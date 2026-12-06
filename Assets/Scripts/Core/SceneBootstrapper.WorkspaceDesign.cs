using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Sandplay.UI;

namespace Sandplay.Core
{
    public partial class SceneBootstrapper
    {
        private Color WorkspaceCard => HomeIsLight ? new Color32(255, 252, 247, 255) : HomeCard;
        private Color WorkspaceBorder => HomeIsLight ? new Color32(222, 216, 204, 255) : HomeCardBorder;
        private Color WorkspaceSelection => HomeIsLight ? new Color32(221, 232, 216, 255) : EntrySelected;
        private Color WorkspaceAccent => HomeIsLight ? new Color32(0, 95, 86, 255) : HomePrimary;
        private Color WorkspaceDanger => HomeIsLight ? new Color32(158, 49, 45, 255) : new Color32(204, 89, 81, 255);

        private bool CompactWorkspace => _safeArea != null &&
            WorkspaceLayout.Compact(((RectTransform)_safeArea.transform).rect.size);

        private float WorkspaceTouchScale => CompactWorkspace
            ? WorkspaceLayout.PhoneUnit(((RectTransform)_safeArea.transform).rect.size) : 1;

        private void StyleWorkspaceCard(Image image, Color? color = null)
        {
            image.color = color ?? WorkspaceCard;
            ApplyHomeRoundedCorners(image, 12f);
            var outline = image.GetComponent<Outline>() ?? image.gameObject.AddComponent<Outline>();
            outline.effectColor = WorkspaceBorder;
            outline.effectDistance = new Vector2(1, -1);
        }

        private void StyleWorkspaceAction(Button button, bool primary = false)
        {
            var label = button.GetComponentInChildren<TMP_Text>();
            label.fontStyle = primary ? FontStyles.Bold : FontStyles.Normal;
            label.enableAutoSizing = true;
            label.fontSizeMax = 17 * WorkspaceTouchScale;
            label.fontSizeMin = 10;
            label.color = primary ? Color.white : EntryInk;
            label.enableWordWrapping = false;
            label.overflowMode = TextOverflowModes.Ellipsis;
            label.raycastTarget = false;
            label.rectTransform.offsetMin += new Vector2(4, 0);
            label.rectTransform.offsetMax -= new Vector2(4, 0);
            var colors = button.colors;
            colors.normalColor = Color.white;
            colors.highlightedColor = new Color(.95f, .95f, .95f, 1);
            colors.selectedColor = new Color(.94f, .97f, .94f, 1);
            colors.pressedColor = new Color(.84f, .87f, .84f, 1);
            button.colors = colors;
            var surface = button.GetComponent<Image>();
            StyleWorkspaceCard(surface, primary ? WorkspaceAccent : HomeIsLight ? WorkspaceCard : HomeChromeButton);
            if (!HomeIsLight)
            {
                DarkActionStyle.ApplyTint(button);
                if (!primary) DarkActionStyle.ApplyBorder(surface);
            }
        }

        private void StyleWorkspaceTextField(TMP_InputField input)
        {
            StyleReportInput(input);
            input.textComponent.alignment = TextAlignmentOptions.MidlineLeft;
            input.textComponent.fontSize = 17;
            if (input.placeholder is TMP_Text placeholder)
            {
                placeholder.alignment = TextAlignmentOptions.MidlineLeft;
                placeholder.enableAutoSizing = false;
                placeholder.fontSize = 15;
            }
        }

        private RectTransform CreateWorkspaceFilterRow(Transform parent, string name, float x, float y, float width, float height)
        {
            var row = ClientRect(parent, name, x, y, width, height);
            var layout = row.gameObject.AddComponent<HorizontalLayoutGroup>();
            layout.childAlignment = TextAnchor.MiddleLeft;
            layout.spacing = 8;
            layout.childControlWidth = layout.childControlHeight = true;
            layout.childForceExpandWidth = layout.childForceExpandHeight = false;
            return row;
        }

