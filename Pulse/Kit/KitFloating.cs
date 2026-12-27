using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using HarmonyLib;
using HMUI;
using Newtonsoft.Json;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using VRUIControls;
using Zenject;

namespace Pulse.Kit;

internal sealed class KitFloating : MonoBehaviour, IPointerDownHandler, IPointerUpHandler
{
    private const float StickSpeed = 1.5f;
    private const float WheelStep = 0.1f;
    private const float MinDistance = 0.25f;
    private const float MaxDistance = 6f;

    private static readonly AccessTools.FieldRef<VRInputModule, VRPointer> PointerOf = AccessTools.FieldRefAccess<VRInputModule, VRPointer>("_vrPointer");
    private static readonly Dictionary<string, KitFloating> Open = new();

    private Canvas _canvas = null!;
    private VRGraphicRaycaster? _raycaster;
    private DiContainer? _raycasterContainer;
    private VRController? _controller;
    private Vector3 _grabPos;
    private Quaternion _grabRot;
    private Vector3 _localPosition;
    private Quaternion _localRotation;

    public string Key { get; private set; } = "";
    public string PoseKey { get; private set; } = "";
    public KitAnchor Anchor { get; private set; }
    public IReadOnlyCollection<KitSceneKind> Scenes { get; private set; } = Array.Empty<KitSceneKind>();
    public Action? Closed;
    public bool Grabbed => _controller != null;
    public bool Draggable { get; private set; }

    public static KitFloating Create(string key, Vector2 size, KitAnchor anchor, IReadOnlyCollection<KitSceneKind> scenes,
        Vector3 defaultPosition, Quaternion defaultRotation, bool draggable)
    {
        if (Open.TryGetValue(key, out var previous) && previous != null) previous.Close();

        var go = new GameObject($"Pulse.Floating.{key}") { layer = 5 };
        DontDestroyOnLoad(go);
        var rect = go.AddComponent<RectTransform>();
        var canvas = go.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.WorldSpace;
        canvas.additionalShaderChannels |= AdditionalCanvasShaderChannels.TexCoord1 | AdditionalCanvasShaderChannels.TexCoord2;
        canvas.sortingOrder = 4;
        var scaler = go.AddComponent<CanvasScaler>();
        scaler.dynamicPixelsPerUnit = 3.44f;
        scaler.referencePixelsPerUnit = 10f;
        go.AddComponent<CurvedCanvasSettings>().SetRadius(0);
        rect.sizeDelta = size;
        rect.localScale = Vector3.one * 0.02f;
        if (draggable) AddGrabSurface(rect);

        var panel = go.AddComponent<KitFloating>();
        panel._canvas = canvas;
        panel.Draggable = draggable;
        panel.Key = key;
        panel.Anchor = anchor;
        panel.PoseKey = PoseKeyFor(key, anchor);
        panel.Scenes = scenes;
        var pose = KitPoses.Get(panel.PoseKey);
        panel._localPosition = pose?.Position ?? defaultPosition;
        panel._localRotation = pose?.Rotation ?? defaultRotation;
        Open[key] = panel;
        KitScene.Changed += panel.SceneChanged;
        panel.SceneChanged();
        return panel;
    }

    private static void AddGrabSurface(RectTransform parent)
    {
        var surface = new GameObject("Pulse.Floating.Grab") { layer = 5 };
        var rect = surface.AddComponent<RectTransform>();
        rect.SetParent(parent, false);
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;
        var image = surface.AddComponent<Image>();
        image.color = Color.clear;
        image.raycastTarget = true;
    }

    public void OnPointerDown(PointerEventData eventData)
    {
        if (!Draggable) return;
        var target = eventData.pointerCurrentRaycast.gameObject;
        if (target != null && target.GetComponentInParent<KitScroller>() != null) return;
        BeginGrab();
    }

    public void OnPointerUp(PointerEventData eventData) => EndGrab();

    public static string PoseKeyFor(string key, KitAnchor anchor) => anchor == KitAnchor.World ? key : key + "@" + KitAnchors.Name(anchor);

    public void Close()
    {
        if (this != null && gameObject != null) Destroy(gameObject);
    }

    public void ResetPose(Vector3 position, Quaternion rotation)
    {
        KitPoses.Forget(PoseKey);
        _localPosition = position;
        _localRotation = rotation;
        Place();
    }

    public void BeginGrab()
    {
        if (EventSystem.current == null || EventSystem.current.currentInputModule is not VRInputModule module) return;
        var pointer = PointerOf(module);
        var controller = pointer != null ? pointer.lastSelectedVrController : null;
        if (controller == null) return;
        _controller = controller;
        _grabPos = controller.transform.InverseTransformPoint(transform.position);
        _grabRot = Quaternion.Inverse(controller.transform.rotation) * transform.rotation;
    }

