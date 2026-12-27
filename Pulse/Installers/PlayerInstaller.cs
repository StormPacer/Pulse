using System;
using Pulse.Game;
using Zenject;

namespace Pulse.Installers;

internal class PlayerInstaller : Installer
{
    public override void InstallBindings()
    {
        Container.BindInterfacesAndSelfTo<NoteTracker>().AsSingle();
        Container.BindInterfacesAndSelfTo<ObstacleTracker>().AsSingle();
        Container.Bind<SaberAccess>().AsSingle();
        Container.Bind<EffectSpawner>().AsSingle();
        Container.Bind<IDisposable>().To<EffectSpawner>().FromResolve();
        Container.BindInterfacesAndSelfTo<GameplaySession>().AsSingle();
        Container.BindInterfacesTo<Kit.KitGameScene>().AsSingle();
    }
}
