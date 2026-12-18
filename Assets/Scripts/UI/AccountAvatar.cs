using System;
using System.Collections;
using UnityEngine;
using UnityEngine.Networking;
using UnityEngine.UI;
using Sandplay.Core;

namespace Sandplay.UI
{
    // A failed/missing photo leaves the default person icon visible.
    public sealed class AccountAvatar : MonoBehaviour
    {
        RawImage photo;
        DefaultAccountAvatar fallback;
        Texture2D texture;
        double nextRefresh;
        string current;
        static int revision;
        public static void RefreshPhotos() { revision++; ProfileImageCache.Shared.Clear(); }
        bool external;
        int externalId, requestVersion;
        string externalUrl, externalScope;
        Graphic externalFallback;
        byte[] localPhoto;
        bool suppressAccountPhoto;

        public void SetPerson(int id, string url, Graphic initials, byte[] preferredPhoto = null, bool hideAccountPhoto = false)
        {
            EnsureInitialized();
            external = true;
            externalId = id;
            externalUrl = url;
            externalScope = ProfileImageCache.AccountScope;
            externalFallback = initials;
            localPhoto = preferredPhoto;
            suppressAccountPhoto = hideAccountPhoto;
            fallback.enabled = false;
            current = null;
        }

        void Awake()
        {
            EnsureInitialized();
        }

        // Friends can refresh beneath an inactive page, before Unity calls Awake.
        void EnsureInitialized()
        {
            if (photo != null) return;
            var background = GetComponent<Image>();
            if (background != null) { background.sprite = SessionAvatars.Circle(); background.type = Image.Type.Simple; background.preserveAspect = true; }
            var mask = GetComponent<Mask>();
            if (mask == null) mask = gameObject.AddComponent<Mask>();
            mask.showMaskGraphic = true;
            var label = new GameObject("DefaultAvatar", typeof(RectTransform));
            label.transform.SetParent(transform, false);
            fallback = label.AddComponent<DefaultAccountAvatar>();
            fallback.color = new Color(.86f, .88f, .92f, 1f);
            fallback.raycastTarget = false;
            Stretch(label.GetComponent<RectTransform>());
            var image = new GameObject("ProfilePhoto", typeof(RectTransform));
            image.transform.SetParent(transform, false);
            photo = image.AddComponent<PortraitPhoto>();
            SessionAvatars.AddPortraitRim(transform);
            photo.raycastTarget = false;
            Stretch(image.GetComponent<RectTransform>());
            photo.enabled = false;
        }

        static void Stretch(RectTransform rt)
        {
            rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.one;
            rt.offsetMin = rt.offsetMax = Vector2.zero;
        }

        public static bool IsGooglePhoto(string value)
        {
            if (!Uri.TryCreate(value, UriKind.Absolute, out var uri)) return false;
            return uri.Scheme == "https" && uri.Port == 443 && string.IsNullOrEmpty(uri.UserInfo) &&
                (uri.Host == "googleusercontent.com" || uri.Host.EndsWith(".googleusercontent.com", StringComparison.OrdinalIgnoreCase));
        }

        void Update()
        {
            var client = BackendClient.Instance;
            int id = external ? externalId : client.UserId;
            bool own = client.IsLoggedIn && client.UserId == id;
            string url = own ? client.UserAvatarUrl : external ? externalUrl : null;
            string scope = ProfileImageCache.AccountScope;
            int photoRevision = revision;
            string key = scope + ":" + id + ":" + url + ":" + revision;
            if (current == key && Time.realtimeSinceStartupAsDouble < nextRefresh) return;
            if (current != key) ShowPlaceholder();
            current = key;
            nextRefresh = Time.realtimeSinceStartupAsDouble + 45;
            int request = ++requestVersion;
            if (external && externalScope != scope) return;
            if (localPhoto != null && SetPhoto(localPhoto)) return;
            if (suppressAccountPhoto) return;
            LoadAccountPhoto(id, url, bytes =>
            {
                if (this == null || request != requestVersion || !isActiveAndEnabled || scope != ProfileImageCache.AccountScope || photoRevision != revision) return;
                if (!SetPhoto(bytes)) ShowPlaceholder();
            });
        }

        void ShowPlaceholder()
        {
            photo.enabled = false; photo.texture = null;
            fallback.enabled = !external;
            if (externalFallback != null) externalFallback.enabled = true;
            ReleaseTexture();
        }

        bool SetPhoto(byte[] bytes)
        {
            if (bytes == null || bytes.Length == 0) return false;
            var value = new Texture2D(2, 2);
            if (value.LoadImage(bytes)) { ShowPhoto(value); return true; }
            if (Application.isPlaying) Destroy(value); else DestroyImmediate(value);
            return false;
        }

