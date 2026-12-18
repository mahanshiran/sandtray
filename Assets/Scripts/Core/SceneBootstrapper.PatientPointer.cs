using System.Collections;
using UnityEngine;
using UnityEngine.UI;
using TMPro;
using Sandplay.Objects;

namespace Sandplay.Core
{
    // Remote activity indicators for a shared tray.
    public partial class SceneBootstrapper
    {
        private GameObject _patientPointerDot;         // 3D quad/sphere in world
        private GameObject _patientActingBadge;        // top-center badge
        private Image _patientActingBadgeBg;
        private TextMeshProUGUI _patientActingBadgeTxt;
        private string _patientActingBadgeLocKey = "therapist.patient_acting";

        private float _lastPatientPointerAt = -999f;
        private bool _patientPointerOverlayWired;

        private const float PatientPointerFadeAfterSec = 1.5f;
        private const float PatientPointerHardHideSec = 2.5f;
        private static readonly Vector3 PointerDotBaseScale = new Vector3(0.06f, 0.06f, 0.06f);

        // Color palette per kind. Picked for high contrast against beige sand
        // *and* dark walls; matches the badge background so the eye links them.
        private static readonly Color SculptColor = new Color(0.30f, 0.85f, 1.00f, 1f); // cyan
        private static readonly Color PaintColor = new Color(1.00f, 0.78f, 0.30f, 1f); // amber
        private static readonly Color IdleColor = new Color(0.70f, 0.70f, 0.74f, 1f); // gray

        private void EnsurePatientPointerOverlay()
        {
            if (_patientPointerOverlayWired) return;
            _patientPointerOverlayWired = true;

            // ── Build the world-space dot (small unlit sphere) ────────────
            _patientPointerDot = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            _patientPointerDot.name = "PatientPointerDot";
            // Strip the default collider — purely cosmetic, must not interfere
            // with sand raycasts or object selection.
            var col = _patientPointerDot.GetComponent<Collider>();
            if (col != null) Destroy(col);
            _patientPointerDot.transform.localScale = PointerDotBaseScale;
            var rend = _patientPointerDot.GetComponent<MeshRenderer>();
            if (rend != null)
            {
                var sh = Shader.Find("Unlit/Color") ?? Shader.Find("Sprites/Default");
                // Use a per-instance material so we can mutate color without
                // affecting the shared sphere material in the asset database.
                var mat = new Material(sh) { color = SculptColor };
                rend.sharedMaterial = mat;
                rend.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                rend.receiveShadows = false;
            }
            if (_sandboxRoot != null)
                _patientPointerDot.transform.SetParent(_sandboxRoot.transform, true);
            _patientPointerDot.SetActive(false);

            // ── Build the top-center "Patient is acting" badge ────────────
            if (_safeArea != null)
            {
                _patientActingBadge = new GameObject("PatientActingBadge");
                _patientActingBadge.transform.SetParent(_safeArea.transform, false);
                _patientActingBadgeBg = _patientActingBadge.AddComponent<Image>();
                _patientActingBadgeBg.color = SculptColor;
                ApplyRoundedCorners(_patientActingBadgeBg);
                var brt = _patientActingBadge.GetComponent<RectTransform>();
                brt.anchorMin = brt.anchorMax = brt.pivot = new Vector2(0.5f, 1f);
                brt.anchoredPosition = new Vector2(0f, -12f);
                brt.sizeDelta = new Vector2(240f, 30f);

                var txtGo = new GameObject("Text");
                txtGo.transform.SetParent(_patientActingBadge.transform, false);
                _patientActingBadgeTxt = txtGo.AddComponent<TextMeshProUGUI>();
                _patientActingBadgeTxt.text = Localization.Get(_patientActingBadgeLocKey);
                _patientActingBadgeTxt.font = GetUIFont();
                _patientActingBadgeTxt.fontSize = 14;
                _patientActingBadgeTxt.fontStyle = FontStyles.Bold;
                _patientActingBadgeTxt.color = new Color(0.05f, 0.15f, 0.22f, 1f);
                _patientActingBadgeTxt.alignment = TextAlignmentOptions.Center;
                var trt = txtGo.GetComponent<RectTransform>();
                trt.anchorMin = Vector2.zero; trt.anchorMax = Vector2.one;
                trt.offsetMin = new Vector2(10f, 0f); trt.offsetMax = new Vector2(-10f, 0f);
                // Note: we deliberately do NOT register this with TrackLocalized.
                // The badge text is volatile (changes per pointer kind, see
                // UpdateBadgeForKind) so registering would either leak entries
                // or fight us on language change. Pointer events arrive within
                // ~1.5s of activity, so a stale label after language switch is
                // self-correcting.
                _patientActingBadge.SetActive(false);
            }

            // ── Subscribe to network events ───────────────────────────────
            if (NetworkBootstrapper.Instance != null)
            {
                NetworkBootstrapper.Instance.OnPatientPointerHover += HandlePatientPointerHover;
            }
            EventBus.Subscribe<ObjectPlacedEvent>(OnPatientObjectPlaced);

            // ── Drive fade-out via a coroutine (no Update hook needed) ────
            StartCoroutine(PatientPointerFadeLoop());
        }

        private void OnPatientObjectPlaced(ObjectPlacedEvent evt)
        {
            if (!evt.PlacementFeedback || evt.PlacedObject == null || ObjectSyncManager.SuppressNetworkSync ||
                GameManager.Instance == null || !GameManager.Instance.IsPatient) return;
            NetworkBootstrapper.Instance?.SendPlacementPointer(evt.PlacedObject.transform.position);
        }

