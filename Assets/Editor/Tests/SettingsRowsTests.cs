using System.Reflection;
using System.Linq;
using NUnit.Framework;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Sandplay.Core;
using Sandplay.Objects;

namespace Sandplay.Tests
{
    public class SettingsRowsTests
    {
        private const BindingFlags Flags = BindingFlags.Instance | BindingFlags.NonPublic;
        private GameObject root;
        private SceneBootstrapper bootstrap;
        private GameConfig config;
        private BackendClient client;
        private string token, type;
        private bool hadAir;
        private int oldAir;
        private object Call(string method, params object[] args) => typeof(SceneBootstrapper).GetMethod(method,Flags).Invoke(bootstrap,args);
        private void Set(string field, object value) => typeof(SceneBootstrapper).GetField(field,Flags).SetValue(bootstrap,value);
        private T Get<T>(string field) => (T)typeof(SceneBootstrapper).GetField(field,Flags).GetValue(bootstrap);
        [SetUp]
        public void SetUp()
        {
            root = new GameObject("SettingsTest",typeof(RectTransform),typeof(Canvas));
            root.GetComponent<RectTransform>().sizeDelta = new Vector2(1000,800);
            bootstrap = root.AddComponent<SceneBootstrapper>();
            config = ScriptableObject.CreateInstance<GameConfig>();
            Set("_config", config);
            Set("_mainMenuPanel",root); Set("_canvasGo",root); Set("_safeArea",root); Set("_sandboxUI",root);
            client = BackendClient.Instance; token=client.AccessToken; type=client.UserType;
            hadAir=PlayerPrefs.HasKey("sandplay_allow_objects_in_air"); oldAir=PlayerPrefs.GetInt("sandplay_allow_objects_in_air");
        }
        [TearDown]
        public void TearDown()
        {
            typeof(BackendClient).GetProperty("AccessToken").SetValue(client,token);
            typeof(BackendClient).GetProperty("UserType").SetValue(client,type);
            if(hadAir) PlayerPrefs.SetInt("sandplay_allow_objects_in_air",oldAir); else PlayerPrefs.DeleteKey("sandplay_allow_objects_in_air");
            PlayerPrefs.Save(); Object.DestroyImmediate(root);
            Object.DestroyImmediate(config);
        }
        [Test]
        public void AccessDialogClosesWhenAccountChanges()
        {
            typeof(BackendClient).GetProperty("AccessToken").SetValue(client, "");
            Call("ShowAccessUsage");
            Assert.NotNull(Get<GameObject>("_clientDialog"));
            Assert.AreEqual(Localization.Get("access.signin"),Get<TMP_Text>("_accessStatus").text);
            typeof(BackendClient).GetProperty("AccessToken").SetValue(client, "different-account-token");
            Call("UpdateAccessUsage");
            Assert.IsNull(Get<GameObject>("_clientDialog"));
        }

        [Test]
        public void LocalRecoveryDoesNotEnableReservationsForSignedOutUser()
        {
            typeof(BackendClient).GetProperty("AccessToken").SetValue(client, "");
            Call("ShowCapacityRecovery");
            var dialog = Get<GameObject>("_clientDialog");
            Assert.NotNull(dialog);
            var labels = dialog.GetComponentsInChildren<TMP_Text>(true);
            Assert.IsTrue(System.Array.Exists(labels, label => label.text.Contains("no local capacity journal") || label.text.Contains("没有本地容量记录")));
            var buttons = dialog.GetComponentsInChildren<Button>(true);
            Assert.IsTrue(System.Array.Exists(buttons, button => !button.interactable));
        }

        [Test]
        public void HostingWarningProvidesSaveActionAndClearsAfterSession()
        {
            Call("ShowHostingWarning", "Test hosting warning");
            var warning=Get<GameObject>("_hostingWarning");
            Assert.IsTrue(warning.activeSelf);
            Assert.AreEqual("Test hosting warning",Get<TMP_Text>("_hostingWarningLabel").text);
            Assert.NotNull(warning.GetComponentInChildren<Button>());
            Set("_hostingWarningSession","previous-session");
            typeof(BackendClient).GetProperty("AccessToken").SetValue(client, "");
            Call("UpdateHostingWarning");
            Assert.IsFalse(warning.activeSelf);
        }