        public static void LoadAccountPhoto(int userId, string publicUrl, Action<byte[]> done)
        {
            var backend = BackendClient.Instance;
            backend.LoadAccountAvatar(userId, bytes =>
            {
                if (bytes != null) { done(bytes); return; }
                // Therapists on servers that predate the account avatar route can still load their own portrait.
                if (Application.isPlaying && backend.IsLoggedIn && userId == backend.UserId && backend.UserType == "psychologist")
                    backend.LoadTherapistImage(done, _ => LoadPublicPhoto(publicUrl, done));
                else LoadPublicPhoto(publicUrl, done);
            });
        }

        public static void LoadPublicPhoto(string url, Action<byte[]> done)
        {
            if (!Uri.TryCreate(url, UriKind.Absolute, out var address) || !ValidPhotoAddress(address))
            { done(null); return; }
            string scope = ProfileImageCache.AccountScope;
            ProfileImageCache.Shared.Get(scope, "public:" + url,
                complete =>
                {
                    if (Application.isPlaying) BackendClient.Instance.StartCoroutine(Load(address, complete));
                    else complete(null, 30);
                },
                bytes => { if (scope == ProfileImageCache.AccountScope) done(bytes); });
        }

        static bool ValidPhotoAddress(Uri address) => address.Scheme == "https" && string.IsNullOrEmpty(address.UserInfo);

        static IEnumerator Load(Uri address, Action<byte[], double> complete)
        {
            for (int hop = 0; hop <= 3; hop++)
            {
                using var request = UnityWebRequest.Get(address.AbsoluteUri);
                request.timeout = 10;
                request.redirectLimit = 0;
                if (UnityRequestLifetime.IsStopping) yield break;
                using var requestLifetime = UnityRequestLifetime.Track(request, null);
                yield return request.SendWebRequest();
                if (request.result == UnityWebRequest.Result.Success && request.downloadedBytes <= 1024 * 1024)
                {
                    complete(request.downloadHandler.data, ProfileImageCache.Lifetime(request.GetResponseHeader("Cache-Control"), request.GetResponseHeader("Age")));
                    yield break;
                }
                var location = request.GetResponseHeader("Location");
                if (request.responseCode < 300 || request.responseCode >= 400 || string.IsNullOrWhiteSpace(location) ||
                    !Uri.TryCreate(address, location, out var next) || !ValidPhotoAddress(next)) break;
                address = next;
            }
            complete(null, 30);
        }

        void ShowPhoto(Texture2D value)
        {
            ReleaseTexture();
            nextRefresh = Time.realtimeSinceStartupAsDouble + 60;
            texture = value;
            photo.texture = texture;
            float aspect = (float)texture.width / texture.height;
            photo.uvRect = aspect > 1 ? new Rect((1 - 1/aspect)/2, 0, 1/aspect, 1)
                : new Rect(0, (1-aspect)/2, 1, aspect);
            photo.enabled = true;
            fallback.enabled = false;
            if (externalFallback != null) externalFallback.enabled = false;
        }

        void ReleaseTexture()
        {
            if (texture == null) return;
            if (Application.isPlaying) Destroy(texture); else DestroyImmediate(texture);
            texture = null;
        }

        void OnDestroy() => ReleaseTexture();

        void OnDisable()
        {
            current = null; // Retry if navigation interrupted the request.
            requestVersion++;
        }
    }

    // Vector UI artwork: crisp at any scale, with no font or network dependency.
    [RequireComponent(typeof(CanvasRenderer))]
    public sealed class DefaultAccountAvatar : MaskableGraphic
    {
        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear();
            var rect = GetPixelAdjustedRect();
            float size = Mathf.Min(rect.width, rect.height);
            AddEllipse(mesh, rect.center + new Vector2(0, size * .17f),
                new Vector2(size * .16f, size * .16f));
            AddEllipse(mesh, rect.center + new Vector2(0, -size * .22f),
                new Vector2(size * .30f, size * .20f));
        }

        void AddEllipse(VertexHelper mesh, Vector2 center, Vector2 radius)
        {
            int first = mesh.currentVertCount;
            mesh.AddVert(center, color, Vector2.zero);
            const int segments = 40;
            for (int i = 0; i <= segments; i++)
            {
                float angle = i * Mathf.PI * 2 / segments;
                mesh.AddVert(center + new Vector2(Mathf.Cos(angle) * radius.x,
                    Mathf.Sin(angle) * radius.y), color, Vector2.zero);
                if (i > 0) mesh.AddTriangle(first, first + i, first + i + 1);
            }
        }
    }
}
