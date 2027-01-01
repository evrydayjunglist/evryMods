using GameServer.Modules.PlayerBots;
using GameServer.Modules.Social;
using System.Net;
using System.Net.Sockets;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.Protocol.Login;
using GameServer.Core.World;
using GameServer.Modding;
using MonsterRarity = GameServer.Core.Protocol.Instance.MonsterRarity;

namespace GameServer.Gateway.Tests;

public sealed class PartyFollowerTests
{
    [Fact]
    public void Accepted_skill_reaches_observers_once_and_only_bot_loot_is_released()
    {
        using var runtime = new Runtime();
        using var wire = new Wire();
        var instance = new InstanceState();
        var leader = runtime.PlayerOf(instance, wire, "Leader");
        leader.Connection.Driven = null;
        var bot = runtime.PlayerOf(instance, wire, "Visitor");
        leader.PartyId = bot.PartyId = 257;
        bot.Walk.Teleport(100, 100, 0);
        BotPlay.HoldControlledFollowerAttack(bot, 0, .75, 0x08000001);
        var previous = GameArea.Own(bot.Area);
        try
        {
            Assert.Null(BotPlay.ShowFollowerSkill(bot, "Cleave", 259, (105, 102), () => false));
            Assert.Null(BotPlay.ShowFollowerSkill(leader, "Cleave", 259, (105, 102), () => true));
            Assert.Empty(bot.Area.Delta.Take());
            Assert.Null(BotPlay.ShowFollowerSkill(bot, "Cleave", 259, (105, 102), () => true));
            var records = bot.Area.Delta.Take();
            Assert.Equal(2, records.Count);
            Assert.All(records, r => { Assert.True(r.For(leader)); Assert.False(r.For(bot)); });
            Assert.Equal(InstanceProtocol.ActionStarted(bot.Id, 100, 100, 105, 102, 259, 0xffff, 0, 0x08000001), records[0].Bytes);
            Assert.Equal(InstanceProtocol.ActionEnded(bot.Id), records[1].Bytes);

            var ground = instance.Ground;
            uint HeldFor(Player owner)
            {
                uint id = ground.Add(new(100, 100, ItemCatalog.Create(Program.Items.Find("Driftwood Wand")!)));
                ground.Allocate(id, GroundAllocation.For(owner, 300000, owner.PartyId));
                return id;
            }
            uint humanDrop = HeldFor(leader), botDrop = HeldFor(bot);
            Assert.True(ground.AllocatedToOther(botDrop, leader));
            Assert.Null(BotPlay.BotLootTick(leader));
            Assert.True(BotPlay.BotLootTick(bot)!(bot, .03).IsCompletedSuccessfully);
            Assert.False(ground.AllocatedToOther(botDrop, leader));
            Assert.True(ground.AllocatedToOther(humanDrop, bot));
            Assert.Equal(botDrop, Assert.Single(bot.Area.Delta.Take()).Entity);
        }
        finally { GameArea.Own(previous); }
    }

