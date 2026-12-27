using UnityEngine.UI;

namespace Pulse.Kit;

internal sealed partial class KitNode
{
    private KitInteraction? _interaction;

    public void EnsureInteractive()
    {
        if (_interaction != null) return;
        if (Kind == KitKind.Text && Text != null) Text.raycastTarget = true;
        else if (Kind == KitKind.Image && Image != null) Image.raycastTarget = true;
        else if (Button == null) EnsureBackground(null).raycastTarget = true;
        _interaction = Go.AddComponent<KitInteraction>();
        _interaction.Node = this;
        _interaction.enabled = _interactable && !Leaving;
    }

    private void SetInteractive(bool on)
    {
        if (Button != null) Button.interactable = on && _interactable;
        if (_interaction != null) _interaction.enabled = on;
    }

    private bool _interactable = true;

    internal void PointerHover(bool on)
    {
        if (_hovered == on) return;
        _hovered = on;
        if (_hover != null)
            foreach (var c in _hover.Keys) MoveTo(c);
        Owner.Dispatch(this, "hover", on);
    }
}
