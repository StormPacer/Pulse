using System;
using HMUI;
using UnityEngine;
using UnityEngine.EventSystems;

namespace Pulse.Kit;

internal sealed class KitScroller : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler, IScrollHandler
{
    private const float IndicatorWidth = 1f;

    private KitNode _node = null!;
    private RectTransform? _track;
    private RectTransform? _thumb;
    private ImageView? _thumbImage;
    private int _hovering;
    private KitFloating? _panel;
    private bool _panelResolved;
    private float _target;
    private float _offset;
    private float _lastSent = -1;
    private float _sendTimer;
    private float _indicatorAlpha;
    private float _idle;

    public float Speed { get; set; } = 90f;
    public float Content { get; private set; }
    public float Viewport { get; private set; }
    public float Max => Math.Max(0, Content - Viewport);
    public float Offset => _offset;

    public void Init(KitNode node)
    {
        _node = node;
        var track = new GameObject("ScrollTrack", typeof(RectTransform)) { layer = 5 };
        _track = (RectTransform) track.transform;
        _track.SetParent(node.Rect, false);
        _track.anchorMin = new Vector2(1, 0);
        _track.anchorMax = new Vector2(1, 1);
        _track.pivot = new Vector2(1, 0.5f);
        _track.sizeDelta = new Vector2(IndicatorWidth, -2);
        _track.anchoredPosition = new Vector2(-0.3f, 0);
        var trackImage = track.AddComponent<ImageView>();
        trackImage.sprite = KitAssets.Sprite("RoundRect10");
        trackImage.type = UnityEngine.UI.Image.Type.Sliced;
        if (KitAssets.NoGlow != null) trackImage.material = KitAssets.NoGlow;
        trackImage.color = new Color(1, 1, 1, 0.08f);
        trackImage.raycastTarget = false;

        var thumb = new GameObject("ScrollThumb", typeof(RectTransform)) { layer = 5 };
        _thumb = (RectTransform) thumb.transform;
        _thumb.SetParent(_track, false);
        _thumb.anchorMin = _thumb.anchorMax = new Vector2(0.5f, 1);
        _thumb.pivot = new Vector2(0.5f, 1);
        _thumbImage = thumb.AddComponent<ImageView>();
        _thumbImage.sprite = KitAssets.Sprite("RoundRect10");
        _thumbImage.type = UnityEngine.UI.Image.Type.Sliced;
        if (KitAssets.NoGlow != null) _thumbImage.material = KitAssets.NoGlow;
        _thumbImage.color = new Color(1, 1, 1, 0.55f);
        _thumbImage.raycastTarget = false;
        track.SetActive(false);
    }

    public void SetSizes(float content, float viewport)
    {
        Content = content;
        Viewport = viewport;
        _target = Mathf.Clamp(_target, 0, Max);
        _node.ChildHost.sizeDelta = new Vector2(_node.ChildHost.sizeDelta.x, content);
        Apply(Mathf.Clamp(_offset, 0, Max));
        _lastSent = -1;
    }

    public void ScrollTo(float offset, bool animated)
    {
        _target = Mathf.Clamp(offset, 0, Max);
        if (!animated) Apply(_target);
        _idle = 0;
    }

    public void OnPointerEnter(PointerEventData eventData) => _hovering++;
    public void OnPointerExit(PointerEventData eventData) => _hovering = Math.Max(0, _hovering - 1);
    private void OnDisable() => _hovering = 0;

    private bool PanelHeld()
    {
        if (!_panelResolved)
        {
            _panel = GetComponentInParent<KitFloating>();
            _panelResolved = true;
        }
        return _panel != null && _panel.Grabbed;
    }

    public void OnScroll(PointerEventData eventData)
    {
        if (Max <= 0 || PanelHeld()) return;
        _target = Mathf.Clamp(_target - eventData.scrollDelta.y * 8f, 0, Max);
        _idle = 0;
    }

    private void Update()
    {
        var dt = Time.unscaledDeltaTime;
        if (_hovering > 0 && Max > 0 && KitAssets.Platform != null && !PanelHeld())
        {
            var axis = KitAssets.Platform.GetAnyJoystickMaxAxis();
            if (Math.Abs(axis.y) > 0.1f)
            {
                _target = Mathf.Clamp(_target - axis.y * Speed * dt, 0, Max);
                _idle = 0;
            }
        }
        if (Math.Abs(_target - _offset) > 0.01f) Apply(Mathf.Lerp(_offset, _target, 1 - Mathf.Exp(-14f * dt)));
        else if (_offset != _target) Apply(_target);

        _idle += dt;
        var wanted = Max > 0 && (_hovering > 0 || _idle < 0.8f) ? 1f : 0f;
        _indicatorAlpha = Mathf.MoveTowards(_indicatorAlpha, wanted, dt * 4f);
        if (_track != null)
        {
            var show = Max > 0 && _indicatorAlpha > 0.01f;
            if (_track.gameObject.activeSelf != show) _track.gameObject.SetActive(show);
            if (show && _thumb != null && _thumbImage != null)
            {
                var trackHeight = Math.Max(1, _track.rect.height);
                var thumbHeight = Math.Max(4, trackHeight * Viewport / Math.Max(Viewport, Content));
                _thumb.sizeDelta = new Vector2(IndicatorWidth, thumbHeight);
                _thumb.anchoredPosition = new Vector2(0, -(trackHeight - thumbHeight) * (Max > 0 ? _offset / Max : 0));
                _thumbImage.color = new Color(1, 1, 1, 0.55f * _indicatorAlpha);
            }
        }

        _sendTimer -= dt;
        if (_sendTimer <= 0 && Math.Abs(_lastSent - _offset) > 0.01f)
        {
            _sendTimer = 1 / 15f;
            _lastSent = _offset;
            _node.Owner.Dispatch(_node, "scroll", new KitScrollState(_offset, Max, Viewport, Content));
        }
    }

    private void Apply(float offset)
    {
        _offset = offset;
        _node.ChildHost.anchoredPosition = new Vector2(0, offset);
    }
}

internal readonly struct KitScrollState
{
    public KitScrollState(float offset, float max, float viewport, float content)
    {
        Offset = offset;
        Max = max;
        Viewport = viewport;
        Content = content;
    }

    public float Offset { get; }
    public float Max { get; }
    public float Viewport { get; }
    public float Content { get; }
}
