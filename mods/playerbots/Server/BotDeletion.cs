using GameServer.Core.Accounts;
using GameServer.Storage;

namespace GameServer.Modules.PlayerBots;

/// <summary>Deletes the bots over the limit for good. A random bot is disposable: no copy is kept and nobody is asked. What is
/// not provably a bot's (<see cref="NotOurs"/>) stays.</summary>
sealed partial class BotDirector
{
    // Run deletes them one at a time. They stay in bots.json until they are gone, so a stop on the way changes nothing.
    readonly List<SavedBot> _extra = [];
    int _deleted;

    bool DeletesExtra => string.Equals(_settings.ExtraBots, "delete", StringComparison.OrdinalIgnoreCase);

    // Bots of other leagues wait for their league to be set again. Only a limit of 0 means every bot there is.
    bool IsExtra(bool elsewhere) => DeletesExtra && _bots.Count + _refused >= _settings.MaxBots && (!elsewhere || _settings.MaxBots <= 0);

    /// <summary>Deletes the next bot over the limit. False when there is none, or the last save of each is still under way.</summary>
    internal bool DeleteExtra()
    {
        SavedBot? next;
        lock (_bots) next = _extra.Find(s => !_closing.TryGetValue(s.CharacterId, out var end) || end.IsCompleted);
        if (next is null) return false;
        string? why;
        try { why = Delete(next); }
        catch (Exception error) { why = $"it could not be deleted: {error.Message}"; }
        lock (_bots)
        {
            _extra.Remove(next);
            if (why is not null) _held.Add(next);
        }
        if (why is not null) Report(next.Account, next.Name, why);
        else
        {
            _deleted++;
            _log.Write(next.Account, next.Name, "deleted: over the limit");
        }
        if (_extra.Count == 0) _console($"bots: deleted {_deleted} over the limit of {_settings.MaxBots}");
        return true;
    }

    // Why it is left alone, or null once it is gone. Characters and accounts are two files, and SQLite keeps a transaction whole
    // within each of them only. The character goes first: a stop in between leaves an empty bot account, which the next start deletes.
    string? Delete(SavedBot s)
    {
        string? why = Saves.Atomically(() =>
        {
            if (_accounts.GetAccount(s.AccountId) is not { } account) return "the account is gone";
            if (_accounts.GetCharacter(s.CharacterId) is { } character)
            {
                if (NotOurs(new() { AccountId = account.Id, CharacterId = character.Id, Account = account.Name, Name = character.Name,
                    Class = character.Class, PeerId = 0 }, deleting: true) is { } refused) return refused;
                // What a failed save left in the server's memory would be written again later.
                if (_closing.TryGetValue(character.Id, out var end) && !Bot.IsSaved(end)) return "its last save failed, so it waits for a restart";
                if (Program.InGame.Keys.Any(p => p.Character.Id == character.Id)) return "someone is playing it";
                DeleteCharacter(character, account.Name);
            }
            else if (!IsEmptyBot(account)) return "the account is not an empty bot account";
            Execute("DELETE FROM account_friends WHERE owner = $v OR friend = $v", account.Id.ToString());
            return null;
        });
        return why ?? Saves.Atomically(() =>
        {
            if (_accounts.GetAccount(s.AccountId) is not { } account || !IsEmptyBot(account)) return "its account changed while it was deleted";
            Execute("DELETE FROM accounts WHERE id = $v", account.Id.ToString());
            return null;
        });
    }

    bool IsEmptyBot(Account account) => IsBot(account) && _accounts.CharactersOf(account.Id).Count == 0;

    // The character and what the server keeps under its account's name. The server remembers the rows it wrote by a save's number, and
    // SQLite gives a deleted save's number to the next one. So each save is emptied by the server's own writer first, and its memory is
    // right for whoever gets the number. Rows that writer does not know make the DELETE fail (foreign keys), which undoes it all.
    void DeleteCharacter(GameServer.Core.Accounts.Character character, string account)
    {
        BotPlay.DropUnsaved(character.Name);
        CharacterEquipmentState.Replaced(character.Name);
        CharacterSaves.Write(character.Name, new([]));
        Execute("DELETE FROM character_saves WHERE name = $v AND deleted_utc IS NULL", character.Name);
        _accounts.DeleteCharacter(character.Id);
        // A bot in a party picks up gold, which is its account's.
        foreach (string? league in new[] { null, character.League, character.HardcoreDeath?.SourceLeague })
            foreach (string kind in new[] { "", "guild:", "trade:" })
            {
                string key = kind + AccountStash.Key(account, league);
                if (Saves.LoadStash(key) is not { } stash) continue;
                for (int tab = 0; tab < stash.Tabs.Count; tab++) Saves.PutStashTab(key, tab, []);
                Saves.PutStash(key, new([]));
                Execute("DELETE FROM stash_saves WHERE account = $v", key);
                AccountStash.Forget(key);
            }
        List<string> villages = [];
        using (var command = Saves.Db.Command("SELECT name FROM sqlite_master WHERE type = 'table' AND name GLOB 'village_*'"))
        using (var rows = command.ExecuteReader())
            while (rows.Read()) villages.Add(rows.GetString(0));
        foreach (string table in villages) Execute($"DELETE FROM {table} WHERE account = $v", account);
    }

    static void Execute(string sql, string value)
    {
        using var command = Saves.Db.Command(sql, ("$v", value));
        command.ExecuteNonQuery();
    }
}
