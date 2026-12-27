using System.Collections.Generic;
using System.Linq;
using Pulse.Integrations;
using Pulse.Scripting;
using IPA.Loader;

namespace Pulse.Services;

internal sealed class ModEnvironment : IModEnvironment
{
    private readonly IntegrationManager _integrations;

    public ModEnvironment(IntegrationManager integrations) => _integrations = integrations;

    public string? GetPluginVersion(string id) => PluginManager.GetPluginFromId(id)?.HVersion.ToString();

    public IEnumerable<(string id, string name, string version)> Plugins =>
        PluginManager.EnabledPlugins.Select(p => (p.Id, p.Name, p.HVersion.ToString()));

    public IEnumerable<(string api, string plugin, bool available, string? reason)> Integrations =>
        _integrations.Statuses.Select(s => (s.Api, s.PluginId, s.Available, s.Reason));
}
