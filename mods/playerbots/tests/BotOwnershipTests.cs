using System.Text.Json;
using GameServer.Core.Accounts;
using GameServer.Modules.PlayerBots;
using GameServer.Storage;

namespace GameServer.Gateway.Tests;

using Character = GameServer.Core.Accounts.Character;

/// <summary>Whose character it is: nothing that is not provably a bot's is written, and with the extra bots kept nothing is deleted
/// (BotDeletionTests has the rest).</summary>
public class BotOwnershipTests
{
    const string Endgame = "2_11_endgame_town";
    static readonly List<BotQuest> Route = [new("Act 1", "1_1_town", "q1", "Test", "Test", false), new("Act 3", "1_3_town", "q2", "Test", "Test", false)];
    internal static SqliteAccountStore Store => new(Saves.Db);

    /// <summary>A bot's account, character and save in the open databases, as Spawn leaves them.</summary>
    internal static Bot MakeBot(string name, string town = "1_1_town", int level = 1, string league = "Standard")
    {
        var now = DateTimeOffset.UtcNow;
        var account = new Account(Guid.NewGuid(), name + "_bot", "PlayerBots:" + Guid.NewGuid().ToString("N"), "", now);
        var character = new Character(Guid.NewGuid(), account.Id, name, CharacterClass.Witch, level, league, town, now, now, town);
        Store.AddAccount(account);
        Store.AddCharacter(character);
        var build = BotPlay.BuildControlledPlayer(character.Class, level);
        CharacterSaves.Write(name, build with { ModuleData = new(build.ModuleData!) { ["witness"] = name } });
        return new Bot { AccountId = account.Id, CharacterId = character.Id, Account = account.Name, Name = name, Class = character.Class,
            PeerId = 1, Town = town, Level = level, GearLevel = level, Gear = ["worn"] };
    }

    internal static object Entry(Bot b) => new { b.AccountId, b.CharacterId, b.Account, b.Name, b.Class, b.Level, b.QuestIndex, b.Deaths,
        b.Town, SecondsLeft = 9999, b.Gear, b.GearLevel };

    // A change only the server's memory holds, as a party kill leaves it: experience and a gem's.
    internal static void EarnUnsaved(string name)
    {
        CharacterSaves.AddExperience(name, 0, xp => xp + 5);
        Assert.NotEmpty(PlayerInventories.For(name, Program.Items).ChangeSocketedGems((_, gem) => gem with { GemExperience = gem.GemExperience + 7 }));
    }
    // What the database holds, without what only the server's memory does.
    static (uint? Experience, int Gems) Stored(string name) => Saves.LoadCharacter(name) is { } s ? (s.Experience,
        s.Inventories.Values.SelectMany(i => i).SelectMany(i => i.Item.Sockets ?? []).Sum(g => g.Gem?.GemExperience ?? 0)) : default;
    // What the Gateway's timer does, and its shutdown.
    internal static void Checkpoint() { CharacterSaves.SaveExperience(); PlayerInventories.SaveAllUnsaved(); Saves.FlushDirty(); }

    internal sealed class World : IDisposable
    {
        readonly string dir = Directory.CreateTempSubdirectory("bot-owner-").FullName;
        readonly PartyFollowerTests.Runtime runtime = new();
        readonly string before;
        public readonly List<string> Said = [];
        public readonly Character Human;
        public string State => Path.Combine(dir, "bots.json");
        string Db => Path.Combine(dir, "test.db");

        public World()
        {
            Saves.Open(Db);
            var auth = new AccountService(Store);
            Human = auth.CreateCharacter(auth.Register("Human_bot", "fictional").Value!.Id, "Untouched", CharacterClass.Ranger).Value!;
            CharacterSaves.Write("Untouched", new(new(), Experience: 123_456));
            before = HumanNow();
        }

        public PartyFollowerTests.Runtime Runtime => runtime;
        public BotDirector Director(string mode = "cycling", int max = 5, double deaths = 0, string extra = "keep") => new(new(MaxBots: max, FirstSpawnSeconds: 9999,
            PersistenceMode: mode, DeathChancePerQuest: deaths, TownBotsMode: "organic", ExtraBots: extra), Route, new BotLog(dir), line => { lock (Said) Said.Add(line); }, State);

        // Starts a director and looks at it before its own loop can take a step.
        public void Run(BotDirector director, Action look)
        {
            try { lock (director._bots) { director.Start(); look(); } }
            finally { director.Stop(); }
        }

        string HumanNow() => JsonSerializer.Serialize(new { Account = Store.GetAccount(Human.AccountId), Character = Store.GetCharacter(Human.Id),
            Save = Saves.Get(SaveDatabase.Table.Characters, "Untouched") });
        public static long Count(string sql) => Saves.Db.Read(() => { using var c = Saves.Db.Command(sql); return (long)c.ExecuteScalar()!; });
        public static string Rows(Bot b) => JsonSerializer.Serialize(new { Account = Store.GetAccount(b.AccountId), Character = Store.GetCharacter(b.CharacterId),
            Save = Saves.Get(SaveDatabase.Table.Characters, b.Name) });

