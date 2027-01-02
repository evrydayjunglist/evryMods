using System.Text.Json;
using GameServer.Core.Accounts;
using GameServer.Modules.PlayerBots;
using GameServer.Storage;
using static GameServer.Gateway.Tests.BotOwnershipTests;

namespace GameServer.Gateway.Tests;

/// <summary>Bots over the limit: gone for good, and nothing else with them.</summary>
public class BotDeletionTests
{
    // Every row of every table of both databases.
    static List<string> Everything() => Saves.Db.Read(() =>
    {
        List<string> tables = [], rows = [];
        foreach (string file in new[] { "main", "auth" })
        {
            using var names = Saves.Db.Command($"SELECT name FROM {file}.sqlite_master WHERE type = 'table' AND name <> 'sqlite_sequence'");
            using var r = names.ExecuteReader();
            while (r.Read()) tables.Add($"{file}.{r.GetString(0)}");
        }
        foreach (string table in tables)
        {
            using var all = Saves.Db.Command($"SELECT * FROM {table}");
            using var r = all.ExecuteReader();
            while (r.Read())
            {
                var values = new object[r.FieldCount];
                r.GetValues(values);
                rows.Add($"{table}: {string.Join(" | ", values)}");
            }
        }
        rows.Sort(StringComparer.Ordinal);
        return rows;
    });

    static void Sql(string sql) => Saves.Atomically(() => { using var c = Saves.Db.Command(sql); c.ExecuteNonQuery(); });
    static long SaveId(string name) => World.Count($"SELECT id FROM character_saves WHERE name = '{name}' AND deleted_utc IS NULL");
    static string Items(string name) => JsonSerializer.Serialize(Saves.LoadCharacter(name)!.Inventories);
    static void DeleteAll(BotDirector director) { while (director.DeleteExtra()) { } }
    static void List(World world, params Bot[] bots) => File.WriteAllText(world.State, JsonSerializer.Serialize(bots.Select(Entry)));
    static List<CharacterSaves.SavedPlacement> Belongings => BotPlay.BuildControlledPlayer(CharacterClass.Witch, 40).Inventories.Values.First(i => i.Count > 0);

    static void InterruptDeletion(World world, Bot bot)
    {
        Sql("CREATE TRIGGER auth.interrupt BEFORE DELETE ON accounts BEGIN SELECT RAISE(ABORT, 'interrupted'); END");
        var director = world.Director(max: 0, extra: "delete");
        try { world.Run(director, () => DeleteAll(director)); }
        finally { Sql("DROP TRIGGER auth.interrupt"); }
        Assert.Null(Store.GetCharacter(bot.CharacterId));
        Assert.NotNull(Store.GetAccount(bot.AccountId));
    }

