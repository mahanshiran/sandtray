using Sandplay.Core;
using TMPro;
using UnityEngine;

namespace Sandplay.UI
{
    public partial class LoginScreen
    {
        private GameObject _wechatSignup;

        private void ShowWeChatSignup()
        {
            if (this == null || _wechatSignup != null) return;
            var font = GetFont();
            var overlay = MakePanel("WeChatSignup", transform, Vector2.zero, Vector2.one, new Color(0, 0, 0, .72f));
            _wechatSignup = overlay;
            var card = MakePanel("Card", overlay.transform, new Vector2(.5f, .5f), new Vector2(.5f, .5f), Surface);
            var rect = card.GetComponent<RectTransform>();
            rect.sizeDelta = new Vector2(480, 455);
            ScaleCardToFit(rect, ((RectTransform)transform).rect.size);
            AddRoundedBorder(card, Border);

            MakeText("Title", card.transform, font, Copy("Verify your email", "验证邮箱"), 25, FontStyles.Bold, Ink,
                new Vector2(.07f, .84f), new Vector2(.92f, .96f));
            MakeText("Help", card.transform, font, Copy("Verify an email to create your Mainland China account.",
                "验证邮箱后即可创建中国内地账户。"), 15, FontStyles.Normal, Muted,
                new Vector2(.07f, .72f), new Vector2(.92f, .84f));
            var email = MakeInputField("Email", card.transform, font, Copy("Email address", "邮箱地址"), false,
                new Vector2(.07f, .59f), new Vector2(.92f, .70f));
            email.contentType = TMP_InputField.ContentType.EmailAddress;
            email.characterLimit = 254;
            var code = MakeInputField("Code", card.transform, font, Copy("Six-digit code", "六位验证码"), false,
                new Vector2(.07f, .44f), new Vector2(.92f, .55f));
            code.contentType = TMP_InputField.ContentType.IntegerNumber;
            code.characterLimit = 6;
            var status = MakeText("Status", card.transform, font, "", 15, FontStyles.Normal, Ink,
                new Vector2(.07f, .28f), new Vector2(.92f, .43f));
            var send = MakeButton("Send", card.transform, Copy("Send code", "发送验证码"), font, Primary,
                new Vector2(.07f, .15f), new Vector2(.47f, .26f));
            var verify = MakeButton("Verify", card.transform, Copy("Verify email", "验证邮箱"), font, Primary,
                new Vector2(.52f, .15f), new Vector2(.92f, .26f));
            var cancel = MakeButton("Cancel", card.transform, Copy("Cancel", "取消"), font, Field,
                new Vector2(.07f, .02f), new Vector2(.92f, .12f));
            cancel.GetComponentInChildren<TMP_Text>().color = Ink;

            bool sent = false;
            bool busy = false;
            var resend = CodeResendButton.Attach(send, System.Guid.NewGuid().ToString("N"), () => !busy);
            code.characterValidation = TMP_InputField.CharacterValidation.Digit;
            bool Current() => this != null && overlay != null && _wechatSignup == overlay;
            void RefreshControls()
            {
                email.interactable = !busy && !sent;
                code.interactable = !busy && sent;
                resend.Refresh();
                verify.interactable = !busy && sent;
            }
            void Cancel()
            {
                if (!Current()) return;
                CloseWeChatSignup();
                BackendClient.Instance.CancelSocialLogin();
                OnLoginError(AuthText("social.cancelled"));
            }
            void Submit(bool sendCode)
            {
                if (busy) return;
                if (string.IsNullOrWhiteSpace(email.text) || (!sendCode && code.text.Length != 6))
                {
                    status.text = sendCode ? Copy("Enter an email address.", "请输入邮箱地址。") : Copy("Enter the six-digit code.", "请输入六位验证码。");
                    return;
                }
                busy = true;
                RefreshControls();
                BackendClient.Instance.SubmitWeChatSignup(email.text.Trim(), code.text, sendCode, result =>
                {
                    if (!Current()) return;
                    sent = result.status == "code";
                    if (sent && sendCode) resend.Sent();
                    busy = result.status == "complete" || result.status == "failed";
                    status.text = result.message;
                    RefreshControls();
                }, error =>
                {
                    if (!Current()) return;
                    status.text = error;
                    busy = false;
                    RefreshControls();
                });
            }

            overlay.AddComponent<KeyboardFocusScope>().Configure(true, Cancel);
            cancel.onClick.AddListener(Cancel);
            send.onClick.AddListener(() => Submit(true));
            verify.onClick.AddListener(() => Submit(false));
            RefreshControls();
        }

        private void CloseWeChatSignup()
        {
            if (_wechatSignup == null) return;
            _wechatSignup.SetActive(false);
            Destroy(_wechatSignup);
            _wechatSignup = null;
        }
    }
}
