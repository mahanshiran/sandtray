using UnityEngine;
using UnityEngine.UI;

namespace Sandplay.UI
{
    /// <summary>Fits the tool background to its contents; short screens scroll the controls.</summary>
    public sealed class ContentSizedToolDock : MonoBehaviour
    {
        private const float EdgePadding = 8f;
        private RectTransform viewport, content;
        private RectTransform lowerControl, flyoutButton, flyout;
        private float width, height;

        public void Initialize(float contentWidth, float contentHeight, RectTransform lowerControl)
        {
            viewport = (RectTransform)transform;
            this.lowerControl = lowerControl;
            width = contentWidth;
            height = contentHeight + 12;
            var group = new GameObject("Tools", typeof(RectTransform));
            content = (RectTransform)group.transform;
            // Existing controls are positioned around their parent's center.
            while (transform.childCount > 0)
                transform.GetChild(0).SetParent(content, false);
            content.SetParent(transform, false);
            content.anchorMin = content.anchorMax = new Vector2(.5f, 1);
            content.pivot = new Vector2(.5f, 1);
            content.sizeDelta = new Vector2(width, height);
            content.anchoredPosition = Vector2.zero;
            viewport.anchorMin = viewport.anchorMax = new Vector2(0, 1);
            viewport.pivot = new Vector2(0, 1);
            gameObject.AddComponent<RectMask2D>();
            var scroll = gameObject.AddComponent<ScrollRect>();
            scroll.viewport = viewport;
            scroll.content = content;
            scroll.horizontal = false;
            scroll.vertical = true;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.scrollSensitivity = 24;
            LateUpdate();
        }

        public void AttachFlyout(RectTransform button, RectTransform panel)
        {
            flyoutButton = button;
            flyout = panel;
        }

        private void LateUpdate()
        {
            if (content == null || viewport.parent is not RectTransform area) return;
            float lowerEdge = lowerControl != null && lowerControl.gameObject.activeInHierarchy
                ? TopIn(area, lowerControl) : area.rect.yMin;
            float available = area.rect.yMax - Mathf.Clamp(lowerEdge, area.rect.yMin, area.rect.yMax);
            float fittedHeight = Mathf.Min(height, Mathf.Max(0, available - EdgePadding * 2));
            viewport.anchoredPosition = new Vector2(4, -(available - fittedHeight) * .5f);
            viewport.sizeDelta = new Vector2(width, fittedHeight);
            var position = content.anchoredPosition;
            position.y = Mathf.Clamp(position.y, 0, height - fittedHeight);
            content.anchoredPosition = position;

            if (flyout == null || !flyout.gameObject.activeSelf || flyoutButton == null) return;
            float highestTop = area.rect.yMax - EdgePadding;
            float lowestTop = Mathf.Min(highestTop, area.rect.yMin + flyout.rect.height + EdgePadding);
            float top = Mathf.Clamp(TopIn(area, flyoutButton), lowestTop, highestTop);
            flyout.anchoredPosition = new Vector2(viewport.anchoredPosition.x + width + EdgePadding, top - area.rect.yMax);
        }

        private static float TopIn(RectTransform area, RectTransform control)
        {
            var top = control.TransformPoint(new Vector3(0, control.rect.yMax, 0));
            return area.InverseTransformPoint(top).y;
        }
    }
}