        [Test]
        public void HostingRecoveryClearsOnAccountChange()
        {
            typeof(BackendClient).GetProperty("AccessToken").SetValue(client,"recovery-token");
            string account=client.UserId+":"+client.AccessToken;
            Set("_hostingWarningSession",account+":ROOM42");
            Set("_hostingLeaseKnown",true);
            Call("UpdateHostingWarning");
            Assert.IsTrue(Get<GameObject>("_hostingWarning").activeSelf);
            StringAssert.Contains(Localization.Get("access.host_recovery"),Get<TMP_Text>("_hostingWarningLabel").text);
            typeof(BackendClient).GetProperty("AccessToken").SetValue(client, "another-token");
            Call("UpdateHostingWarning");
            Assert.IsFalse(Get<GameObject>("_hostingWarning").activeSelf);
        }

        [Test]
        public void CompletedBoardExitClearsHostingRecoveryState()
        {
            Call("ShowHostingWarning", Localization.Get("access.host_recovery"));
            Set("_hostingWarningSession", "account:token:ROOM42");
            Set("_hostingLeaseKnown", true);
            Set("_hostingLeaseFailed", true);
            Set("_hostingRecoveryUntil", 999d);
            Set("_hostingRecoveryAccount", "account:token");

            Call("ClearHostingWarningAfterBoardExit");

            Assert.IsFalse(Get<GameObject>("_hostingWarning").activeSelf);
            Assert.IsNull(Get<string>("_hostingWarningSession"));
            Assert.IsFalse(Get<bool>("_hostingLeaseKnown"));
            Assert.IsFalse(Get<bool>("_hostingLeaseFailed"));
            Assert.AreEqual(0d, Get<double>("_hostingRecoveryUntil"));
            Assert.IsNull(Get<string>("_hostingRecoveryAccount"));
        }

        [Test]
        public void CountBadgeIsCircularAndOffsetsFromTopRight()
        {
            var parent = new GameObject("BadgeParent", typeof(RectTransform));
            parent.transform.SetParent(root.transform, false);
            try
            {
                var label = (TMP_Text)Call("CreateRequestBadge", parent.transform);
                var badge = label.transform.parent.GetComponent<RectTransform>();
                var image = badge.GetComponent<Image>();

                Assert.AreEqual(Vector2.one, badge.anchorMin);
                Assert.AreEqual(Vector2.one, badge.anchorMax);
                Assert.AreEqual(new Vector2(.5f, .5f), badge.pivot);
                Assert.AreEqual(badge.sizeDelta.x, badge.sizeDelta.y);
                Assert.Greater(badge.anchoredPosition.x, 0);
                Assert.Greater(badge.anchoredPosition.y, 0);
                Assert.NotNull(image.sprite);
                Assert.IsFalse(image.raycastTarget);
                Assert.IsFalse(label.enableWordWrapping);
            }
            finally { Object.DestroyImmediate(parent); }
        }

