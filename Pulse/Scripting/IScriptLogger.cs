namespace Pulse.Scripting;

internal interface IScriptLogger
{
    void Debug(string message);
    void Info(string message);
    void Warn(string message);
    void Error(string message);
}
