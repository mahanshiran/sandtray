using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Sandplay.UI
{
    // Keep the Button's normal navigation and click handling. Unity's ColorTint
    // multiplies the Image color, so it cannot turn a teal surface neutral by itself.
    public sealed class SandtrayActionButton : Button
    {
        internal static readonly Color LightEdge = new Color32(73, 133, 125, 255);
        internal static readonly Color DarkEdge = new Color32(101, 151, 156, 255);
        internal static Color Fill(bool light) => light ? new Color32(219, 239, 233, 255) : new Color32(36, 71, 77, 255);
        internal static Color Ink(bool light) => light ? new Color32(13, 78, 71, 255) : new Color32(226, 247, 240, 255);
        internal static Color Primary(bool light) => light ? new Color32(12, 101, 91, 255) : new Color32(20, 109, 100, 255);

        private bool themed, lightTheme, muted;
        private TMP_Text caption;
        private Outline edge;
        private Color enabledFill, enabledInk, enabledEdge;
        private Color InactiveFill => lightTheme ? new Color32(225, 229, 228, 255) : new Color32(52, 61, 65, 255);
        private Color InactiveInk => lightTheme ? new Color32(84, 97, 99, 255) : new Color32(180, 191, 194, 255);

        internal static void ApplyTint(Selectable control)
        {
            var tint = ColorBlock.defaultColorBlock;
            tint.highlightedColor = new Color(.90f, .96f, .94f);
            tint.selectedColor = new Color(.84f, .93f, .91f);
            tint.pressedColor = new Color(.70f, .83f, .80f);
            tint.disabledColor = new Color(.66f, .70f, .70f, .42f);
            tint.fadeDuration = .09f;
            control.colors = tint;
        }

        internal static void Style(Button button, bool light, bool primary)
        {
            var action = button as SandtrayActionButton;
            if (action != null) action.RestoreColors();
            var surface = button.image;
            var label = button.GetComponentInChildren<TMP_Text>(true);
            var outline = surface.GetComponent<Outline>() ?? surface.gameObject.AddComponent<Outline>();
            surface.color = primary ? Primary(light) : Fill(light);
            if (label != null)
            {
                label.color = primary ? Color.white : Ink(light);
                label.fontStyle |= FontStyles.Bold;
            }
            outline.effectColor = primary ? surface.color : light ? LightEdge : DarkEdge;
            outline.effectDistance = new Vector2(1, -1);
            outline.enabled = true;
            if (action != null)
            {
                action.caption = label;
                action.edge = outline;
                action.lightTheme = light;
                action.themed = true;
            }
            ApplyTint(button);
            if (action != null) action.DoStateTransition(action.currentSelectionState, true);
        }

        protected override void DoStateTransition(SelectionState state, bool instant)
        {
            if (themed && state == SelectionState.Disabled && transition == Transition.ColorTint && image != null && image.color.a > 0)
            {
                if (!muted)
                {
                    enabledFill = image.color;
                    if (caption != null) enabledInk = caption.color;
                    if (edge != null) enabledEdge = edge.effectColor;
                    muted = true;
                }
                image.color = InactiveFill;
                if (caption != null) caption.color = InactiveInk;
                if (edge != null) edge.effectColor = InactiveFill;
                targetGraphic.CrossFadeColor(Color.white, 0, true, true);
                return;
            }
            RestoreColors();
            base.DoStateTransition(state, instant);
        }

        private void RestoreColors()
        {
            if (!muted) return;
            muted = false;
            if (image != null && image.color == InactiveFill) image.color = enabledFill;
            if (caption != null && caption.color == InactiveInk) caption.color = enabledInk;
            if (edge != null && edge.effectColor == InactiveFill) edge.effectColor = enabledEdge;
        }
    }
}
