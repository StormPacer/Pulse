using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.XR;

namespace Pulse.Kit;

internal enum KitAnchor { World, Head, LeftHand, RightHand, Pause, Track }

internal static class KitAnchors
{
    private const float SearchInterval = 1f;

    private static readonly Dictionary<XRNode, VRController> Controllers = new();
    private static readonly Dictionary<XRNode, float> LastControllerSearch = new();
    private static FlyingGameHUDRotation? _track;
    private static float _lastTrackSearch = float.NegativeInfinity;

    public static KitAnchor? Parse(string name) => name switch
    {
        "world" => KitAnchor.World,
        "head" => KitAnchor.Head,
        "leftHand" => KitAnchor.LeftHand,
        "rightHand" => KitAnchor.RightHand,
        "pause" => KitAnchor.Pause,
        "track" => KitAnchor.Track,
        _ => null,
    };

    public static string Name(KitAnchor anchor) => anchor switch
    {
        KitAnchor.Head => "head",
        KitAnchor.LeftHand => "leftHand",
        KitAnchor.RightHand => "rightHand",
        KitAnchor.Pause => "pause",
        KitAnchor.Track => "track",
        _ => "world",
    };

    public static (Vector3 Position, Vector3 Rotation) DefaultPose(KitAnchor anchor) => anchor switch
    {
        KitAnchor.Head => (new Vector3(0f, -0.25f, 1.2f), Vector3.zero),
        KitAnchor.LeftHand or KitAnchor.RightHand => (new Vector3(0f, 0.08f, 0.05f), new Vector3(60f, 0f, 0f)),
        KitAnchor.Pause => (new Vector3(0f, 0.6f, 1.6f), new Vector3(25f, 0f, 0f)),
        KitAnchor.Track => (new Vector3(0f, 2.6f, 4f), Vector3.zero),
        _ => (new Vector3(0f, 1.1f, 1.6f), new Vector3(25f, 0f, 0f)),
    };

    public static void SceneChanged()
    {
        Controllers.Clear();
        LastControllerSearch.Clear();
        _track = null;
        _lastTrackSearch = float.NegativeInfinity;
    }

    public static bool TryGetPose(KitAnchor anchor, out Vector3 position, out Quaternion rotation)
    {
        position = Vector3.zero;
        rotation = Quaternion.identity;
        switch (anchor)
        {
            case KitAnchor.World:
                return true;
            case KitAnchor.Head:
                return TryGetTransform(Camera.main != null ? Camera.main.transform : null, out position, out rotation);
            case KitAnchor.LeftHand:
                return TryGetTransform(Controller(XRNode.LeftHand)?.transform, out position, out rotation);
            case KitAnchor.RightHand:
                return TryGetTransform(Controller(XRNode.RightHand)?.transform, out position, out rotation);
            case KitAnchor.Pause:
                return KitScene.Current == KitSceneKind.Pause && TryGetTransform(KitScene.PauseContainer, out position, out rotation);
            case KitAnchor.Track:
                var track = Track();
                if (track != null) rotation = Quaternion.Euler(0f, track.transform.eulerAngles.y, 0f);
                return true;
            default:
                return false;
        }
    }

    private static bool TryGetTransform(Transform? transform, out Vector3 position, out Quaternion rotation)
    {
        position = transform != null ? transform.position : Vector3.zero;
        rotation = transform != null ? transform.rotation : Quaternion.identity;
        return transform != null;
    }

    private static VRController? Controller(XRNode node)
    {
        if (Controllers.TryGetValue(node, out var cached) && cached != null && cached.isActiveAndEnabled) return cached;
        if (LastControllerSearch.TryGetValue(node, out var last) && Time.unscaledTime - last < SearchInterval) return null;
        LastControllerSearch[node] = Time.unscaledTime;
        var found = Resources.FindObjectsOfTypeAll<VRController>().FirstOrDefault(c => c != null && c.node == node && c.isActiveAndEnabled);
        if (found != null) Controllers[node] = found;
        else Controllers.Remove(node);
        return found;
    }

    private static FlyingGameHUDRotation? Track()
    {
        if (KitScene.Current is not (KitSceneKind.Game or KitSceneKind.Pause)) return null;
        if (_track != null) return _track;
        if (Time.unscaledTime - _lastTrackSearch < SearchInterval) return null;
        _lastTrackSearch = Time.unscaledTime;
        _track = Object.FindAnyObjectByType<FlyingGameHUDRotation>();
        return _track;
    }
}
