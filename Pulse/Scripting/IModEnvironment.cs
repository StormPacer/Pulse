using System.Collections.Generic;

namespace Pulse.Scripting;

internal interface IModEnvironment
{
    string? GetPluginVersion(string id);
    IEnumerable<(string id, string name, string version)> Plugins { get; }
    IEnumerable<(string api, string plugin, bool available, string? reason)> Integrations { get; }
}