        private Button CreateWorkspaceFilterChip(Transform parent, string name, string text, System.Action onClick,
            bool selected = false)
        {
            var button = CreateMenuButton(parent, name, text, Vector2.zero, Vector2.one, Color.clear);
            ConfigureWorkspaceFilterChip(button);
            var label = button.GetComponentInChildren<TMP_Text>();
            label.fontStyle = FontStyles.Bold;
            var size = button.gameObject.AddComponent<LayoutElement>();
            size.minWidth = 44;
            size.preferredWidth = Mathf.Max(52, label.GetPreferredValues(text).x + 24);
            size.preferredHeight = 32;
            StyleWorkspaceFilterChip(button, selected);
            button.onClick.AddListener(() => onClick());
            return button;
        }

        private void ConfigureWorkspaceFilterChip(Button button)
        {
            var surface = button.GetComponent<Image>();
            ApplyHomeRoundedCorners(surface, 16);
            var border = surface.GetComponent<Outline>() ?? surface.gameObject.AddComponent<Outline>();
            border.effectDistance = new Vector2(1, -1);
            var colors = button.colors;
            colors.normalColor = Color.white;
            colors.highlightedColor = new Color(.88f, .95f, .95f);
            colors.selectedColor = colors.highlightedColor;
            colors.pressedColor = new Color(.76f, .86f, .86f);
            button.colors = colors;

            var label = button.GetComponentInChildren<TMP_Text>();
            label.fontSize = 13;
            label.enableAutoSizing = true;
            label.fontSizeMin = 10;
            label.fontSizeMax = 13;
            label.enableWordWrapping = false;
            label.overflowMode = TextOverflowModes.Ellipsis;
            label.richText = false;
            label.margin = new Vector4(6, 0, 6, 0);
            label.raycastTarget = false;
        }

        private void StyleWorkspaceFilterChip(Button button, bool selected)
        {
            if (button == null) return;
            var surface = button.GetComponent<Image>();
            surface.color = selected
                ? Color.Lerp(WorkspaceCard, WorkspaceAccent, HomeIsLight ? .12f : .43f)
                : WorkspaceCard;
            var outlineColor = HomeIsLight ? WorkspaceBorder : Color.Lerp(WorkspaceBorder, DarkActionStyle.Border, .45f);
            surface.GetComponent<Outline>().effectColor = selected
                ? Color.Lerp(WorkspaceAccent, HomeIsLight ? WorkspaceBorder : EntryInk, HomeIsLight ? .43f : .18f)
                : outlineColor;
            var label = button.GetComponentInChildren<TMP_Text>();
            label.color = selected ? EntryInk : HomeMuted;
            label.fontStyle = selected ? FontStyles.Bold : FontStyles.Normal;
        }

        private Button WorkspaceSettings(Transform parent)
        {
            var button = ClientButton(parent, "", 0, 0, 0, 0, () => ShowHomeSection("settings"));
            button.name = "WorkspaceSettings";
            StyleWorkspaceAction(button);
            AddHomeIconGraphic(button.transform, "settings", new Vector2(.22f, .22f), new Vector2(.78f, .78f), EntryInk);
            return button;
        }

        private void PlaceWorkspaceDialog(RectTransform card, float width, float height, bool fullPage = false,
            bool centerOnPhone = false)
        {
            var available = ((RectTransform)card.parent).rect.size;
            if (!WorkspaceLayout.Compact(available) || centerOnPhone)
            {
                card.anchorMin = card.anchorMax = new Vector2(.5f, .5f);
                card.pivot = new Vector2(.5f, .5f);
                card.anchoredPosition = Vector2.zero;
                card.sizeDelta = new Vector2(Mathf.Max(0, Mathf.Min(width, available.x - 32)),
                    Mathf.Max(0, Mathf.Min(height, available.y - 32)));
                return;
            }
            float usable = Mathf.Max(0, available.y - 12);
            WorkspaceLayout.BottomSheet(card, fullPage ? usable : Mathf.Min(height, usable));
            var handle = ClientRect(card, "SheetHandle", .5f, 1, 0, 0);
            handle.sizeDelta = new Vector2(42, 4);
            handle.anchoredPosition = new Vector2(0, -9);
            var image = handle.gameObject.AddComponent<Image>();
            image.color = WorkspaceBorder;
            image.raycastTarget = false;
            ApplyHomeRoundedCorners(image, 5);
        }
    }
}
