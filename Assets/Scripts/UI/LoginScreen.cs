using UnityEngine;
using UnityEngine.UI;
using TMPro;
using Sandplay.Core;

namespace Sandplay.UI
{
    /// <summary>
    /// Full-screen login / register overlay.
    /// Calls BackendClient and notifies the caller when auth state changes.
    /// </summary>
    public partial class LoginScreen : MonoBehaviour
    {
        internal enum EntryMode { SignIn, Register, Client }
        internal EntryMode Entry { get; set; }
        private bool IsClientEntry => Entry == EntryMode.Client;

        public System.Action OnAuthChanged;   // fired after login, register, or sign-out

        private string _signupRegion;
        private GameObject _regionRow;
        private Button _hongKongRegion, _hangzhouRegion;

        private TMP_InputField _emailField;
        private TMP_InputField _passwordField;
        private TextMeshProUGUI _statusText;
        private Button _submitBtn;
        private TextMeshProUGUI _submitLabel;
        private Button _toggleModeBtn;
        private TextMeshProUGUI _toggleLabel;
        private bool _isRegisterMode;
        private Button _googleBtn, _appleBtn, _openBrowserBtn;
        private RectTransform _authCard, _emailRowRt, _passRowRt;
        private TextMeshProUGUI _headingText;
        private GameObject _emailLabel, _passwordLabel;
        private RectTransform _socialRow;
        private RecordSearchGlyph _passwordEye;
        private bool _passwordVisible;
        private GameObject _marketingConsentRow;
        private Image _marketingConsentBox;
        private TextMeshProUGUI _marketingConsentMark;
        private bool _marketingEmailConsent;
        private bool _googleEnabled, _appleEnabled, _socialBusy;
        private int _providerRequest;
        private bool _emailBusy;
        private string _pendingRegistrationEmail, _pendingRegistrationPassword;

        private const int RoundedSpriteSize = 64;
        private const int RoundedSpriteRadius = 18;
        private const int RoundedSpriteBorder = 3;
        private static Sprite _roundedFillSprite;
        private static Sprite _roundedBorderSprite;

        // ── Build UI ──────────────────────────────────────────────────────────

        public void Initialize()
        {
            var rt = gameObject.AddComponent<RectTransform>();
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;

            var bg = gameObject.AddComponent<Image>();
            bg.color = new Color(0.015f, 0.025f, 0.035f, IsLightTheme ? 0.54f : 0.72f);

            // If already logged in, show the "logged in" state instead
            if (BackendClient.Instance != null && BackendClient.Instance.IsLoggedIn && !BackendClient.Instance.RequiresSignIn)
            {
                BuildLoggedInView();
                return;
            }

            _isRegisterMode = Entry == EntryMode.Register;
            BuildAuthForm();
            if (BackendClient.Instance != null && BackendClient.Instance.RequiresSignIn)
                SetStatus(Localization.Current == Language.Chinese
                    ? "登录已过期，请重新登录以连接会话。"
                    : "Your login expired. Please sign in again to connect.", true);
        }

        // ── Logged-in view ────────────────────────────────────────────────────

        private void BuildLoggedInView()
        {
            var font = GetFont();

            var card = MakePanel("Card", transform,
                new Vector2(0.2f, 0.35f), new Vector2(0.8f, 0.65f),
                new Color(0.12f, 0.12f, 0.18f, 1f));
            AddRoundedBorder(card, new Color(0.78f, 0.68f, 0.46f, 0.55f));

            var titleTxt = MakeText("Title", card.transform, font,
                AuthText("login.title"), 24, FontStyles.Bold, Color.white,
                new Vector2(0.05f, 0.75f), new Vector2(0.95f, 0.95f));

            var info = BackendClient.Instance;
            MakeText("Info", card.transform, font,
                AuthText("login.logged_in_as", info.UserName + "\n" + info.UserEmail),
                15, FontStyles.Normal, new Color(0.8f, 0.8f, 0.8f),
                new Vector2(0.05f, 0.45f), new Vector2(0.95f, 0.72f));

            var signOutBtn = MakeButton("SignOutBtn", card.transform,
                AuthText("login.sign_out"), font,
                new Color(0.7f, 0.2f, 0.2f, 1f),
                new Vector2(0.2f, 0.10f), new Vector2(0.8f, 0.32f));
            signOutBtn.onClick.AddListener(() =>
            {
                BackendClient.Instance?.SignOut();
                OnAuthChanged?.Invoke();
                Destroy(gameObject);
            });

            var closeBtn = MakeButton("CloseBtn", card.transform,
                AuthText("dialog.cancel"), font,
                new Color(0.25f, 0.25f, 0.3f, 1f),
                new Vector2(0.75f, 0.75f), new Vector2(0.98f, 0.95f));
            closeBtn.onClick.AddListener(() => Destroy(gameObject));
        }

        // ── Auth form (login + register) ──────────────────────────────────────

