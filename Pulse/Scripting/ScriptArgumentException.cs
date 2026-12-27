using System;

namespace Pulse.Scripting;

public sealed class ScriptArgumentException : Exception
{
    public ScriptArgumentException(string message) : base(message)
    {
    }
}
