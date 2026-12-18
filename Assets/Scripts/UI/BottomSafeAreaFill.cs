using UnityEngine;
using UnityEngine.UI;

namespace Sandplay.UI
{
    // Continue a bottom surface behind the home indicator while its controls stay in the safe area.
    [DisallowMultipleComponent]
    internal sealed class BottomSafeAreaFill : MonoBehaviour
    {
        private Image surface;
        private Image fill;
        private RectTransform host;
        private Canvas canvas;

        internal static void Attach(RectTransform host)
        {
            if (host.GetComponent<BottomSafeAreaFill>() == null)
                host.gameObject.AddComponent<BottomSafeAreaFill>();
        }

        private void Start()
        {
            surface = GetComponent<Image>();
            var parentCanvas = GetComponentInParent<Canvas>();
            if (surface == null || parentCanvas == null)
            {
                enabled = false;
                return;
            }
            canvas = parentCanvas.rootCanvas;
            host = (RectTransform)transform;
            fill = new GameObject("BottomSafeArea", typeof(RectTransform), typeof(Image)).GetComponent<Image>();
            fill.raycastTarget = false;
            var rect = fill.rectTransform;
            rect.SetParent(host, false);
            rect.SetAsFirstSibling();
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.right;
            rect.pivot = new Vector2(.5f, 1);
            rect.anchoredPosition = Vector2.zero;
            UpdateFill();
        }

        private void LateUpdate() => UpdateFill();

        private void UpdateFill()
        {
            var camera = canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;
            var bottom = RectTransformUtility.WorldToScreenPoint(camera, host.TransformPoint(new Vector2(0, host.rect.yMin)));
            bool atSafeEdge = Screen.safeArea.yMin > 0 && Mathf.Abs(bottom.y - Screen.safeArea.yMin) < 2;
            fill.enabled = atSafeEdge;
            if (!atSafeEdge) return;
            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(host, new Vector2(bottom.x, 0), camera, out var edge)) return;
            var size = new Vector2(0, Mathf.Max(0, host.rect.yMin - edge.y));
            if (fill.rectTransform.sizeDelta != size) fill.rectTransform.sizeDelta = size;
            fill.color = surface.color;
        }
    }
}