        private void BuildAuthForm()
        {
            var font = GetFont();

            var card = MakePanel("Card", transform, new Vector2(.5f, .5f), new Vector2(.5f, .5f), Surface);
            _authCard = card.GetComponent<RectTransform>();
            _authCard.sizeDelta = new Vector2(512, 600);
            AddRoundedBorder(card, Border);
            var shadow = card.AddComponent<Shadow>();
            shadow.effectColor = new Color(0f, 0f, 0f, IsLightTheme ? .24f : .5f);
            shadow.effectDistance = new Vector2(0f, -8f);

            var closeBtn = MakeButton("CloseBtn", card.transform, "×", font, Color.clear,
                Vector2.one, Vector2.one);
            var closeRect = (RectTransform)closeBtn.transform;
            closeRect.pivot = Vector2.one;
            closeRect.sizeDelta = new Vector2(54, 54);
            closeRect.anchoredPosition = new Vector2(-18, -22);
            closeBtn.GetComponentInChildren<TextMeshProUGUI>().color = Ink;
            closeBtn.GetComponentInChildren<TextMeshProUGUI>().fontSize = 31;
            closeBtn.onClick.AddListener(() => Destroy(gameObject));

            _headingText = MakeText("Heading", card.transform, font, "",
                38, FontStyles.Bold, Ink, Vector2.zero, Vector2.zero);
            _headingText.alignment = TextAlignmentOptions.MidlineLeft;
            _headingText.enableAutoSizing = true;
            _headingText.fontSizeMin = 24;
            _headingText.fontSizeMax = 38;
            PlaceAuthRow(_headingText.rectTransform, 26, 60, right: 82);
            if (IsClientEntry)
            {
                var hint = MakeText("ClientSignInHint", card.transform, font, Localization.Get("entry.client_hint"),
                    20, FontStyles.Normal, Muted, Vector2.zero, Vector2.zero);
                hint.alignment = TextAlignmentOptions.MidlineLeft;
                PlaceAuthRow(hint.rectTransform, 88, 46);
            }
            _emailLabel = MakeFieldLabel("EmailLabel", card.transform, font, Copy("Email or username", "邮箱或用户名"));
            var emailRow = MakePanel("EmailRow", card.transform, Vector2.zero, Vector2.zero, Color.clear);
            _emailRowRt = emailRow.GetComponent<RectTransform>();
            _emailField = MakeInputField("EmailField", emailRow.transform, font,
                "", false, Vector2.zero, Vector2.one);
            _emailField.contentType = TMP_InputField.ContentType.Standard;

            _passwordLabel = MakeFieldLabel("PasswordLabel", card.transform, font, AuthText("login.password"));
            var passRow = MakePanel("PassRow", card.transform, Vector2.zero, Vector2.zero, Color.clear);
            _passRowRt = passRow.GetComponent<RectTransform>();
            _passwordField = MakeInputField("PassField", passRow.transform, font,
                "", true, Vector2.zero, Vector2.one);
            _passwordField.textViewport.anchorMax = new Vector2(.86f, 1f);
            _passwordField.textViewport.offsetMax = new Vector2(-6, 0);
            var passwordToggle = MakePanel("PasswordToggle", passRow.transform,
                new Vector2(.86f, 0), new Vector2(1, 1), Color.clear);
            var eyeButton = passwordToggle.AddComponent<Button>();
            eyeButton.targetGraphic = passwordToggle.GetComponent<Image>();
            eyeButton.onClick.AddListener(TogglePasswordVisibility);
            var eye = new GameObject("Eye", typeof(RectTransform), typeof(RecordSearchGlyph));
            eye.transform.SetParent(passwordToggle.transform, false);
            var eyeRect = (RectTransform)eye.transform;
            eyeRect.anchorMin = eyeRect.anchorMax = new Vector2(.5f, .5f);
            eyeRect.anchoredPosition = Vector2.zero;
            eyeRect.sizeDelta = new Vector2(30, 30);
            _passwordEye = eye.GetComponent<RecordSearchGlyph>();
            _passwordEye.Icon = RecordSearchGlyph.Kind.Eye;
            _passwordEye.color = Ink;
            _passwordEye.raycastTarget = false;
            foreach (var field in new[] { _emailField, _passwordField })
            {
                field.textComponent.fontSize = 22;
                ((TMP_Text)field.placeholder).fontSize = 19;
            }

            _signupRegion = AccountRegion.DeviceSuggestion();
            _regionRow = MakePanel("AccountRegion", card.transform,
                new Vector2(.07f, .484f), new Vector2(.93f, .602f), Color.clear);
            var regionLabel = MakeText("Label", _regionRow.transform, font, Copy("Account region", "账户地区"),
                20, FontStyles.Bold, Ink, new Vector2(0f, .72f), Vector2.one);
            regionLabel.alignment = TextAlignmentOptions.MidlineLeft;
            _hangzhouRegion = MakeButton("Hangzhou", _regionRow.transform, AuthText("login.region_hangzhou"),
                font, Field, new Vector2(0f, .34f), new Vector2(.485f, .70f));
            _hongKongRegion = MakeButton("HongKong", _regionRow.transform, AuthText("login.region_hong_kong"),
                font, Field, new Vector2(.515f, .34f), new Vector2(1f, .70f));
            if (IsLightTheme)
            {
                AddRoundedBorder(_hangzhouRegion.gameObject, Border);
                AddRoundedBorder(_hongKongRegion.gameObject, Border);
            }
            else
            {
                DarkActionStyle.ApplyBorder(_hangzhouRegion.image);
                DarkActionStyle.ApplyBorder(_hongKongRegion.image);
            }
            _hangzhouRegion.onClick.AddListener(() => SelectSignupRegion(AccountRegion.Hangzhou));
            _hongKongRegion.onClick.AddListener(() => SelectSignupRegion(AccountRegion.HongKong));
            var regionHint = MakeText("RegionHelp", _regionRow.transform, font,
                Localization.Get("entry.region_permanent"),
                15, FontStyles.Normal, Muted, Vector2.zero, new Vector2(1f, .31f));
            regionHint.alignment = TextAlignmentOptions.MidlineLeft;
            SelectSignupRegion(_signupRegion);
            _marketingConsentRow = MakePanel("MarketingEmailConsent", card.transform,
                Vector2.zero, Vector2.zero, Color.clear);
            var consentButton = _marketingConsentRow.AddComponent<Button>();
            consentButton.targetGraphic = _marketingConsentRow.GetComponent<Image>();
            consentButton.onClick.AddListener(() =>
            {
                _marketingEmailConsent = !_marketingEmailConsent;
                RefreshMarketingConsentVisual();
            });
            const float consentTextBottom = .28f;
            var consentBoxAnchor = new Vector2(0f, (1f + consentTextBottom) * .5f);
            var consentBox = MakePanel("Checkbox", _marketingConsentRow.transform,
                consentBoxAnchor, consentBoxAnchor, Field);
            var consentBoxRt = consentBox.GetComponent<RectTransform>();
            consentBoxRt.pivot = new Vector2(0f, .5f);
            consentBoxRt.anchoredPosition = Vector2.zero;
            consentBoxRt.sizeDelta = new Vector2(28f, 28f);
            _marketingConsentBox = consentBox.GetComponent<Image>();
            _marketingConsentBox.pixelsPerUnitMultiplier = 3;
            AddRoundedBorder(consentBox, Border);
            consentBox.transform.Find("RoundedBorder").GetComponent<Image>().pixelsPerUnitMultiplier = 3;
            _marketingConsentMark = MakeText("Checkmark", consentBox.transform, font, "✓", 18,
                FontStyles.Bold, Color.white, Vector2.zero, Vector2.one);
            _marketingConsentMark.raycastTarget = false;
            var consentText = MakeText("ConsentText", _marketingConsentRow.transform, font,
                AuthText("login.marketing_consent"), 14, FontStyles.Normal, Ink,
                new Vector2(.09f, consentTextBottom), Vector2.one);
            consentText.alignment = TextAlignmentOptions.MidlineLeft;
            consentText.enableWordWrapping = true;
            FitAuthLabel(consentText, 14);
            consentText.raycastTarget = false;
            var privacyButton = MakeButton("MarketingPrivacyPolicy", _marketingConsentRow.transform,
                Localization.Get("sub.privacy"), font, Color.clear,
                new Vector2(.09f, 0f), new Vector2(.75f, .30f));
            var privacyLabel = privacyButton.GetComponentInChildren<TextMeshProUGUI>();
            privacyLabel.color = Primary;
            privacyLabel.fontSize = 15;
            privacyLabel.alignment = TextAlignmentOptions.Left;
            privacyButton.onClick.AddListener(() => Application.OpenURL("https://sandtraypro.com/privacy/"));
            RefreshMarketingConsentVisual();

            var statusGo = new GameObject("Status");
            statusGo.transform.SetParent(card.transform, false);
            _statusText = statusGo.AddComponent<TextMeshProUGUI>();
            _statusText.font = font;
            _statusText.fontSize = 17;
            _statusText.enableAutoSizing = true;
            _statusText.fontSizeMin = 13;
            _statusText.fontSizeMax = 17;
            _statusText.alignment = TextAlignmentOptions.MidlineLeft;
            _statusText.color = Muted;

            _submitBtn = MakeButton("SubmitBtn", card.transform,
                AuthText("login.sign_in"), font, Primary, Vector2.zero, Vector2.zero);
            _submitLabel = _submitBtn.GetComponentInChildren<TextMeshProUGUI>();
            _submitLabel.fontStyle = FontStyles.Bold;
            FitAuthLabel(_submitLabel, 24);
            _submitBtn.onClick.AddListener(OnSubmit);

            _socialRow = new GameObject("SocialSignInRow", typeof(RectTransform)).GetComponent<RectTransform>();
            _socialRow.SetParent(card.transform, false);
            _socialRow.anchorMin = _socialRow.anchorMax = _socialRow.pivot = new Vector2(.5f, 1);
            _socialRow.sizeDelta = new Vector2(146, 62);
            _googleBtn = MakeSocialButton("GoogleSignIn", _socialRow, "Google", 0);
            _appleBtn = MakeSocialButton("AppleSignIn", _socialRow, "Apple", 1);

            _toggleModeBtn = MakeButton("ToggleBtn", card.transform, AuthText("login.create_account"),
                font, Color.clear, Vector2.zero, Vector2.zero);
            _toggleLabel = _toggleModeBtn.GetComponentInChildren<TextMeshProUGUI>();
            _toggleLabel.color = Primary;
            _toggleLabel.fontStyle = FontStyles.Bold;
            FitAuthLabel(_toggleLabel, 18);
            _toggleModeBtn.onClick.AddListener(ToggleMode);
            _openBrowserBtn = MakeButton("OpenSocialBrowser", card.transform, AuthText("social.open"), font,
                Primary, Vector2.zero, Vector2.zero);
            _openBrowserBtn.gameObject.SetActive(false);

            _forgotPassword = MakeButton("ForgotPassword", card.transform, AuthText("login.forgot_password"), font,
                Color.clear, new Vector2(.60f,.557f), new Vector2(.93f,.600f));
            var forgotLabel = _forgotPassword.GetComponentInChildren<TMP_Text>();
            FitAuthLabel(forgotLabel, 17);
            forgotLabel.color = Primary;
            forgotLabel.alignment = TextAlignmentOptions.Right;
            _forgotPassword.onClick.AddListener(() => { if (!_emailBusy && !_socialBusy) ShowEmailFlow(true); });
            ApplyAuthModeLayout();
            _googleBtn.interactable = _appleBtn.interactable = false;
            _googleBtn.onClick.AddListener(() => StartSocial("google"));
            _appleBtn.onClick.AddListener(() => StartSocial("apple"));
            RefreshSocialProviders();
        }

