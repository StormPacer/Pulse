using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using HarmonyLib;
using TMPro;
using HMUI;
using UnityEngine;
using UnityEngine.TextCore.LowLevel;
using UnityEngine.UI;
using Zenject;

namespace Pulse.Kit;

internal static class KitAssets
{
    private static readonly AccessTools.FieldRef<MainMenuViewController, Button> SoloButton =
        AccessTools.FieldRefAccess<MainMenuViewController, Button>("_soloButton");
    private static readonly AccessTools.FieldRef<StandardLevelDetailViewController, StandardLevelDetailView> LevelDetailView =
        AccessTools.FieldRefAccess<StandardLevelDetailViewController, StandardLevelDetailView>("_standardLevelDetailView");
    private static readonly AccessTools.FieldRef<PracticeViewController, Button> PracticePlayButton =
        AccessTools.FieldRefAccess<PracticeViewController, Button>("_playButton");

    private static readonly Dictionary<string, Sprite> Sprites = new();

    public static TMP_FontAsset? Font { get; private set; }
    public static Material? FontMaterial { get; private set; }
    public static Material? NoGlow { get; private set; }
    public static Button? ButtonPrefab { get; private set; }
    public static Button? PrimaryButtonPrefab { get; private set; }
    public static Material? Fog { get; private set; }
    public static IVRPlatformHelper? Platform { get; private set; }
    public static DiContainer? Container { get; private set; }
    public static bool Ready => Font != null;
    public static event Action? Loaded;

    private static readonly Dictionary<string, ImageView> Templates = new();

    public static void Load(DiContainer container)
    {
        Container = container;
        Platform = container.TryResolve<IVRPlatformHelper>();
        Templates.Clear();
        Fog = Resources.FindObjectsOfTypeAll<Material>().FirstOrDefault(m => m != null && m.name == "UIFogBG");
        var mainMenu = container.TryResolve<MainMenuViewController>();
        var solo = mainMenu != null ? SoloButton(mainMenu) : null;
        if (solo != null)
        {
            var text = solo.transform.Find("Text")?.GetComponent<TextMeshProUGUI>();
            if (text != null)
            {
                Font = text.font;
                FontMaterial = text.fontSharedMaterial;
            }
            var image = solo.transform.Find("Image/Image0")?.GetComponent<Image>();
            if (image != null && NoGlow == null) NoGlow = new Material(image.material) { name = "PulseNoGlow" };
        }
        var detail = container.TryResolve<StandardLevelDetailViewController>();
        if (detail != null) ButtonPrefab = LevelDetailView(detail)?.practiceButton;
        var practice = container.TryResolve<PracticeViewController>();
        if (practice != null) PrimaryButtonPrefab = PracticePlayButton(practice);
        if (Font != null) AddSymbolFallback(Font);
        if (Font == null) Plugin.Log.Warn("Pulse UI: the game's main font wasn't found; text uses the TMP default.");
        if (ButtonPrefab == null) Plugin.Log.Warn("Pulse UI: the game's button prefab wasn't found; buttons fall back to plain panels.");
        Loaded?.Invoke();
    }

    private const string Symbols = "\u00b7\u2022\u2026\u2039\u203a\u2190\u2192\u2191\u2193\u2665\u2661\u2713\u2715\u00d7\u2014\u2013";

    private static TMP_FontAsset? _symbolFont;

    private static void AddSymbolFallback(TMP_FontAsset font)
    {
        if (Symbols.All(c => font.HasCharacter(c, true, false))) return;
        try
        {
            _symbolFont ??= CreateSymbolFont(font);
        }
        catch (Exception e)
        {
            Plugin.Log.Warn($"Pulse UI: couldn't load the symbol font, so symbols like \u00b7 and \u2192 show as ?: {e}");
            return;
        }
        if (_symbolFont == null) return;
        font.fallbackFontAssetTable ??= new List<TMP_FontAsset>();
        if (!font.fallbackFontAssetTable.Contains(_symbolFont)) font.fallbackFontAssetTable.Add(_symbolFont);
    }

    private static TMP_FontAsset? CreateSymbolFont(TMP_FontAsset main)
    {
        var path = Path.Combine(Plugin.DataDir, "fonts", "pulse-symbols.ttf");
        using (var stream = typeof(KitAssets).Assembly.GetManifestResourceStream("Pulse.UI.pulse-symbols.ttf")
            ?? throw new InvalidOperationException("the font is missing from Pulse.dll"))
        {
            var bytes = new byte[stream.Length];
            _ = stream.Read(bytes, 0, bytes.Length);
            if (!File.Exists(path) || new FileInfo(path).Length != bytes.Length)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllBytes(path, bytes);
            }
        }
        var defaultShader = AccessTools.Field(typeof(ShaderUtilities), "k_ShaderRef_MobileSDF");
        var previous = defaultShader?.GetValue(null) as Shader;
        if (previous == null) defaultShader?.SetValue(null, main.material.shader);
        TMP_FontAsset? asset;
        try
        {
            asset = TMP_FontAsset.CreateFontAsset(path, 0, 90, 9, GlyphRenderMode.SDFAA, 1024, 1024);
        }
        finally
        {
            if (previous == null) defaultShader?.SetValue(null, null);
        }
        if (asset == null) throw new InvalidOperationException($"TextMeshPro couldn't read {path}");
        asset.name = "Pulse Symbols";
        var material = new Material(main.material) { name = "Pulse Symbols Material" };
        material.SetTexture(ShaderUtilities.ID_MainTex, asset.atlasTexture);
        material.SetFloat(ShaderUtilities.ID_TextureWidth, asset.atlasWidth);
        material.SetFloat(ShaderUtilities.ID_TextureHeight, asset.atlasHeight);
        material.SetFloat(ShaderUtilities.ID_GradientScale, asset.atlasPadding + 1);
        asset.material = material;
        return asset;
    }

    public static Sprite? Sprite(string name)
    {
        if (Sprites.TryGetValue(name, out var cached) && cached != null) return cached;
        var sprite = Resources.FindObjectsOfTypeAll<Sprite>().FirstOrDefault(s => s != null && s.name == name);
        if (sprite != null) Sprites[name] = sprite;
        return sprite;
    }

    public static ImageView? Template(string name)
    {
        if (Templates.TryGetValue(name, out var cached) && cached != null) return cached;
        var (objectName, parentName) = name switch
        {
            "panel" => ("KeyboardWrapper", "Wrapper"),
            "panel-top" => ("BG", "PracticeButton"),
            "title" => ("BG", "TitleViewController"),
            _ => (null, null),
        };
        if (objectName == null) return null;
        var template = Resources.FindObjectsOfTypeAll<ImageView>()
            .FirstOrDefault(i => i != null && i.name == objectName && i.transform.parent != null && i.transform.parent.name == parentName);
        if (template != null) Templates[name] = template;
        return template;
    }

    public static Sprite? Background(string name) => name switch
    {
        "panel" or "round" or "tint" or "fog" => Sprite("RoundRect10"),
        "thin" => Sprite("RoundRect10Thin"),
        "stroke" => Sprite("RoundRectSmallStroke"),
        "stroke-big" or "border" => Sprite("RoundRectBigStroke"),
        "fill" or "white" => Sprite("WhitePixel"),
        "screen" => Sprite("MainScreenMask"),
        _ => Sprite(name),
    };
}
