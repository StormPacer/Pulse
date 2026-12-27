using System.Runtime.CompilerServices;
using IPA.Config.Stores;

[assembly: InternalsVisibleTo(GeneratedStore.AssemblyVisibilityTarget)]

namespace Pulse;

internal class PluginConfig
{
    public virtual bool VerboseLogging { get; set; } = false;

    public virtual bool HotReload { get; set; } = true;

    public virtual string StoreUrl { get; set; } = "https://pulsebs.pages.dev";
}