        private void RefreshSocialProviders()
        {
            int request = ++_providerRequest;
            _googleEnabled = _appleEnabled = false;
            _googleBtn.interactable = _appleBtn.interactable = false;
            string region = _isRegisterMode ? _signupRegion : SocialSignInRegion;
            if (region == null || IsClientEntry) return;
            BackendClient.Instance.FetchSocialProviders(providers =>
            {
                if (this == null || request != _providerRequest || providers == null) return;
                _googleEnabled = providers.google; _appleEnabled = providers.apple;
                if (!_socialBusy && !_emailBusy) SetSocialBusy(false);
            }, region);
        }

        private Button MakeSocialButton(string name, Transform parent, string provider, float edge)
        {
            var anchor = new Vector2(edge, .5f);
            var surface = MakePanel(name, parent, anchor, anchor, Color.clear);
            var buttonRect = surface.GetComponent<RectTransform>();
            buttonRect.pivot = anchor;
            buttonRect.anchoredPosition = Vector2.zero;
            buttonRect.sizeDelta = new Vector2(62, 62);
            var button = surface.AddComponent<Button>();
            var icon = new GameObject("ProviderIcon");
            icon.transform.SetParent(button.transform, false);
            var raw = icon.AddComponent<RawImage>();
            raw.texture = Resources.Load<Texture2D>("SocialLogin/" + provider);
            raw.raycastTarget = false;
            button.targetGraphic = raw;
            var rt = icon.GetComponent<RectTransform>();
            rt.anchorMin = rt.anchorMax = new Vector2(.5f, .5f);
            rt.anchoredPosition = Vector2.zero;
            rt.sizeDelta = new Vector2(54, 54);
            return button;
        }

