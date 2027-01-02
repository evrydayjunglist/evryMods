using GameServer.Core.Protocol.Instance;
using GameServer.Core.Accounts;

public static class BonusTests
{
    public static void Run()
    {
        const string owner = "test-prestige-bonuses";
        var league = new LeagueRuntime(new("prestige-test", "Standard", false, false), new HashSet<string> { owner });
        var settings = new PrestigeSettings();
        var player = new Player(new(1, "1_1_1", 100, 100, 10, 10, null, []), 2, 2) { PlayerLife = 25, LeagueModule = league };
        player.Character.Id = Guid.NewGuid();
        player.Character.Name = "BonusTestWitch";
        player.Character.League = "Standard";
        player.Character.Account = Guid.NewGuid().ToString();
        player.Character.ClassRow = Program.Skills.RowOfClass((int)CharacterClass.Witch);
        var originalLogic = global::Program.GameLogicOrNull;
        try
        {
            global::Program.SetGameLogic(new GameServer.Modules.Game.GameLogic());
            var history = PrestigeRetirement.History(player.Character.Name!);
            foreach (var reward in new[] { PrestigeReward.Life, PrestigeReward.Mana, PrestigeReward.MovementSpeed })
                history = PrestigeRules.Retire(settings, history, 100, true, "Witch", reward);
            CharacterSaves.ChangeModuleData(player.Character.Name!, PrestigeRules.Key, _ => PrestigeRules.Write(history));
            var items = PlayerInventories.For(player.Character.Name!, global::Program.Items);
            Check(items.EquipmentSnapshot().Count == 0, "new life starts without worn gear");
            var naked = Game.PoolsFor(player, 1);
            PrestigeBonuses.Register(owner);
            var sources = new Dictionary<uint, int> { [Stat.BaseMaximumLife] = 15, [Stat.BaseMaximumMana] = int.MaxValue };
            Assert.Same(sources, GameEvents.WithPlayerStatSources(player, sources));
            Assert.Equal(15 + settings.LifePerPick, sources[Stat.BaseMaximumLife]);
            Assert.Equal(int.MaxValue, sources[Stat.BaseMaximumMana]);
            AssertBonuses(naked, Game.PoolsFor(player, 1));
            var equipment = Game.EquipmentForStats(player);
            var conditions = Game.EquipmentConditionValues(equipment, global::Program.Items);
            Check(conditions["equipped_total"] == 0 && conditions["equipped_normal"] == 0 &&
                conditions["equipped_uncorrupted"] == 0, "prestige must never activate conditional item counts on a naked player");

            var bow = ItemCatalog.Create(global::Program.Items.Find("Metadata/Items/Weapons/TwoHandWeapons/Bows/Bow2")!) with { RequiredLevel = 1 };
            var unavailable = Game.EquipmentStatSources(player, [(PlayerInventories.Weapon1, new InventoryItem(734, 0, 0, bow))], level: 1);
            Check(unavailable.Inactive.Contains(734), "the level-one Witch still needs real Dexterity for a Short Bow");
            var helmet = ItemCatalog.Create(global::Program.Items.Find("Metadata/Items/Armours/Helmets/HelmetStr1")!);
            items.Add(PlayerInventories.Helmet, 0, 0, helmet);
            var equipped = Game.PoolsFor(player, 1);
            GameEventOwners.Release(owner, GameEventOwners.ModuleRank);
            AssertBonuses(Game.PoolsFor(player, 1), equipped);
        }
        finally
        {
            GameEventOwners.Release(owner, GameEventOwners.ModuleRank);
            global::Program.SetGameLogic(originalLogic!);
        }

        void AssertBonuses(CharacterStats.Pools before, CharacterStats.Pools after) =>
            Check(after.Life == before.Life + settings.LifePerPick && after.Mana == before.Mana + settings.ManaPerPick &&
                after.MovementVelocityPct == before.MovementVelocityPct + settings.MovementSpeedPerPick && after.Dexterity == before.Dexterity,
                $"real level-one pool bonuses: life {before.Life}->{after.Life}, mana {before.Mana}->{after.Mana}, movement {before.MovementVelocityPct}->{after.MovementVelocityPct}");
    }

    static void Check(bool condition, string reason)
    {
        if (!condition) throw new Exception("Prestige retirement test failed: " + reason);
    }
}
