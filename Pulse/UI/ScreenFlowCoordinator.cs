using System;
using HMUI;

namespace Pulse.UI;

internal sealed class ScreenFlowCoordinator : FlowCoordinator
{
    private ViewController? _main;
    private ViewController? _left;
    private ViewController? _right;
    private string _title = "";

    public Action? BackPressed { get; set; }
    public Action? Closed { get; set; }
    public bool Suspended { get; set; }

    public void Setup(string title, ViewController main, ViewController? left = null, ViewController? right = null)
    {
        _title = title;
        _main = main;
        _left = left;
        _right = right;
    }

    protected override void DidActivate(bool firstActivation, bool addedToHierarchy, bool screenSystemEnabling)
    {
        if (firstActivation) showBackButton = true;
        SetTitle(_title);
        if (addedToHierarchy) ProvideInitialViewControllers(_main, _left, _right);
    }

    protected override void DidDeactivate(bool removedFromHierarchy, bool screenSystemDisabling)
    {
        if (removedFromHierarchy && !Suspended) Closed?.Invoke();
    }

    protected override void BackButtonWasPressed(ViewController topViewController) => BackPressed?.Invoke();
}
