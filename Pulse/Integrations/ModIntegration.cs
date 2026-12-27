namespace Pulse.Integrations;

internal abstract class ModIntegration
{
    public abstract string Api { get; }
    public abstract string PluginId { get; }
    public abstract string VersionRange { get; }

    public abstract object CreateApi();

    public virtual void Shutdown()
    {
    }
}
