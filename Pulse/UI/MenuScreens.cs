using System.Linq;
using HMUI;
using UnityEngine;
using VRUIControls;
using Zenject;

namespace Pulse.UI;

internal static class MenuScreens
{
    public static ViewController CreateView(DiContainer container, string name)
    {
        var go = new GameObject(name) { layer = 5 };
        var rect = go.AddComponent<RectTransform>();
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.sizeDelta = Vector2.zero;
        rect.anchoredPosition = Vector2.zero;
        var canvas = go.AddComponent<Canvas>();
        canvas.additionalShaderChannels |= AdditionalCanvasShaderChannels.TexCoord2;
        container.InstantiateComponent<VRGraphicRaycaster>(go);
        var view = container.InstantiateComponent<ViewController>(go);
        go.SetActive(false);
        return view;
    }

    public static ScreenFlowCoordinator CreateFlow(DiContainer container, string name) =>
        container.InstantiateComponentOnNewGameObject<ScreenFlowCoordinator>(name);

    public static MainFlowCoordinator? MainFlow(DiContainer container) =>
        container.TryResolve<MainFlowCoordinator>() ?? Resources.FindObjectsOfTypeAll<MainFlowCoordinator>().FirstOrDefault();
}