        private void SetSocialBusy(bool busy)
        {
            _socialBusy = busy;
            _socialRow.gameObject.SetActive(!busy && !IsClientEntry);
            _googleBtn.interactable = _googleEnabled && !busy; _appleBtn.interactable = _appleEnabled && !busy;
            _submitBtn.interactable = !busy; _toggleModeBtn.interactable = !busy;
            if (_forgotPassword != null) _forgotPassword.interactable = !busy;
            if (!busy) _openBrowserBtn.gameObject.SetActive(false);
        }

        // All existing linked Apple and Google accounts are hosted in Hong Kong.
        private string SocialSignInRegion => BackendClient.Instance.RequiresSignIn ? AccountRegion.Current : AccountRegion.HongKong;

        private void StartSocial(string provider)
        {
            if (_emailBusy || _socialBusy || !PrepareSignupRegion()) return;
            SetSocialBusy(true);
            SetStatus(AuthText("social.preparing"), false);
            BackendClient.Instance.BeginSocialLogin(provider, _isRegisterMode ? _signupRegion : AccountRegion.DeviceSuggestion(), url =>
            {
                if (this == null) return;
                SetStatus(AuthText("social.waiting"), false);
                _openBrowserBtn.gameObject.SetActive(true);
                _openBrowserBtn.onClick.RemoveAllListeners();
                // Keep a user-initiated fallback for platforms that block automatic opening.
                _openBrowserBtn.onClick.AddListener(() => Application.OpenURL(url));
                Application.OpenURL(url);
            }, name => { if (this != null) { _socialBusy = false; OnLoginSuccess(name); } },
               error => { if (this != null) { SetSocialBusy(false); OnLoginError(error); } }, ShowMainlandEmail,
                _isRegisterMode ? _signupRegion : SocialSignInRegion);
        }

        private void ShowMainlandEmail(bool register)
        {
            if (this == null) return;
            SetSocialBusy(false);
            _isRegisterMode = register;
            _passwordField.text = "";
            SelectSignupRegion(AccountRegion.Hangzhou);
            ApplyAuthModeLayout();
            if (!register) RefreshSocialProviders();
            SetStatus(register ? Copy("Create your Mainland China account with email.", "请使用邮箱创建中国内地账户。")
                               : Copy("Sign in to your Mainland China account with email.", "请使用邮箱登录中国内地账户。"), false);
            _emailField.ActivateInputField();
        }

        private void OnDestroy()
        {
            if (_socialBusy) BackendClient.Instance.CancelSocialLogin();
            ClearPendingRegistrationCredentials();
        }

