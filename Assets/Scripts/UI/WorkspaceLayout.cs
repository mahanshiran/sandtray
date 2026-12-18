using System;
using UnityEngine;

namespace Sandplay.UI
{
    internal sealed class WorkspaceLayout : MonoBehaviour
    {
        private Action<Vector2> _layout;
        private Vector2 _size;

        internal static void Track(Transform view, Action<Vector2> layout)
        {
            var component = view.gameObject.AddComponent<WorkspaceLayout>();
            component._layout = layout;
            component.Apply();
        }

        private void LateUpdate() => Apply();

        private void Apply()
        {
            var size = ((RectTransform)transform).rect.size;
            if (_layout == null || size.x <= 0 || size.y <= 0 || size == _size) return;
            _size = size;
            _layout(size);
        }

        internal static bool Compact(Vector2 size) => size.x < 720 || size.x < size.y * .92f;

        internal static float PhoneUnit(Vector2 size) => Mathf.Clamp(size.x / 390f, 1, 1.55f);

        internal static void Top(Transform control, float left, float right, float top, float height,
            float insetLeft = 0, float insetRight = 0)
        {
            var rect = (RectTransform)control;
            rect.anchorMin = new Vector2(left, 1);
            rect.anchorMax = new Vector2(right, 1);
            rect.offsetMin = new Vector2(insetLeft, -top - height);
            rect.offsetMax = new Vector2(-insetRight, -top);
        }

        internal static void Body(Transform control, float left, float right, float top,
            float bottom = 0, float insetLeft = 0, float insetRight = 0)
        {
            var rect = (RectTransform)control;
            rect.anchorMin = new Vector2(left, 0);
            rect.anchorMax = new Vector2(right, 1);
            rect.offsetMin = new Vector2(insetLeft, bottom);
            rect.offsetMax = new Vector2(-insetRight, -top);
        }

        internal static void BottomSheet(RectTransform card, float height)
        {
            card.anchorMin = Vector2.zero;
            card.anchorMax = Vector2.right;
            card.pivot = new Vector2(.5f, 0);
            card.offsetMin = Vector2.zero;
            card.offsetMax = new Vector2(0, height);
            BottomSafeAreaFill.Attach(card);
        }

        internal static void Bottom(Transform control, float left, float right, float bottom, float height,
            float insetLeft = 0, float insetRight = 0)
        {
            var rect = (RectTransform)control;
            rect.anchorMin = new Vector2(left, 0);
            rect.anchorMax = new Vector2(right, 0);
            rect.offsetMin = new Vector2(insetLeft, bottom);
            rect.offsetMax = new Vector2(-insetRight, bottom + height);
        }
    }
}
