using System;
using UnityEngine;
using UnityEngine.EventSystems;

namespace Sandplay.UI
{
    public sealed class ReportTraySnip : MonoBehaviour, IPointerDownHandler, IPointerUpHandler,
        IInitializePotentialDragHandler, IDragHandler
    {
        private const int MinimumSnipSize = 8;
        private const int MaxRenderEdge = 1440;
        private RectTransform surface, outline;
        private UnityEngine.Camera trayCamera;
        private Action<byte[]> finished;
        private int? pointerId;
        private Vector2 start;

        public void Initialize(RectTransform selectionOutline, UnityEngine.Camera camera, Action<byte[]> completed)
        {
            surface = (RectTransform)transform;
            outline = selectionOutline;
            trayCamera = camera;
            finished = completed;
        }

        public void OnInitializePotentialDrag(PointerEventData data) => data.useDragThreshold = false;

        public void OnPointerDown(PointerEventData data)
        {
            if (pointerId.HasValue || data.button != PointerEventData.InputButton.Left) return;
            if (!TryLocalPoint(data, out start)) return;
            pointerId = data.pointerId;
        }

        public void OnDrag(PointerEventData data)
        {
            if (data.pointerId != pointerId || !TryLocalPoint(data, out var end)) return;
            outline.anchoredPosition = Vector2.Min(start, end) - surface.rect.min;
            outline.sizeDelta = Vector2.Max(start, end) - Vector2.Min(start, end);
            outline.gameObject.SetActive(true);
        }

        public void OnPointerUp(PointerEventData data)
        {
            if (data.pointerId != pointerId) return;
            pointerId = null;
            outline.gameObject.SetActive(false);
            foreach (var touch in Input.touches)
                if (touch.fingerId == data.pointerId && touch.phase == TouchPhase.Canceled) return;
            if (trayCamera == null || !TryLocalPoint(data, out var end)) return;

            var a = RectTransformUtility.WorldToScreenPoint(data.pressEventCamera, surface.TransformPoint(start));
            var b = RectTransformUtility.WorldToScreenPoint(data.pressEventCamera, surface.TransformPoint(end));
            var viewport = trayCamera.pixelRect;
            var crop = CropPixels(viewport, a, b);
            if (crop.width < MinimumSnipSize || crop.height < MinimumSnipSize) return;
            finished?.Invoke(Capture(trayCamera, viewport, crop));
        }

        private bool TryLocalPoint(PointerEventData data, out Vector2 point)
        {
            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(surface, data.position,
                    data.pressEventCamera, out point)) return false;
            point = Vector2.Min(Vector2.Max(point, surface.rect.min), surface.rect.max);
            return true;
        }

        internal static RectInt CropPixels(Rect viewport, Vector2 a, Vector2 b)
        {
            float scale = Mathf.Min(1f, MaxRenderEdge / Mathf.Max(1f, viewport.width, viewport.height));
            var min = Vector2.Max(Vector2.Min(a, b), viewport.min) - viewport.min;
            var max = Vector2.Min(Vector2.Max(a, b), viewport.max) - viewport.min;
            int left = Mathf.Max(0, Mathf.FloorToInt(min.x * scale));
            int bottom = Mathf.Max(0, Mathf.FloorToInt(min.y * scale));
            int right = Mathf.Min(Mathf.RoundToInt(viewport.width * scale), Mathf.CeilToInt(max.x * scale));
            int top = Mathf.Min(Mathf.RoundToInt(viewport.height * scale), Mathf.CeilToInt(max.y * scale));
            return new RectInt(left, bottom, Mathf.Max(0, right - left), Mathf.Max(0, top - bottom));
        }

        private static byte[] Capture(UnityEngine.Camera camera, Rect viewport, RectInt crop)
        {
            float scale = Mathf.Min(1f, MaxRenderEdge / Mathf.Max(viewport.width, viewport.height));
            var previousTarget = camera.targetTexture;
            var previousViewport = camera.rect;
            var previousActive = RenderTexture.active;
            RenderTexture target = null;
            Texture2D image = null;

            try
            {
                target = RenderTexture.GetTemporary(Mathf.RoundToInt(viewport.width * scale),
                    Mathf.RoundToInt(viewport.height * scale), 24);
                camera.targetTexture = target;
                camera.rect = new Rect(0, 0, 1, 1);
                camera.Render();
                RenderTexture.active = target;
                image = new Texture2D(crop.width, crop.height, TextureFormat.RGB24, false);
                image.ReadPixels(new Rect(crop.x, crop.y, crop.width, crop.height), 0, 0, false);
                return image.EncodeToJPG(85);
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[Report snip] Capture failed: " + ex.Message);
                return null;
            }
            finally
            {
                camera.targetTexture = previousTarget;
                camera.rect = previousViewport;
                RenderTexture.active = previousActive;
                if (target != null) RenderTexture.ReleaseTemporary(target);
                if (image != null)
                {
                    if (Application.isPlaying) Destroy(image);
                    else DestroyImmediate(image);
                }
            }
        }

        private void OnDisable()
        {
            pointerId = null;
            if (outline != null) outline.gameObject.SetActive(false);
        }
    }
}
