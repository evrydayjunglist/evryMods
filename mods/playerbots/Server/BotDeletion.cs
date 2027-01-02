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
        Task<bool>? end = null;
        lock (_bots) next = _extra.Find(s => !_closing.TryGetValue(s.CharacterId, out end) || end.IsCompleted);
        if (next is null) return false;
        string? why;
        // Hold the connection lock through the commit and cache cleanup so a checkpoint cannot race them.
        try { why = Saves.Db.Read(() => Delete(next, end)); }
        catch (Exception error) { why = $"its deletion did not finish: {error.Message}"; }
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
            // Keep the marker until auth.db commits. A crash here only leaves a marker for an account that is gone.
            try { Saves.Atomically(() => Execute("DELETE FROM meta WHERE key = $v", PendingDeletion(next.AccountId))); }
            catch (Exception error) { _log.Error(next.Account, next.Name, error); }
        }
        if (_extra.Count == 0) _console($"bots: deleted {_deleted} over the limit of {_settings.MaxBots}");
        return true;
    }

    // An empty marked account can also mean its character moved away. Only resume a deletion the character database committed.
    static string PendingDeletion(Guid account) => $"playerbots/deleting/{account:N}";

    // Why it is left alone, or null once it is gone. Characters and accounts are two files, and SQLite keeps a transaction whole
    // within each of them only. The character goes first: a stop in between leaves an empty bot account, which the next start deletes.
    string? Delete(SavedBot s, Task<bool>? end)
    {
        (string Name, List<string> Stashes)? removed = null;
        string? why = Saves.Atomically(() =>
        {
            if (_accounts.GetAccount(s.AccountId) is not { } account) return "the account is gone";
            if (_accounts.GetCharacter(s.CharacterId) is { } character)
            {
                if (NotOurs(new() { AccountId = account.Id, CharacterId = character.Id, Account = account.Name, Name = character.Name,
                    Class = character.Class, PeerId = 0 }, deleting: true) is { } refused) return refused;
                // What a failed save left in the server's memory would be written again later.
                if (end is not null && !Bot.IsSaved(end)) return "its last save failed, so it waits for a restart";
                if (Program.InGame.Keys.Any(p => p.Character.Id == character.Id)) return "someone is playing it";
                DeleteCharacter(character);
                removed = (character.Name, DeleteBelongings(account));
                Saves.Db.SetMeta(PendingDeletion(account.Id), account.Name);
            }
            return null;
        });
        if (removed is { } bot)
        {
            BotPlay.DropUnsaved(bot.Name);
            CharacterEquipmentState.Replaced(bot.Name);
            foreach (string key in bot.Stashes) AccountStash.Forget(key);
        }
        return why ?? Saves.Atomically(() =>
        {
            if (_accounts.GetAccount(s.AccountId) is not { } account || !IsEmptyBot(account)
                || Saves.Db.GetMeta(PendingDeletion(account.Id)) != account.Name) return "its account changed while it was deleted";
            if (NameClash("", account.Name) is { } clash) return clash;
            Execute("DELETE FROM accounts WHERE id = $v", account.Id.ToString());
            return null;
        });
    }

    bool IsEmptyBot(Account account) => IsBot(account) && _accounts.CharactersOf(account.Id).Count == 0;

    // The server remembers the rows it wrote by a save's number, and SQLite gives a deleted save's number to the next one. So each
    // save is emptied by the server's own writer first, and its memory is right for whoever gets the number. Rows that writer does
    // not know make the DELETE fail (foreign keys), which undoes it all.
    void DeleteCharacter(GameServer.Core.Accounts.Character character)
    {
        CharacterSaves.Write(character.Name, new([]));
        Execute("DELETE FROM character_saves WHERE name = $v AND deleted_utc IS NULL", character.Name);
        _accounts.DeleteCharacter(character.Id);
    }

    // The server's own tables of a village (VillageStore): another mod's may have a name like these.
    static readonly string[] Villages = ["towns", "resources", "farm_plots", "workers", "recruits", "ships", "port_quotas", "map_devices",
        "reward_items", "disenchant_queue"];

    // What the server keeps under the account's name and number. A bot in a party picks up gold, which is its account's.
    static List<string> DeleteBelongings(Account account)
    {
        var stashes = StashKeys(account.Name, StringComparison.Ordinal);
        foreach (string key in stashes)
        {
            for (int tab = Saves.LoadStash(key)!.Tabs.Count - 1; tab >= 0; tab--) Saves.PutStashTab(key, tab, []);
            Saves.PutStash(key, new([]));
            Execute("DELETE FROM stash_saves WHERE account = $v", key);
        }
        foreach (string table in Villages) Execute($"DELETE FROM village_{table} WHERE account = $v COLLATE BINARY", account.Name);
        Execute("DELETE FROM account_friends WHERE owner = $v OR friend = $v", account.Id.ToString());
        return stashes;
    }

    // The account's own stash, its guild tabs and its merchant tabs, in every league it ever was in. No account's name holds a colon
    // or a space, so nobody else's key looks like one of these.
    static List<string> StashKeys(string account, StringComparison letters) => Saves.Db.Read(() =>
    {
        List<string> keys = [];
        using var command = Saves.Db.Command("SELECT account FROM stash_saves");
        using var rows = command.ExecuteReader();
        while (rows.Read())
        {
            string key = rows.GetString(0), owner = key.StartsWith("guild:") || key.StartsWith("trade:") ? key[6..] : key;
            if (owner.Equals(account, letters) || owner.StartsWith(account + " (", letters)) keys.Add(key);
        }
        return keys;
    });

    // An account that is gone can have left these, and they may be a person's. The server's memory does not tell letter case apart.
    static bool HasBelongings(string account) => StashKeys(account, StringComparison.OrdinalIgnoreCase).Count != 0 || Saves.Db.Read(() =>
    {
        using var command = Saves.Db.Command("SELECT account FROM village_towns");
        using var rows = command.ExecuteReader();
        while (rows.Read()) if (rows.GetString(0).Equals(account, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    });

    static void Execute(string sql, string value)
    {
        using var command = Saves.Db.Command(sql, ("$v", value));
        command.ExecuteNonQuery();
    }
}
