using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using TMPro;
using Sandplay.Core;
namespace Sandplay.UI
{
    public partial class LoginScreen
    {
        Button _forgotPassword;
        GameObject _emailFlow;
        readonly Dictionary<(bool reset, string address), DateTime> _resendAfter = new();
        string _registeredAddress, _registeredRegion;

        static (bool, string) EmailCodeKey(bool reset, string address) =>
            (reset, address.Trim().ToLowerInvariant());

        private void OnRegistrationCreated(string email)
        {
            if (this == null) return;
            _emailBusy = false; SetSocialBusy(false);
            _registeredAddress = email;
            _registeredRegion = _signupRegion;
            _resendAfter[EmailCodeKey(false, email)] = DateTime.UtcNow.AddSeconds(60);
            _emailField.text = email;
            ShowEmailFlow(false);
        }

        private void CompleteEmailVerification(string email, System.Action close)
        {
            string verifiedEmail = email?.Trim() ?? "";
            string password = string.Equals(verifiedEmail, _pendingRegistrationEmail,
                System.StringComparison.OrdinalIgnoreCase) ? _pendingRegistrationPassword : null;

            _emailField.text = verifiedEmail;
            _passwordField.text = "";
            close();
            _isRegisterMode = false;
            RefreshSocialProviders();

            if (string.IsNullOrEmpty(password))
            {
                SetStatus(FriendsClient.Text("Email verified. Sign in with your password.",
                    "邮箱已验证，请使用密码登录。"), false);
                return;
            }

            _emailBusy = true;
            _submitBtn.interactable = false;
            _toggleModeBtn.interactable = false;
            _googleBtn.interactable = false;
            _appleBtn.interactable = false;
            _wechatBtn.interactable = false;
            if (_forgotPassword != null) _forgotPassword.interactable = false;
            SetStatus(FriendsClient.Text("Email verified. Signing you in…", "邮箱已验证，正在登录…"), false);
            SignInWithEmail(verifiedEmail, password, verified: true);
        }

        private void SignInWithEmail(string email, string password, bool verified)
        {
            ClearPendingRegistrationCredentials();
            BackendClient.Instance.Login(email, password, OnLoginSuccess, error =>
            {
                if (this == null) return;
                OnLoginError(verified ? Copy("Email verified. ", "邮箱已验证。") + error : error);
                if (!verified && !IsClientEntry && error != null && error.Contains("Verify your email"))
                {
                    _pendingRegistrationEmail = email;
                    _pendingRegistrationPassword = password;
                    _emailField.text = email;
                    ShowEmailFlow(false);
                }
            }, confirm =>
            {
                if (this != null) ShowAccountSwitch(email, verified, confirm);
            }, verified && string.Equals(email, _registeredAddress, StringComparison.OrdinalIgnoreCase) ? _registeredRegion : null);
        }

        private void ShowAccountSwitch(string email, bool verified, Action confirm)
        {
            var font = GetFont();
            var overlay = MakePanel("AccountSwitch", transform, Vector2.zero, Vector2.one, new Color(0, 0, 0, .72f));
            var center = new Vector2(.5f, .5f);
            var card = MakePanel("Card", overlay.transform, center, center, Surface);
            var rect = card.GetComponent<RectTransform>();
            rect.sizeDelta = new Vector2(500, 260);
            ScaleCardToFit(rect, ((RectTransform)transform).rect.size);
            AddRoundedBorder(card, Border);
            MakeText("Title", card.transform, font, verified ? Copy("Email verified", "邮箱已验证") : Copy("Switch accounts?", "切换账户？"),
                24, FontStyles.Bold, Ink, new Vector2(.06f, .72f), new Vector2(.94f, .94f));
            var body = MakeText("Account", card.transform, font,
                string.Format(Copy("This device has another account. Sign out of that account and continue as {0}?",
                    "此设备上已有其他账户。要退出当前账户并以 {0} 登录吗？"), email),
                17, FontStyles.Normal, Ink, new Vector2(.06f, .31f), new Vector2(.94f, .72f));
            body.richText = false;
            bool closed = false;
            void Close(bool proceed)
            {
                if (closed) return;
                closed = true;
                overlay.SetActive(false);
                if (Application.isPlaying) Destroy(overlay); else DestroyImmediate(overlay);
                if (proceed) { confirm(); return; }
                _emailBusy = false;
                _passwordField.text = "";
                SetSocialBusy(false);
                SetStatus(Copy("Your current account is still selected.", "已保留当前账户。"), false);
            }
            overlay.AddComponent<KeyboardFocusScope>().Configure(true, () => Close(false));
            var cancel = MakeButton("Cancel", card.transform, AuthText("dialog.cancel"), font, Field,
                new Vector2(.06f, .07f), new Vector2(.47f, .27f));
            cancel.GetComponentInChildren<TMP_Text>().color = Ink;
            cancel.onClick.AddListener(() => Close(false));
            MakeButton("Switch", card.transform, Copy("Switch account", "切换账户"), font, Primary,
                new Vector2(.50f, .07f), new Vector2(.94f, .27f)).onClick.AddListener(() => Close(true));
        }

