using System;
using HMUI;
using UnityEngine;
using UnityEngine.EventSystems;

namespace Pulse.Kit;

internal sealed class KitInteraction : MonoBehaviour, IPointerClickHandler, IPointerEnterHandler, IPointerExitHandler, IPointerDownHandler,
    IPointerUpHandler, IInitializePotentialDragHandler, IBeginDragHandler, IDragHandler, IEndDragHandler
{
    public KitNode Node = null!;

    private PointerEventData? _held;
    private Vector3 _lastWorld;
    private bool _moved;

    public void OnPointerClick(PointerEventData eventData)
    {
        if (Node.Button != null) return;
        Node.Owner.Dispatch(Node, "click", Point(eventData, null));
    }

    public void OnPointerEnter(PointerEventData eventData) => Node.PointerHover(true);
    public void OnPointerExit(PointerEventData eventData) => Node.PointerHover(false);

    public void OnPointerDown(PointerEventData eventData)
    {
        if (Node.DragsWindow) GetComponentInParent<KitFloating>()?.BeginGrab();
        _held = eventData;
        _lastWorld = HitPoint(eventData);
        _moved = false;
        Node.Owner.Dispatch(Node, "press", Point(eventData, true));
    }

    public void OnPointerUp(PointerEventData eventData)
    {
        if (Node.DragsWindow) GetComponentInParent<KitFloating>()?.EndGrab();
        var wasMoved = _held != null && _moved;
        _held = null;
        if (wasMoved) Node.Owner.Dispatch(Node, "drag", Point(eventData, null, "end"));
        Node.Owner.Dispatch(Node, "press", Point(eventData, false));
    }

    private void Update()
    {
        if (_held == null || Node == null || Node.Destroyed) return;
        var world = HitPoint(_held);
        if (world == Vector3.zero || (world - _lastWorld).sqrMagnitude < 1e-10f) return;
        _lastWorld = world;
        var phase = _moved ? "move" : "start";
        _moved = true;
        Node.Owner.Dispatch(Node, "drag", Point(_held, null, phase));
    }

    private static Vector3 HitPoint(PointerEventData e) =>
        e.pointerCurrentRaycast.worldPosition != Vector3.zero ? e.pointerCurrentRaycast.worldPosition : Vector3.zero;

    public void OnInitializePotentialDrag(PointerEventData eventData) => eventData.useDragThreshold = false;
    public void OnBeginDrag(PointerEventData eventData) { }
    public void OnDrag(PointerEventData eventData) { }
    public void OnEndDrag(PointerEventData eventData) { }

    private KitPointer Point(PointerEventData eventData, bool? down, string? phase = null)
    {
        var (x, y) = LocalFraction(eventData);
        return new KitPointer(x, y, down, phase);
    }

    private (float, float) LocalFraction(PointerEventData eventData)
    {
        var world = eventData.pointerCurrentRaycast.worldPosition;
        if (world == Vector3.zero) world = eventData.pointerPressRaycast.worldPosition;
        if (world == Vector3.zero) return (0.5f, 0.5f);
        var curved = GetComponentInParent<CurvedCanvasSettings>();
        var space = curved != null ? curved.transform : (GetComponentInParent<Canvas>()?.rootCanvas.transform ?? transform);
        var p = space.InverseTransformPoint(world);
        var r = curved != null ? curved.radius : 0;
        if (r > 0.01f) p.x = r * Mathf.Atan2(p.x, p.z + r);
        var rect = Node.Rect;
        var center = space.InverseTransformPoint(rect.TransformPoint(rect.rect.center));
        var scale = rect.lossyScale.x / Math.Max(1e-6f, space.lossyScale.x);
        var size = rect.rect.size * scale;
        if (size.x <= 0 || size.y <= 0) return (0.5f, 0.5f);
        return (Mathf.Clamp01((p.x - center.x) / size.x + 0.5f), Mathf.Clamp01(0.5f - (p.y - center.y) / size.y));
    }

    private void OnDisable()
    {
        _held = null;
        if (Node != null && !Node.Destroyed) Node.PointerHover(false);
    }
}

internal readonly struct KitPointer
{
    public KitPointer(float x, float y, bool? down, string? phase)
    {
        X = x;
        Y = y;
        Down = down;
        Phase = phase;
    }

    public float X { get; }
    public float Y { get; }
    public bool? Down { get; }
    public string? Phase { get; }
}