    [Fact]
    public async Task Invited_body_counts_for_nearby_kills_only_until_it_leaves()
    {
        using var runtime = new Runtime();
        using var wire = new Wire();
        var area = new InstanceState();
        var leader = runtime.PlayerOf(area, wire, "Leader", areaId: "1_1_2");
        leader.Connection.Driven = null;
        leader.Character.Account = "Leader";
        var body = runtime.PlayerOf(area, wire, "Visitor", areaId: "1_1_2");
        leader.Pools = leader.Pools with { Level = 21 };
        body.Pools = body.Pools with { Level = 11 };
        foreach (var p in new[] { leader, body })
        {
            p.Character.League = "Standard";
            p.LeagueModule = new(new GameServer.Core.Accounts.League("Standard", "Standard", false, false), new HashSet<string>(["Game"]));
            area.Presence.AddPlayer(p);
            p.Walk.Teleport(100, 100, 0);
        }
        var dir = Directory.CreateTempSubdirectory("bot-party-");
        var director = new BotDirector(new(PersistenceMode: "persistent"), [], new BotLog(dir.FullName), _ => { }, "");
        director._bots.Add(new Bot { Name = "Visitor", Account = "Visitor_bot", AccountId = Guid.NewGuid(),
            CharacterId = Guid.NewGuid(), PeerId = body.Id, Class = GameServer.Core.Accounts.CharacterClass.Witch, Body = body });
        try
        {
            Assert.Equal(BotInvite.Joined, await director.Invite(leader, "Visitor"));
            Assert.NotEqual(0u, leader.PartyId);
            Assert.Equal(leader.PartyId, body.PartyId);
            Assert.Equal(11, Game.EffectivePartyLevel(leader));
            await PartyRoster.SetPartyOptions(leader, true, 0, 1);
            Assert.Equal(21, Game.EffectivePartyLevel(leader));
            body.Pools = body.Pools with { Level = 31 };
            await PartyRoster.SetPartyOptions(leader, true, 0, 0);
            BotDirector.SyncPartyOptions(body, leader);
            Assert.Equal(21, Game.EffectivePartyLevel(body));
            Assert.Equal(31, body.Pools.Level);
            foreach (var p in new[] { leader, body })
            {
                Assert.Equal(new Game.PartyFactors(1.23, 2, 1.5), Game.PartyFactorsOf(p, (100, 100)));
                Assert.Equal(Game.PartyFactors.Solo, Game.PartyFactorsOf(p, (400, 400)));
            }
            body.PlayerLife = 0;
            Assert.Equal(Game.PartyFactors.Solo, Game.PartyFactorsOf(leader, (100, 100)));
            Assert.True(await director.LeaveAny(leader));
            Assert.Equal(0u, body.PartyId);
            Assert.Equal(1, body.PartySize);
        }
        finally { director.Stop(); dir.Delete(true); }
    }

