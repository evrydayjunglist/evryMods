using System.Runtime.CompilerServices;

[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace GameServer.Gateway.Tests;

static class Catalogs
{
    [ModuleInitializer]
    internal static void Load()
    {
        Directory.SetCurrentDirectory(TestEnvironment.Repository);
        GameServer.Storage.SqlUpdater.Update(GameServer.Core.ClientTables.DefaultPath, "client", log: _ => { });
        string scratch = Path.GetDirectoryName(TestEnvironment.ScratchSaves)!;
        Directory.CreateDirectory(scratch);
        GameData.Open(Path.Combine(scratch, "world.db"));
        GameServer.Core.ClientTables.LoadAll();
        WorldLoader.Load();
        GameServer.Modules.Game.GameModule.LoadData();
    }
}