    // What an account has beside its character: tabs with an item, gold, a guild and a merchant stash, a village and friends.
    static void FillAccount(World world, Bot bot, string league)
    {
        string key = AccountStash.Key(bot.Account, league);
        foreach (string stash in new[] { key, "guild:" + key, "trade:" + key })
        {
            AccountStash.For(stash, Program.Items).AddGold(50);
            Saves.PutStash(stash, new([new("1", 0, 1, 2, 3, []), new("2", 0, 1, 2, 3, [])], Gold: 50, ModuleData: new() { ["a"] = "b" }));
            Saves.PutStashTab(stash, 1, Belongings);
        }
        Sql($"INSERT INTO village_towns (account, league) VALUES ('{bot.Account}', '{league}')");
        Sql($"INSERT INTO village_resources (account, league, resource_id) VALUES ('{bot.Account}', '{league}', 1)");
        var friends = new SqliteFriendStore(Saves.Db);
        Assert.True(friends.Add(world.Human.AccountId, bot.AccountId) && friends.Add(bot.AccountId, world.Human.AccountId));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Lowering_the_limit_leaves_the_databases_as_if_the_extra_bots_never_were(bool listed)
    {
        using var world = new World();
        // Without the file the oldest stay, whatever their names.
        Bot first = MakeBot("Yara", "1_3_town", 15), second = MakeBot("Bram"), elsewhere = MakeBot("Zed", league: "Gone");
        // Names like the ones that go: another account's stashes, and a table of another mod.
        foreach (string key in new[] { "Cora", "Cora_bot2", "Cora_bot-x (Gone)", "guild:g:Cora_bot", "league:Cora_bot" }) Saves.PutStash(key, new([], Gold: 1));
        Sql("CREATE TABLE village_history (account TEXT, note TEXT) STRICT; INSERT INTO village_history VALUES ('Cora_bot', 'a')");
        var before = Everything();
        Bot third = MakeBot("Cora", "1_3_town", 15), fourth = MakeBot("Dorn", "2_11_endgame_town", 90);
        FillAccount(world, third, "Standard");
        EarnUnsaved("Cora");
        if (listed) List(world, first, second, third, fourth);

        var director = world.Director(max: 2, extra: "delete");
        world.Run(director, () =>
        {
            DeleteAll(director);
            Assert.Equal(["Yara", "Bram"], director._bots.Select(b => b.Name));
            Checkpoint();
            Assert.Equal(before, Everything());
        });
        string state = File.ReadAllText(world.State);
        Assert.DoesNotContain("Cora", state);
        Assert.DoesNotContain("Dorn", state);
        Assert.NotNull(Store.GetCharacter(elsewhere.CharacterId));
        Assert.Contains(world.Said, line => line.Contains("deleted 2"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_oldest_bot_stays_even_if_the_file_is_partial_or_out_of_order(bool partial)
    {
        using var world = new World();
        var older = MakeBot("Yara");
        var newer = MakeBot("Bram");
        if (partial) List(world, newer);
        else List(world, newer, older);
        var director = world.Director(max: 1, extra: "delete");
        world.Run(director, () =>
        {
            DeleteAll(director);
            Assert.Equal(older.CharacterId, Assert.Single(director._bots).CharacterId);
        });
        Assert.Null(Store.GetAccount(newer.AccountId));
    }

    [Theory]
    [InlineData("Gone", "Gone", 1)]
    [InlineData("Gone", "Standard", 1)]
    [InlineData("Standard", "Gone", 2)]
    [InlineData("Standard", "Standard", 2)]
    public void A_shared_account_takes_one_place_only_in_its_league(string league, string siblingLeague, int max)
    {
        using var world = new World();
        var first = MakeBot("Alda", league: league);
        var original = Store.GetCharacter(first.CharacterId)!;
        var sibling = original with { Id = Guid.NewGuid(), Name = "Sibling", League = siblingLeague, CreatedUtc = original.CreatedUtc.AddHours(1) };
        Store.AddCharacter(sibling);
        var second = MakeBot("Bram");
        if (league == "Standard") List(world, first, With(first, first.AccountId, sibling.Id, sibling.Name), second);
        var before = Everything();
        var director = world.Director(max: max, extra: "delete");
        world.Run(director, () =>
        {
            DeleteAll(director);
            Assert.Equal(second.CharacterId, Assert.Single(director._bots).CharacterId);
            Assert.Equal(before, Everything());
        });
    }

    [Fact]
    public void Zero_deletes_every_bot_of_every_league_and_raising_it_brings_none_back()
    {
        using var world = new World();
        var before = Everything();
        Bot here = MakeBot("Alda"), there = MakeBot("Bram", league: "Gone"), dead = MakeBot("Cora"), moved = MakeBot("Dorn", league: "Gone");
        FillAccount(world, there, "Gone");
        // From a league it was in before.
        foreach (string kind in new[] { "", "guild:", "trade:" }) Saves.PutStash(kind + "Alda_bot (Older)", new([], Gold: 1));
        // A death moves the character, and what it had in the Hardcore league stays under that league.
        FillAccount(world, dead, "Hardcore");
        Happen(world, dead, "hardcore");
        Sql("UPDATE account_characters SET hardcore_death_league = 'Hardcore' WHERE name = 'Cora'");
        List(world, here, moved);
        // The setting's own default, and the director's own loop.
        string folder = Path.GetDirectoryName(world.State)!;
        var wipe = new BotDirector(new(MaxBots: 0), [], new BotLog(folder), _ => { }, world.State);
        wipe.Start();
        try { Assert.True(SpinWait.SpinUntil(() => Store.Accounts().Count == 1, TimeSpan.FromSeconds(20))); }
        finally { wipe.Stop(); }
        Assert.Equal(before, Everything());
        Assert.Equal("[]", File.ReadAllText(world.State));

        var raised = world.Director(max: 5, extra: "delete");
        world.Run(raised, () => Assert.Empty(raised._bots));
        Assert.Equal(before, Everything());
    }

    [Fact]
    public void Whoever_gets_a_deleted_bots_name_or_numbers_gets_nothing_of_the_bot_and_keeps_their_own()
    {
        using var world = new World();
        var bot = MakeBot("Example", "1_3_town", 40);
        FillAccount(world, bot, "Standard");
        long save = SaveId("Example"), stash = World.Count("SELECT max(id) FROM stash_saves");
        string items = Items("Example");
        var build = Saves.LoadCharacter("Example")!;
        EarnUnsaved("Example");
        CharacterEquipmentState.Inactive["Example"] = [1];
        var director = world.Director(max: 0, extra: "delete");
        world.Run(director, () => DeleteAll(director));
        Assert.False(CharacterEquipmentState.Inactive.ContainsKey("Example"));

        // The same items, which the server would take for written already if it still remembered them under this number.
        Assert.True(new AccountService(Store).CreateCharacter(world.Human.AccountId, "Example", CharacterClass.Ranger).Ok);
        CharacterSaves.Write("Example", build);
        Checkpoint();
        Assert.Equal((save, items, build.Experience), (SaveId("Example"), Items("Example"), Saves.LoadCharacter("Example")!.Experience));
        foreach (string key in new[] { "Human_bot", "guild:Human_bot", "trade:Human_bot" })
        {
            Saves.PutStash(key, new([new("1", 0, 1, 2, 3, []), new("2", 0, 1, 2, 3, [])], Gold: 50, ModuleData: new() { ["a"] = "b" }));
            Saves.PutStashTab(key, 1, Belongings);
            Assert.Equal((2, "b", Belongings.Count), (Saves.LoadStash(key)!.Tabs.Count, Saves.LoadStash(key)!.ModuleData!["a"], Saves.LoadStashTab(key, 1)!.Count));
        }
        Assert.Equal(stash, World.Count("SELECT max(id) FROM stash_saves"));
        Assert.True(new AccountService(Store).Register("Example_bot", "fictional").Ok);
        foreach (string kind in new[] { "", "guild:", "trade:" }) Assert.Equal(0u, AccountStash.For(kind + "Example_bot", Program.Items).Gold);
    }

    [Theory]
    [InlineData("password", "a person's")]
    [InlineData("sibling", "character")]
    [InlineData("import", "imported a build")]
    [InlineData("other character", "not the one the account was made with")]
    [InlineData("letter case", "letter case")]
    [InlineData("account letter case", "renamed")]
    [InlineData("crossed letter case", "renamed")]
    [InlineData("renamed", "renamed")]
    [InlineData("renamed account", "renamed")]
    public void What_is_not_provably_a_bots_is_never_deleted(string change, string said)
    {
        foreach (bool listed in new[] { true, false })
        {
            using var world = new World();
            var bot = MakeBot(change.EndsWith("letter case") ? "Лада" : "Example");
            FillAccount(world, bot, "Standard");
            if (listed) List(world, bot);
            if (change == "renamed") Assert.True(Store.RenameCharacter(bot.CharacterId, "Claimed"));
            else if (change == "renamed account") Store.UpdateAccount(Store.GetAccount(bot.AccountId)! with { Name = "Claimed" });
            else Happen(world, bot, change);
            var before = Everything();
            // At every start, and as many times.
            for (int start = 0; start < 2; start++)
            {
                var director = world.Director(max: 0, extra: "delete");
                world.Run(director, () => DeleteAll(director));
                Assert.Equal(before, Everything());
            }
            // With a password it is a person's, which is nothing to talk about.
            if (change != "password") Assert.Contains(world.Said, line => line.Contains(said));
            else Assert.DoesNotContain(world.Said, line => line.Contains("delet") || line.Contains(bot.Name));
        }
    }

    [Fact]
    public void A_state_file_that_lists_a_persons_character_does_not_delete_it()
    {
        using var world = new World();
        var bot = MakeBot("Example");
        List(world, With(bot, world.Human.AccountId, world.Human.Id, "Untouched"), With(bot, world.Human.AccountId, bot.CharacterId, "Example"),
            With(bot, bot.AccountId, world.Human.Id, "Example"), With(bot, Guid.NewGuid(), Guid.NewGuid(), "Nobody"));
        var director = world.Director(max: 0, extra: "delete");
        world.Run(director, () => DeleteAll(director));
        // World checks the person's. The bot is found by its own account.
        Assert.Null(Store.GetAccount(bot.AccountId));
        Assert.DoesNotContain(world.Said, line => line.Contains("Untouched"));
    }

    [Theory]
    [InlineData("under way")]
    [InlineData("failed")]
    [InlineData("played")]
    public void A_bot_the_server_still_holds_is_not_deleted(string why)
    {
        using var world = new World();
        using var wire = new PartyFollowerTests.Wire();
        var bot = MakeBot("Example");
        var before = Everything();
        var closing = new TaskCompletionSource<bool>();
        if (why == "failed") closing.SetResult(false);
        if (why != "played") AppContext.SetData("LocalExile.PlayerBots.Closing", new Dictionary<Guid, Task<bool>> { [bot.CharacterId] = closing.Task });
        var director = world.Director(max: 0, extra: "delete");
        if (why == "under way")
        {
            // A stop before it was its turn.
            world.Run(director, () => { });
            Assert.Contains("Example", File.ReadAllText(world.State));
            director = world.Director(max: 0, extra: "delete");
        }
        if (why == "played") world.Runtime.PlayerOf(new InstanceState(), wire, "Example").Character.Id = bot.CharacterId;
        world.Run(director, () =>
        {
            DeleteAll(director);
            Assert.Equal(before, Everything());
            if (why != "under way") return;
            closing.SetResult(true);
            DeleteAll(director);
            Assert.Null(Store.GetAccount(bot.AccountId));
        });
        Assert.Equal(why != "under way", File.ReadAllText(world.State).Contains("Example"));
        // The next start finds it free.
        foreach (var playing in Program.InGame.Keys) Program.InGame.TryRemove(playing, out _);
        AppContext.SetData("LocalExile.PlayerBots.Closing", null);
        var next = world.Director(max: 0, extra: "delete");
        world.Run(next, () => DeleteAll(next));
        Assert.Null(Store.GetAccount(bot.AccountId));
    }

    [Theory]
    [InlineData("waiting")]
    [InlineData("empty")]
    [InlineData("half deleted")]
    public void An_account_someone_takes_over_at_the_last_moment_is_left_to_them(string when)
    {
        using var world = new World();
        var bot = MakeBot("Example");
        FillAccount(world, bot, "Standard");
        if (when == "empty") InterruptDeletion(world, bot);
        List<string>? taken = null;
        void Take() => Assert.True(new AccountService(Store).SetPassword(bot.Account, "fictional").Ok);
        var director = world.Director(max: 0, extra: "delete");
        // Between the two files: after the character's check, before the account's.
        if (when == "half deleted") Saves.FailWrite = name => { if (name == "Example") Take(); return false; };
        try { world.Run(director, () => { if (when != "half deleted") { Take(); taken = Everything(); } DeleteAll(director); }); }
        finally { Saves.FailWrite = null; }
        if (taken is not null) Assert.Equal(taken, Everything());
        Assert.NotNull(Store.GetAccount(bot.AccountId));
        Assert.Equal(when == "waiting", Store.GetCharacter(bot.CharacterId) is not null);
    }

    [Fact]
    public void A_person_who_took_over_a_bot_takes_no_place_among_the_bots()
    {
        using var world = new World();
        Bot first = MakeBot("Alda"), second = MakeBot("Bram"), third = MakeBot("Cora");
        void Take(Bot bot) => Assert.True(new AccountService(Store).SetPassword(bot.Account, "fictional").Ok);
        List(world, first, second, third);
        Take(first);
        var director = world.Director(max: 2, extra: "delete");
        world.Run(director, () =>
        {
            Assert.Equal(["Bram", "Cora"], director._bots.Select(b => b.Name));
            Assert.False(director.DeleteExtra());
        });
        // While the server runs, a new bot comes for it.
        director = world.Director(max: 1);
        director._bots.Add(second);
        Take(second);
        second.QuestIndex = 1;
        Assert.Throws<InvalidOperationException>(() => director.BeginQuest(second, DateTime.UtcNow));
        director.EnsureTownPopulation([], DateTime.UtcNow.AddDays(1));
        Assert.NotEqual("Bram", Assert.Single(director._bots).Name);
        director.Stop();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_bot_left_alone_takes_one_place_and_none_over_the_limit(bool listed)
    {
        using var world = new World();
        Bot first = MakeBot("Alda"), second = MakeBot("Bram"), third = MakeBot("Cora");
        Happen(world, first, "sibling");
        Happen(world, third, "import");
        if (listed) List(world, first, second, third);
        var director = world.Director(max: 2);
        world.Run(director, () =>
        {
            var resumed = Assert.Single(director._bots);
            Assert.Equal("Bram", resumed.Name);
            Assert.True(new AccountService(Store).SetPassword(second.Account, "fictional").Ok);
            (resumed.BuildUnchecked, resumed.QuestIndex) = (false, 1);
            Assert.Throws<InvalidOperationException>(() => director.BeginQuest(resumed, DateTime.UtcNow));
            // One new bot for the person's. The first one's place stays its own.
            for (int day = 1; day < 4; day++) director.EnsureTownPopulation([], DateTime.UtcNow.AddDays(day));
            Assert.NotEqual("Bram", Assert.Single(director._bots).Name);
        });
    }

    [Fact]
    public void An_unlisted_bot_account_with_two_characters_still_takes_a_place()
    {
        using var world = new World();
        Happen(world, MakeBot("Alda"), "sibling");
        MakeBot("Bram");
        var director = world.Director(max: 1);
        world.Run(director, () => Assert.Empty(director._bots));
    }

    [Theory]
    [InlineData("disk")]
    [InlineData("commit")]
    [InlineData("unknown table")]
    public void A_deletion_that_fails_changes_nothing_and_is_tried_again_at_the_next_start(string failure)
    {
        using var world = new World();
        var bot = MakeBot("Example", "1_3_town", 40);
        FillAccount(world, bot, "Standard");
        uint? earned = (Saves.LoadCharacter("Example")!.Experience ?? 0) + 5;
        EarnUnsaved("Example");
        var beforeCommit = Saves.Db.BeforeCommit;
        if (failure == "disk") Saves.FailWrite = name => name == bot.Account;
        else if (failure == "commit") Saves.Db.BeforeCommit = (db, writes) =>
        {
            beforeCommit?.Invoke(db, writes);
            if (writes) throw new IOException("commit failed");
        };
        // What a later LocalExile or another mod may add.
        else Sql($"CREATE TABLE character_later (save INTEGER NOT NULL REFERENCES character_saves (id)) STRICT; INSERT INTO character_later SELECT id FROM character_saves WHERE name = 'Example'");
        var before = Everything();
        try
        {
            var director = world.Director(max: 0, extra: "delete");
            world.Run(director, () => DeleteAll(director));
            Assert.Equal(before, Everything());
            Assert.Contains(world.Said, line => line.Contains("its deletion did not finish"));
            Assert.Contains("Example", File.ReadAllText(world.State));
        }
        finally { Saves.FailWrite = null; Saves.Db.BeforeCommit = beforeCommit; }
        // What the server had not saved yet is still there.
        Checkpoint();
        Assert.Equal(earned, Saves.LoadCharacter("Example")!.Experience);
        if (failure == "unknown table") Sql("DELETE FROM character_later");
        var next = world.Director(max: 0, extra: "delete");
        world.Run(next, () => DeleteAll(next));
        Assert.Null(Store.GetAccount(bot.AccountId));
        Assert.Equal(1, World.Count("SELECT count(*) FROM character_saves"));
    }

    [Theory]
    [InlineData("delete", 0)]
    [InlineData("delete", 5)]
    [InlineData("keep", 0)]
    public void An_interrupted_deletion_is_finished_by_the_next_start(string extra, int max)
    {
        using var world = new World();
        var bot = MakeBot("Example");
        List(world, bot);
        // What a stop between the two files leaves: characters.db is done, auth.db is not.
        Saves.PutStash("Example_bot (Older)", new([], Gold: 1));
        InterruptDeletion(world, bot);
        Assert.Null(Saves.LoadStash("Example_bot (Older)"));
        File.Delete(world.State);
        // A new account has no character yet either.
        var person = new AccountService(Store).Register("Newcomer", "fictional").Value!;
        var director = world.Director(max: max, extra: extra);
        world.Run(director, () => { Assert.Empty(director._bots); DeleteAll(director); });
        Assert.Equal(extra == "keep", Store.GetAccount(bot.AccountId) is not null);
        Assert.Equal(extra == "keep" ? 1 : 0, World.Count("SELECT count(*) FROM meta WHERE key LIKE 'playerbots/deleting/%'"));
        Assert.Equal(extra == "keep", world.Said.Any(line => line.Contains("extraBots is keep")));
        Assert.Equal(person, Store.GetAccount(person.Id));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void An_empty_bot_account_takes_nothing_of_a_person_whose_name_differs_only_in_letter_case(bool personIsThere)
    {
        using var world = new World();
        var bot = MakeBot("Лада");
        InterruptDeletion(world, bot);
        // The database keeps these two apart. Without the person's account it is what one left.
        if (personIsThere) AddLegacyAccount(world, "лада_bot");
        foreach (string key in new[] { "лада_bot", "guild:лада_bot (Gone)" }) Saves.PutStash(key, new([], Gold: 50));
        var stashes = Everything().Where(row => row.Contains("лада")).ToList();
        var director = world.Director(max: 0, extra: "delete");
        world.Run(director, () => DeleteAll(director));
        Assert.Equal(stashes, Everything().Where(row => row.Contains("лада")));
        Assert.Equal(personIsThere, Store.GetAccount(bot.AccountId) is not null);
    }

    [Fact]
    public void Deleting_a_bot_leaves_the_stash_and_village_of_a_name_in_other_letters()
    {
        using var world = new World();
        Bot[] bots = [MakeBot("Лада"), MakeBot("Example")];
        // What persons' accounts that are gone left.
        foreach (string key in new[] { "лада_bot", "guild:лада_bot (Gone)" }) Saves.PutStash(key, new([], Gold: 50));
        Sql("INSERT INTO village_towns (account, league) VALUES ('example_BOT', 'Standard')");
        List<string> Left() => Everything().Where(row => row.Contains("лада") || row.Contains("example_BOT")).ToList();
        var before = Left();
        var director = world.Director(max: 0, extra: "delete");
        world.Run(director, () => DeleteAll(director));
        Assert.Equal(before, Left());
        Assert.All(bots, bot => Assert.Null(Store.GetAccount(bot.AccountId)));
    }

    [Fact]
    public void The_retry_marker_is_removed_only_after_the_account_deletion_commits()
    {
        using var world = new World();
        var bot = MakeBot("Example");
        Sql("CREATE TRIGGER pause_cleanup BEFORE DELETE ON meta WHEN old.key LIKE 'playerbots/deleting/%' BEGIN SELECT RAISE(ABORT, 'interrupted'); END");
        var director = world.Director(max: 0, extra: "delete");
        world.Run(director, () => Assert.True(director.DeleteExtra()));
        Assert.Equal(1, World.Count("SELECT count(*) FROM meta WHERE key LIKE 'playerbots/deleting/%'"));
        Assert.Null(Store.GetAccount(bot.AccountId));
        Assert.Null(Store.GetCharacter(bot.CharacterId));
    }

    [Fact]
    public void An_empty_account_is_not_evidence_of_an_interrupted_deletion()
    {
        using var world = new World();
        var bot = MakeBot("Example");
        FillAccount(world, bot, "Standard");
        Store.UpdateCharacter(Store.GetCharacter(bot.CharacterId)! with { AccountId = world.Human.AccountId });
        var before = Everything();
        var director = world.Director(max: 0, extra: "delete");
        world.Run(director, () => DeleteAll(director));
        Assert.Equal(before, Everything());
    }

    [Theory]
    [InlineData("Claimed_bot", true)]
    [InlineData("Claimed", true)]
    [InlineData("Example_bot", false)]
    public void An_empty_bot_account_someone_renamed_stays_and_one_in_other_letters_keeps_its_village(string name, bool stays)
    {
        using var world = new World();
        var bot = MakeBot("Example");
        InterruptDeletion(world, bot);
        Store.UpdateAccount(Store.GetAccount(bot.AccountId)! with { Name = name });
        // What a person's account that is gone left: the village tables do not tell English letter case apart by themselves.
        Sql("INSERT INTO village_towns (account, league) VALUES ('example_BOT', 'Standard')");
        var director = world.Director(max: 0, extra: "delete");
        world.Run(director, () => DeleteAll(director));
        Assert.Equal(stays, Store.GetAccount(bot.AccountId) is not null);
        Assert.Equal(1, World.Count("SELECT count(*) FROM village_towns"));
    }

    [Fact]
    public void Extra_bots_are_deleted_unless_the_setting_says_otherwise()
    {
        using var settings = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "settings.json")));
        Assert.Equal("delete", settings.RootElement.GetProperty("settings").GetProperty("extraBots").GetProperty("default").GetString());
        Assert.Equal("delete", JsonSerializer.Deserialize<BotSettings>("{}")!.ExtraBots);
    }

    [Theory]
    [InlineData(null, "delete")]
    [InlineData("""{"maxBots":0}""", "delete")]
    [InlineData("""{"maxBots":0,"mcpEnabled":true,"mcpPort":1,"mcpLeaseSeconds":5}""", "delete")]
    [InlineData("""{"maxBots":0,"mcpPort ":1}""", "keep")]
    [InlineData("""{"extraBots":"keepp","mcpEnabled":true}""", "keep")]
    [InlineData("""{"maxBots":0,"extraBot":"keep"}""", "keep")]
    [InlineData("""{"maxBots":0,"extraBots":"keep"}""", "keep")]
    [InlineData("""{"maxBots":0,"extraBots":"keepp"}""", "keep")]
    [InlineData("""{"maxBots":-1}""", "keep")]
    [InlineData("{", "keep")]
    public void Only_valid_settings_can_delete_bots(string? values, string expected) =>
        Assert.Equal(expected, PlayerBotsModule.ReadSettings(AppContext.BaseDirectory, values, _ => { }).ExtraBots);

    [Fact]
    public void Kept_bots_come_back_with_their_progress_before_any_new_one_and_can_still_be_deleted()
    {
        using var world = new World();
        Bot first = MakeBot("Alda"), second = MakeBot("Bram", "1_3_town", 15);
        second.Deaths = 3;
        List(world, first, second);
        var before = Everything();
        var kept = world.Director(max: 1);
        world.Run(kept, () =>
        {
            Assert.False(kept.DeleteExtra());
            Assert.Equal("Alda", Assert.Single(kept._bots).Name);
            kept.EnsureTownPopulation([], DateTime.UtcNow.AddDays(1));
            Assert.Equal(before, Everything());
        });
        var raised = world.Director(max: 2, extra: "delete");
        world.Run(raised, () =>
        {
            Assert.False(raised.DeleteExtra());
            Assert.Equal([("Alda", 0), ("Bram", 3)], raised._bots.Select(b => (b.Name, b.Deaths)));
        });
        world.Run(world.Director(max: 1), () => { });
        var lowered = world.Director(max: 1, extra: "delete");
        world.Run(lowered, () => DeleteAll(lowered));
        Assert.Null(Store.GetAccount(second.AccountId));
        Assert.NotNull(Store.GetAccount(first.AccountId));
    }
}