    [Fact]
    public async Task Followers_clear_the_entrance_remain_calm_and_balance_attacking_with_catching_up()
    {
        ControlledPlayerBuildChecks.VerifyCampaignBuilds();
        using var runtime = new Runtime();
        using var wire = new Wire();
        var instance = new InstanceState();
        var leader = runtime.PlayerOf(instance, wire);
        var bot = runtime.PlayerOf(instance, wire);
        leader.Walk.Teleport(100, 100, 0);
        leader.Walk.Order(180, 100, 0);
        var ahead = BotPlay.ControlledFollowerPoint(bot, leader, arrival: true);
        Assert.True(ahead.X > 110);
        Assert.InRange(Math.Sqrt(Math.Pow(ahead.X - 100, 2) + Math.Pow(ahead.Y - 100, 2)), 12, 32);
        bot.Walk.Teleport(201, 100, 0);
        BotPlay.BodyOf(bot).NextAction = 1000;
        Assert.True(BotPlay.KeepControlledFollowerNear(bot, leader, 0));
        var returned = bot.Walk.Position(0);
        Assert.True(Game.Dist(returned, (100, 100)) < 32);
        Assert.Equal(.35, BotPlay.BodyOf(bot).NextAction);
        bot.Walk.Teleport(180, 100, 0);
        int action = bot.ActionCount;
        Assert.True(BotPlay.KeepControlledFollowerNear(bot, leader, 0));
        Assert.Equal((180, 100), bot.Walk.Position(0)); // Normal catch-up walks, rather than teleports.
        Assert.True(bot.ActionCount > action);
        Assert.True(bot.Walk.Destination.X > 110);
        Assert.True(Game.Dist(bot.Walk.Destination, (100, 100)) < 32);
        // A nearby swing/cast gets its contact before following resumes, rather than being cancelled every AI tick.
        bot.Walk.Teleport(70, 100, 0);
        bot.Walk.Order(70, 100, 0);
        BotPlay.HoldControlledFollowerAttack(bot, 0, .75, 123);
        action = bot.ActionCount;
        Assert.True(BotPlay.KeepControlledFollowerNear(bot, leader, .2));
        Assert.Equal(action, bot.ActionCount);
        Assert.Equal((70, 100), bot.Walk.Destination);
        Assert.True(BotPlay.KeepControlledFollowerNear(bot, leader, 1));
        Assert.True(bot.ActionCount > action);
        Assert.True(BotPlay.ControlledFollowAttackFits(20, 37, .75, ahead: -20));
        Assert.True(BotPlay.ControlledFollowAttackFits(30, 40, .75, ahead: 30));
        Assert.False(BotPlay.ControlledFollowAttackFits(49, 37, .75));
        Assert.False(BotPlay.ControlledFollowAttackFits(50, 70, 1));
        Assert.False(BotPlay.ControlledFollowAttackFits(0, 37, 3));
        var inFront = runtime.PlayerOf(instance, wire);
        inFront.Walk.Teleport(137, 100, 0);
        Assert.False(BotPlay.KeepControlledFollowerNear(inFront, leader, 0));
        Assert.Equal(0, inFront.ActionCount);
        Assert.Equal((137, 100), inFront.Walk.Destination);

        leader.Walk.Teleport(100, 100, 0);
        var idle = runtime.PlayerOf(instance, wire);
        idle.Walk.Teleport(160, 100, 0);
        action = idle.ActionCount;
        int adjustments = 0;
        for (int tick = 0; tick <= 1200; tick++)
        {
            double now = tick / 10.0; // Two minutes of simulated AI, without a real-time wait.
            Assert.False(BotPlay.KeepControlledFollowerNear(idle, leader, now),
                $"idle at {now}: follower {idle.Walk.Position(now)}, leader {leader.Walk.Position(now)}, goal {leader.Walk.Destination}");
            var before = idle.Walk.Position(now);
            BotPlay.IdleControlledFollower(idle, leader, now);
            if (idle.ActionCount != action)
            {
                adjustments++;
                Assert.InRange(Game.Dist(before, idle.Walk.Destination), 3, 8);
                Assert.True(Game.Dist(idle.Walk.Destination, (100, 100)) <= 60);
                action = idle.ActionCount;
            }
            if (now < 14) Assert.Equal(0, adjustments);
        }
        Assert.InRange(adjustments, 1, 3);
        foreach (int gap in new[] { 0, 3, 55, 60 })
        {
            var standing = runtime.PlayerOf(instance, wire);
            standing.Walk.Teleport(100 + gap, 100, 0);
            for (int tick = 0; tick < 100; tick++)
            {
                double now = tick / 10.0;
                Assert.False(BotPlay.KeepControlledFollowerNear(standing, leader, now));
                BotPlay.IdleControlledFollower(standing, leader, now);
                Assert.Equal(0, standing.ActionCount);
            }
        }
        var delayed = runtime.PlayerOf(instance, wire);
        delayed.Walk.Teleport(180, 100, 0);
        delayed.Walk.SetSpeed(1, 0);
        Assert.True(BotPlay.KeepControlledFollowerNear(delayed, leader, 0));
        Assert.Equal((180, 100), delayed.Walk.Position(0));
        Assert.True(BotPlay.KeepControlledFollowerNear(delayed, leader, 1.3));
        Assert.True(Game.Dist(delayed.Walk.Position(1.3), (100, 100)) < 32);
        // Formation search cannot cross a disconnected wall into an apparently clear pocket.
        var isolated = new Player(new(1, "pocket", 300, 300, 100, 100,
            (x, y) => x <= 105 || x >= 115, []), 1, 1);
        Assert.True(BotPlay.ControlledFollowerPoint(isolated, leader, arrival: true).X <= 105);
        await ControlledPlayerBuildChecks.VerifyReservationAttackSelection(runtime, wire);
    }