        public void Dispose()
        {
            try
            {
                Assert.Equal(before, HumanNow());
                Assert.Equal(0, Count("SELECT count(*) FROM character_saves WHERE deleted_utc IS NOT NULL"));
                Assert.Equal(0, Count("SELECT count(*) FROM account_characters c LEFT JOIN auth.accounts a ON a.id = c.account_id WHERE a.id IS NULL"));
            }
            finally { AppContext.SetData("LocalExile.PlayerBots.Closing", null); runtime.Dispose(); TestEnvironment.ReleaseSaves(Db); Directory.Delete(dir, true); }
        }
    }

    [Theory]
    [InlineData("cycling", null)]
    [InlineData("cycling", "null")]
    [InlineData("cycling", "[]")]
    [InlineData("cycling", "other")]
    [InlineData("persistent", null)]
    public void A_missing_or_old_state_file_deletes_nothing_and_the_bots_go_on_as_they_were(string mode, string? file)
    {
        using var world = new World();
        Bot bot = MakeBot("Example", "1_3_town", 15), other = MakeBot("Other"), elsewhere = MakeBot("Elsewhere", league: "Gone");
        string[] Now() => [World.Rows(bot), World.Rows(other), World.Rows(elsewhere)];
        string[] before = Now();
        if (file is not null) File.WriteAllText(world.State, file == "other" ? JsonSerializer.Serialize(new[] { Entry(other) }) : file);

        world.Run(world.Director(mode, max: 0), () => { });
        Assert.Equal(before, Now());
        if (file is null) File.Delete(world.State); else File.WriteAllText(world.State, "[]");

        var director = world.Director(mode);
        world.Run(director, () =>
        {
            Assert.Equal(new[] { bot.CharacterId, other.CharacterId }.Order(), director._bots.Select(b => b.CharacterId).Order());
            foreach (var resumed in director._bots) director.Step(resumed, DateTime.MinValue, []);
            // Same save, so the same equipment and bag: no new build for want of the file.
            Assert.Equal(before, Now());
        });
    }

    [Theory]
    [InlineData("password", "a person's")]
    [InlineData("sibling", "another character")]
    [InlineData("import", "imported a build")]
    [InlineData("league", "another league")]
    [InlineData("hardcore", "Hardcore")]
    [InlineData("human account", "another account")]
    [InlineData("human character", "another account")]
    [InlineData("other character", "not the one the account was made with")]
    [InlineData("letter case", "letter case")]
    [InlineData("account letter case", "letter case")]
    [InlineData("crossed letter case", "letter case")]
    public void What_is_not_provably_a_bots_is_left_alone(string change, string said)
    {
        foreach (bool whileRunning in new[] { false, true })
        {
            using var world = new World();
            var bot = MakeBot(change.EndsWith("letter case") ? "Лада" : "Example");
            // The state file pairs a bot with a person's account or character.
            if (change == "human account") bot = With(bot, world.Human.AccountId, bot.CharacterId, bot.Name);
            if (change == "human character") bot = With(bot, bot.AccountId, world.Human.Id, world.Human.Name);
            if (!whileRunning) Happen(world, bot, change);
            var director = world.Director();
            string rows = "";
            if (whileRunning)
            {
                director._bots.Add(bot);
                Happen(world, bot, change);
                rows = World.Rows(bot);
                // A new town brings a new level and a new build: every write has to refuse.
                bot.QuestIndex = 1;
                Assert.Throws<InvalidOperationException>(() => director.BeginQuest(bot, DateTime.UtcNow));
                Assert.Empty(director._bots);
                director.Stop();
            }
            else
            {
                rows = World.Rows(bot);
                File.WriteAllText(world.State, JsonSerializer.Serialize(new[] { Entry(bot) }));
                // With a person's account in the file, the bot is still found through its own account, never through theirs,
                // and goes on with its quests.
                world.Run(director, () => Assert.DoesNotContain(director._bots, b => b.CharacterId == bot.CharacterId && b.AccountId == bot.AccountId));
                if (change != "league") Assert.Contains(world.Said, line => line.Contains(said));
                // An entry with another account's character is gone: the account's own bot takes its place.
                Assert.Equal(change != "human character", File.ReadAllText(world.State).Contains(bot.CharacterId.ToString()));
            }
            if (change != "human account" || whileRunning) Assert.Equal(rows, World.Rows(bot));
        }
    }

