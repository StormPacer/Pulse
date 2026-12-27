using System;
using UnityEngine;
using UnityEngine.UI;

namespace Pulse.UI;

internal sealed class OwnedSprite : MonoBehaviour
{
    public int Generation;
    public Action? Loaded;
    private Texture2D? _texture;
    private Sprite? _sprite;

    public void Assign(Image image, Sprite? sprite, Texture2D? texture)
    {
        Release();
        _sprite = texture != null ? sprite : null;
        _texture = texture;
        image.sprite = sprite;
        image.enabled = sprite != null;
        try
        {
            Loaded?.Invoke();
        }
        catch (Exception e)
        {
            Plugin.Log.Warn($"Image loaded callback failed: {e.Message}");
        }
    }

    private void Release()
    {
        if (_sprite != null) Destroy(_sprite);
        if (_texture != null) Destroy(_texture);
        _sprite = null;
        _texture = null;
    }

    private void OnDestroy() => Release();
}