        // ── Interaction ───────────────────────────────────────────────────────

        private void SelectSignupRegion(string region)
        {
            if (_emailBusy || _socialBusy) return;
            _signupRegion = region;
            if (_isRegisterMode && _googleBtn != null) RefreshSocialProviders();
            foreach (var button in new[] { _hongKongRegion, _hangzhouRegion })
            {
                bool selected = button == _hangzhouRegion ? region == AccountRegion.Hangzhou : region == AccountRegion.HongKong;
                button.image.color = selected ? Primary : IsLightTheme ? Field : DarkActionStyle.Fill;
                var label = button.GetComponentInChildren<TMP_Text>();
                label.color = selected ? Color.white : Ink;
                FitAuthLabel(label, 19);
                label.enableWordWrapping = false;
                label.margin = new Vector4(8, 0, 8, 0);
            }
        }

        private bool PrepareSignupRegion()
        {
            if (!_isRegisterMode) return true;
            if (_signupRegion == AccountRegion.HongKong || _signupRegion == AccountRegion.Hangzhou) return true;
            SetStatus(Copy("Select your account region before registering.", "请先选择账户地区。"), true);
            return false;
        }

        private void ToggleMode()
        {
            if (_socialBusy) return;
            _isRegisterMode = !_isRegisterMode;
            _statusText.text = "";
            ApplyAuthModeLayout();
            RefreshSocialProviders();
        }

        private void ApplyAuthModeLayout()
        {
            bool client = IsClientEntry;
            bool register = !client && _isRegisterMode;
            _authCard.sizeDelta = new Vector2(512, client ? 486 : register ? 758 : 592);
            _headingText.text = Localization.Get(client ? "entry.client_signin" :
                register ? "entry.therapist_register" : "entry.therapist_signin");
            _emailLabel.GetComponent<TMP_Text>().text = client ? Localization.Get("entry.username") :
                register ? AuthText("login.email_address") : Copy("Email or username", "邮箱或用户名");

            _regionRow.SetActive(register);
            _marketingConsentRow.SetActive(register);
            _forgotPassword.gameObject.SetActive(!client && !register);
            _socialRow.gameObject.SetActive(!client && !_socialBusy);
            _toggleModeBtn.gameObject.SetActive(!client);
            _submitLabel.text = AuthText(register ? "login.register" : "login.sign_in");
            _toggleLabel.text = register
                ? AuthText("login.have_account") + " " + AuthText("login.sign_in")
                : AuthText("login.create_account");

            float fieldTop = client ? 148 : 100;
            PlaceAuthRow((RectTransform)_emailLabel.transform, fieldTop, 25);
            PlaceAuthRow(_emailRowRt, fieldTop + 31, 62);
            PlaceAuthRow((RectTransform)_passwordLabel.transform, fieldTop + 109, 25);
            PlaceAuthRow(_passRowRt, fieldTop + 140, 62);
            PlaceAuthRow((RectTransform)_forgotPassword.transform, 307, 30, left: 235);
            PlaceAuthRow((RectTransform)_regionRow.transform, 320, 120);
            PlaceAuthRow((RectTransform)_marketingConsentRow.transform, 449, 66);

            float submitTop = client ? 400 : register ? 554 : 377;
            PlaceAuthRow(_statusText.rectTransform, submitTop - 38, 36);
            PlaceAuthRow((RectTransform)_submitBtn.transform, submitTop, 62);
            float socialTop = submitTop + 77;
            _socialRow.anchoredPosition = new Vector2(0, -socialTop);
            PlaceAuthRow((RectTransform)_openBrowserBtn.transform, socialTop, 62);
            PlaceAuthRow((RectTransform)_toggleModeBtn.transform, socialTop + 70, 40);
        }

        private static void PlaceAuthRow(RectTransform rect, float top, float height, float left = 32, float right = 32)
        {
            rect.anchorMin = new Vector2(0, 1);
            rect.anchorMax = Vector2.one;
            rect.offsetMin = new Vector2(left, -top - height);
            rect.offsetMax = new Vector2(-right, -top);
        }

        private void TogglePasswordVisibility()
        {
            _passwordVisible = !_passwordVisible;
            _passwordField.inputType = _passwordVisible
                ? TMP_InputField.InputType.Standard
                : TMP_InputField.InputType.Password;
            _passwordField.ForceLabelUpdate();
            _passwordEye.Icon = _passwordVisible ? RecordSearchGlyph.Kind.EyeOff : RecordSearchGlyph.Kind.Eye;
            _passwordEye.SetVerticesDirty();
        }

        private void RefreshMarketingConsentVisual()
        {
            if (_marketingConsentBox == null || _marketingConsentMark == null) return;
            var color = _marketingEmailConsent ? Primary : Field;
            ApplyRoundedImage(_marketingConsentBox, color);
            _marketingConsentMark.gameObject.SetActive(_marketingEmailConsent);
        }

        private void LateUpdate()
        {
            var available = ((RectTransform)transform).rect.size;
            if (available.x <= 0f || available.y <= 0f) return;
            ScaleCardToFit(_authCard, available, available.y > available.x ? 1.25f : 1f);
        }