    /// <summary>Something that makes a bot not provably the mod's, or out of play.</summary>
    internal static void Happen(World world, Bot bot, string change)
    {
        var character = Store.GetCharacter(bot.CharacterId)!;
        switch (change)
        {
            case "password": Assert.True(new AccountService(Store).SetPassword(bot.Account, "fictional").Ok); break;
            case "sibling": Assert.True(new AccountService(Store).CreateCharacter(bot.AccountId, "Sibling", CharacterClass.Duelist).Ok); break;
            case "import": Saves.Db.SetMeta($"character-build-backup/{bot.CharacterId:N}/{Guid.NewGuid():N}", "{}"); break;
            case "league": Store.UpdateCharacter(character with { League = "Hardcore" }); break;
            case "other character": Store.UpdateCharacter(character with { CreatedUtc = character.CreatedUtc.AddSeconds(1) }); break;
            // Older saves can contain names that current account creation rejects.
            case "letter case": Store.AddCharacter(world.Human with { Id = Guid.NewGuid(), Name = "лада" }); break;
            case "account letter case":
                Assert.True(Store.RenameCharacter(bot.CharacterId, "Renamed"));
                AddLegacyAccount(world, "лада_bot");
                break;
            // The character now has the account's name in another case, and a person's character has the account's exact name.
            case "crossed letter case":
                Assert.True(Store.RenameCharacter(bot.CharacterId, "лада_bot"));
                Store.AddCharacter(world.Human with { Id = Guid.NewGuid(), Name = "Лада_bot" });
                break;
            case "hardcore": Store.UpdateCharacter(character with { HardcoreDeath = new("Standard", DateTimeOffset.UtcNow, true) }); break;
        }
    }

    internal static void AddLegacyAccount(World world, string name) =>
        Store.AddAccount(Store.GetAccount(world.Human.AccountId)! with { Id = Guid.NewGuid(), Name = name });

    internal static Bot With(Bot b, Guid account, Guid character, string name) => new() { AccountId = account, CharacterId = character, Account = b.Account, Name = name,
        Class = b.Class, PeerId = 1, Level = b.Level, GearLevel = b.GearLevel, Gear = b.Gear };

    [Theory]
    [InlineData("cycling", "older")]
    [InlineData("persistent", "older")]
    [InlineData("persistent", "a level behind")]
    [InlineData("cycling", "from a visit to the endgame town")]
    [InlineData("cycling", "other kit level")]
    [InlineData("cycling", "newer")]
    [InlineData("persistent", "newer")]
    public void A_state_file_that_differs_from_the_databases_never_changes_the_character(string mode, string file)
    {
        using var world = new World();
        // newer: the databases are from a backup, which has no state file.
        var bot = file == "newer" ? MakeBot("Example", "1_3_town", 15) : MakeBot("Example", Endgame, 95);
        string before = World.Rows(bot);
        var wrong = With(bot, bot.AccountId, bot.CharacterId, bot.Name);
        (wrong.Town, wrong.Level, wrong.QuestIndex, wrong.Class) = file switch
        {
            "older" => ("1_1_town", 2, 0, CharacterClass.Marauder),
            "newer" => (Endgame, 90, Route.Count, bot.Class),
            "from a visit to the endgame town" => (Endgame, 72, 1, bot.Class),
            "other kit level" => (Endgame, 95, Route.Count, bot.Class),
            _ => (Endgame, 94, Route.Count, bot.Class),
        };
        wrong.GearLevel = file == "other kit level" ? 94 : wrong.Level;
        File.WriteAllText(world.State, JsonSerializer.Serialize(new[] { Entry(wrong) }));
        var director = world.Director(mode);
        world.Run(director, () =>
        {
            var resumed = Assert.Single(director._bots);
            for (int i = 0; i < 3; i++) director.Step(resumed, DateTime.MinValue, []);
            Assert.Equal((bot.Level, bot.Town, file == "newer" ? 1 : Route.Count, bot.Class), (resumed.Level, resumed.Town, resumed.QuestIndex, resumed.Class));
            Assert.Equal(before, World.Rows(bot));
        });
    }

    [Fact]
    public void A_bot_that_outgrew_its_gear_in_a_party_gets_new_gear_after_a_restart()
    {
        using var world = new World();
        var bot = MakeBot("Example", Endgame, 95);
        byte[] Worn() => [.. CharacterSaves.Load("Example")!.Inventories.Values.SelectMany(i => i).Select(i => i.Item.ItemLevel)];
        Assert.All(Worn(), level => Assert.Equal(95, level));
        // A party saves what it earned as experience only. At 100 no later level would bring new gear.
        CharacterSaves.Write("Example", CharacterSaves.Load("Example")! with { Experience = CharacterStats.ExperienceFor(100) });
        File.WriteAllText(world.State, JsonSerializer.Serialize(new[] { Entry(bot) }));
        var director = world.Director();
        world.Run(director, () =>
        {
            var resumed = Assert.Single(director._bots);
            director.Step(resumed, DateTime.MinValue, []);
            Assert.Equal((100, 100), (resumed.Level, resumed.GearLevel));
        });
        Assert.All(Worn(), level => Assert.Equal(100, level));
        Assert.Equal(CharacterStats.ExperienceFor(100), CharacterSaves.Load("Example")!.Experience);
    }

