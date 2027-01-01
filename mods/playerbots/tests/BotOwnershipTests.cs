using System.Text.Json;
using GameServer.Core.Accounts;
using GameServer.Modules.PlayerBots;
using GameServer.Storage;

namespace GameServer.Gateway.Tests;

using Character = GameServer.Core.Accounts.Character;

/// <summary>Whose character it is: nothing is ever deleted, and nothing that is not provably a bot's is written.</summary>
public class BotOwnershipTests
{
    const string Endgame = "2_11_endgame_town";
    static readonly List<BotQuest> Route = [new("Act 1", "1_1_town", "q1", "Test", "Test", false), new("Act 3", "1_3_town", "q2", "Test", "Test", false)];
    static SqliteAccountStore Store => new(Saves.Db);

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

    static object Entry(Bot b) => new { b.AccountId, b.CharacterId, b.Account, b.Name, b.Class, b.Level, b.QuestIndex, b.Deaths,
        b.Town, SecondsLeft = 9999, b.Gear, b.GearLevel };

    sealed class World : IDisposable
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
        public BotDirector Director(string mode = "cycling", int max = 5, double deaths = 0) => new(new(MaxBots: max, FirstSpawnSeconds: 9999,
            PersistenceMode: mode, DeathChancePerQuest: deaths, TownBotsMode: "organic"), Route, new BotLog(dir), line => { lock (Said) Said.Add(line); }, State);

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
            finally { runtime.Dispose(); TestEnvironment.ReleaseSaves(Db); Directory.Delete(dir, true); }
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
    public void What_is_not_provably_a_bots_is_left_alone(string change, string said)
    {
        foreach (bool whileRunning in new[] { false, true })
        {
            using var world = new World();
            var bot = MakeBot("Example");
            // The state file pairs a bot with a person's account or character.
            if (change == "human account") bot = With(bot, world.Human.AccountId, bot.CharacterId, bot.Name);
            if (change == "human character") bot = With(bot, bot.AccountId, world.Human.Id, world.Human.Name);
            void Happen()
            {
                var character = Store.GetCharacter(bot.CharacterId)!;
                switch (change)
                {
                    case "password": Assert.True(new AccountService(Store).SetPassword(bot.Account, "fictional").Ok); break;
                    case "sibling": Assert.True(new AccountService(Store).CreateCharacter(bot.AccountId, "Sibling", CharacterClass.Duelist).Ok); break;
                    case "import": Saves.Db.SetMeta($"character-build-backup/{bot.CharacterId:N}/{Guid.NewGuid():N}", "{}"); break;
                    case "league": Store.UpdateCharacter(character with { League = "Hardcore" }); break;
                    case "hardcore": Store.UpdateCharacter(character with { HardcoreDeath = new("Standard", DateTimeOffset.UtcNow, true) }); break;
                }
            }
            if (!whileRunning) Happen();
            var director = world.Director();
            string rows = "";
            if (whileRunning)
            {
                director._bots.Add(bot);
                Happen();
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
                Assert.Contains(bot.CharacterId.ToString(), File.ReadAllText(world.State));
            }
            if (change != "human account" || whileRunning) Assert.Equal(rows, World.Rows(bot));
        }
    }

    static Bot With(Bot b, Guid account, Guid character, string name) => new() { AccountId = account, CharacterId = character, Account = b.Account, Name = name,
        Class = b.Class, PeerId = 1, Level = b.Level, GearLevel = b.GearLevel, Gear = b.Gear };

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
        for (int i = 0; i < 400 && bot.Level < 100; i++) Lap();
        Assert.Equal((Route.Count, 100, Endgame), (bot.QuestIndex, bot.Level, bot.Town));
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
    public void A_new_build_waits_for_the_last_bodys_save_also_across_a_reload()
    {
        using var world = new World();
        var bot = MakeBot("Example");
        bot.QuestIndex = 1;
        var closing = new TaskCompletionSource<bool>();
        bot.Closing = closing.Task;
        string rows = World.Rows(bot);
        var old = world.Director();
        old._bots.Add(bot);
        old.BeginQuest(bot, DateTime.UtcNow);
        old.Step(bot, DateTime.UtcNow, []);
        Assert.Equal(rows, World.Rows(bot));
        File.WriteAllText(world.State, JsonSerializer.Serialize(new[] { Entry(bot) }));
        old.Stop();

        var director = world.Director();
        world.Run(director, () =>
        {
            var resumed = Assert.Single(director._bots);
            Assert.Same(closing.Task, resumed.Closing);
            director.BeginQuest(resumed, DateTime.UtcNow);
            director.Step(resumed, DateTime.UtcNow, []);
            Assert.Equal(rows, World.Rows(bot));
            closing.SetResult(true);
            director.Step(resumed, DateTime.UtcNow, []);
            Assert.InRange(Store.GetCharacter(bot.CharacterId)!.Level, 11, 21);
            resumed.Closing = Task.FromResult(false);
            director.Step(resumed, DateTime.UtcNow, []);
            Assert.Empty(director._bots);
        });
        Assert.Contains(world.Said, line => line.Contains("last save failed"));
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

        var login = world.Runtime.PlayerOf(area, wire, "Example");
        login.Character.Id = bot.CharacterId;
        Assert.Same(body, Assert.Single(Game.ClaimCharacter(login)));
        var ending = Program.EndAsync(body, "another login took this character");
        await Task.Delay(200);
        Assert.False(ending.IsCompleted);
        // The password came first: the body's own copy must not be written over the person's character.
        Assert.True(new AccountService(Store).SetPassword(bot.Account, "fictional").Ok);
        CharacterSaves.AddExperience("Example", 0, xp => xp + 5);
        string rows = World.Rows(bot);
        Assert.Null(director.OpenBody(bot, host)); // as its next step in town would
        await ending.WaitAsync(TimeSpan.FromSeconds(10));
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
        Game.ForgetClaimedCharacters();
        director.Stop();
    }
}