        private static void ScaleCardToFit(RectTransform card, Vector2 available, float maxScale = 1f)
        {
            if (card == null || card.sizeDelta.x <= 0f || card.sizeDelta.y <= 0f) return;
            float scale = Mathf.Min(maxScale, (available.x - 32f) / card.sizeDelta.x,
                (available.y - 32f) / card.sizeDelta.y);
            card.localScale = Vector3.one * Mathf.Max(.1f, scale);
        }

        private void OnSubmit()
        {
            if (_socialBusy || _emailBusy) return;
            string email = _emailField?.text?.Trim() ?? "";
            string password = _passwordField?.text ?? "";

            if (string.IsNullOrEmpty(email) || string.IsNullOrEmpty(password))
            {
                SetStatus(AuthText("login.error", "Please fill all fields."), true);
                return;
            }

            if (!PrepareSignupRegion()) return;
            _submitBtn.interactable = false;
            _emailBusy = true;
            _googleBtn.interactable = _appleBtn.interactable = _toggleModeBtn.interactable = false;

            if (_isRegisterMode)
            {
                SetStatus(AuthText("login.registering"), false);
                _pendingRegistrationEmail = email;
                _pendingRegistrationPassword = password;
                BackendClient.Instance.Register(email, password, _marketingEmailConsent,
                    OnRegistrationCreated, error =>
                    {
                        ClearPendingRegistrationCredentials();
                        OnLoginError(error);
                    }, home => OnRegistrationRegionConflict(email, home), _signupRegion);
            }
            else
            {
                SetStatus(AuthText("login.signing_in"), false);
                BackendClient.Instance.Login(email, password,
                    OnLoginSuccess, OnLoginError);
            }
        }

        private void OnRegistrationRegionConflict(string email, string homeRegion)
        {
            if (this == null) return;
            ClearPendingRegistrationCredentials();
            if (homeRegion == null)
            {
                OnLoginError(AuthText("login.registration_conflict"));
                return;
            }

            _emailBusy = false;
            _isRegisterMode = false;
            _emailField.text = email;
            _passwordField.text = "";
            SetSocialBusy(false);
            ApplyAuthModeLayout();
            RefreshSocialProviders();
            string region = AuthText(homeRegion == AccountRegion.Hangzhou ? "login.region_hangzhou" : "login.region_hong_kong");
            SetStatus(AuthText("login.registration_region_conflict", region), false);
        }

        private void OnLoginSuccess(string userName)
        {
            if (this == null) return;
            ClearPendingRegistrationCredentials();
            SetStatus(AuthText("login.success", userName), false);
            if (_statusText != null) _statusText.color = IsLightTheme ? new Color(.06f, .32f, .22f) : new Color(.3f, 1f, .5f);
            OnAuthChanged?.Invoke();
            Invoke(nameof(SelfDestroy), 0.8f);
        }

        private static string Copy(string english, string chinese) => FriendsClient.Text(english, chinese);

        private void OnLoginError(string error)
        {
            if (this == null) return;
            _emailBusy = false;
            if (_googleBtn != null) SetSocialBusy(false);
            SetStatus(AuthText("login.error", error), true);
            if (!IsClientEntry && error != null && error.Contains("Verify your email")) ShowEmailFlow(false);
            if (_submitBtn != null) _submitBtn.interactable = true;
        }

        private void SelfDestroy() => Destroy(gameObject);

        private void ClearPendingRegistrationCredentials()
        {
            _pendingRegistrationEmail = null;
            _pendingRegistrationPassword = null;
        }

        private void SetStatus(string msg, bool isError)
        {
            if (_statusText == null) return;
            _statusText.text = msg;
            _statusText.color = isError
                ? (IsLightTheme ? new Color(.69f, .20f, .15f) : new Color(1f, .52f, .46f))
                : Muted;
        }

        // Keep newly introduced copy readable when an existing Play session still
        // holds the localization dictionaries from before a script reload.
        private static string AuthText(string key, params object[] args)
        {
            string text = Localization.Get(key);
            if (text == key)
            {
                switch (key)
                {
                    case "login.welcome_back": text = Localization.Text("Welcome back", "欢迎回来"); break;
                    case "login.create_heading": text = Localization.Text("Create your account", "创建账户"); break;
                    case "login.email_address": text = Localization.Text("Email address", "邮箱地址"); break;
                    case "login.email_placeholder": text = "you@example.com"; break;
                    case "login.password_placeholder": text = Localization.Text("Enter your password", "输入密码"); break;
                    case "login.marketing_consent": text = Localization.Text(
                        "Email me updates, tips, and offers. Unsubscribe in Edit profile.",
                        "接收更新、提示和优惠邮件。可在“编辑个人资料”中退订。"); break;
                    case "login.or": text = Localization.Text("or", "或"); break;
                    case "login.have_account": text = Localization.Text("Already have an account?", "已有账户？"); break;
                    case "login.create_account": text = Localization.Text("Create account", "创建账户"); break;
                    case "login.forgot_password": text = Localization.Text("Forgot password?", "忘记密码？"); break;
                    case "login.type_organization": text = Localization.Text("Organization", "机构"); break;
                    case "social.continue_google": text = Localization.Text("Continue with Google", "使用 Google 继续"); break;
                    case "social.continue_apple": text = Localization.Text("Continue with Apple", "使用 Apple 继续"); break;
                }
            }
            return args.Length == 0 ? text : string.Format(Localization.Culture, text, args);
        }

