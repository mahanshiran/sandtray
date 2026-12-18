using System;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;

namespace Sandplay.UI
{
    internal sealed class KeyboardAwareLayout : MonoBehaviour
    {
        private TMP_InputField _input;
        private Action<Vector2, float> _layout;
        private Vector2 _size;
        private float _inset = -1;

        internal void Configure(TMP_InputField input, Action<Vector2, float> layout)
        {
            _input = input;
            _layout = layout;
            Apply();
        }

        private void LateUpdate() => Apply();

        private void Apply()
        {
            if (_layout == null) return;
            var rect = (RectTransform)transform;
            var size = rect.rect.size;
            if (size.x <= 0 || size.y <= 0) return;

            float inset = 0;
            var focus = _input;
            if (focus == null && EventSystem.current != null)
            {
                var selected = EventSystem.current.currentSelectedGameObject;
                if (selected != null) focus = selected.GetComponent<TMP_InputField>();
            }
            if (focus != null && focus.transform.IsChildOf(transform) && focus.isFocused && TouchScreenKeyboard.visible)
            {
                var canvas = GetComponentInParent<Canvas>()?.rootCanvas;
                var camera = canvas != null && canvas.renderMode != RenderMode.ScreenSpaceOverlay
                    ? canvas.worldCamera : null;
                var keyboard = TouchScreenKeyboard.area;
#if UNITY_IOS && !UNITY_EDITOR
                // UIKit reports the keyboard frame from the top of the screen.
                float keyboardTop = keyboard.height > 0 ? Screen.height - keyboard.yMin : 0;
#else
                float keyboardTop = keyboard.yMax;
#endif
                if (RectTransformUtility.ScreenPointToLocalPointInRectangle(rect,
                        new Vector2(Screen.width * .5f, keyboardTop), camera, out var point))
                    inset = Mathf.Clamp(point.y - rect.rect.yMin, 0, size.y);
            }
            if (size == _size && Mathf.Approximately(inset, _inset)) return;
            _size = size;
            _inset = inset;
            _layout(size, inset);
        }
    }
}