        [Test]
        public void HomeSettings_HasAlignedRowsAndCurrentLanguageDropdown()
        {
            Call("BuildHomeSettingsPage");
            var page=Get<GameObject>("_settingsPage"); page.SetActive(true);
            var list=page.transform.Find("SettingsList/Content");
            Assert.IsNull(page.transform.Find("Title"));
            Assert.That(list.parent.GetComponent<RectTransform>().anchorMax.y,Is.GreaterThanOrEqualTo(.98f));
            Assert.IsNull(list.parent.GetComponent<Outline>());
            Assert.AreEqual("settings.language", list.GetChild(0).name);
            Assert.IsNull(list.GetChild(0).Find("RowDivider"));
            var sections = list.Cast<Transform>().Where(row => row.name.StartsWith("settings.section_")).ToArray();
            CollectionAssert.AreEqual(new[] { "settings.section_data",
                "settings.section_account", "settings.section_help" }, sections.Select(section => section.name));
            foreach (var section in sections)
            {
                Assert.IsNull(section.Find("SectionDivider"));
                Assert.IsNull(list.GetChild(section.GetSiblingIndex() + 1).Find("RowDivider"));
            }
            Assert.NotNull(list.Find("settings.theme/RowDivider"));
            foreach (var name in new[] { "Btn_LocalOwnership", "Btn_CloudBackups", "Btn_AccessUsage", "Btn_AccountDeletion", "Btn_HelpSupport", "Btn_SettingsPrivacy", "Btn_SettingsTerms" })
                Assert.NotNull(page.GetComponentsInChildren<Button>(true).Single(b => b.name == name));
            foreach (var row in list.Cast<Transform>().Except(sections))
            {
                Assert.NotNull(row.Find("Title"));
                Assert.IsNull(row.GetComponent<Image>());
                Assert.IsNull(row.GetComponent<Outline>());
                var control=row.GetComponentsInChildren<Selectable>(true).First();
                var hitArea = control.GetComponent<RectTransform>();
                Assert.AreEqual(Vector2.zero, hitArea.anchorMin);
                Assert.AreEqual(Vector2.one, hitArea.anchorMax);
                Assert.AreEqual(0f, control.colors.normalColor.a);
                Assert.IsNull(control.GetComponent<Outline>());
            }
            Assert.That(list.Find("settings.language").GetSiblingIndex(), Is.LessThan(sections[0].GetSiblingIndex()));
            Assert.That(list.Find("cloud.title").GetSiblingIndex(), Is.InRange(sections[0].GetSiblingIndex() + 1, sections[1].GetSiblingIndex() - 1));
            Assert.That(list.Find("access.title").GetSiblingIndex(), Is.InRange(sections[1].GetSiblingIndex() + 1, sections[2].GetSiblingIndex() - 1));
            var language=page.GetComponentsInChildren<TMP_Dropdown>().Single(d=>d.name=="LanguageDropdown");
            Assert.AreEqual(System.Array.IndexOf(Localization.SupportedLanguages,Localization.Current),language.value);
            Assert.AreEqual(Localization.SupportedLanguages.Length,language.options.Count);
            var theme=page.GetComponentsInChildren<TMP_Dropdown>().Single(d=>d.name=="ThemeDropdown");
            Assert.AreEqual(2,theme.options.Count);
            Assert.IsFalse(language.template.gameObject.activeSelf);
            Assert.That(language.itemText.GetComponentInParent<Toggle>(true).GetComponent<RectTransform>().rect.height,Is.GreaterThanOrEqualTo(44));
        }
        [TestCase(0)]
        [TestCase(1)]
        public void SettingsValuesHaveReadableContrastInBothThemes(int theme)
        {
            const string preference = "sandplay_home_theme";
            bool saved = PlayerPrefs.HasKey(preference);
            int oldTheme = PlayerPrefs.GetInt(preference);
            try
            {
                PlayerPrefs.SetInt(preference, theme);
                typeof(BackendClient).GetProperty("AccessToken").SetValue(client, "settings-contrast-test");
                typeof(BackendClient).GetProperty("UserType").SetValue(client, "psychologist");
                Call("BuildHomeSettingsPage");
                var page = Get<GameObject>("_settingsPage");
                var dropdowns = page.GetComponentsInChildren<TMP_Dropdown>(true)
                    .Where(control => control.name == "LanguageDropdown" || control.name == "ThemeDropdown").ToArray();
                Assert.That(dropdowns.Length, Is.EqualTo(2));
                var surface = (Color)typeof(SceneBootstrapper).GetProperty("HomeCard", Flags).GetValue(bootstrap);
                var access = page.GetComponentsInChildren<Button>(true).Single(control => control.name == "Btn_ControlsSettings");
                var actionLabel = access.GetComponentInChildren<TMP_Text>(true);
                foreach (var dropdown in dropdowns)
                {
                    Assert.That(dropdown.captionText.alignment, Is.EqualTo(TextAlignmentOptions.MidlineRight));
                    Assert.That(dropdown.captionText.color, Is.EqualTo(actionLabel.color));
                    Assert.That(Contrast(dropdown.captionText.color, surface), Is.GreaterThanOrEqualTo(4.5f));
                }
                Assert.That(Contrast(actionLabel.color, surface), Is.GreaterThanOrEqualTo(4.5f));
            }
            finally
            {
                if (saved) PlayerPrefs.SetInt(preference, oldTheme);
                else PlayerPrefs.DeleteKey(preference);
            }
        }

