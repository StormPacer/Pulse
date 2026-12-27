using System;
using System.Linq;
using HarmonyLib;
using HMUI;
using Pulse.UI.ModManager;
using SiraUtil.Logging;
using UnityEngine;
using UnityEngine.UI;
using Zenject;
using Object = UnityEngine.Object;

namespace Pulse.UI;

internal sealed class PulseMenuButton : IInitializable, IDisposable
{
    private const string Hint = "Pulse: your JavaScript mods and the mod store";

    private static readonly Color32 Normal = new(255, 255, 255, 150);
    private static readonly Color32 Highlight = new(255, 61, 110, 255);
    private static readonly Color32 Pressed = new(214, 38, 84, 255);
    private static readonly Color32 Disabled = new(255, 255, 255, 60);

    private static Sprite[]? _icons;

    private readonly DiContainer _container;
    private readonly ModManagerScreen _screen;
    private readonly SiraLog _log;
    private GameObject? _button;

    public PulseMenuButton(DiContainer container, ModManagerScreen screen, SiraLog log)
    {
        _container = container;
        _screen = screen;
        _log = log;
    }

    public void Initialize()
    {
        try
        {
            var menu = _container.TryResolve<MainMenuViewController>() ?? Resources.FindObjectsOfTypeAll<MainMenuViewController>().FirstOrDefault()
                ?? throw new InvalidOperationException("no main menu");
            var template = (Button) AccessTools.Field(typeof(MainMenuViewController), "_optionsButton").GetValue(menu);
            var parent = template.transform.parent;
            _button = _container.InstantiatePrefab(template.gameObject, parent);
            _button.name = "PulseButton";
            _button.transform.SetSiblingIndex(template.transform.GetSiblingIndex());

            var button = _button.GetComponent<Button>();
            button.onClick = new Button.ButtonClickedEvent();
            button.onClick.AddListener(_screen.Open);

            foreach (var localized in _button.GetComponentsInChildren<MonoBehaviour>(true).Where(c => c.GetType().Name == "LocalizedHoverHint"))
                Object.DestroyImmediate(localized);
            var hint = _button.GetComponent<HoverHint>() ?? _container.InstantiateComponent<HoverHint>(_button);
            hint.text = Hint;

            var sprites = Icons();
            var icon = IconImage(_button);
            if (icon != null) icon.sprite = sprites[0];
            var swap = _button.GetComponent<ButtonSpriteSwap>();
            if (swap != null)
            {
                var fields = new[] { "_normalStateSprite", "_highlightStateSprite", "_pressedStateSprite", "_disabledStateSprite" };
                for (var i = 0; i < fields.Length; i++) AccessTools.Field(typeof(ButtonSpriteSwap), fields[i])?.SetValue(swap, sprites[i]);
            }
        }
        catch (Exception e)
        {
            _log.Error($"Could not add the Pulse button to the main menu: {e}");
        }
    }

    public void Dispose()
    {
        if (_button != null) Object.Destroy(_button);
        _button = null;
    }

    private static Image? IconImage(GameObject button)
    {
        var images = button.GetComponentsInChildren<Image>(true).Where(i => i.gameObject != button).ToList();
        return images.FirstOrDefault(i => i.gameObject.name.IndexOf("icon", StringComparison.OrdinalIgnoreCase) >= 0) ?? images.LastOrDefault();
    }

    private static Sprite[] Icons()
    {
        if (_icons != null && _icons.All(i => i != null)) return _icons;
        using var stream = typeof(PulseMenuButton).Assembly.GetManifestResourceStream("Pulse.UI.pulse-icon.png")
            ?? throw new InvalidOperationException("missing pulse-icon.png");
        var bytes = new byte[stream.Length];
        _ = stream.Read(bytes, 0, bytes.Length);
        var source = new Texture2D(2, 2, TextureFormat.RGBA32, false);
        source.LoadImage(bytes);
        var pixels = source.GetPixels32();
        _icons = new[] { Normal, Highlight, Pressed, Disabled }.Select((tint, i) => Tinted(source, pixels, tint, i)).ToArray();
        Object.Destroy(source);
        return _icons;
    }

    private static Sprite Tinted(Texture2D source, Color32[] pixels, Color32 tint, int state)
    {
        var tinted = new Color32[pixels.Length];
        for (var i = 0; i < pixels.Length; i++)
            tinted[i] = new Color32(tint.r, tint.g, tint.b, (byte) (pixels[i].a * tint.a / 255));
        var texture = new Texture2D(source.width, source.height, TextureFormat.RGBA32, true) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Trilinear };
        texture.SetPixels32(tinted);
        texture.Apply(true, true);
        var sprite = Sprite.Create(texture, new Rect(0, 0, texture.width, texture.height), new Vector2(0.5f, 0.5f), 100f);
        sprite.name = $"PulseIcon{state}";
        return sprite;
    }
}
