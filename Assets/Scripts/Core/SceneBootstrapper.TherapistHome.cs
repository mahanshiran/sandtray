using System;
using System.Linq;
using Sandplay.Data;
using Sandplay.UI;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Sandplay.Core
{
    public partial class SceneBootstrapper
    {
        private RectTransform _therapistRecentBoards;
        private const float RecentBoardGap = 10;
        private const float RecentBoardFooterHeight = 55;
        private const float RecentBoardImageInset = 1;

        private void AddRecentBoardMore(RectTransform hitArea, Action open)
        {
            EntryFill(hitArea, Color.clear);
            var face = ClientRect(hitArea, "MenuSurface", .5f, .5f, 0, 0);
            face.sizeDelta = new Vector2(28, 28);
            var surface = EntryFill(face, HomeChromeButton, rounded: true);
            surface.raycastTarget = false;
            AddHomeIconGraphic(face, "more", new Vector2(.17f, .17f), new Vector2(.83f, .83f), EntryInk);
            var button = hitArea.gameObject.AddComponent<Button>();
            button.targetGraphic = surface;
            button.onClick.AddListener(() => open());
        }

        private RectTransform TherapistHomeCard(Transform parent, string name, float x, float y, float width, float height)
        {
            var card = EntryRect(parent, name, x, y, width, height);
            EntryFill(card, HomeIsLight ? WorkspaceCard : new Color32(22, 36, 41, 255), rounded: true);
            EntryBorder(card, EntryLine, 1);
            return card;
        }

        private void BuildTherapistEntry(RectTransform body)
        {
            float width = body.rect.width;
            bool phone = _entryCompact;
            float margin = phone ? 14 : 20;
            float gap = phone ? 10 : 16;
            float main = width - margin * 2;
            float top = 68;
            float heroWidth = phone ? main : (main - gap) * .63f;
            float heroHeight = phone ? 131 : 171;

            float actionsLeft = BuildClientHomeActions(body, width - margin, 9, 48);
            EntryText(body, F("Workspace", "工作空间"), margin, 9, actionsLeft - margin - 8, 48, phone ? 21 : 34, bold: true)
                .enableWordWrapping = false;

            var hero = TherapistHomeCard(body, "StartSession", margin, top, heroWidth, heroHeight);
            hero.gameObject.AddComponent<RectMask2D>();
            EntryArt(hero, heroWidth * (phone ? .68f : .48f), 0, heroWidth * (phone ? .32f : .52f), heroHeight);
            float titleWidth = heroWidth * .57f;
            EntryText(hero, F("Sandtray session", "沙盘会话"), 16, phone ? 12 : 19, titleWidth, 34, phone ? 21 : 27, bold: true);
            if (!phone) EntryText(hero, "entry.host_hint", 16, 55, titleWidth, 30, 15, muted: true);
            float actionWidth = phone ? 118 : Mathf.Min(145, (heroWidth * .57f - 38) / 2);
            float actionTop = phone ? 68 : 104;
            EntryButton(hero, "entry.new_board", 15, actionTop, actionWidth, 44, EntryButtonStyle.Filled, OpenEntryNewBoard, 15);
            var host = EntryButton(hero, "entry.host", 23 + actionWidth, actionTop, actionWidth, 44,
                EntryButtonStyle.Outline, TryStartHostOnline, 15);
            host.GetComponentInChildren<TMP_Text>().text = F("Host online", "在线主持");

            float recoveryHeight = BuildRecoveryHomeRow(body, true, margin, top + heroHeight + gap, heroWidth);
            float recoverySpace = recoveryHeight > 0 ? recoveryHeight + gap : 0;
            float scheduleTop = phone ? top + heroHeight + gap + recoverySpace : top;
            float scheduleX = phone ? margin : margin + heroWidth + gap;
            float scheduleWidth = phone ? main : main - heroWidth - gap;
            float scheduleHeight = phone ? 110 : heroHeight;
            var schedule = TherapistHomeCard(body, "UpcomingSession", scheduleX, scheduleTop, scheduleWidth, scheduleHeight);
            AddHomeIconGraphic(EntryRect(schedule, "CalendarIcon", 15, 12, 23, 23), "calendar", Vector2.zero, Vector2.one, EntryInk);
            EntryText(schedule, "entry.upcoming", 44, 8, scheduleWidth - 59, 32, phone ? 17 : 23, bold: true);
            _entryScheduleStatus = EntryText(schedule, "entry.schedule_loading", 15, phone ? 40 : 48,
                scheduleWidth - 30, phone ? 25 : 45, phone ? 14 : 18, muted: true);
            bool canSchedule = CanUsePersonalClientDirectory;
            float scheduleActionWidth = canSchedule ? (scheduleWidth - 38) / 2 : scheduleWidth - 30;
            if (!BackendClient.Instance.IsOrganizationTherapist || BackendClient.Instance.ManagedCanCreateSchedules)
            {
                _entryScheduleListButton = EntryButton(schedule, "entry.view_schedule", 15, scheduleHeight - 42, scheduleActionWidth, 35,
                    EntryButtonStyle.Outline, () => ShowSchedules(), phone ? 13 : 15);
                WorkspaceLayout.Body(_entryScheduleListButton.GetComponentInChildren<TMP_Text>().transform, 0, 1, 0, 0, 8, 8);
                WorkspaceLayout.Body(_entryScheduleListButton.transform.Find("Border"), 0, 1, 0);
            }
            if (canSchedule)
                _entryScheduleButton = EntryButton(schedule, "entry.schedule_session", 23 + scheduleActionWidth,
                    scheduleHeight - 42, scheduleActionWidth, 35, EntryButtonStyle.Outline, OpenEntrySchedule, phone ? 13 : 15);

            float recentY = scheduleTop + scheduleHeight + gap + (phone ? 0 : recoverySpace);
            float recentWidth = main - 24;
            int recentColumns = phone ? 2 : 3;
            float recentCardWidth = (recentWidth - RecentBoardGap * (recentColumns - 1)) / recentColumns;
            if (!phone) recentCardWidth = Mathf.Min(recentCardWidth, 202);
            float recentCardHeight = recentCardWidth - RecentBoardImageInset + RecentBoardFooterHeight;
            float recentHeight = recentCardHeight + 62;
            var recent = TherapistHomeCard(body, "RecentBoards", margin, recentY, main, recentHeight);
            EntryText(recent, F("Recent sandtrays", "最近沙盘"), 14, 5, main - 125, 38, phone ? 19 : 23, bold: true);
            var all = EntryButton(recent, "menu.view_all", main - 105, 6, 94, 34, EntryButtonStyle.Outline,
                () => ShowHomeSection("boards"), 13);
            all.GetComponentInChildren<TMP_Text>().enableWordWrapping = false;
            _therapistRecentBoards = EntryRect(recent, "RecentBoardCards", 12, 50, recentWidth, recentCardHeight);
            RenderTherapistRecentBoards();

            float toolsTop = recentY + recentHeight + gap;
            bool canManageClients = CanShowClientNavigation;
            var tools = new (string Label, string Icon, Action Open)[]
            {
                ("menu.tile_replays", "replays", () => ShowHomeSection("replays")),
                ("menu.tile_objects", "objects", OpenHomeObjectsEntry)
            };
            int clientColumns = !phone && canManageClients ? 1 : 0;
            int columns = tools.Length + clientColumns;
            float utilityWidth = (main - gap * (columns - 1)) / columns;
            if (canManageClients)
            {
                float contactsWidth = phone ? main : utilityWidth;
                var contacts = TherapistToolTile(body, "ClientsTool", "clients.title", "join", margin, toolsTop, contactsWidth,
                    phone ? 57 : 111, () => { _clientProfileOpen = false; ShowHomeSection("clients"); });
                var add = EntryButton(contacts, "entry.add_client", phone ? contactsWidth - 138 : 12, phone ? 8 : 57,
                    phone ? 128 : contactsWidth - 24, 41, EntryButtonStyle.Filled, () => ShowClientEditor(null), 13);
                add.GetComponentInChildren<TMP_Text>().enableWordWrapping = false;
            }
            float utilityTop = phone && canManageClients ? toolsTop + 57 + gap : toolsTop;
            float utilityHeight = phone ? 59 : 111;
            for (int i = 0; i < tools.Length; i++)
            {
                var tool = tools[i];
                TherapistToolTile(body, tool.Icon + "Tool", tool.Label, tool.Icon,
                    margin + (i + clientColumns) * (utilityWidth + gap),
                    utilityTop, utilityWidth, utilityHeight, tool.Open);
            }
            body.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical,
                Mathf.Max(body.rect.height, utilityTop + utilityHeight + margin));
        }

        private RectTransform TherapistToolTile(Transform parent, string name, string label, string icon,
            float x, float y, float width, float height, Action open)
        {
            var card = TherapistHomeCard(parent, name, x, y, width, height);
            var button = card.gameObject.AddComponent<Button>();
            button.targetGraphic = card.GetComponent<Image>();
            button.onClick.AddListener(() => open());
            float iconX = _entryCompact ? 9 : 15;
            float titleY = height > 60 && name == "ClientsTool" ? 8 : (height - 34) * .5f;
            var glyph = EntryRect(card, "Icon", iconX, titleY + 5, 22, 22);
            AddHomeIconGraphic(glyph, icon, Vector2.zero, Vector2.one, EntryInk);
            EntryText(card, label, iconX + 28, titleY, width - iconX - 35, 34, _entryCompact ? 14 : 18, bold: true)
                .enableWordWrapping = false;
            return card;
        }

        private void RenderTherapistRecentBoards()
        {
            var list = _therapistRecentBoards;
            if (list == null) return;
            ClearClientChildren(list);
            int count = _entryCompact ? 2 : 3;
            var boards = PersonalWorkspaceBoards()?.Take(count).ToArray();
            float width = list.rect.width, height = list.rect.height;
            if (boards == null || boards.Length == 0)
            {
                EntryText(list, F("Your recent sandtrays will appear here.", "最近打开的沙盘将显示在这里。"),
                    4, 8, width - 8, height - 16, 15, muted: true);
                return;
            }

            float footerTop = height - RecentBoardFooterHeight;
            float imageSize = footerTop - RecentBoardImageInset;
            float cardWidth = imageSize + 2 * RecentBoardImageInset;
            for (int i = 0; i < boards.Length; i++)
            {
                var board = boards[i];
                string name = board.SessionName;
                var card = TherapistHomeCard(list, "RecentBoard_" + name,
                    i * (cardWidth + RecentBoardGap), 0, cardWidth, height);
                var open = card.gameObject.AddComponent<Button>();
                open.targetGraphic = card.GetComponent<Image>();
                open.onClick.AddListener(() => { CloseBoardOverflowMenu(); EnterSandbox(name, false); });

                var preview = EntryRect(card, "Preview", RecentBoardImageInset, RecentBoardImageInset, imageSize, imageSize);
                EntryFill(preview, EntryPanel).raycastTarget = false;
                var visual = EntryRect(preview, "Thumbnail", 0, 0, imageSize, imageSize).gameObject.AddComponent<Image>();
                visual.sprite = ScreenshotManager.LoadThumbnail(name);
                visual.enabled = visual.sprite != null;
                visual.preserveAspect = true;
                visual.raycastTarget = false;
                var caption = EntryText(card, "", 9, footerTop, cardWidth - 54, 26, _entryCompact ? 13 : 16, bold: true);
                caption.text = name;
                caption.enableWordWrapping = false;
                if (DateTime.TryParse(board.ModifiedAt, out var date))
                    EntryText(card, "", 9, footerTop + 26, cardWidth - 18, 19, 11, muted: true).text =
                        date.ToString("g", Localization.Culture);
                float hitSize = _entryCompact ? 44 : 36;
                var more = EntryRect(card, "Btn_More", cardWidth - hitSize - 3,
                    footerTop + (RecentBoardFooterHeight - hitSize) * .5f, hitSize, hitSize);
                AddRecentBoardMore(more, () => ToggleBoardOverflowMenu(card, name, name, name));
            }
        }
    }
}
