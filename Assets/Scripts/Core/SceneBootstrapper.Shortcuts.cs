using System;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Sandplay.UI;

namespace Sandplay.Core
{
    public partial class SceneBootstrapper
    {
        private static readonly (string Name, (string Action, string Binding)[] Fixed, ShortcutAction[] Editable)[] ControlGroups =
        {
            ("camera", new[] {
                ("orbit", "controls.mouse2_drag"), ("orbit_horizontal", "A / D"),
                ("pan", "controls.mouse3_drag"), ("zoom", "controls.wheel"), ("zoom_in_out", "W / S"),
                ("focus_object", "controls.mouse1_double"), ("view_cube", "controls.mouse1"),
            }, Array.Empty<ShortcutAction>()),
            ("objects", new[] {
                ("select", "controls.mouse1"), ("move", "controls.mouse1_drag"),
                ("box_select", "controls.mouse1_drag"), ("toggle_selection", "controls.shift_mouse1"),
                ("add_box", "controls.shift_mouse1_drag"), ("transform_handles", "controls.mouse1_drag"),
                ("fine_adjust", "Shift"),
                ("cancel_transform", "Esc"),
            }, new[] { ShortcutAction.Raise, ShortcutAction.Lower, ShortcutAction.RotateLeft,
                ShortcutAction.RotateRight, ShortcutAction.Enlarge, ShortcutAction.Shrink }),
            ("editing", Array.Empty<(string, string)>(), new[] { ShortcutAction.Undo, ShortcutAction.Redo,
                ShortcutAction.Copy, ShortcutAction.Paste, ShortcutAction.Duplicate, ShortcutAction.Delete }),
            ("tools", new[] {
                ("sand_stroke", "controls.mouse1_drag"), ("place_catalog", "controls.mouse1_drag"),
                ("scale_catalog", "controls.wheel"), ("cancel_catalog", "Esc"),
            }, Array.Empty<ShortcutAction>()),
            ("walk", new[] {
                ("walk_move", "W / A / S / D"), ("walk_look", "controls.mouse_move"),
                ("walk_jump", "Space"), ("walk_exit", "Esc"),
            }, Array.Empty<ShortcutAction>()),
            ("navigation", new[] {
                ("focus_next", "Tab"), ("focus_previous", "Shift + Tab"),
                ("focus_direction", "controls.arrow_keys"), ("activate_focused", "Enter / Space"),
                ("focus_first_last", "Home / End"), ("scroll_page", "Page Up / Page Down"),
                ("board_search", "controls.primary_f"), ("new_board", "controls.primary_n"),
                ("close_menu", "Esc"),
            }, Array.Empty<ShortcutAction>()),
        };

        private static bool SupportsDesktopControls(RuntimePlatform platform) =>
            platform == RuntimePlatform.OSXPlayer || platform == RuntimePlatform.WindowsPlayer ||
            platform == RuntimePlatform.OSXEditor || platform == RuntimePlatform.WindowsEditor;