        private static float Contrast(Color first, Color second)
        {
            float Luminance(Color color)
            {
                var rgb = color.linear;
                return .2126f * rgb.r + .7152f * rgb.g + .0722f * rgb.b;
            }
            float a = Luminance(first), b = Luminance(second);
            return (Mathf.Max(a, b) + .05f) / (Mathf.Min(a, b) + .05f);
        }

        [TestCase("normal")]
        [TestCase("psychologist")]
        [TestCase("client")]
        public void SettingsHasNoAccountTypePickerAndKeepsTheTherapistProfile(string role)
        {
            typeof(BackendClient).GetProperty("AccessToken").SetValue(client,"test-only");
            typeof(BackendClient).GetProperty("UserType").SetValue(client,role);
            Call("BuildHomeSettingsPage");
            var fields = Get<GameObject>("_settingsPage").transform.Find("SettingsList/Content");
            Assert.That(fields.Find("account.type_title"), Is.Null);
            var profile = fields.Find("Therapist profile");
            if (role == "client") Assert.That(profile, Is.Null);
            else Assert.That(profile.gameObject.activeSelf, Is.EqualTo(role == "psychologist"));
        }
        [Test]
        public void TrayDropdown_SavesPlacementAndRestoreDefaultsUpdatesValue()
        {
            Call("CreateSettingsPanel");
            var dropdown=Get<TMP_Dropdown>("_allowAirDropdown");
            dropdown.value=0; dropdown.value=1;
            Assert.IsTrue(ObjectPlacer.AllowObjectsInAir);
            Call("RestoreDefaultColors"); Assert.IsFalse(ObjectPlacer.AllowObjectsInAir); Assert.AreEqual(0,dropdown.value);
            var panel=Get<GameObject>("_settingsPanel");
            Assert.NotNull(panel.GetComponentsInChildren<Button>().Single(b=>b.name=="Btn_ControlsSettings"));
        }

        [Test]
        public void TrayColors_ShowSwatchesForPresetsAndSyncCustomColors()
        {
            Call("CreateSettingsPanel");
            var panel = Get<GameObject>("_settingsPanel");
            var palettes = panel.GetComponentsInChildren<TMP_Dropdown>(true)
                .Where(dropdown => dropdown.itemImage != null).ToArray();
            Assert.AreEqual(4, palettes.Length);
            foreach (var palette in palettes)
            {
                Assert.AreEqual(6, palette.options.Count);
                Assert.That(palette.options.Take(5), Has.All.Matches<TMP_Dropdown.OptionData>(
                    option => option.image != null && string.IsNullOrEmpty(option.text)));
                Assert.AreEqual(Localization.Get("settings.custom_color"), palette.options.Last().text);
                Assert.AreSame(palette.options[0].image, palette.captionImage.sprite);
            }

            var sand = palettes.Single(dropdown => dropdown.name == "Sand ColorDropdown");
            sand.value = 2;
            Assert.AreSame(sand.options[2].image, sand.captionImage.sprite);
            var custom = new Color32(10, 50, 90, 255);
            bootstrap.ApplyNetworkColor("Sand Color", custom);
            Assert.AreEqual(7, sand.options.Count);
            var sprite = sand.captionImage.sprite;
            Assert.AreEqual(custom, (Color32)sprite.texture.GetPixel((int)sprite.rect.x, 0));
            sand.value = sand.options.Count - 1;
            Assert.AreSame(sprite, sand.captionImage.sprite);
            Assert.NotNull(Get<GameObject>("_colorPickerDialog"));

            Call("RestoreDefaultColors");
            Assert.AreEqual(6, sand.options.Count);
            Assert.AreSame(sand.options[0].image, sand.captionImage.sprite);
        }
        [Test]
        public void SettingsSheet_GroupsPreferencesAndSupportAndDismissesCleanly()
        {
            Call("ShowHomeSettingsSheet");
            var sheet=Get<GameObject>("_homeSettingsSheet");
            var list = sheet.transform.Find("Box/SettingsList/Content");
            CollectionAssert.AreEqual(new[] { "settings.section_help" },
                list.Cast<Transform>().Where(row => row.name.StartsWith("settings.section_")).Select(row => row.name));
            Assert.NotNull(list.Find("sub.privacy/Btn_SettingsPrivacy"));
            Assert.NotNull(list.Find("support.regulatory_filing/Btn_GovernmentFiling"));
            Call("CloseHomeSettingsSheet"); Assert.IsNull(Get<GameObject>("_homeSettingsSheet"));
        }
        [Test]
        public void DesktopControlsOpensFromEverySettingsEntry()
        {
            foreach (var entry in new[]{"BuildHomeSettingsPage","ShowHomeSettingsSheet","CreateSettingsPanel"})
            {
                Call(entry);
                var field=entry=="BuildHomeSettingsPage"?"_settingsPage":entry=="ShowHomeSettingsSheet"?"_homeSettingsSheet":"_settingsPanel";
                var host=Get<GameObject>(field); host.SetActive(true);
                var button=host.GetComponentsInChildren<Button>().Single(b=>b.name=="Btn_ControlsSettings");
                try
                {
                    button.onClick.Invoke();
                    Assert.IsTrue(KeyboardShortcuts.IsEditing);
                    var dialog = Get<GameObject>("_clientDialog");
                    Assert.NotNull(dialog.transform.Find("Card/ControlBindings/Content/orbit/FixedBinding"));
                }
                finally { Call("CloseClientDialog"); }
                Assert.IsFalse(KeyboardShortcuts.IsEditing);
                if(host!=null) Object.DestroyImmediate(host);
                Set(field,null);
            }
        }

