using System;
using System.Collections;
using UnityEngine;
using UnityEngine.UI;
using TMPro;
using Sandplay.Core;
namespace Sandplay.UI
{
    public sealed class SessionAvatars : MonoBehaviour
    {
        public Action<SessionProfile> OpenProfile;
        public Func<SessionProfile, (byte[] bytes, bool suppressAccountPhoto)> LocalPhoto;
        public TMP_FontAsset Font;
        private NetworkBootstrapper network;
        private int version = -1;
        private static Sprite circle;
        private static Sprite portraitRim;

        public static Sprite Circle() => circle != null ? circle : circle = MakeCircle(false);

        internal static void AddPortraitRim(Transform parent)
        {
            var rim = new GameObject("PortraitRim", typeof(RectTransform), typeof(Image));
            rim.transform.SetParent(parent, false);
            Stretch((RectTransform)rim.transform);
            var image = rim.GetComponent<Image>();
            image.sprite = portraitRim != null ? portraitRim : portraitRim = MakeCircle(true);
            image.preserveAspect = true;
            image.color = new Color32(186, 201, 202, 205);
            image.raycastTarget = false;
        }

        private static Sprite MakeCircle(bool rim)
        {
            const int size = 256;
            const float radius = size / 2f - 1;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, true);
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.filterMode = FilterMode.Trilinear;
            var pixels = new Color32[size * size];
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float dx = x + .5f - size / 2f, dy = y + .5f - size / 2f;
                float edge = radius - Mathf.Sqrt(dx * dx + dy * dy);
                float coverage = Mathf.Clamp01(edge + .5f);
                if (rim) coverage *= Mathf.Clamp01(4.5f - edge);
                pixels[y * size + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(255 * coverage));
            }
            tex.SetPixels32(pixels);
            tex.Apply(true, true);
            return Sprite.Create(tex, new Rect(0, 0, size, size), Vector2.one * .5f, 100, 0, SpriteMeshType.FullRect);
        }
        private void Update()
        {
            var net = NetworkBootstrapper.Instance;
            if (net == null || !net.IsOnline || !net.IsRelayMode)
            { if (transform.childCount > 0) Clear(); network = null; version = -1; return; }
            net.RequestSessionProfiles();
            if (network == net && version == net.ProfileVersion) return;
            network = net; version = net.ProfileVersion; Clear();
            foreach (var profile in net.LiveProfiles)
            {
                var go = new GameObject("Participant_"+profile.token, typeof(RectTransform), typeof(Image), typeof(Button));
                go.transform.SetParent(transform,false);
                MeetingDock.AddItem(transform, go, 48);
                go.GetComponent<Image>().sprite = Circle();
                go.GetComponent<Image>().color = new Color(.22f,.32f,.43f);
                go.AddComponent<Mask>().showMaskGraphic = true;
                go.GetComponent<Button>().onClick.AddListener(() => OpenProfile?.Invoke(profile));
                var labelGo = new GameObject("Name",typeof(RectTransform),typeof(TextMeshProUGUI));
                labelGo.transform.SetParent(go.transform,false); Stretch((RectTransform)labelGo.transform);
                var label = labelGo.GetComponent<TextMeshProUGUI>(); label.font=Font; label.fontSize=18;
                label.richText=false; label.alignment=TextAlignmentOptions.Center; label.raycastTarget=false;
                label.text=string.IsNullOrWhiteSpace(profile.name) ? "?" : System.Globalization.StringInfo.GetNextTextElement(profile.name.Trim()).ToUpperInvariant();
                AddPortraitRim(go.transform);
                StartCoroutine(Photo(go.transform, label, profile, LocalPhoto?.Invoke(profile) ?? default));
            }
        }
        private void Clear() { foreach (Transform child in transform) { child.gameObject.SetActive(false); Destroy(child.gameObject); } }
        private static void Stretch(RectTransform rt) { rt.anchorMin=Vector2.zero;rt.anchorMax=Vector2.one;rt.offsetMin=rt.offsetMax=Vector2.zero; }
        public static IEnumerator Photo(Transform target, TMP_Text label, SessionProfile profile,
            (byte[] bytes, bool suppressAccountPhoto) local = default)
        {
            byte[] bytes = local.bytes;
            if (bytes == null && local.suppressAccountPhoto) yield break;
            if (bytes == null && !string.IsNullOrEmpty(profile.image_data))
            { try { bytes=Convert.FromBase64String(profile.image_data); } catch (FormatException) {} }
            if (bytes == null)
            {
                int id = profile.user_id;
                var network = NetworkBootstrapper.Instance;
                if (id == 0 && network != null && !string.IsNullOrEmpty(profile.token) && profile.token == network.LocalProfileToken)
                    id = BackendClient.Instance.UserId;
                bool loaded = false;
                string scope = ProfileImageCache.AccountScope;
                AccountAvatar.LoadAccountPhoto(id, profile.avatar_url, image => { bytes = image; loaded = true; });
                double deadline = Time.realtimeSinceStartupAsDouble + 45;
                while (!loaded && target != null && target.gameObject.activeInHierarchy && scope == ProfileImageCache.AccountScope &&
                    Time.realtimeSinceStartupAsDouble < deadline) yield return null;
                if (scope != ProfileImageCache.AccountScope) yield break;
            }
            if(target==null || !target.gameObject.activeInHierarchy || bytes==null) yield break;
            var imageGo=new GameObject("Photo",typeof(RectTransform),typeof(PortraitPhoto),typeof(ClientAvatarTexture));
            imageGo.transform.SetParent(target,false);Stretch((RectTransform)imageGo.transform);
            var raw=imageGo.GetComponent<RawImage>();raw.raycastTarget=false;
            if(imageGo.GetComponent<ClientAvatarTexture>().Set(raw,bytes))
            {
                if (label != null) label.gameObject.SetActive(false);
                float aspect=(float)raw.texture.width/raw.texture.height;
                raw.uvRect=aspect>1?new Rect((1-1/aspect)/2,0,1/aspect,1):new Rect(0,(1-aspect)/2,1,aspect);
            }
            else Destroy(imageGo);
        }
    }
    // Keeps portraits in permission rows and call tiles in sync with the live roster.
    public sealed class SessionAvatarBinding : MonoBehaviour
    {
        public Func<SessionProfile> Resolve;
        public Action<SessionProfile> Open;
        public Func<SessionProfile, (byte[] bytes, bool suppressAccountPhoto)> LocalPhoto;
        public TMP_Text Initials;
        public TMP_Text DisplayName;
        string key;
        string initialName, initialLabel;
        void OnDisable() { StopAllCoroutines(); key = null; }
        void Update()
        {
            var profile = Resolve?.Invoke();
            string next = profile == null ? "" : JsonUtility.ToJson(profile);
            if (next == key) return;
            key = next;
            StopAllCoroutines();
            var old = transform.Find("Photo");
            if (old != null) { old.gameObject.SetActive(false); Destroy(old.gameObject); }
            if (Initials != null) Initials.gameObject.SetActive(true);
            if (profile == null)
            {
                if (Initials != null) Initials.text = initialLabel;
                if (DisplayName != null) DisplayName.text = initialName;
                return;
            }
            if (Initials != null) Initials.text = string.IsNullOrWhiteSpace(profile.name) ? "?" : System.Globalization.StringInfo.GetNextTextElement(profile.name.Trim());
            if (DisplayName != null) { DisplayName.text = profile.name; DisplayName.richText = false; }
            StartCoroutine(SessionAvatars.Photo(transform, Initials, profile, LocalPhoto?.Invoke(profile) ?? default));
        }
        public void Initialize()
        {
            initialName = DisplayName != null ? DisplayName.text : "";
            initialLabel = Initials != null ? Initials.text : "?";
            if (Initials != null) Initials.richText = false;
            var image = GetComponent<Image>(); image.sprite = SessionAvatars.Circle(); image.type = Image.Type.Simple; image.raycastTarget = true;
            if (GetComponent<Mask>() == null) gameObject.AddComponent<Mask>();
            if (transform.Find("PortraitRim") == null) SessionAvatars.AddPortraitRim(transform);
            var button = GetComponent<Button>() ?? gameObject.AddComponent<Button>();
            button.onClick.AddListener(() => { var profile = Resolve?.Invoke(); if (profile != null) Open?.Invoke(profile); });
        }
    }

}
