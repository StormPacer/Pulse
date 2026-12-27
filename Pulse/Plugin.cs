using System.IO;
using Pulse.Installers;
using IPA;
using IPA.Config.Stores;
using IPA.Loader;
using IPA.Utilities;
using SiraUtil.Zenject;
using IpaConfig = IPA.Config.Config;
using IpaLogger = IPA.Logging.Logger;

namespace Pulse;

[Plugin(RuntimeOptions.SingleStartInit)]
internal class Plugin
{
    internal static IpaLogger Log { get; private set; } = null!;

    internal static string DataDir { get; } = Path.Combine(UnityGame.UserDataPath, "Pulse");
    internal static string LogsDir => Path.Combine(DataDir, "logs");
    internal static string VersionString { get; private set; } = "0.0.0";

    [Init]
    public Plugin(
        IpaLogger logger,
        Zenjector zenjector,
        PluginMetadata metadata)
    {
        Log = logger;

        Directory.CreateDirectory(DataDir);
        var pluginConfig = IpaConfig.GetConfigFor("Pulse/config").Generated<PluginConfig>();

        zenjector.UseLogger(logger);
        zenjector.Install<AppInstaller>(Location.App, pluginConfig);
        zenjector.Install<MenuInstaller>(Location.Menu);
        zenjector.Install<PlayerInstaller>(Location.Player);

        VersionString = metadata.HVersion.ToString();
    }

    [OnStart]
    public void OnApplicationStart()
    {
    }

    [OnExit]
    public void OnApplicationQuit()
    {
    }
}
