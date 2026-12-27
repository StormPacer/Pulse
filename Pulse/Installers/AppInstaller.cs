using System;
using Pulse.Game;
using Pulse.Integrations;
using Pulse.Scripting;
using Pulse.Services;
using Zenject;

namespace Pulse.Installers;

internal class AppInstaller : Installer
{
    private readonly PluginConfig _config;

    public AppInstaller(PluginConfig config) => _config = config;

    public override void InstallBindings()
    {
        Container.BindInstance(_config).AsSingle();

        Container.BindInterfacesAndSelfTo<ThreadDispatcher>().AsSingle();
        Container.BindInterfacesAndSelfTo<ScriptLog>().AsSingle();
        Container.BindInterfacesAndSelfTo<StorageManager>().AsSingle();
        Container.Bind<ApiRegistry>().AsSingle();
        Container.Bind<ModSettings>().AsSingle();
        Container.BindInterfacesAndSelfTo<IntegrationManager>().AsSingle();
        Container.Bind<IModEnvironment>().To<ModEnvironment>().AsSingle();
        Container.Bind<ScriptHost>().FromMethod(ctx =>
        {
            var c = ctx.Container;
            var storage = c.Resolve<StorageManager>();
            return new ScriptHost(c.Resolve<IScriptLogger>(), c.Resolve<ApiRegistry>(), storage.Get, c.Resolve<IModEnvironment>());
        }).AsSingle();
        Container.Bind<IDisposable>().To<ScriptHost>().FromResolve();
        Container.BindInterfacesAndSelfTo<ScriptEventQueue>().AsSingle();
        Container.BindInterfacesAndSelfTo<Kit.KitRegistry>().AsSingle();
        Container.BindInterfacesAndSelfTo<Patching.PatchManager>().AsSingle();
        Container.BindInterfacesAndSelfTo<Net.NetManager>().AsSingle();

        Container.BindInterfacesAndSelfTo<Pulse.Game.GameState>().AsSingle();
        Container.BindInterfacesTo<LevelFinishHooks>().AsSingle();
        Container.BindInterfacesAndSelfTo<ScriptManager>().AsSingle();
        Container.BindInterfacesAndSelfTo<Store.StoreService>().AsSingle();
        Container.BindInterfacesAndSelfTo<UI.ModManager.ManagerApi>().AsSingle();
        Container.BindExecutionOrder<IntegrationManager>(90);
        Container.BindExecutionOrder<Store.StoreService>(95);
        Container.BindExecutionOrder<UI.ModManager.ManagerApi>(95);
        Container.BindExecutionOrder<ScriptManager>(100);
    }
}
