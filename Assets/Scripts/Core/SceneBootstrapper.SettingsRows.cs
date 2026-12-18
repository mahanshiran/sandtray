using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Sandplay.Core
{
    public partial class SceneBootstrapper
    {
        private TMP_Text _settingsSubscriptionValue;
        private const float SettingsInset = 12f;
        private Color SettingsValueColor => HomeIsLight ? HomePrimary : new Color32(145, 220, 210, 255);

        private bool IsSandboxSettingsTransform(Transform transform)
        {
            return transform != null && _settingsPanel != null &&
                transform.IsChildOf(_settingsPanel.transform);
        }

        private void RefreshSettingsValues()
        {
            var client = BackendClient.Instance;
            if (_settingsSubscriptionValue != null)
                _settingsSubscriptionValue.text = SettingsValueText(client.IsSubscribed ? "sub.subscribed_badge" : "settings.view_plans");
        }
        private Transform SettingsRow(Transform list, string key, float height = 76, bool grouped = false)
        {
            var row = grouped ? ClientRect(list, key, 0, 0, 1, 0) : ClientRow(list, key, height);
            if (grouped)
            {
                row.gameObject.AddComponent<LayoutElement>().preferredHeight = 56;
                int index = row.GetSiblingIndex();
                if (index > 0 && list.GetChild(index - 1).Find("Title") != null) AddListDivider(row);
            }
            bool lightSurface = IsHomeSettingsTransform(list) || IsSandboxSettingsTransform(list);
            var title = ClientText(row, Localization.Get(key), 16, .035f,.14f,.48f,.72f,
                lightSurface ? HomeText : Color.white);
            if (grouped)
            {
                title.rectTransform.anchorMin = Vector2.zero;
                title.rectTransform.anchorMax = new Vector2(.52f, 1);
                title.rectTransform.offsetMin = new Vector2(SettingsInset, 0);
                title.rectTransform.offsetMax = new Vector2(-4, 0);
            }
            title.name = "Title";
            title.fontStyle = FontStyles.Normal;
            title.enableWordWrapping = true;
            TrackLocalized((TextMeshProUGUI)title, key);
            return row;
        }

        private static string SettingsValueText(string key) => Localization.Get(key).TrimEnd('›', ' ');

        private void StyleSettingsCell(Selectable control)
        {
            var surface = control.GetComponent<Image>();
            surface.color = Color.white;
            control.targetGraphic = surface;
            var colors = control.colors;
            colors.normalColor = Color.clear;
            colors.highlightedColor = colors.selectedColor = new Color(HomeText.r, HomeText.g, HomeText.b, .09f);
            colors.pressedColor = new Color(HomeText.r, HomeText.g, HomeText.b, .16f);
            colors.disabledColor = Color.clear;
            control.colors = colors;
            control.transform.SetAsFirstSibling();
        }

        private void AlignSettingsValue(TMP_Text label)
        {
            var rect = label.rectTransform;
            rect.anchorMin = new Vector2(.52f, 0);
            rect.anchorMax = Vector2.one;
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = new Vector2(-36, 0);
            label.alignment = TextAlignmentOptions.MidlineRight;
            label.color = HomeMuted;
        }

        private Button SettingsAction(Transform list, string key, string name, string value, Action action, bool grouped = false)
        {
            var row = SettingsRow(list, key, grouped: grouped);
            if (grouped)
            {
                var cell = ClientRect(row, name, 0, 0, 1, 1);
                cell.gameObject.AddComponent<Image>();
                var link = cell.gameObject.AddComponent<Button>();
                link.onClick.AddListener(() => action());
                StyleSettingsCell(link);
                if (value == "settings.view")
                {
                    var title = (RectTransform)row.Find("Title");
                    title.anchorMax = Vector2.one;
                    title.offsetMax = new Vector2(-36, 0);
                }
                else
                {
                    var detail = ClientText(cell, SettingsValueText(value), 16, 0, 0, 1, 1, HomeMuted);
                    AlignSettingsValue(detail);
                }
                var accessory = ClientRect(cell, "Disclosure", 1, .5f, 0, 0);
                accessory.sizeDelta = new Vector2(14, 14);
                accessory.anchoredPosition = new Vector2(-SettingsInset - 7, 0);
                AddHomeIconGraphic(accessory, "chevron", Vector2.zero, Vector2.one, HomeMuted);
                return link;
            }
            var button = ClientButton(row, value, .55f,.20f,.425f,.60f, action);
            button.name = name;
            var image = button.GetComponent<Image>();
            image.color = HomeChromeButton;
            ApplyHomeRoundedCorners(image, 10f);
            var label = button.GetComponentInChildren<TMP_Text>();
            label.richText = false;
            label.color = SettingsValueColor;
            return button;
        }

        private TMP_Dropdown SettingsDropdown(Transform row, string name, string[] choices, int selected, Action<int> changed, bool useHomeTheme = false)
        {
            // Unity's complete template provides keyboard navigation, scrolling and an
            // outside-click blocker; style it to match the shortcut settings controls.
            var go = TMP_DefaultControls.CreateDropdown(new TMP_DefaultControls.Resources());
            go.name = name;
            go.transform.SetParent(row, false);
            var rect = go.GetComponent<RectTransform>();
            rect.anchorMin = new Vector2(.55f,.20f); rect.anchorMax = new Vector2(.975f,.80f);
            rect.offsetMin = rect.offsetMax = Vector2.zero;
            var dropdown = go.GetComponent<TMP_Dropdown>();
            bool lightSurface = useHomeTheme || IsHomeSettingsTransform(row) || IsSandboxSettingsTransform(row);
            var dropdownImage = go.GetComponent<Image>();
            if (useHomeTheme)
            {
                rect.anchorMin = Vector2.zero;
                rect.anchorMax = Vector2.one;
                StyleSettingsCell(dropdown);
                dropdown.template.anchorMin = new Vector2(1, 0);
                dropdown.template.anchorMax = new Vector2(1, 0);
                dropdown.template.pivot = new Vector2(1, 1);
                dropdown.template.anchoredPosition = new Vector2(-SettingsInset, 0);
            }
            else
            {
                dropdownImage.color = !HomeIsLight ? HomeChromeButton :
                    lightSurface ? new Color(.94f,.96f,.96f) : new Color(.20f,.25f,.32f);
                ApplyHomeRoundedCorners(dropdownImage, 10f);
                if (!HomeIsLight)
                {
                    DarkActionStyle.ApplyTint(dropdown);
                    DarkActionStyle.ApplyBorder(dropdownImage);
                }
            }
            StylePopupSurface(dropdown.template.GetComponent<Image>());
            dropdown.template.sizeDelta = new Vector2(useHomeTheme ? 184 : 0, Mathf.Min(260, choices.Length*44+12));
            var scrollbar = dropdown.template.GetComponentInChildren<Scrollbar>(true);
            scrollbar.GetComponent<RectTransform>().sizeDelta = new Vector2(6,0);
            scrollbar.GetComponent<Image>().color = PopupSurface;
            scrollbar.targetGraphic.color = useHomeTheme ? HomeMuted : new Color(.42f,.52f,.65f);
            dropdown.template.Find("Viewport").GetComponent<RectTransform>().sizeDelta = new Vector2(-8,0);
            var item = dropdown.itemText.GetComponentInParent<Toggle>(true);
            item.GetComponent<RectTransform>().sizeDelta = new Vector2(0,44);
            ((RectTransform)item.transform.parent).sizeDelta = new Vector2(0,52);
            item.targetGraphic.color = PopupSurface;
            var colors = item.colors;
            colors.highlightedColor = useHomeTheme ? Color.Lerp(Color.white, HomePrimary, .3f) : new Color(.65f,.80f,1f);
            colors.selectedColor = colors.highlightedColor;
            item.colors = colors;
            item.graphic.color = useHomeTheme ? HomePrimary : new Color(.55f,.78f,1f);
            item.graphic.rectTransform.sizeDelta = new Vector2(4,20);
            foreach (var text in go.GetComponentsInChildren<TMP_Text>(true))
            {
                text.font = GetUIFont(); text.fontSize = 14;
                text.enableAutoSizing = true; text.fontSizeMin = 11; text.fontSizeMax = 14;
                text.color = lightSurface ? HomeText : Color.white; text.raycastTarget = false;
                text.richText = false;
            }
            dropdown.itemText.color = HomeText;
            if (useHomeTheme) AlignSettingsValue(dropdown.captionText);
            // Null built-in sprites must not render as solid arrow-sized squares.
            var arrow = go.transform.Find("Arrow");
            arrow.GetComponent<Image>().enabled = false;
            if (useHomeTheme) ((RectTransform)arrow).anchoredPosition = new Vector2(-SettingsInset - 7, 0);
            for (int i = 0; i < 2; i++)
            {
                var stroke = ClientRect(arrow, "Chevron", .5f,.5f,0,0);
                stroke.sizeDelta = new Vector2(7,1.5f);
                stroke.anchoredPosition = new Vector2(i == 0 ? -2.2f : 2.2f, 0);
                stroke.localRotation = Quaternion.Euler(0,0,i == 0 ? -45 : 45);
                var graphic = stroke.gameObject.AddComponent<Image>();
                graphic.color = HomeMuted; graphic.raycastTarget = false;
            }
            dropdown.ClearOptions();
            dropdown.AddOptions(new List<string>(choices));
            dropdown.SetValueWithoutNotify(selected);
            if (changed != null) dropdown.onValueChanged.AddListener(value => changed(value));
            return dropdown;
        }

        private void AddSettingsSection(Transform list, string key)
        {
            var heading = ClientRect(list, key, 0, 0, 1, 0);
            heading.gameObject.AddComponent<LayoutElement>().preferredHeight = 36f;
            var label = ClientText(heading, Localization.Get(key), 15, 0, 0, 1, .78f, HomeMuted);
            label.rectTransform.offsetMin = new Vector2(SettingsInset, 0);
            label.rectTransform.offsetMax = new Vector2(-SettingsInset, 0);
            label.fontStyle = FontStyles.Bold;
            label.raycastTarget = false;
            TrackLocalized((TextMeshProUGUI)label, key);
        }

        private void BuildGeneralSettingsRows(Transform list, bool account)
        {
            var panel = list.parent.GetComponent<Image>();
            panel.color = HomeCard;
            list.GetComponent<VerticalLayoutGroup>().spacing = 0;

            var client = BackendClient.Instance;
            var language = SettingsRow(list, "settings.language", grouped: true);
            SettingsDropdown(language, "LanguageDropdown", Localization.NativeLanguageNames,
                Array.IndexOf(Localization.SupportedLanguages, Localization.Current), index =>
                {
                    var next = Localization.SupportedLanguages[index];
                    if (next == Localization.Current) return;
                    CloseHomeSettingsSheet();
                    Localization.SetLanguage(next);
                }, useHomeTheme: true);
            var theme = SettingsRow(list, "settings.theme", grouped: true);
            SettingsDropdown(theme, "ThemeDropdown",
                new[] { Localization.Get("settings.theme_light"), Localization.Get("settings.theme_dark") },
                (int)CurrentHomeTheme, index => SetHomeTheme((HomeTheme)index), useHomeTheme: true);
            if (SupportsDesktopControls(Application.platform))
                SettingsAction(list, "controls.title", "Btn_ControlsSettings", "settings.configure", () =>
                { CloseHomeSettingsSheet(); ShowDesktopControls(); }, grouped: true);
            if (account && !client.IsClientAccount)
            {
                AddSettingsSection(list, "settings.section_data");
                SettingsAction(list, "ownership.title", "Btn_LocalOwnership", "settings.view", () =>
                { CloseHomeSettingsSheet(); ShowLocalOwnershipPreparation(); }, grouped: true);
                SettingsAction(list, "records.local", "Btn_LocalRecordImportRecovery", "settings.view", () =>
                { CloseHomeSettingsSheet(); ShowLocalRecords(); }, grouped: true);
                SettingsAction(list, "cloud.title", "Btn_CloudBackups", "settings.view", () =>
                { CloseHomeSettingsSheet(); ShowCloudBackups(); }, grouped: true);

                AddSettingsSection(list, "settings.section_account");
                BuildAccountSettings(list);
                SettingsAction(list, F("Hosting minutes", "主持分钟数"), "Btn_HostingUsage", "settings.view", () =>
                { CloseHomeSettingsSheet(); ShowHostingUsage(); }, grouped: true);
                SettingsAction(list, "access.title", "Btn_AccessUsage", "settings.view", () =>
                { CloseHomeSettingsSheet(); ShowAccessUsage(); }, grouped: true);
                _settingsSubscriptionValue = SettingsAction(list, "settings.subscription", "Btn_ProSettings",
                    Localization.Get(client.IsSubscribed ? "sub.subscribed_badge" : "settings.view_plans"),
                    () => ShowPaywallPanel(), grouped: true).GetComponentInChildren<TMP_Text>();
            }

            if (account && (client.IsClientAccount || client.IsTherapistAccount))
            {
                AddSettingsSection(list, "entry.workspace_tools");
                SettingsAction(list, "entry.profile", "Btn_WorkspaceProfile", "settings.view", ShowAccountPopover, grouped: true);
                SettingsAction(list, "entry.notifications", "Btn_WorkspaceNotifications", "settings.view", OpenNotificationCenter, grouped: true);
                if (client.IsTherapistAccount)
                {
                    SettingsAction(list, "entry.reports", "Btn_WorkspaceReports", "settings.view", OpenReceivedReports, grouped: true);
                    SettingsAction(list, "menu.tile_replays", "Btn_WorkspaceReplays", "settings.view", () => ShowHomeSection("replays"), grouped: true);
                    SettingsAction(list, "menu.tile_objects", "Btn_WorkspaceObjects", "settings.view", OpenHomeObjectsEntry, grouped: true);
                }
            }

            AddSettingsSection(list, "settings.section_help");
            BuildSupportSettingsRows(list, grouped: true);
            SettingsAction(list, "credits.title", "Btn_Attributions", "settings.view", () =>
            { CloseHomeSettingsSheet(); ShowAttributionsPanel(); }, grouped: true);
        }
    }
}
