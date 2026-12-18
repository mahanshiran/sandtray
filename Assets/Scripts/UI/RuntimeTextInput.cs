using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Sandplay.UI
{
    internal static class RuntimeTextInput
    {
        internal static void SetPasswordVisibility(TMP_InputField field, bool visible)
        {
            if (visible)
            {
                field.inputType = TMP_InputField.InputType.Standard;
                // The search keyboard allows spaces and punctuation without sentence capitalization.
                field.keyboardType = TouchScreenKeyboardType.Search;
            }
            else field.contentType = TMP_InputField.ContentType.Password;
            field.ForceLabelUpdate();
        }

        internal static TMP_InputField Add(RectTransform root, RectTransform viewport, TMP_Text text,
            Graphic placeholder = null)
        {
            var fieldObject = root.gameObject;
            bool wasActive = fieldObject.activeSelf;
            // TMP creates the caret on enable, so its text and viewport must already be assigned.
            if (wasActive) fieldObject.SetActive(false);
            var input = fieldObject.AddComponent<TMP_InputField>();
            input.targetGraphic = root.GetComponent<Image>();
            input.textViewport = viewport;
            input.textComponent = text;
            input.placeholder = placeholder;
            input.caretWidth = 2;
            input.shouldHideMobileInput = true;
            if (wasActive) fieldObject.SetActive(true);
            return input;
        }
    }
}