        [TestCase(RuntimePlatform.OSXPlayer, true)]
        [TestCase(RuntimePlatform.WindowsPlayer, true)]
        [TestCase(RuntimePlatform.IPhonePlayer, false)]
        [TestCase(RuntimePlatform.Android, false)]
        public void ControlsAvailabilityFollowsPlatform(RuntimePlatform platform, bool available)
        {
            var method = typeof(SceneBootstrapper).GetMethod("SupportsDesktopControls", BindingFlags.Static | BindingFlags.NonPublic);
            Assert.That(method.Invoke(null, new object[] { platform }), Is.EqualTo(available));
        }

        [Test]
        public void ControlsShowsFixedMouseBindingsAndOpensEditableHotkeys()
        {
            Call("ShowDesktopControls");
            try
            {
                var card = Get<GameObject>("_clientDialog").transform.Find("Card");
                var list = card.Find("ControlBindings/Content");
                Assert.AreEqual(Localization.Get("controls.mouse2_drag"), list.Find("orbit/FixedBinding").GetComponentInChildren<TMP_Text>().text);
                Assert.IsNull(list.Find("Undo"));

                var controlGroups = card.Find("ControlGroups/Content");
                var cameraIndicator = (RectTransform)controlGroups.Find("camera/TabIndicator");
                var editing = controlGroups.Find("editing");
                var editingIndicator = (RectTransform)editing.Find("TabIndicator");
                Assert.That(cameraIndicator.gameObject.activeSelf, Is.True);
                Assert.That(cameraIndicator.rect.width, Is.EqualTo(3));
                editing.GetComponent<Button>().onClick.Invoke();
                Assert.That(cameraIndicator.gameObject.activeSelf, Is.False);
                Assert.That(editingIndicator.gameObject.activeSelf, Is.True);
                var undo = list.Find("Undo/ChangeBinding").GetComponent<Button>();
                Assert.AreEqual(KeyboardShortcuts.Label(ShortcutAction.Undo), undo.GetComponentInChildren<TMP_Text>().text);
                undo.onClick.Invoke();
                Assert.NotNull(card.Find("ShortcutOverlay/Card"));

                card.Find("ShortcutOverlay/Card/dialog.cancel").GetComponent<Button>().onClick.Invoke();
                card.Find("ControlSearch").GetComponent<TMP_InputField>().text = Localization.Get("controls.mouse3_drag");
                Assert.NotNull(list.Find("pan/FixedBinding"));
                Assert.IsNull(list.Find("Undo"));
            }
            finally { Call("CloseClientDialog"); }
        }
    }
}
