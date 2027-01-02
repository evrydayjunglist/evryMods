using System.Text.Json.Nodes;
using GameServer.Core;
using GameServer.Gateway.Tests;

public sealed class PrestigeTests
{
    static PrestigeTests()
    {
        GameServer.Storage.SqlUpdater.Update(ClientTables.DefaultPath, "client", log: _ => { });
        GameData.Open(Path.Combine(Path.GetDirectoryName(TestEnvironment.ScratchSaves)!, "world.db"));
        ClientTables.LoadAll();
        WorldLoader.Load();
        GameServer.Modules.Game.GameModule.LoadData();
    }

    [Fact] public void Rules() => RulesTests.Run();
    [Fact] public void Bonuses() => BonusTests.Run();
    [Fact] public void Chronicler() => ChroniclerTests.Run();
    [Fact] public void Panel() => PanelTests.Run();
    [Fact] public void Retirement() => RetirementTests.Run();

    [Fact]
    public void NewLifeClearsPerLifeState()
    {
        string[] keys = ["inventory.weaponSet", "Game.SkillBar.Unassigned.Set2", "Game.SkillBar.AttackInPlace.Set2",
            "Game.SkillBar.Mask52.Set2", "Game.EnergyBlade", "Game.AnimatedGuardianEquipment", "Game.SpectreBank",
            "passives.free_reset", "passives.recovery.v1", "Game.Golems", "Game.SummonedMinions", "Game.SkillBar.Unassigned",
            "Game.CraftedAspects", "Game.CooldownTriggers", VendorStock.Key("Metadata/NPC/Act1/Nessa", "Standard")];
        var data = keys.ToDictionary(key => key, _ => "1");
        var fresh = PrestigeRetirement.NewLife(new([], ModuleData: data), new([]), new());
        Assert.Empty(keys.Intersect(fresh.ModuleData!.Keys));
        Assert.Equal(keys.Length, data.Count);
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData("{}", false)]
    [InlineData("""{"3":{}}""", true)]
    public void GuardianGearIsWarnedAboutOnlyWhenWorn(string? gear, bool warned)
    {
        var data = gear is null ? null : new Dictionary<string, string> { ["Game.AnimatedGuardianEquipment"] = gear };
        CharacterSaves.Write("GuardianTestWitch", new([], ModuleData: data));
        Assert.Equal(warned, PrestigeRetirement.LosesGuardianGear("GuardianTestWitch"));
    }

    [Fact]
    public void NewLifeParksPermanentHiresAndRemovesTemporaryRecruit()
    {
        const string roster = """
            {"Slots":{"0":{"Level":82},"1":{"Dead":true},"2":{"Seed":17},"3":{"RemainingAreas":1}},
             "InvitedKey":3,"InvitedBeforeTemporary":0,"ExiledPairs":["AQI="]}
            """;
        var save = new CharacterSaves.Save([], ModuleData: new() { ["mercenary.roster"] = roster });
        var helmet = CharacterSaves.ToSaved(ItemCatalog.Create(Program.Items.Find("Metadata/Items/Armours/Helmets/HelmetStr1")!));
        foreach (byte row in new byte[] { 95, 96, 97, 107 })
            save.Inventories[row] = [new(row, 0, 0, helmet)];
        var fresh = PrestigeRetirement.NewLife(save, new([]), new());
        var parked = JsonNode.Parse(fresh.ModuleData!["mercenary.roster"])!;
        Assert.Null(parked["InvitedKey"]);
        Assert.Null(parked["InvitedBeforeTemporary"]);
        Assert.Null(parked["Slots"]!["3"]);
        Assert.DoesNotContain((byte)107, fresh.Inventories.Keys);
        var previous = JsonNode.Parse(roster)!;
        Assert.True(JsonNode.DeepEquals(previous["ExiledPairs"], parked["ExiledPairs"]));
        for (byte slot = 0; slot < 3; slot++)
        {
            Assert.True(JsonNode.DeepEquals(previous["Slots"]![slot.ToString()], parked["Slots"]![slot.ToString()]));
            byte row = (byte)(95 + slot);
            Assert.Equal(new CharacterSaves.SavedPlacement(row, 0, 0, helmet), Assert.Single(fresh.Inventories[row]));
        }
    }

    [Fact]
    public void InvalidRosterAbortsRetirementBeforeDiscardingGear()
    {
        var save = new CharacterSaves.Save([], ModuleData: new() { ["mercenary.roster"] = "null" });
        Assert.Throws<InvalidDataException>(() => PrestigeRetirement.NewLife(save, new([]), new()));
    }

    [Fact]
    public void AtlasJewelsStaySocketedAndCharacterJewelsStillBlockRetirement()
    {
        // Stock 3.29.3d has no Atlas sockets. Model one supplied by a league on an isolated tree.
        var original = Program.Passives;
        try
        {
            Program.Passives = new PassiveTree();
            var sockets = Assert.IsAssignableFrom<IDictionary<int, ushort>>(Program.Passives.AtlasJewelSlots);
            sockets[60] = 1234;
            CheckJewelSlots();
        }
        finally { Program.Passives = original; }
    }

    static void CheckJewelSlots()
    {
        const byte row = PlayerInventories.PassiveJewels;
        var player = new Player(new(1, "1_1_town", 100, 100, 10, 10, null, []), 1, 1);
        player.Character.Name = "AtlasTestWitch";
        player.Character.ClassRow = Program.Skills.RowOfClass((int)GameServer.Core.Accounts.CharacterClass.Witch);
        var jewel = CharacterSaves.ToSaved(ItemCatalog.Create(Program.Items.Find("Metadata/Items/Jewels/JewelInt")!));
        var atlas = new CharacterSaves.SavedPlacement(1, 60, 0, jewel);
        var save = new CharacterSaves.Save(new() { [row] = [atlas] });
        CharacterSaves.Write(player.Character.Name, save);
        Assert.Null(PrestigeRetirement.InventoryRefusal(player));

        byte socket = (byte)Enumerable.Range(0, 256).First(x => Program.Passives.JewelNodeForSlot(x) != null);
        var mixed = save with { Inventories = new() { [row] = [atlas, new(2, socket, 0, jewel)] } };
        CharacterSaves.Write(player.Character.Name, mixed);
        Assert.Contains("inventory 23", PrestigeRetirement.InventoryRefusal(player, false));
        var starter = new CharacterSaves.Save(new() { [PlayerInventories.MainInventory] = [new(1, 0, 0, jewel)] });
        var fresh = PrestigeRetirement.NewLife(mixed, starter, new());
        Assert.Equal(atlas, Assert.Single(fresh.Inventories[row]));
        Assert.NotEqual(atlas.Id, Assert.Single(fresh.Inventories[PlayerInventories.MainInventory]).Id);
    }
}
