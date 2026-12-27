namespace Pulse.Integrations.SongCore;

internal sealed class SongCoreIntegration : ModIntegration
{
    private SongCoreApi? _api;

    public override string Api => "SongCore";
    public override string PluginId => "SongCore";
    public override string VersionRange => ">=3.0.0 <4.0.0";

    public override object CreateApi()
    {
        _api = new SongCoreApi();
        _api.Start();
        return _api;
    }

    public override void Shutdown() => _api?.Stop();
}
