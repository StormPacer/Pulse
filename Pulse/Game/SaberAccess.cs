using SiraUtil.Sabers;
using UnityEngine;
using Zenject;

namespace Pulse.Game;

internal sealed class SaberAccess
{
    private readonly SaberManager? _sabers;
    private readonly SaberModelManager? _models;
    private readonly ColorManager? _colors;

    public SaberAccess([InjectOptional] SaberManager? sabers, [InjectOptional] SaberModelManager? models,
        [InjectOptional] ColorManager? colors)
    {
        _sabers = sabers;
        _models = models;
        _colors = colors;
    }

    public Saber? Get(bool left)
    {
        if (_sabers == null) return null;
        var saber = left ? _sabers.leftSaber : _sabers.rightSaber;
        return saber != null && saber.isActiveAndEnabled ? saber : null;
    }

    public Color? GetColor(bool left)
    {
        var saber = Get(left);
        if (saber == null) return null;
        if (_models != null) return _models.GetPhysicalSaberColor(saber);
        return _colors?.ColorForSaberType(saber.saberType);
    }

    public bool SetColor(bool left, Color color)
    {
        var saber = Get(left);
        if (saber == null || _models == null) return false;
        _models.SetColor(saber, color);
        return true;
    }

    public bool? IsVisible(bool left)
    {
        var model = Model(left);
        return model != null ? model.gameObject.activeSelf : null;
    }

    public bool SetVisible(bool left, bool visible)
    {
        var model = Model(left);
        if (model == null) return false;
        model.gameObject.SetActive(visible);
        return true;
    }

    private SaberModelController? Model(bool left)
    {
        var saber = Get(left);
        if (saber == null || _models == null) return null;
        var model = _models.GetSaberModelController(saber);
        return model != null ? model : null;
    }
}