        private bool IsLightTheme => PlayerPrefs.GetInt("sandplay_home_theme", 0) == 0;
        private Color Surface => IsLightTheme ? new Color32(247, 242, 233, 255) : new Color32(23, 36, 42, 255);
        private Color Field => IsLightTheme ? Color.white : new Color(.085f, .13f, .145f, 1f);
        private Color Ink => IsLightTheme ? new Color32(9, 48, 57, 255) : new Color(.95f, .97f, .98f, 1f);
        private Color Muted => IsLightTheme ? new Color32(83, 90, 71, 255) : new Color(.65f, .72f, .79f, 1f);
        private Color Border => IsLightTheme ? new Color32(186, 180, 168, 255) : new Color32(74, 94, 104, 255);
        private Color Primary => IsLightTheme ? new Color32(15, 60, 62, 255) : new Color32(17, 112, 106, 255);

        // ── UI helpers ────────────────────────────────────────────────────────

        private GameObject MakeFieldLabel(string name, Transform parent, TMP_FontAsset font, string label)
        {
            var text = MakeText(name, parent, font, label, 20, FontStyles.Bold, Ink, Vector2.zero, Vector2.zero);
            FitAuthLabel(text, 20);
            text.alignment = TextAlignmentOptions.BottomLeft;
            return text.gameObject;
        }

        private static void FitAuthLabel(TMP_Text label, float size)
        {
            label.fontSize = size;
            label.enableAutoSizing = true;
            label.fontSizeMin = size * .72f;
            label.fontSizeMax = size;
        }

        private static void SetRect(RectTransform rt, Vector2 anchorMin, Vector2 anchorMax)
        {
            rt.anchorMin = anchorMin;
            rt.anchorMax = anchorMax;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
        }

        private static TMP_FontAsset GetFont()
        {
            return Resources.Load<TMP_FontAsset>("Fonts & Materials/LiberationSans SDF");
        }

        private static GameObject MakePanel(string name, Transform parent,
            Vector2 anchorMin, Vector2 anchorMax, Color color)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var img = go.AddComponent<Image>();
            img.color = color;
            ApplyRoundedImage(img, color);
            var rt = go.GetComponent<RectTransform>();
            rt.anchorMin = anchorMin; rt.anchorMax = anchorMax;
            rt.offsetMin = Vector2.zero; rt.offsetMax = Vector2.zero;
            return go;
        }

        private TextMeshProUGUI MakeText(string name, Transform parent, TMP_FontAsset font,
            string text, int size, FontStyles style, Color color,
            Vector2 anchorMin, Vector2 anchorMax)
        {
            if (SameTextColor(color, Muted)) size = Mathf.Max(6, size - 2);
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var txt = go.AddComponent<TextMeshProUGUI>();
            txt.text = text; txt.font = font; txt.fontSize = size;
            txt.fontStyle = style; txt.color = color;
            txt.alignment = TextAlignmentOptions.Center;
            var rt = go.GetComponent<RectTransform>();
            rt.anchorMin = anchorMin; rt.anchorMax = anchorMax;
            rt.offsetMin = Vector2.zero; rt.offsetMax = Vector2.zero;
            return txt;
        }

        private static bool SameTextColor(Color left, Color right)
        {
            const float tolerance = .002f;
            return Mathf.Abs(left.r - right.r) < tolerance && Mathf.Abs(left.g - right.g) < tolerance &&
                   Mathf.Abs(left.b - right.b) < tolerance && Mathf.Abs(left.a - right.a) < tolerance;
        }

        private static Button MakeButton(string name, Transform parent, string label, TMP_FontAsset font,
            Color bgColor, Vector2 anchorMin, Vector2 anchorMax)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var img = go.AddComponent<Image>();
            img.color = bgColor;
            ApplyRoundedImage(img, bgColor);
            var btn = go.AddComponent<Button>();
            if (PlayerPrefs.GetInt("sandplay_home_theme", 0) == 0)
            {
                var colors = btn.colors;
                colors.highlightedColor = bgColor * 1.25f;
                colors.pressedColor = bgColor * 0.75f;
                btn.colors = colors;
            }
            else DarkActionStyle.ApplyTint(btn);
            var rt = go.GetComponent<RectTransform>();
            rt.anchorMin = anchorMin; rt.anchorMax = anchorMax;
            rt.offsetMin = Vector2.zero; rt.offsetMax = Vector2.zero;

            var lblGo = new GameObject("Label");
            lblGo.transform.SetParent(go.transform, false);
            var txt = lblGo.AddComponent<TextMeshProUGUI>();
            txt.text = label; txt.font = font; txt.fontSize = 15;
            txt.alignment = TextAlignmentOptions.Center; txt.color = Color.white;
            var lrt = lblGo.GetComponent<RectTransform>();
            lrt.anchorMin = Vector2.zero; lrt.anchorMax = Vector2.one;
            lrt.offsetMin = Vector2.zero; lrt.offsetMax = Vector2.zero;

