using System;
using System.IO;
using Pulse.Scripting;
using IPA.Logging;

namespace Pulse.Services;

internal sealed class ScriptLog : IScriptLogger, IDisposable
{
    private readonly Logger _ipa;
    private readonly object _fileLock = new();
    private StreamWriter? _file;

    public ScriptLog()
    {
        _ipa = Plugin.Log.GetChildLogger("JS");
        try
        {
            Directory.CreateDirectory(Plugin.LogsDir);
            var latest = Path.Combine(Plugin.LogsDir, "latest.log");
            var previous = Path.Combine(Plugin.LogsDir, "previous.log");
            if (File.Exists(latest))
            {
                if (File.Exists(previous)) File.Delete(previous);
                File.Move(latest, previous);
            }
            _file = new StreamWriter(new FileStream(latest, FileMode.Create, FileAccess.Write, FileShare.ReadWrite)) { AutoFlush = true };
        }
        catch (Exception e)
        {
            _ipa.Warn($"Could not open script log file: {e.Message}");
            _file = null;
        }
    }

    public void Debug(string message) => Write(Logger.Level.Debug, "DEBUG", message);
    public void Info(string message) => Write(Logger.Level.Info, "INFO", message);
    public void Warn(string message) => Write(Logger.Level.Warning, "WARN", message);
    public void Error(string message) => Write(Logger.Level.Error, "ERROR", message);

    private void Write(Logger.Level level, string tag, string message)
    {
        _ipa.Log(level, message);
        lock (_fileLock)
        {
            if (_file == null) return;
            try
            {
                _file.WriteLine($"[{DateTime.Now:HH:mm:ss.fff}] [{tag}] {message}");
            }
            catch (Exception)
            {
                _file = null;
            }
        }
    }

    public void Dispose()
    {
        lock (_fileLock)
        {
            _file?.Dispose();
            _file = null;
        }
    }
}
