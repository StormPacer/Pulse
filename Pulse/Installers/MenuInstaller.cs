using Pulse.UI;
using Zenject;

namespace Pulse.Installers;

internal class MenuInstaller : Installer
{
    public override void InstallBindings()
    {
        Container.BindInterfacesAndSelfTo<Kit.KitPresenter>().AsSingle();
        Container.BindInterfacesTo<Kit.KitGameplayTabs>().AsSingle();
        Container.BindInterfacesAndSelfTo<UI.ModManager.ModManagerScreen>().AsSingle();
        Container.BindInterfacesTo<PulseMenuButton>().AsSingle();
        Container.BindInterfacesAndSelfTo<MenuReturn>().AsSingle();
    }
}