        private void ShowEmailFlow(bool reset)
        {
            if (_emailFlow != null) return;
            var font = GetFont();
            var overlay = MakePanel("EmailSecurity", transform, Vector2.zero, Vector2.one, new Color(0,0,0,.72f));
            _emailFlow = overlay;
            var card = MakePanel("Card", overlay.transform, new Vector2(.5f,.5f), new Vector2(.5f,.5f), Surface);
            var rt = card.GetComponent<RectTransform>(); rt.sizeDelta = new Vector2(520, reset ? 620 : 470);
            var size = ((RectTransform)transform).rect.size;
            rt.localScale = Vector3.one * Mathf.Min(1, (size.x-24)/520, (size.y-24)/rt.sizeDelta.y);
            AddRoundedBorder(card, Border);
            string T(string en,string zh) => FriendsClient.Text(en,zh);
            MakeText("Title",card.transform,font,reset ? T("Reset password","重置密码"):T("Verify email","验证邮箱"),24,FontStyles.Bold,Ink,new Vector2(.07f,.87f),new Vector2(.85f,.97f));
            MakeText("Help",card.transform,font,T("Enter the six-digit code from your latest email. It expires in 10 minutes.","请输入最新邮件中的六位验证码，有效期为 10 分钟。"),14,FontStyles.Normal,Muted,new Vector2(.07f,.75f),new Vector2(.93f,.86f));
            TMP_InputField Input(string title,float y,bool password=false)
            {
                MakeText(title,card.transform,font,title,13,FontStyles.Normal,Muted,new Vector2(.07f,y+.075f),new Vector2(.93f,y+.12f));
                return MakeInputField(title,card.transform,font,"",password,new Vector2(.07f,y),new Vector2(.93f,y+.075f));
            }
            var email=Input(T("Email","邮箱"),.63f);email.contentType=TMP_InputField.ContentType.EmailAddress;email.characterLimit=254;email.text=_emailField.text;
            var code=Input(T("Verification code","验证码"),.48f);code.characterLimit=6;code.contentType=TMP_InputField.ContentType.IntegerNumber;code.characterValidation=TMP_InputField.CharacterValidation.Digit;
            TMP_InputField passwordField=null, confirmField=null;
            if(reset){passwordField=Input(T("New password","新密码"),.34f,true);confirmField=Input(T("Confirm password","确认密码"),.20f,true);passwordField.characterLimit=confirmField.characterLimit=128;}
            var status=MakeText("Status",card.transform,font,"",13,FontStyles.Normal,Muted,new Vector2(.07f,reset ? .10f:.25f),new Vector2(.93f,reset ? .19f:.36f));
            bool busy=false;
            string RegistrationRegion() => !reset && string.Equals(email.text.Trim(), _registeredAddress, StringComparison.OrdinalIgnoreCase)
                ? _registeredRegion : null;
            bool Current()=>this!=null && overlay!=null && _emailFlow==overlay;
            void Close(){if(!Current())return;_emailFlow=null;overlay.SetActive(false);if(Application.isPlaying)Destroy(overlay);else DestroyImmediate(overlay);}
            overlay.AddComponent<KeyboardFocusScope>().Configure(true,Close);
            var secondaryFill = IsLightTheme ? new Color(.83f,.91f,.90f,1f) : DarkActionStyle.Fill;
            var secondaryText = IsLightTheme ? new Color(.02f,.24f,.25f,1f) : Ink;
            var close=MakeButton("Close",card.transform,"×",font,secondaryFill,new Vector2(.87f,.89f),new Vector2(.96f,.97f));
            close.GetComponentInChildren<TextMeshProUGUI>().color=secondaryText;
            close.onClick.AddListener(Close);
            var send=MakeButton("SendCode",card.transform,T("Send code","发送验证码"),font,secondaryFill,new Vector2(.07f,reset ? .015f:.11f),new Vector2(.47f,reset ? .09f:.22f));
            send.GetComponentInChildren<TextMeshProUGUI>().color=secondaryText;
            if (IsLightTheme) AddRoundedBorder(send.gameObject, new Color(.38f,.61f,.60f,1f));
            else
            {
                DarkActionStyle.ApplyBorder(close.image);
                DarkActionStyle.ApplyBorder(send.image);
            }
            var finish=MakeButton("Confirm",card.transform,reset ? T("Reset password","重置密码"):T("Verify","验证"),font,Primary,new Vector2(.53f,reset ? .015f:.11f),new Vector2(.93f,reset ? .09f:.22f));
            var sendLabel = send.GetComponentInChildren<TMP_Text>();
            int RefreshSend()
            {
                bool requested = _resendAfter.TryGetValue(EmailCodeKey(reset, email.text), out var until);
                int seconds = requested ? Math.Max(0, (int)Math.Ceiling((until - DateTime.UtcNow).TotalSeconds)) : 0;
                send.interactable = !busy && seconds == 0 && !string.IsNullOrWhiteSpace(email.text);
                sendLabel.text = seconds > 0 ? string.Format(T("Resend in {0}s", "{0} 秒后重发"), seconds)
                    : requested ? T("Resend code","重新发送") : T("Send code","发送验证码");
                return seconds;
            }
            IEnumerator UpdateCountdown()
            {
                while (Current())
                {
                    RefreshSend();
                    yield return new WaitForSecondsRealtime(1);
                }
            }
            void Pending(bool value)
            {
                busy=value; finish.interactable=!value; email.interactable=code.interactable=!value;
                if(reset)passwordField.interactable=confirmField.interactable=!value;
                RefreshSend();
            }
            email.onValueChanged.AddListener(_ => { code.text=""; status.text=""; RefreshSend(); });
            if (RegistrationRegion() != null)
                status.text = T("Check your inbox and spam folder for your verification email.","请到收件箱和垃圾邮件文件夹查看验证邮件。");
            RefreshSend();
            if (Application.isPlaying) StartCoroutine(UpdateCountdown());
            send.onClick.AddListener(()=>
            {
                if(busy || RefreshSend() > 0 || !send.interactable)return;
                Pending(true);status.text=T("Requesting code…","正在获取验证码…");
                BackendClient.Instance.EmailAuth(reset ? "password-reset/request":"email-verification/request",new BackendClient.EmailAuthData{email=email.text.Trim()},false,
                    message=>{if(!Current())return;_resendAfter[EmailCodeKey(reset,email.text)]=DateTime.UtcNow.AddSeconds(60);code.text="";Pending(false);status.text=T("If eligible, a code was sent. Check your inbox and spam folder.","如果账号符合条件，验证码已发送，请检查收件箱和垃圾邮件。");},
                    error=>{if(Current()){Pending(false);status.text=error;}}, RegistrationRegion());
            });
            finish.onClick.AddListener(()=>
            {
                if(busy)return;
                if(reset && (passwordField.text.Length==0 || passwordField.text!=confirmField.text)){status.text=T("Passwords must match.","两次输入的密码必须一致。");return;}
                if(code.text.Length != 6){status.text=T("Enter the six-digit code.","请输入六位验证码。");return;}
                Pending(true);status.text=T("Checking…","正在验证…");
                BackendClient.Instance.EmailAuth(reset ? "password-reset/confirm":"email-verification/confirm",new BackendClient.EmailAuthData{email=email.text.Trim(),code=code.text.Trim(),new_password=passwordField?.text??""},false,
                    message=>
                    {
                        if(!Current())return;
                        if(reset)
                        {
                            ClearPendingRegistrationCredentials();
                            _emailField.text=email.text.Trim();_passwordField.text="";Close();_isRegisterMode=false;RefreshSocialProviders();
                            SetStatus(T("Done. Sign in with your password.","已完成，请使用密码登录。"),false);
                        }
                        else CompleteEmailVerification(email.text,Close);
                    },
                    error=>{if(Current()){Pending(false);status.text=error;}}, RegistrationRegion());
            });
        }
    }
}