    [Fact]
    public void Idle_followers_retry_short_steps_and_leave_blocked_routes_untouched()
    {
        using var runtime = new Runtime();
        using var wire = new Wire();
        foreach (uint peer in new uint[] { 0x2000012a, 0x20000152 })
        {
            var instance = new InstanceState();
            var leader = runtime.PlayerOf(instance, wire);
            var idle = runtime.PlayerOf(instance, wire, peer: peer);
            leader.Walk.Teleport(100, 100, 0);
            idle.Walk.Teleport(160, 100, 0);
            BotPlay.IdleControlledFollower(idle, leader, 0);
            // These peers first adjust at 28 s. Their first reachable candidate rounds to (-2, 2),
            // below the three-cell movement minimum; another candidate is reachable in the same decision.
            BotPlay.IdleControlledFollower(idle, leader, 28);
            Assert.Equal(1, idle.ActionCount);
            Assert.Equal(1, idle.ChannelGeneration);
            Assert.True(idle.Walk.Moving(28));
            Assert.InRange(Game.Dist((160, 100), idle.Walk.Destination), 3, 8);
            Assert.True(Game.Dist(idle.Walk.Position(29), (160, 100)) >= 3);
            Assert.All(idle.Walk.Steps(28, 29), step =>
                Assert.True(Game.Dist(step.Cell, (100, 100)) <= BotPlay.ControlledFollowerLeash));
        }

        var blockedInstance = new InstanceState();
        var blockedLeader = runtime.PlayerOf(blockedInstance, wire);
        var blocked = runtime.PlayerOf(blockedInstance, wire, peer: 0x2000012a);
        blockedLeader.Walk.Teleport(100, 100, 0);
        blocked.Walk.Teleport(160, 100, 0);
        var barrier = new HashSet<(int X, int Y)>();
        for (int x = 152; x <= 168; x++)
            for (int y = 92; y <= 108; y++)
                if ((x, y) != (160, 100)) barrier.Add((x, y));
        blocked.Barrier = barrier;
        BotPlay.IdleControlledFollower(blocked, blockedLeader, 0);
        BotPlay.IdleControlledFollower(blocked, blockedLeader, 28);
        BotPlay.IdleControlledFollower(blocked, blockedLeader, 28.1);
        Assert.Equal(0, blocked.ActionCount);
        Assert.Equal(0, blocked.ChannelGeneration);
        Assert.Equal((160, 100), blocked.Walk.Position(29));
        Assert.False(blocked.Walk.Moving(29));
    }

    internal sealed class Runtime : IDisposable
    {
        readonly IGameLogic? previousLogic = Program.GameLogicOrNull;
        readonly IModuleLifetime? previousLifetime = Game.CombatLifetime;
        readonly ModuleLifetime lifetime = new("Game");
        readonly List<Player> players = [];
        public Runtime()
        {
            Game.CombatLifetime = lifetime;
            Program.SetGameLogic(new GameServer.Modules.Game.GameLogic());
        }
        // peer: a fixed id for a rule that is seeded by it; otherwise the next id of the process.
        public Player PlayerOf(InstanceState instance, Wire wire, string? character = null, uint? peer = null, string areaId = "follower")
        {
            AreaLayout layout = new(1, areaId, 300, 300, 100, 100, null, []);
            var player = peer is { } id
                ? new Player(layout, 1, 1) { Instance = instance, Character = { Name = character }, Id = id }
                : new Player(layout, 1, 1) { Instance = instance, Character = { Name = character } };
            player.PlayerLife = 1000; player.Connection.PlayerSent = true; player.Connection.Driven = new(); player.Connection.LockstepClient = false;
            player.Connection.Session = new("follower-test", wire.Stream, wire.Ciphers);
            players.Add(player); Program.InGame.TryAdd(player, 0);
            return player;
        }
        public void Dispose()
        {
            foreach (var player in players) { player.Closed = true; Program.InGame.TryRemove(player, out _); }
            lifetime.Stop(ex => throw ex);
            Game.CombatLifetime = previousLifetime;
            Program.SetGameLogic(previousLogic!);
        }
    }

    internal sealed class Wire : IDisposable
    {
        readonly TcpListener listener = new(IPAddress.Loopback, 0);
        readonly TcpClient writer = new();
        readonly TcpClient reader;
        public readonly ConnectionCiphers Ciphers = new(new byte[64], false);
        public NetworkStream Stream => writer.GetStream();
        public Wire()
        {
            listener.Start();
            var accepting = listener.AcceptTcpClientAsync();
            writer.Connect(IPAddress.Loopback, ((IPEndPoint)listener.LocalEndpoint).Port);
            reader = accepting.GetAwaiter().GetResult();
        }
        public void Dispose() { reader.Dispose(); writer.Dispose(); listener.Stop(); }
    }
}