        private void ShowDesktopControls()
        {
            if (!SupportsDesktopControls(Application.platform)) return;
            var box = WorkspaceDialog(Localization.Get("controls.title"), 910, 700, fullPage: true);
            RaiseAboveSandboxToolbar(_clientDialog);
            var session = _clientDialog.AddComponent<ShortcutKeyCapture>();
            session.BeginSession();
            WorkspaceLayout.Top(box.GetComponentInChildren<TMP_Text>().transform, 0, 1, 12, 40, 20, 60);
            WorkspaceLayout.Top(box.Find("Close"), 1, 1, 10, 44, -56, 10);
            var legend = ClientText(box, Localization.Get("controls.mouse_legend"), 15, 0, 0, 1, 1, HomeMuted);
            WorkspaceLayout.Top(legend.transform, 0, 1, 53, 28, 20, 20);

            var search = ClientInput(box, "", Localization.Get("shortcuts.search"), 0, 0, 1, 1, 80);
            search.name = "ControlSearch";
            WorkspaceLayout.Top(search.transform, 0, 1, 90, 40, 20, 165);
            var resetAll = WorkspaceAction(box, Localization.Get("controls.restore"), null);
            resetAll.name = "RestoreControlDefaults";
            WorkspaceLayout.Top(resetAll.transform, 1, 1, 90, 40, -155, 20);

            var groups = ClientScroll(box, "ControlGroups", 0, 0, 1, 1);
            WorkspaceLayout.Body(groups.parent, 0, .25f, 142, 46, 20, 4);
            groups.GetComponent<VerticalLayoutGroup>().padding = new RectOffset(6, 8, 8, 8);
            var list = ClientScroll(box, "ControlBindings", 0, 0, 1, 1);
            WorkspaceLayout.Body(list.parent, .25f, 1, 142, 46, 6, 20);
            var status = ClientText(box, Localization.Get("controls.edit_hint"), 15, 0, 0, 1, 1, HomeMuted);
            status.name = "ControlStatus";
            WorkspaceLayout.Bottom(status.transform, 0, 1, 9, 29, 20, 20);
            var groupButtons = new Button[ControlGroups.Length];
            int selectedGroup = 0;
            for (int index = 0; index < ControlGroups.Length; index++)
            {
                int group = index;
                var button = ClientButton(groups, "controls.group." + ControlGroups[index].Name, 0, 0, 1, 0, () =>
                {
                    selectedGroup = group;
                    search.SetTextWithoutNotify("");
                    Populate("");
                });
                button.name = ControlGroups[index].Name;
                button.gameObject.AddComponent<LayoutElement>().preferredHeight = 42;
                button.GetComponentInChildren<TMP_Text>().alignment = TextAlignmentOptions.MidlineLeft;
                groupButtons[index] = button;
            }
            _clientDialog.GetComponent<KeyboardFocusScope>().Configure(true, CloseClientDialog, () =>
            {
                search.Select();
                search.ActivateInputField();
            });

            void Populate(string query, bool resetScroll = true)
            {
                var scroll = list.parent.GetComponent<ScrollRect>();
                float position = resetScroll ? 1 : scroll.verticalNormalizedPosition;
                scroll.StopMovement();
                ClearClientChildren(list);
                query = query?.Trim() ?? "";
                bool searching = query.Length > 0;
                for (int index = 0; index < ControlGroups.Length; index++)
                {
                    var group = ControlGroups[index];
                    bool selected = !searching && index == selectedGroup;
                    StyleContentTab(groupButtons[index], selected, vertical: true);
                    if (!selected && !searching) continue;

                    string groupName = Localization.Get("controls.group." + group.Name);
                    bool heading = false;
                    Transform AddRow(string id, string name)
                    {
                        if (!heading)
                        {
                            AddSettingsSection(list, "controls.group." + group.Name);
                            heading = true;
                        }
                        var row = ClientRow(list, id, 48);
                        var label = ClientText(row, name, 16, 0, 0, 1, 1, EntryInk);
                        WorkspaceLayout.Top(label.transform, 0, .57f, 3, 42, 12, 5);
                        return row;
                    }
                    bool Match(string name, string binding) => !searching || (groupName + " " + name + " " + binding)
                        .IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0;

                    foreach (var (id, keys) in group.Fixed)
                    {
                        string name = Localization.Get("controls.action." + id);
                        string binding = keys == "controls.primary_f" ? KeyboardShortcuts.Label(new ShortcutBinding(KeyCode.F, true)) :
                            keys == "controls.primary_n" ? KeyboardShortcuts.Label(new ShortcutBinding(KeyCode.N, true)) : Localization.Get(keys);
                        if (!Match(name, binding)) continue;

                        var row = AddRow(id, name);
                        var keycap = ClientRect(row, "FixedBinding", 0, 0, 1, 1);
                        WorkspaceLayout.Top(keycap, .57f, 1, 8, 32, 0, 8);
                        var face = keycap.gameObject.AddComponent<Image>();
                        face.color = HomeChromeButton;
                        face.raycastTarget = false;
                        ApplyHomeRoundedCorners(face, 7f);
                        var label = ClientText(keycap, binding, 14, .025f, 0, .95f, 1, HomeText);
                        label.alignment = TextAlignmentOptions.Center;
                        label.enableWordWrapping = false;
                    }
                    foreach (var action in group.Editable)
                    {
                        string name = Localization.Get("shortcuts.action." + action);
                        bool custom = KeyboardShortcuts.Map.IsCustom(action);
                        string binding = KeyboardShortcuts.Label(action);
                        if (action == ShortcutAction.Delete && !custom) binding += " / Backspace";
                        if (!Match(name, binding)) continue;

                        var row = AddRow(action.ToString(), name);
                        var change = WorkspaceAction(row, binding, () => ShowShortcutRecorder(box, session, action, Saved));
                        change.name = "ChangeBinding";
                        change.GetComponentInChildren<TMP_Text>().color = SettingsValueColor;
                        WorkspaceLayout.Top(change.transform, .57f, 1, 6, 36, 0, custom ? 74 : 8);
                        if (!custom) continue;
                        var restore = WorkspaceAction(row, Localization.Get("shortcuts.reset"), () =>
                        {
                            if (KeyboardShortcuts.TrySave(action, ShortcutMap.Default(action), out var error)) Saved();
                            else status.text = ShortcutError(error);
                        });
                        restore.name = "RestoreBinding";
                        WorkspaceLayout.Top(restore.transform, 1, 1, 6, 36, -69, 8);
                    }
                }
                if (list.childCount == 0)
                    ClientText(ClientRow(list, "Empty", 60), Localization.Get("controls.empty"), 15, .03f, .1f, .94f, .8f, HomeMuted);
                resetAll.interactable = ShortcutMap.Actions.Any(KeyboardShortcuts.Map.IsCustom);
                LayoutRebuilder.ForceRebuildLayoutImmediate((RectTransform)list);
                scroll.verticalNormalizedPosition = position;
            }

            void Saved()
            {
                Populate(search.text, resetScroll: false);
                status.text = Localization.Get("shortcuts.saved");
            }

            void ConfirmReset()
            {
                var overlay = ShortcutOverlay(box, out var card, 460, 280);
                void Close() => DestroyShortcutOverlay(overlay);
                overlay.AddComponent<KeyboardFocusScope>().Configure(true, Close);
                ClientText(card, Localization.Get("shortcuts.reset_confirm"), 18, .07f, .43f, .86f, .45f, HomeText);
                ClientButton(card, "dialog.cancel", .07f, .10f, .40f, .20f, Close);
                ClientButton(card, "controls.restore", .53f, .10f, .40f, .20f, () =>
                {
                    Close();
                    if (KeyboardShortcuts.ResetAll()) Saved();
                    else status.text = Localization.Get("shortcuts.save_error");
                }, true);
            }

            resetAll.onClick.AddListener(ConfirmReset);
            search.onValueChanged.AddListener(query => Populate(query));
            Populate("");
        }