    public void EndGrab()
    {
        if (_controller == null) return;
        _controller = null;
        KitPoses.Set(PoseKey, _localPosition, _localRotation);
    }

    private void SceneChanged()
    {
        if (this == null) return;
        var visible = Scenes.Contains(KitScene.Current);
        if (!visible) EndGrab();
        if (visible && KitScene.Container != null && KitScene.Container != _raycasterContainer)
        {
            if (_raycaster != null) DestroyImmediate(_raycaster);
            _raycaster = KitScene.Container.InstantiateComponent<VRGraphicRaycaster>(gameObject);
            _raycasterContainer = KitScene.Container;
        }
        gameObject.SetActive(visible);
        if (visible) Place();
    }

    private void LateUpdate()
    {
        if (_controller != null && !_controller.gameObject.activeInHierarchy) EndGrab();
        if (_controller != null) FollowController();
        Place();
    }

    private void FollowController()
    {
        if (!KitAnchors.TryGetPose(Anchor, out var anchorPosition, out var anchorRotation)) return;
        var dt = Time.unscaledDeltaTime;
        var push = _controller!.thumbstick.y * StickSpeed * dt + Input.mouseScrollDelta.y * WheelStep;
        if (push != 0) _grabPos.z = Mathf.Clamp(_grabPos.z + push, MinDistance, MaxDistance);
        var target = _controller.transform.TransformPoint(_grabPos);
        var targetRotation = _controller.transform.rotation * _grabRot;
        var position = Vector3.Lerp(transform.position, target, 10f * dt);
        var rotation = Quaternion.Slerp(transform.rotation, targetRotation, 5f * dt);
        var inverse = Quaternion.Inverse(anchorRotation);
        _localPosition = inverse * (position - anchorPosition);
        _localRotation = inverse * rotation;
    }

    private void Place()
    {
        var found = KitAnchors.TryGetPose(Anchor, out var anchorPosition, out var anchorRotation);
        if (_canvas.enabled != found) _canvas.enabled = found;
        if (found) transform.SetPositionAndRotation(anchorPosition + anchorRotation * _localPosition, anchorRotation * _localRotation);
    }

    private void OnDestroy()
    {
        KitScene.Changed -= SceneChanged;
        if (_controller != null) KitPoses.Set(PoseKey, _localPosition, _localRotation);
        if (Open.TryGetValue(Key, out var current) && current == this) Open.Remove(Key);
        var closed = Closed;
        Closed = null;
        closed?.Invoke();
    }
}

internal static class KitPoses
{
    private sealed class Entry
    {
        public float[] p = Array.Empty<float>();
        public float[] r = Array.Empty<float>();
    }

    public readonly struct Pose
    {
        public Pose(Vector3 position, Quaternion rotation)
        {
            Position = position;
            Rotation = rotation;
        }

        public Vector3 Position { get; }
        public Quaternion Rotation { get; }
    }

    private static Dictionary<string, Entry>? _poses;
    private static string FilePath => Path.Combine(Plugin.DataDir, "panels.json");

    public static Pose? Get(string key)
    {
        Load();
        if (!_poses!.TryGetValue(key, out var e) || e.p.Length != 3 || e.r.Length != 4) return null;
        return new Pose(new Vector3(e.p[0], e.p[1], e.p[2]), new Quaternion(e.r[0], e.r[1], e.r[2], e.r[3]));
    }

    public static void Set(string key, Vector3 position, Quaternion rotation)
    {
        Load();
        _poses![key] = new Entry { p = new[] { position.x, position.y, position.z }, r = new[] { rotation.x, rotation.y, rotation.z, rotation.w } };
        Save();
    }

    public static void Forget(string key)
    {
        Load();
        if (_poses!.Remove(key)) Save();
    }

    private static void Save()
    {
        try
        {
            Directory.CreateDirectory(Plugin.DataDir);
            File.WriteAllText(FilePath, JsonConvert.SerializeObject(_poses, Formatting.Indented));
        }
        catch (Exception e)
        {
            Plugin.Log.Warn($"Couldn't save panel positions: {e.Message}");
        }
    }

    private static void Load()
    {
        if (_poses != null) return;
        _poses = new Dictionary<string, Entry>();
        try
        {
            if (File.Exists(FilePath))
                _poses = JsonConvert.DeserializeObject<Dictionary<string, Entry>>(File.ReadAllText(FilePath)) ?? _poses;
        }
        catch (Exception e)
        {
            Plugin.Log.Warn($"Couldn't read panel positions ({FilePath}): {e.Message}");
        }
    }
}
