using System;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Sandplay.UI
{
    [RequireComponent(typeof(ScrollRect))]
    internal sealed class MobileListGestures : MonoBehaviour, IBeginDragHandler, IDragHandler, IEndDragHandler
    {
        private const float PullThreshold = 64;
        private const float LoadDistance = 150;
        private ScrollRect _scroll;
        private ScrollRect.MovementType _desktopMovement;
        private Action _refresh, _loadMore;
        private Action<float> _showPull;
        private Func<bool> _canPull;
        private Vector2 _start;
        private int? _pointer;
        private bool _startedAtTop, _movingTowardMore, _requestedMore, _coasting, _moreAtTop;

        internal bool IsMobile { get; private set; }
        internal bool HasMore { get; set; }

        internal static bool UseGestures(Vector2 size) => WorkspaceLayout.Compact(size) ||
            Application.isMobilePlatform && size.x > size.y * 1.5f;

        internal void Initialize(Action refresh, Action loadMore, Action<float> showPull, Func<bool> canPull = null, bool moreAtTop = false)
        {
            _scroll = GetComponent<ScrollRect>();
            _desktopMovement = _scroll.movementType;
            _refresh = refresh;
            _loadMore = loadMore;
            _showPull = showPull;
            _canPull = canPull;
            _moreAtTop = moreAtTop;
        }

        internal void SetMobile(bool mobile)
        {
            if (IsMobile == mobile) return;
            IsMobile = mobile;
            _scroll.movementType = mobile ? ScrollRect.MovementType.Elastic : _desktopMovement;
            ClearDrag();
        }

        public void OnBeginDrag(PointerEventData data)
        {
            if (!IsMobile || _pointer.HasValue || data.button != PointerEventData.InputButton.Left ||
                !Position(data, out _start)) return;
            _pointer = data.pointerId;
            _coasting = false;
            _startedAtTop = Overflow <= 1 || _scroll.verticalNormalizedPosition >= .995f;
            _requestedMore = false;
        }

        public void OnDrag(PointerEventData data)
        {
            if (_pointer != data.pointerId || !Position(data, out var point)) return;
            var delta = point - _start;
            float towardMore = _moreAtTop ? delta.y : -delta.y;
            _movingTowardMore = towardMore > Mathf.Max(12, Mathf.Abs(delta.x));
            _showPull?.Invoke(PullDistance(delta));
            LoadMoreNearEdge();
        }

        public void OnEndDrag(PointerEventData data)
        {
            if (_pointer != data.pointerId) return;
            bool refresh = Position(data, out var point) && PullDistance(point - _start) >= 1;
            bool coast = !refresh && _movingTowardMore && !_requestedMore;
            ClearDrag();
            _coasting = coast;
            if (!refresh) return;
            _scroll.StopMovement();
            _refresh?.Invoke();
        }

        private void LateUpdate()
        {
            float speed = _moreAtTop ? -_scroll.velocity.y : _scroll.velocity.y;
            if (_coasting && speed <= 0) _coasting = false;
            if (_movingTowardMore || _coasting) LoadMoreNearEdge();
        }

        private void LoadMoreNearEdge()
        {
            if (!HasMore || (!_movingTowardMore && !_coasting) || _requestedMore) return;
            float position = _scroll.verticalNormalizedPosition;
            if ((_moreAtTop ? 1 - position : position) * Overflow > LoadDistance) return;
            _requestedMore = true;
            _coasting = false;
            _loadMore?.Invoke();
        }

        private float Overflow => Mathf.Max(0, _scroll.content.rect.height - _scroll.viewport.rect.height);

        private bool Position(PointerEventData data, out Vector2 point) =>
            RectTransformUtility.ScreenPointToLocalPointInRectangle(_scroll.viewport, data.position, data.pressEventCamera, out point);

        private float PullDistance(Vector2 delta) => _refresh != null && _startedAtTop && (_canPull?.Invoke() ?? true) && delta.y > Mathf.Abs(delta.x)
            ? Mathf.Clamp01(delta.y / PullThreshold) : 0;

        private void OnDisable() => ClearDrag();

        private void ClearDrag()
        {
            _pointer = null;
            _movingTowardMore = false;
            _coasting = false;
            _showPull?.Invoke(0);
        }
    }
}