        private string ShortcutError(string error) => error != null && error.StartsWith("shortcuts.action.")
            ? Localization.Get("shortcuts.conflict", Localization.Get(error)) : Localization.Get(error ?? "shortcuts.save_error");

        private GameObject ShortcutOverlay(Transform parent, out RectTransform card, float width, float height)
        {
            var overlay = ClientRect(parent, "ShortcutOverlay", 0, 0, 1, 1);
            overlay.gameObject.AddComponent<Image>().color = new Color(0, 0, 0, HomeIsLight ? .42f : .72f);
            Sandplay.UI.DialogBackdrop.Apply(overlay.gameObject.GetComponent<Image>());
            card = ClientRect(overlay, "Card", .5f, .5f, 0, 0);
            var size = ((RectTransform)parent).rect.size;
            card.sizeDelta = new Vector2(Mathf.Min(width, size.x - 24), Mathf.Min(height, size.y - 24));
            card.gameObject.AddComponent<Image>().color = HomeCard;
            var outline = card.gameObject.AddComponent<Outline>();
            outline.effectColor = HomeCardBorder;
            outline.effectDistance = new Vector2(1,-1);
            return overlay.gameObject;
        }
        private void DestroyShortcutOverlay(GameObject overlay)
        {
            overlay.SetActive(false);
            if (Application.isPlaying) Destroy(overlay); else DestroyImmediate(overlay);
        }
        private void ShowShortcutRecorder(Transform parent, ShortcutKeyCapture session, ShortcutAction action, Action saved)
        {
            var overlay = ShortcutOverlay(parent, out var card, 530, 420);
            overlay.AddComponent<KeyboardFocusScope>().Configure(true);
            var draft = KeyboardShortcuts.Map.Get(action);
            ClientText(card, Localization.Get("shortcuts.action." + action), 22, .07f, .82f, .86f, .11f, HomeText);
            ClientText(card, Localization.Get("shortcuts.press"), 13, .07f, .64f, .86f, .15f, HomeMuted);
            var preview = ClientText(card, KeyboardShortcuts.Label(draft), 27, .07f, .44f, .86f, .17f, HomeText);
            preview.alignment = TextAlignmentOptions.Center;
            var errorText = ClientText(card, "", 13, .07f, .24f, .86f, .17f, new Color(1, .72f, .5f));
            void Close() { session.StopListening(); DestroyShortcutOverlay(overlay); }
            var save = ClientButton(card, "shortcuts.save", .69f, .07f, .24f, .12f, () =>
            {
                if (KeyboardShortcuts.TrySave(action, draft, out var error)) { Close(); saved(); }
                else errorText.text = ShortcutError(error);
            }, true);
            void SetDraft(ShortcutBinding candidate)
            {
                candidate.key = ShortcutMap.Canonical(candidate.key);
                if (ShortcutMap.IsTransform(action)) candidate.shift = false;
                draft = candidate;
                preview.text = KeyboardShortcuts.Label(candidate);
                bool valid = KeyboardShortcuts.Map.CanSet(action, candidate, out var error);
                save.interactable = valid;
                errorText.text = valid ? (ShortcutMap.IsTransform(action) ? Localization.Get("shortcuts.fine") : "") : ShortcutError(error);
            }
            ClientButton(card, "dialog.cancel", .07f, .07f, .27f, .12f, Close);
            ClientButton(card, "shortcuts.unassign", .37f, .07f, .29f, .12f, () => SetDraft(new ShortcutBinding(KeyCode.None)));
            // Search loses focus before recording so key presses do not alter the search text.
            UnityEngine.EventSystems.EventSystem.current?.SetSelectedGameObject(null);
            session.Listen(SetDraft, Close);
            SetDraft(draft);
        }
    }
}