    [Fact]
    public void A_new_bot_never_takes_a_name_someone_has_or_had_a_save_under()
    {
        using var world = new World();
        Assert.False(BotDirector.NameTaken("Example"));
        CharacterSaves.Write("Example", new(new(), Experience: 777));
        Assert.True(BotDirector.NameTaken("Example"));
        Assert.True(new AccountService(Store).Register("злата_BOT", "fictional").Ok);
        Assert.True(BotDirector.NameTaken("Злата"));
        Assert.True(BotDirector.NameTaken("UNTOUCHED"));
        CharacterSaves.Write("любава", new(new(), Experience: 777));
        Assert.True(BotDirector.NameTaken("Любава"));
        // What an account that is gone left.
        Saves.PutStash("guild:Lena_bot (Gone)", new([], Gold: 1));
        Assert.True(BotDirector.NameTaken("Lena"));
        Saves.Atomically(() => { using var c = Saves.Db.Command("INSERT INTO village_towns (account, league) VALUES ('мара_bot', 'Gone')"); c.ExecuteNonQuery(); });
        Assert.True(BotDirector.NameTaken("Мара"));
    }

    [Theory]
    [InlineData("phase")]
    [InlineData("quest")]
    [InlineData("character")]
    public void A_damaged_entry_in_the_state_file_does_not_stop_its_bot(string damage)
    {
        using var world = new World();
        var bot = MakeBot("Example");
        File.WriteAllText(world.State, JsonSerializer.Serialize(new[] { new { bot.AccountId,
            CharacterId = damage == "character" ? world.Human.Id : bot.CharacterId, bot.Account, bot.Name, bot.Class, bot.Level,
            QuestIndex = damage == "quest" ? -1 : 0, bot.Town, Phase = damage == "phase" ? 99 : (int)BotPhase.Questing, bot.Gear, bot.GearLevel } }));
        // The entry takes no place from the bot either, also not at the next restart.
        foreach (int restart in new[] { 1, 2 })
        {
            var director = world.Director(max: 1);
            world.Run(director, () =>
            {
                var resumed = Assert.Single(director._bots);
                Assert.Equal(bot.CharacterId, resumed.CharacterId);
                for (int i = 1; i <= 6; i++) director.Step(resumed, DateTime.UtcNow.AddHours(restart * 10 + i), []);
                Assert.True(resumed.QuestIndex > 0);
            });
            Assert.Single(JsonDocument.Parse(File.ReadAllText(world.State)).RootElement.EnumerateArray());
        }
    }

    [Fact]
    public void A_damaged_entry_does_not_hide_the_right_one_of_the_same_character()
    {
        using var world = new World();
        var bot = MakeBot("Example");
        bot.Deaths = 3;
        File.WriteAllText(world.State, JsonSerializer.Serialize(new[] { Entry(With(bot, world.Human.AccountId, bot.CharacterId, bot.Name)), Entry(bot) }));
        var director = world.Director();
        world.Run(director, () => Assert.Equal(3, Assert.Single(director._bots).Deaths));
    }

    [Fact]
    public void A_bot_whose_character_was_moved_to_another_account_keeps_its_place_and_progress()
    {
        using var world = new World();
        var bot = MakeBot("Example");
        bot.Deaths = 3;
        File.WriteAllText(world.State, JsonSerializer.Serialize(new[] { Entry(bot) }));
        var character = Store.GetCharacter(bot.CharacterId)!;
        Store.UpdateCharacter(character with { AccountId = world.Human.AccountId });
        foreach (int _ in new[] { 1, 2 })
        {
            var director = world.Director(max: 1);
            world.Run(director, () =>
            {
                director.EnsureTownPopulation([], DateTime.UtcNow.AddDays(1));
                Assert.Empty(director._bots);
            });
        }
        Store.UpdateCharacter(character);
        var back = world.Director(max: 1);
        world.Run(back, () => Assert.Equal((bot.CharacterId, 3), (Assert.Single(back._bots).CharacterId, back._bots[0].Deaths)));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(999)]
    public void A_damaged_quest_never_sends_a_finished_bot_back_to_the_campaign(int quest)
    {
        using var world = new World();
        // Within Karui Shores' levels, where the town alone does not tell a finished bot from a visitor.
        var bot = MakeBot("Example", Endgame, 72);
        bot.QuestIndex = quest;
        File.WriteAllText(world.State, JsonSerializer.Serialize(new[] { Entry(bot) }));
        var experience = Stored(bot.Name).Experience;
        var director = world.Director();
        world.Run(director, () =>
        {
            var resumed = Assert.Single(director._bots);
            for (int i = 1; i <= 8; i++) director.Step(resumed, DateTime.UtcNow.AddHours(i * 10), []);
            Assert.Equal((Route.Count, Endgame), (resumed.QuestIndex, resumed.Town));
            Assert.True(Stored(bot.Name).Experience >= experience);
            Assert.Equal(bot.Name, CharacterSaves.ModuleData(bot.Name, "witness"));
        });
    }

