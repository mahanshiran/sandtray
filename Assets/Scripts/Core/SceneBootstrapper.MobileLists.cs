using System;
using Sandplay.UI;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Sandplay.Core
{
    public partial class SceneBootstrapper
    {
        private MobileListGestures UseMobileList(Transform content, Action refresh, Action more = null,
            Action<bool> layout = null, Transform layoutRoot = null, bool trackRoot = false,
            bool moreAtTop = false)
        {
            var viewport = content.parent;
            var gestures = viewport.gameObject.AddComponent<MobileListGestures>();
            TMP_Text prompt = null;
            if (refresh != null)
            {
                var pill = ClientRect(viewport, "PullToRefresh", 0, 0, 1, 0);
                var background = pill.gameObject.AddComponent<Image>();
                StyleWorkspaceCard(background);
                background.raycastTarget = false;
                WorkspaceLayout.Top(pill, .5f, .5f, 8, 32, -92, -92);
                prompt = ClientText(pill, "", 13, 0, 0, 1, 1, EntryInk);
                prompt.alignment = TextAlignmentOptions.Center;
                prompt.raycastTarget = false;
                pill.gameObject.SetActive(false);
            }
            gestures.Initialize(refresh, more, progress =>
            {
                if (prompt == null) return;
                prompt.transform.parent.gameObject.SetActive(progress > .18f);
                prompt.text = progress < 1 ? F("Pull to refresh", "下拉刷新") : F("Release to refresh", "松开刷新");
            }, moreAtTop: moreAtTop);
            var root = (RectTransform)(layoutRoot ?? _safeArea?.transform ?? viewport);
            bool? lastMobile = null;
            WorkspaceLayout.Track(trackRoot ? root : viewport, _ =>
            {
                bool mobile = MobileListGestures.UseGestures(root.rect.size);
                if (lastMobile == mobile) return;
                lastMobile = mobile;
                gestures.SetMobile(mobile);
                layout?.Invoke(mobile);
            });
            return gestures;
        }
    }
}
