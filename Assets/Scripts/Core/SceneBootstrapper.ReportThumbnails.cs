using System;
using System.Collections;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using Sandplay.Data;
using Sandplay.UI;
using UnityEngine;
using UnityEngine.UI;

namespace Sandplay.Core
{
    public partial class SceneBootstrapper
    {
        private const int ReportThumbnailSize = 64;
        private const int MaxPreviewPixels = 128;
        private const int MaxEmbeddedPreviewBytes = 4 * 1024 * 1024;
        private static readonly Regex ReportImageSource = new Regex(
            @"<img\b[^<>]*?\s+src\s*=\s*(['""])(data:image/(?:png|jpeg);base64,[A-Za-z0-9+/=\s]+)\1",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100));

        private Image AddReportThumbnail(Transform row)
        {
            var thumbnail = ClientRect(row, "ReportThumbnail", 0, 0, 0, 0);
            WorkspaceLayout.Top(thumbnail, 0, 0, 9, ReportThumbnailSize, 10, -10 - ReportThumbnailSize);
            var fill = thumbnail.gameObject.AddComponent<Image>();
            fill.color = HomeChromeButton;
            fill.raycastTarget = false;
            ApplyHomeRoundedCorners(fill, 10);
            AddHomeIconGraphic(thumbnail, "report", new Vector2(.26f, .26f), new Vector2(.74f, .74f), EntryMuted);
            var imageRect = ClientRect(thumbnail, "Preview", 0, 0, 1, 1);
            var image = imageRect.gameObject.AddComponent<Image>();
            image.preserveAspect = true;
            image.raycastTarget = false;
            image.enabled = false;
            return image;
        }

        private static void ShowReportThumbnail(Image image, Sprite sprite)
        {
            if (image == null) return;
            image.sprite = sprite;
            image.enabled = sprite != null;
            image.transform.parent.Find("Icon").gameObject.SetActive(sprite == null);
        }

        private void AddLocalReportThumbnail(Transform row, AnalysisReport report, string board)
        {
            var image = AddReportThumbnail(row);
            var sprite = DecodeReportThumbnail(report?.Sections?.RichHtml);
            if (sprite == null && !string.IsNullOrEmpty(report?.ReportId))
                sprite = ScreenshotManager.LoadAnalysisPreview(report.ReportId);
            if (sprite == null && !string.IsNullOrEmpty(board))
                sprite = ScreenshotManager.LoadThumbnail(board);
            ShowReportThumbnail(image, sprite);
            if (sprite != null)
                image.gameObject.AddComponent<FriendViewLifetime>().Released = () => ReleaseReportThumbnail(sprite);
        }

        private static Sprite DecodeReportThumbnail(string html)
        {
            if (string.IsNullOrEmpty(html)) return null;
            try
            {
                foreach (Match match in ReportImageSource.Matches(html))
                {
                    if (match.Groups[2].Length > 4 * ((MaxEmbeddedPreviewBytes + 2) / 3) + 32) continue;
                    string source = match.Groups[2].Value;
                    int start = source.IndexOf(',') + 1;
                    if (source.Length - start > 4 * ((MaxEmbeddedPreviewBytes + 2) / 3)) continue;
                    byte[] bytes;
                    try { bytes = Convert.FromBase64String(source.Substring(start)); }
                    catch (FormatException) { continue; }
                    if (bytes.Length == 0 || bytes.Length > MaxEmbeddedPreviewBytes) continue;

                    var sourceTexture = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                    if (!sourceTexture.LoadImage(bytes, markNonReadable: true))
                    {
                        ReleaseReportPreviewObject(sourceTexture);
                        continue;
                    }
                    var texture = sourceTexture;
                    if (Math.Max(texture.width, texture.height) > MaxPreviewPixels)
                    {
                        texture = ReduceReportThumbnail(sourceTexture);
                        ReleaseReportPreviewObject(sourceTexture);
                    }
                    return Sprite.Create(texture, new Rect(0, 0, texture.width, texture.height), new Vector2(.5f, .5f));
                }
            }
            catch (RegexMatchTimeoutException) { }
            return null;
        }

        private static Texture2D ReduceReportThumbnail(Texture2D source)
        {
            float scale = (float)MaxPreviewPixels / Math.Max(source.width, source.height);
            int width = Math.Max(1, Mathf.RoundToInt(source.width * scale));
            int height = Math.Max(1, Mathf.RoundToInt(source.height * scale));
            var previous = RenderTexture.active;
            var target = RenderTexture.GetTemporary(width, height, 0, RenderTextureFormat.ARGB32);
            try
            {
                Graphics.Blit(source, target);
                RenderTexture.active = target;
                var thumbnail = new Texture2D(width, height, TextureFormat.RGBA32, false);
                thumbnail.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                thumbnail.Apply(false, true);
                return thumbnail;
            }
            finally
            {
                RenderTexture.active = previous;
                RenderTexture.ReleaseTemporary(target);
            }
        }

        private static void ReleaseReportThumbnail(Sprite sprite)
        {
            if (sprite == null) return;
            ReleaseReportPreviewObject(sprite.texture);
            ReleaseReportPreviewObject(sprite);
        }

        private static void ReleaseReportPreviewObject(UnityEngine.Object value)
        {
            if (Application.isPlaying) Destroy(value);
            else DestroyImmediate(value);
        }

        private IEnumerator LoadVisibleReportThumbnails(
            List<(string Id, Image Image)> rows, RectTransform viewport, Dictionary<string, Sprite> previews, Func<bool> current)
        {
            // Wait for the scroll layout so detail requests only go out for on-screen rows.
            yield return null;
            while (current() && rows.Count > 0)
            {
                int index = rows.FindIndex(row => row.Image != null &&
                    LazyCatalogThumbnail.IsNearViewport(viewport, (RectTransform)row.Image.transform.parent, 48));
                if (index < 0)
                {
                    yield return new WaitForSecondsRealtime(.15f);
                    continue;
                }
                var row = rows[index];
                rows.RemoveAt(index);
                if (previews.TryGetValue(row.Id, out var cached))
                {
                    ShowReportThumbnail(row.Image, cached);
                    continue;
                }

                bool finished = false;
                FriendsClient.Instance.Request<SharedReportInfo>("reports/received/" + Uri.EscapeDataString(row.Id) + "/", null, report =>
                {
                    finished = true;
                    if (!current()) return;
                    var sprite = DecodeReportThumbnail(report?.rich_html);
                    previews[row.Id] = sprite;
                    ShowReportThumbnail(row.Image, sprite);
                }, _ => finished = true);
                // Keep detail downloads sequential, and stop if this page or account changes.
                float deadline = Time.realtimeSinceStartup + 18;
                while (!finished && current() && Time.realtimeSinceStartup < deadline) yield return null;
            }
        }
    }
}
