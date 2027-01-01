using LocalExile.Client.Sdk;
using LocalExile.Client.Sdk.Engine;

namespace LocalExile.Mods.Zoom.Client;

/// <summary>Keeps an area's fog as thick as in the game's own view while the camera stands further back.</summary>
public sealed class ZoomClientMod : IClientMod
{
    public void Load(IClientContext context) => context.Game.Camera.SetOverrides(new CameraOverrides { KeepStockFog = true });

    /// <summary>LECE takes the override back by itself.</summary>
    public void Unload() { }
}
