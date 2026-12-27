using System.Collections.Generic;

namespace Pulse.Scripting;

internal interface IScriptStorage
{
    bool TryGet(string key, out string json);
    void Set(string key, string json);
    bool Remove(string key);
    IEnumerable<string> Keys { get; }
}