    [Fact]
    public void A_marked_account_is_recovered_only_with_the_one_character_it_was_made_with()
    {
        using var world = new World();
        var now = DateTimeOffset.UtcNow;
        Account empty = new(Guid.NewGuid(), "Empty_bot", "PlayerBots:empty", "", now), filled = new(Guid.NewGuid(), "Filled_bot", "PlayerBots:filled", "", now);
        Store.AddAccount(empty);
        Store.AddAccount(filled);
        var put = new AccountService(Store).CreateCharacter(filled.Id, "PutThere", CharacterClass.Ranger).Value!;
        var director = world.Director();
        world.Run(director, () => Assert.Empty(director._bots));
        Assert.NotNull(Store.GetAccount(empty.Id));
        Assert.Equal(put, Store.GetCharacter(put.Id));
    }

    [Fact]
    public void A_renamed_bot_is_written_under_its_own_name_and_never_over_its_old_ones_new_owner()
    {
        using var world = new World();
        var bot = MakeBot("Example");
        File.WriteAllText(world.State, JsonSerializer.Serialize(new[] { Entry(bot) }));
        Assert.True(Store.RenameCharacter(bot.CharacterId, "Renamed"));
        Assert.True(new AccountService(Store).CreateCharacter(world.Human.AccountId, "Example", CharacterClass.Ranger).Ok);
        CharacterSaves.Write("Example", new(new(), Experience: 777));
        string person = Saves.Get(SaveDatabase.Table.Characters, "Example")!;
        var director = world.Director();
        world.Run(director, () =>
        {
            var resumed = Assert.Single(director._bots);
            Assert.Equal("Renamed", resumed.Name);
            director.Step(resumed, DateTime.MinValue, []);
            resumed.QuestIndex = 1;
            director.BeginQuest(resumed, DateTime.UtcNow);
            Assert.InRange(resumed.Level, 11, 21);
        });
        Assert.Equal(person, Saves.Get(SaveDatabase.Table.Characters, "Example"));
        Assert.Equal(CharacterStats.ExperienceFor(Store.GetCharacter(bot.CharacterId)!.Level), CharacterSaves.Load("Renamed")!.Experience);
    }

    [Theory]
    [InlineData("cycling")]
    [InlineData("persistent")]
    public void A_finished_bot_goes_on_with_maps_as_the_same_character(string mode)
    {
        using var world = new World();
        var bot = MakeBot("Example");
        long saves = World.Count("SELECT count(*) FROM character_saves");
        var director = world.Director(mode);
        director._bots.Add(bot);
        void Lap() { director.BeginQuest(bot, DateTime.UtcNow); director.FinishQuest(bot, DateTime.UtcNow); }
        while (bot.Town != Endgame) Lap();
        // From here on it keeps what it has through every new kit.
        CharacterSaves.ChangeModuleData("Example", "witness", _ => "kept");
        for (int i = 0; i < 400 && bot.Level < 100; i++)
        {
            uint had = CharacterSaves.Load("Example")!.Experience!.Value;
            Lap();
            Assert.True(CharacterSaves.Load("Example")!.Experience >= had);
        }
        Assert.Equal((Route.Count, 100, Endgame), (bot.QuestIndex, bot.Level, bot.Town));
        Assert.Equal("kept", CharacterSaves.ModuleData("Example", "witness"));
        for (int i = 0; i < 25; i++) Lap();
        Assert.Same(bot, Assert.Single(director._bots));
        Assert.Equal(100, Store.GetCharacter(bot.CharacterId)!.Level);
        Assert.Equal(saves, World.Count("SELECT count(*) FROM character_saves"));
        director.Stop();
        // A restart leaves its level: only campaign bots are moved into a town's range.
        File.WriteAllText(world.State, JsonSerializer.Serialize(new[] { Entry(bot) }));
        string rows = World.Rows(bot);
        var next = world.Director(mode);
        world.Run(next, () =>
        {
            var resumed = Assert.Single(next._bots);
            next.Step(resumed, DateTime.MinValue, []);
            Assert.Equal(100, resumed.Level);
        });
        Assert.Equal(rows, World.Rows(bot));
    }