            return btn;
        }

        private TMP_InputField MakeInputField(string name, Transform parent, TMP_FontAsset font,
            string placeholder, bool isPassword, Vector2 anchorMin, Vector2 anchorMax)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var img = go.AddComponent<Image>();
            var fillColor = Field;
            img.color = fillColor;
            ApplyRoundedImage(img, fillColor);
            AddRoundedBorder(go, Border);
            var rt = go.GetComponent<RectTransform>();
            rt.anchorMin = anchorMin; rt.anchorMax = anchorMax;
            rt.offsetMin = Vector2.zero; rt.offsetMax = Vector2.zero;

            var textArea = new GameObject("Text Area", typeof(RectTransform), typeof(RectMask2D));
            textArea.transform.SetParent(go.transform, false);
            var viewport = (RectTransform)textArea.transform;
            SetRect(viewport, new Vector2(.06f, 0), new Vector2(.96f, 1));

            var phTxt = MakeText("Placeholder", viewport, font, placeholder, 14, FontStyles.Normal, Muted,
                Vector2.zero, Vector2.one);
            phTxt.alignment = TextAlignmentOptions.Left;
            phTxt.raycastTarget = false;
            var inputTxt = MakeText("Text", viewport, font, "", 14, FontStyles.Normal, Ink,
                Vector2.zero, Vector2.one);
            inputTxt.alignment = TextAlignmentOptions.Left;
            inputTxt.raycastTarget = false;
            inputTxt.richText = false;
            var field = RuntimeTextInput.Add(rt, viewport, inputTxt, phTxt);
            if (isPassword)
                field.inputType = TMP_InputField.InputType.Password;

            return field;
        }

        private static void ApplyRoundedImage(Image image, Color color)
        {
            image.sprite = GetRoundedFillSprite();
            image.type = Image.Type.Sliced;
            image.color = color;
        }

        private static void AddRoundedBorder(GameObject target, Color borderColor)
        {
            var borderGo = new GameObject("RoundedBorder");
            borderGo.transform.SetParent(target.transform, false);
            borderGo.transform.SetAsLastSibling();

            var border = borderGo.AddComponent<Image>();
            border.sprite = GetRoundedBorderSprite();
            border.type = Image.Type.Sliced;
            border.color = borderColor;
            border.raycastTarget = false;

            var rt = borderGo.GetComponent<RectTransform>();
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
        }

        internal static Sprite GetRoundedFillSprite()
        {
            if (_roundedFillSprite == null)
                _roundedFillSprite = CreateRoundedSprite(false);
            return _roundedFillSprite;
        }

        internal static Sprite GetRoundedBorderSprite()
        {
            if (_roundedBorderSprite == null)
                _roundedBorderSprite = CreateRoundedSprite(true);
            return _roundedBorderSprite;
        }

        private static Sprite CreateRoundedSprite(bool borderOnly)
        {
            var texture = new Texture2D(RoundedSpriteSize, RoundedSpriteSize, TextureFormat.RGBA32, false);
            texture.hideFlags = HideFlags.HideAndDontSave;
            texture.filterMode = FilterMode.Bilinear;
            texture.wrapMode = TextureWrapMode.Clamp;

            float radius = RoundedSpriteRadius;
            float innerRadius = Mathf.Max(0f, radius - RoundedSpriteBorder);

            for (int y = 0; y < RoundedSpriteSize; y++)
            {
                for (int x = 0; x < RoundedSpriteSize; x++)
                {
                    float outerDistance = RoundedRectDistance(x + 0.5f, y + 0.5f, radius);
                    float outerAlpha = Mathf.Clamp01(0.5f - outerDistance);
                    float alpha = outerAlpha;

                    if (borderOnly)
                    {
                        float innerDistance = RoundedRectDistance(
                            x + 0.5f, y + 0.5f,
                            innerRadius,
                            RoundedSpriteBorder,
                            RoundedSpriteBorder,
                            RoundedSpriteSize - RoundedSpriteBorder,
                            RoundedSpriteSize - RoundedSpriteBorder);
                        float innerAlpha = Mathf.Clamp01(0.5f - innerDistance);
                        alpha = Mathf.Clamp01(outerAlpha - innerAlpha);
                    }

                    texture.SetPixel(x, y, new Color(1f, 1f, 1f, alpha));
                }
            }

            texture.Apply(false, true);

            var rect = new Rect(0, 0, RoundedSpriteSize, RoundedSpriteSize);
            var pivot = new Vector2(0.5f, 0.5f);
            var border = new Vector4(RoundedSpriteRadius, RoundedSpriteRadius, RoundedSpriteRadius, RoundedSpriteRadius);
            var sprite = Sprite.Create(texture, rect, pivot, 100f, 0, SpriteMeshType.FullRect, border);
            sprite.hideFlags = HideFlags.HideAndDontSave;
            return sprite;
        }

        private static float RoundedRectDistance(float x, float y, float radius)
        {
            return RoundedRectDistance(x, y, radius, 0f, 0f, RoundedSpriteSize, RoundedSpriteSize);
        }

        private static float RoundedRectDistance(float x, float y, float radius,
            float minX, float minY, float maxX, float maxY)
        {
            float centerX = Mathf.Clamp(x, minX + radius, maxX - radius);
            float centerY = Mathf.Clamp(y, minY + radius, maxY - radius);
            float dx = x - centerX;
            float dy = y - centerY;
            return Mathf.Sqrt(dx * dx + dy * dy) - radius;
        }
    }
}