        private void HandlePatientPointerHover(Vector3 worldPos, PatientPointerKind kind)
        {
            if (kind == PatientPointerKind.Place)
            {
                if (_patientActingBadge != null) _patientActingBadge.SetActive(false);
                if (_patientPointerDot != null) _patientPointerDot.SetActive(false);
                var network = NetworkBootstrapper.Instance;
                string editor = network != null && !network.SessionWaitingForEditor &&
                    (network.IsHost ? network.ConnectedClients > 1 : network.LiveProfiles.Length > 2)
                    ? network.SessionEditorName : null;
                ShowPlacementHighlight(worldPos, _sandboxUI, editor);
                return;
            }
            _lastPatientPointerAt = Time.unscaledTime;

            if (_patientPointerDot != null)
            {
                _patientPointerDot.transform.position = worldPos + new Vector3(0f, 0.02f, 0f);
                if (!_patientPointerDot.activeSelf) _patientPointerDot.SetActive(true);
                var r = _patientPointerDot.GetComponent<MeshRenderer>();
                if (r != null && r.sharedMaterial != null)
                {
                    var c = ColorForKind(kind); c.a = 1f;
                    r.sharedMaterial.color = c;
                }
            }
            UpdateBadgeForKind(kind);
            if (_patientActingBadge != null && !_patientActingBadge.activeSelf)
                _patientActingBadge.SetActive(true);
        }

        private void ShowPlacementHighlight(Vector3 position, GameObject view, string editor = null)
        {
            if (view == null || !view.activeInHierarchy) return;
            var camera = UnityEngine.Camera.main;
            if (camera == null) return;
            StartCoroutine(PlacementHighlight(position, (RectTransform)view.transform, camera, editor));
        }

        private IEnumerator PlacementHighlight(Vector3 position, RectTransform parent, UnityEngine.Camera camera, string editor)
        {
            var marker = ClientRect(parent, "PlacementHighlight", .5f, .5f, 0, 0);
            var dot = marker.gameObject.AddComponent<Image>();
            dot.sprite = Sandplay.UI.SessionAvatars.Circle();
            dot.color = new Color(.16f, .76f, .68f, .50f);
            dot.raycastTarget = false;
            var group = marker.gameObject.AddComponent<CanvasGroup>();
            group.blocksRaycasts = false;
            group.interactable = false;

            if (!string.IsNullOrWhiteSpace(editor))
            {
                var label = ClientRect(marker, "PlacedBy", .5f, 1, 0, 0);
                label.pivot = new Vector2(.5f, 0);
                var background = label.gameObject.AddComponent<Image>();
                background.color = new Color(.08f, .20f, .20f, .94f);
                background.raycastTarget = false;
                ApplyRoundedCorners(background);
                var text = ClientText(label, Localization.Get("session.placed_by", editor), 13, 0, 0, 1, 1, Color.white);
                text.enableWordWrapping = false;
                text.alignment = TextAlignmentOptions.Center;
                label.sizeDelta = new Vector2(Mathf.Min(180, text.preferredWidth + 16), 24);
            }

            float start = Time.unscaledTime;
            float duration = string.IsNullOrWhiteSpace(editor) ? .8f : 1.4f;
            while (marker != null && parent.gameObject.activeInHierarchy && camera != null)
            {
                float progress = (Time.unscaledTime - start) / duration;
                if (progress >= 1) break;
                Vector3 screen = camera.WorldToScreenPoint(position);
                if (screen.z <= 0) break;
                RectTransformUtility.ScreenPointToLocalPointInRectangle(parent, screen, null, out var local);
                marker.localPosition = local;
                marker.sizeDelta = Vector2.one * Mathf.Lerp(18, 38, progress);
                group.alpha = 1 - Mathf.SmoothStep(0, 1, Mathf.InverseLerp(.4f, 1, progress));
                yield return null;
            }
            if (marker != null) Destroy(marker.gameObject);
        }

        private void UpdateBadgeForKind(PatientPointerKind kind)
        {
            if (_patientActingBadgeTxt == null) return;
            string key = kind switch
            {
                PatientPointerKind.Paint => "therapist.patient_painting",
                _ => "therapist.patient_acting", // sculpt / idle fallback
            };
            _patientActingBadgeLocKey = key;
            _patientActingBadgeTxt.text = Localization.Get(key);
            if (_patientActingBadgeBg != null)
            {
                var c = ColorForKind(kind); c.a = 0.92f;
                _patientActingBadgeBg.color = c;
            }
        }

        private static Color ColorForKind(PatientPointerKind kind) => kind switch
        {
            PatientPointerKind.Sculpt => SculptColor,
            PatientPointerKind.Paint => PaintColor,
            _ => IdleColor,
        };

        private IEnumerator PatientPointerFadeLoop()
        {
            var wait = new WaitForSecondsRealtime(1f / 30f);
            while (true)
            {
                yield return wait;
                if (_patientPointerDot == null) continue;

                if (_lastPatientPointerAt < 0f) continue;
                float since = Time.unscaledTime - _lastPatientPointerAt;
                if (since > PatientPointerHardHideSec)
                {
                    if (_patientPointerDot.activeSelf) _patientPointerDot.SetActive(false);
                    if (_patientActingBadge != null && _patientActingBadge.activeSelf)
                        _patientActingBadge.SetActive(false);
                }
                else if (since > PatientPointerFadeAfterSec)
                {
                    var r = _patientPointerDot.GetComponent<MeshRenderer>();
                    if (r != null && r.sharedMaterial != null)
                    {
                        float t = 1f - Mathf.Clamp01((since - PatientPointerFadeAfterSec)
                            / (PatientPointerHardHideSec - PatientPointerFadeAfterSec));
                        var c = r.sharedMaterial.color; c.a = t;
                        r.sharedMaterial.color = c;
                    }
                }
            }
        }
    }
}