    [Fact]
    public async Task A_new_build_waits_for_the_last_bodys_save_also_across_reloads()
    {
        using var world = new World();
        using var wire = new PartyFollowerTests.Wire();
        var host = world.Runtime.PlayerOf(new InstanceState(), wire, "Host", areaId: "1_1_town");
        host.Character.League = "Standard";
        var bot = MakeBot("Example");
        bot.QuestIndex = 1;
        var closing = new TaskCompletionSource<bool>();
        string rows = World.Rows(bot);
        var old = world.Director();
        old._closing[bot.CharacterId] = bot.Closing = closing.Task;
        old._bots.Add(bot);
        bot.Phase = BotPhase.Idling;
        Assert.Equal(BotInvite.NotFound, await old.Invite(host, "Example"));
        old.BeginQuest(bot, DateTime.UtcNow);
        old.Step(bot, DateTime.UtcNow, []);
        Assert.Equal(rows, World.Rows(bot));
        File.WriteAllText(world.State, "[]");
        world.Run(old, () => { });
        Assert.Contains(bot.CharacterId.ToString(), File.ReadAllText(world.State));

        // In between a director that keeps every bot out of play.
        world.Run(world.Director(max: 0), () => { });
        var director = world.Director();
        world.Run(director, () =>
        {
            var resumed = Assert.Single(director._bots);
            Assert.Same(closing.Task, resumed.Closing);
            director.Step(resumed, DateTime.UtcNow, []);
            Assert.Equal(rows, World.Rows(bot));
            closing.SetResult(true);
            director.Step(resumed, DateTime.UtcNow, []);
            // It began the quest it waited for, and did not finish it unplayed.
            Assert.Equal(1, resumed.QuestIndex);
            Assert.InRange(Store.GetCharacter(bot.CharacterId)!.Level, 11, 21);
            director._closing[resumed.CharacterId] = resumed.Closing = Task.FromResult(false);
        });
        // A reload does not make a failed save good.
        var last = world.Director();
        world.Run(last, () =>
        {
            last.Step(Assert.Single(last._bots), DateTime.UtcNow, []);
            Assert.Empty(last._bots);
        });
        Assert.Contains(world.Said, line => line.Contains("last save failed"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_body_in_play_goes_as_soon_as_its_character_is_a_persons(bool reused)
    {
        using var world = new World();
        using var wire = new PartyFollowerTests.Wire();
        var host = world.Runtime.PlayerOf(new InstanceState(), wire, "Host", areaId: "1_1_town");
        var bot = MakeBot("Example");
        var director = world.Director();
        director._bots.Add(bot);
        var body = director.OpenBody(bot, host)!;
        BotPlay.BodyOf(body).Prepared = true;
        director.Step(bot, DateTime.UtcNow, []);
        Assert.Same(body, bot.Body);
        EarnUnsaved("Example");

        Assert.True(new AccountService(Store).SetPassword(bot.Account, "fictional").Ok);
        if (reused)
        {
            // The person renames it, and another character of theirs gets the name the body still has.
            Assert.True(Store.RenameCharacter(bot.CharacterId, "Renamed"));
            Assert.True(new AccountService(Store).CreateCharacter(world.Human.AccountId, "Example", CharacterClass.Ranger).Ok);
            CharacterSaves.Write("Example", BotPlay.BuildControlledPlayer(CharacterClass.Ranger, 30));
        }
        string rows = World.Rows(bot), now = Saves.Get(SaveDatabase.Table.Characters, "Example")!;
        // The area's frame is slow: its end comes after the server's timer.
        var updates = new TaskCompletionSource();
        body.PlayerUpdatesState = new PlayerUpdatesState(null!, null!) { Completion = updates.Task };
        director.Step(bot, DateTime.UtcNow.AddSeconds(1), []);
        Assert.Empty(director._bots);
        Assert.Null(bot.Body);
        Checkpoint();
        Assert.False(bot.Closing.IsCompleted);
        updates.SetResult();
        Assert.True(await bot.Closing.WaitAsync(TimeSpan.FromSeconds(10)));
        Checkpoint();
        Assert.Equal(rows, World.Rows(bot));
        Assert.Equal(now, Saves.Get(SaveDatabase.Table.Characters, "Example"));
        director.Stop();
    }

    // A player in the bots' league, as its client's connection makes it.
    static Player Person(World world, PartyFollowerTests.Wire wire, string area = "1_1_town")
    {
        var host = world.Runtime.PlayerOf(new InstanceState(), wire, "Host", areaId: area);
        (host.Character.League, host.Character.Account, host.Connection.Driven) = ("Standard", "Host", null);
        return host;
    }

    // The area's time as a step reads it. The server shows a level that was earned before at any moment, so also within a step.
    sealed class Clock(Action first) : IPlayerUpdateSchedule
    {
        Action? _first = first;
        public double Now(Player player) { Interlocked.Exchange(ref _first, null)?.Invoke(); return 1; }
        public Task Wait(int ms, CancellationToken stop) => Task.Delay(ms, stop);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_level_gained_in_a_party_is_never_written_to_a_persons_character(bool taken)
    {
        using var world = new World();
        using var wire = new PartyFollowerTests.Wire();
        var host = Person(world, wire, "1_1_2");
        var bot = MakeBot("Example");
        var director = world.Director();
        director._bots.Add(bot);
        var body = director.OpenBody(bot, host)!;
        body.LeagueModule = new(new League("test", "Standard", false, false), new HashSet<string>(["Game"]));
        Game.PrepareCharacterForArea(body, 1);
        body.PlayerLife = 100;
        Assert.Equal(BotInvite.Joined, await director.Invite(host, "Example"));
        director.Step(bot, DateTime.UtcNow, []);
        int had = CharacterSaves.Load("Example")!.Passives!.Count;
        if (taken) Assert.True(new AccountService(Store).SetPassword(bot.Account, "fictional").Ok);
        var context = Game.AreaUpdateContext.Value;
        Game.AreaUpdateContext.Value = new(Game.CombatLifetime!, new Clock(() => body.Pools = body.Pools with { Level = had + 2 }));
        try { await director.StepCombat(bot); }
        finally { Game.AreaUpdateContext.Value = context; }
        Assert.Equal(taken ? had : had + 1, CharacterSaves.Load("Example")!.Passives!.Count);
        Assert.Equal(taken, bot.Body is null);
        director.Stop();
        Assert.True(await bot.Closing.WaitAsync(TimeSpan.FromSeconds(10)));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_body_refused_while_it_enters_the_area_does_not_stay_in_the_game(bool rename)
    {
        using var world = new World();
        using var wire = new PartyFollowerTests.Wire();
        var host = Person(world, wire);
        var bot = MakeBot("Example");
        var director = world.Director();
        director._bots.Add(bot);
        var body = director.OpenBody(bot, host)!;
        // A league as Ruthless, where entering an area writes the character's life and mana.
        ServerLeagues.AddRules("KeepsVitals", () => new() { PersistsVitals = true });
        body.LeagueModule = new(new League("test", "Standard", false, false), new HashSet<string>(["Game", "KeepsVitals"]));
        try
        {
            if (rename) Store.UpdateAccount(Store.GetAccount(bot.AccountId)! with { Name = "Renamed" });
            else Assert.True(new AccountService(Store).SetPassword(bot.Account, "fictional").Ok);
            string rows = World.Rows(bot);
            Assert.Equal(BotInvite.NotFound, await director.Invite(host, "Example"));
            Assert.True(await bot.Closing.WaitAsync(TimeSpan.FromSeconds(10)));
            await BotPlay.InitializeControlledPlayer(body, host, CancellationToken.None, (100, 100));
            Assert.DoesNotContain(body, Program.InGame.Keys);
            Assert.Equal(rows, World.Rows(bot));
        }
        finally { ServerLeagues.RemoveRules("KeepsVitals"); director.Stop(); }
    }

    [Fact]
    public async Task A_stopped_director_takes_no_invites()
    {
        using var world = new World();
        using var wire = new PartyFollowerTests.Wire();
        var host = Person(world, wire);
        var bot = MakeBot("Example");
        bot.Phase = BotPhase.Idling;
        var director = world.Director();
        director._bots.Add(bot);
        director.Stop();
        string rows = World.Rows(bot);
        Assert.Equal(BotInvite.NotFound, await director.Invite(host, "Example"));
        Assert.Equal(rows, World.Rows(bot));
    }

    [Theory]
    [InlineData((int)BotPhase.Following)]
    [InlineData((int)BotPhase.Departing)]
    public void A_bot_whose_party_is_gone_after_a_restart_starts_its_quest_and_does_not_finish_it(int phase)
    {
        using var world = new World();
        var bot = MakeBot("Example");
        File.WriteAllText(world.State, JsonSerializer.Serialize(new[] { new { bot.AccountId, bot.CharacterId, bot.Account, bot.Name, bot.Class, bot.Level,
            bot.QuestIndex, bot.Town, Phase = phase, bot.Gear, bot.GearLevel, LeaderName = "Gone", Party = 311 } }));
        var director = world.Director();
        world.Run(director, () =>
        {
            var resumed = Assert.Single(director._bots);
            director.Step(resumed, DateTime.UtcNow.AddSeconds(1), []);
            Assert.Equal((0, BotPhase.Questing), (resumed.QuestIndex, resumed.Phase));
            Assert.True(resumed.Until > DateTime.UtcNow.AddSeconds(30));
        });
    }

    [Fact]
    public async Task A_bodys_end_saves_what_it_earned_and_never_drops_what_a_person_of_that_name_did()
    {
        using var world = new World();
        using var wire = new PartyFollowerTests.Wire();
        var host = world.Runtime.PlayerOf(new InstanceState(), wire, "Host", areaId: "1_1_town");
        var bot = MakeBot("Example");
        foreach (bool ours in new[] { true, false })
        {
            var had = Stored("Example");
            var body = BotPlay.Open(Store.GetCharacter(bot.CharacterId)!, bot.Account, host);
            BotPlay.BodyOf(body).Prepared = true;
            EarnUnsaved("Example");
            if (!ours) world.Runtime.PlayerOf(new InstanceState(), wire, "Example").Connection.Driven = null; // a client's
            Assert.True(await BotPlay.CloseAsync(body, () => ours));
            // The bot's with its end, the person's later with the server's timer.
            if (!ours) { Assert.Equal(had, Stored("Example")); Checkpoint(); }
            Assert.Equal(had.Experience + 5, Stored("Example").Experience);
            Assert.True(Stored("Example").Gems > had.Gems);
        }
    }

    sealed class PausedFrame(Task resume) : SynchronizationContext
    {
        public override void Post(SendOrPostCallback callback, object? state) =>
            resume.ContinueWith(_ => callback(state), TaskScheduler.Default);
    }

    [Theory]
    [InlineData("playing")]
    [InlineData("stopping")]
    [InlineData("after reload")]
    public async Task A_login_during_a_delayed_close_discards_unsaved_bot_progress_before_the_checkpoint(string when)
    {
        using var world = new World();
        using var wire = new PartyFollowerTests.Wire();
        var host = Person(world, wire);
        var bot = MakeBot("Example");
        var director = world.Director();
        director._bots.Add(bot);
        var body = director.OpenBody(bot, host)!;
        var updates = new TaskCompletionSource();
        body.PlayerUpdatesState = new PlayerUpdatesState(null!, null!) { Completion = updates.Task };
        try
        {
            EarnUnsaved(bot.Name);
            if (when == "after reload")
            {
                // Chat runs /mod_reload in the area frame. It cannot pump callbacks until the stalled update finishes.
                var previous = SynchronizationContext.Current;
                SynchronizationContext.SetSynchronizationContext(new PausedFrame(updates.Task));
                try { director.Stop(); }
                finally { SynchronizationContext.SetSynchronizationContext(previous); }
                director = world.Director(max: 0);
                director.Start();
            }
            Assert.True(new AccountService(Store).SetPassword(bot.Account, "fictional").Ok);
            string before = World.Rows(bot);
            body.Closed = true;
            if (when == "playing")
            {
                director.BeginQuest(bot, DateTime.UtcNow);
                director.Step(bot, DateTime.UtcNow.AddSeconds(2), []);
            }
            else if (when == "stopping") director.Stop();
            else Assert.True(SpinWait.SpinUntil(() => PlayerInventories.Current(bot.Name) is null, TimeSpan.FromSeconds(5)));
            Checkpoint();
            Assert.Equal(before, World.Rows(bot));
        }
        finally
        {
            updates.SetResult();
            if (when != "stopping") director.Stop();
            await bot.Closing.WaitAsync(TimeSpan.FromSeconds(10));
        }
    }

    [Fact]
    public async Task A_login_to_a_bots_character_waits_for_the_bots_last_save()
    {
        using var world = new World();
        using var wire = new PartyFollowerTests.Wire();
        var area = new InstanceState();
        var host = world.Runtime.PlayerOf(area, wire, "Host", areaId: "1_1_town");
        var bot = MakeBot("Example");
        var director = world.Director();
        director._bots.Add(bot);
        var body = director.OpenBody(bot, host)!;
        Assert.Same(body, bot.Body);
        BotPlay.BodyOf(body).Prepared = true;

        var login = world.Runtime.PlayerOf(area, wire, "Example");
        login.Character.Id = bot.CharacterId;
        Assert.Same(body, Assert.Single(Game.ClaimCharacter(login)));
        var ending = Program.EndAsync(body, "another login took this character");
        await Task.Delay(200);
        Assert.False(ending.IsCompleted);
        // The password came first: the body's own copy must not be written over the person's character.
        Assert.True(new AccountService(Store).SetPassword(bot.Account, "fictional").Ok);
        EarnUnsaved("Example");
        string rows = World.Rows(bot);
        Assert.Null(director.OpenBody(bot, host)); // as its next step in town would
        await ending.WaitAsync(TimeSpan.FromSeconds(10));
        Checkpoint();
        Assert.Equal(rows, World.Rows(bot));
        Assert.Empty(director._bots);
        // The person's hold outlives the bot's.
        Assert.Same(login, Assert.Single(Game.ClaimCharacter(body)));
        Game.ForgetClaimedCharacters();
        director.Stop();
    }

    [Fact]
    public void A_bot_never_takes_its_character_from_someone_playing_it()
    {
        using var world = new World();
        using var wire = new PartyFollowerTests.Wire();
        var area = new InstanceState();
        var host = world.Runtime.PlayerOf(area, wire, "Host", areaId: "1_1_town");
        var bot = MakeBot("Example");
        var playing = world.Runtime.PlayerOf(area, wire, "Example");
        playing.Character.Id = bot.CharacterId;
        Assert.Empty(Game.ClaimCharacter(playing));
        var director = world.Director();
        director._bots.Add(bot);
        Assert.Null(director.OpenBody(bot, host));
        Assert.Empty(director._bots);
        Assert.False(playing.Closed);
        Assert.Same(playing, Assert.Single(Game.ClaimCharacter(world.Runtime.PlayerOf(area, wire, "Example") is var next
            && (next.Character.Id = bot.CharacterId) is not null ? next : playing)));
        Game.ForgetClaimedCharacters();
        director.Stop();
    }
}
