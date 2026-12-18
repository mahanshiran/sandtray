using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEngine;
using UnityEngine.Networking;

namespace Sandplay.Core
{
    /// <summary>
    /// Singleton that talks to the Django REST API.
    /// Persists JWT credentials in the operating system credential store.
    /// </summary>
    public partial class BackendClient : MonoBehaviour
    {
        private static BackendClient _instance;
        public static BackendClient Instance
        {
            get
            {
                if (_instance == null)
                {
                    var go = new GameObject("BackendClient");
                    _instance = go.AddComponent<BackendClient>();
                }
                return _instance;
            }
        }

        internal static string BaseUrl => AccountRegion.Api;

        private const string PrefKeyToken = "backend_access_token";
        private const string PrefKeyRefreshToken = "backend_refresh_token";
        private const string PrefKeyName = "backend_user_name";
        private const string PrefKeyEmail = "backend_user_email";
        private const string PrefKeyUserId = "backend_user_id";
        private const string PrefKeyRevenueCatUserId = "backend_revenuecat_user_id";
        private const string PrefKeyUserType = "backend_user_type";
        private const string PrefKeySubscriptionExpires = "backend_subscription_expires";
        private const string PrefKeyManagedTherapist = "backend_managed_therapist";
        private const string PrefKeyManagedExternalContacts = "backend_managed_external_contacts";

        // Local identity stays available for offline boards when cloud credentials expire.
        public bool IsLoggedIn => !string.IsNullOrEmpty(AccessToken);
        private Func<bool> _rejectedCredentials;
        public bool RequiresSignIn => IsLoggedIn && _rejectedCredentials?.Invoke() == true;
        public bool CanUseCloudSession => IsLoggedIn && !RequiresSignIn;
        private void RequireCloudSignIn()
        {
            if (RequiresSignIn) return;
            _rejectedCredentials = CaptureCredentialGuard();
            OnAccountStatusChanged?.Invoke();
        }

        internal void RecoverCloudSession(string rejectedToken, Action recovered, Action<string> failure)
            => RetryWithFreshAccessToken(rejectedToken, recovered, failure);

        private bool BlockRejectedSession(string token, Action<string> failure)
        {
            if (string.IsNullOrEmpty(token) || token != AccessToken || !RequiresSignIn) return false;
            failure?.Invoke("Session expired. Please sign in again.");
            return true;
        }

        [Serializable] private class RelayTicketResponse { public string ticket; public int expires_in; }

        public void RequestRelayTicket(string roomCode, Action<string> success, Action<string> failure, string clientCodeAccess = null,
            string hostedSessionId = null)
            => RequestRelayTicketInternal(roomCode, success, failure, true, clientCodeAccess, hostedSessionId);

        private void RequestRelayTicketInternal(string roomCode, Action<string> success, Action<string> failure,
            bool allowRefresh, string clientCodeAccess, string hostedSessionId)
        {
            if (!IsLoggedIn || !Uri.TryCreate(BaseUrl, UriKind.Absolute, out var uri) || uri.Scheme != "https")
            { failure?.Invoke("Secure sign-in is required for sessions."); return; }
            if (RequiresSignIn) { failure?.Invoke("Session expired. Please sign in again."); return; }
            string token = AccessToken;
            int user = UserId;
            string body;
            if (string.IsNullOrEmpty(roomCode))
            {
                string organizationId = IsManagedTherapist ? ManagedOrganizationId : ActiveHostingOrganizationId;
                body = "{\"purpose\":\"host\"";
                if (!string.IsNullOrEmpty(organizationId)) body += ",\"organization_id\":\"" + EscapeForJson(organizationId) + "\"";
                else if (!string.IsNullOrEmpty(clientCodeAccess)) body += ",\"client_code_access\":\"" + EscapeForJson(clientCodeAccess) + "\"";
                if (!string.IsNullOrEmpty(hostedSessionId)) body += ",\"hosted_session_id\":\"" + EscapeForJson(hostedSessionId) + "\"";
                body += "}";
            }
            else body = "{\"purpose\":\"join\",\"room_code\":\"" + EscapeForJson(roomCode) + "\"}";
            StartCoroutine(Post($"{BaseUrl}/auth/relay/ticket/", body, token, json =>
            {
                if (AccessToken != token || UserId != user)
                { failure?.Invoke("Account changed. Please connect again."); return; }
                var response = JsonUtility.FromJson<RelayTicketResponse>(json);
                if (response == null || string.IsNullOrEmpty(response.ticket) || response.ticket.Length > 4096)
                { failure?.Invoke("Invalid session credential response."); return; }
                success?.Invoke(response.ticket);
            }, error =>
            {
                if (AccessToken != token || UserId != user)
                { failure?.Invoke("Account changed. Please connect again."); return; }
                if (allowRefresh && IsAuthenticationError(error))
                {
                    RefreshAccessToken(() => RequestRelayTicketInternal(roomCode, success, failure, false, clientCodeAccess, hostedSessionId), failure);
                    return;
                }
                if (IsAuthenticationError(error))
                    failure?.Invoke("Session expired. Please sign in again.");
                else if (!string.IsNullOrEmpty(roomCode) && NetworkBootstrapper.RelayJoinFailureKey(error) != null)
                    failure?.Invoke(error);
                else if ((IsOrganizationTherapist || !string.IsNullOrEmpty(ActiveHostingOrganizationId)) &&
                         !string.IsNullOrWhiteSpace(error))
                    failure?.Invoke(error);
                else
                    failure?.Invoke("Session service unavailable. Please try again.");
            }));
        }
        public string AccessToken { get; private set; }
        private string RefreshToken { get; set; }
        public int UserId { get; private set; }
        public string UserName { get; private set; }
        public string UserAvatarUrl { get; private set; }
        public string UserEmail { get; private set; }
        public string UserType { get; private set; }  // psychologist, client, or internal admin
        // Compatibility for cached accounts and older servers during rollout.
        private static string NormalizeAccountType(string value) =>
            value == "therapist_org" ? "psychologist" : value == "organization" ? "normal" : value;
        public bool IsClientAccount => UserType == "client";
        [Serializable] private class ClientCredentials { public string username, password; }
        public void CreateClientAccount(string username, string password, Action<FriendPerson> success, Action<string> failure)
        {
            if (!IsLoggedIn || !IsTherapistAccount) { failure?.Invoke("Only therapists can create client accounts."); return; }
            StartCoroutine(Post($"{BaseUrl}/auth/clients/new-account/",
                JsonUtility.ToJson(new ClientCredentials { username = username, password = password }), AccessToken,
                json => success?.Invoke(JsonUtility.FromJson<FriendPerson>(json)), failure));
        }

        [Serializable] internal class ClientAccountLogin
        {
            public string username;
            public bool can_reset_password;
        }

        [Serializable] private class ClientPasswordReset { public string new_password; }

        internal void FetchClientAccountLogin(int clientUserId, Action<ClientAccountLogin> success, Action<string> failure)
        {
            StartCoroutine(Get(ClientAccountLoginUrl(clientUserId), AccessToken,
                json => success(JsonUtility.FromJson<ClientAccountLogin>(json)), failure));
        }

        internal void ResetClientAccountPassword(int clientUserId, string password, Action success, Action<string> failure)
        {
            var body = JsonUtility.ToJson(new ClientPasswordReset { new_password = password });
            StartCoroutine(Post(ClientAccountLoginUrl(clientUserId), body, AccessToken, _ => success(), failure));
        }

        private static string ClientAccountLoginUrl(int userId) => $"{BaseUrl}/auth/clients/accounts/{userId}/login/";

        public bool IsTherapistAccount => UserType == "psychologist";
        public bool IsOrganizationTherapist => false;
        public bool IsManagedTherapist { get; private set; }
        public bool MustChangePassword { get; private set; }
        public string ManagedOrganizationName { get; private set; }
        public string ManagedOrganizationId { get; private set; }
        // Empty means personal hosting. Independent therapists may select an
        // organization workspace explicitly; managed accounts are forced above.
        public string ActiveHostingOrganizationId { get; set; }
        public bool ManagedCanCreateClients { get; private set; }
        public bool ManagedCanCreateSchedules { get; private set; }
        public bool ManagedCanHostSessions { get; private set; }
        public bool ManagedCanCreateReports { get; private set; }
        public bool ManagedCanInviteClients { get; private set; }
        public bool ManagedAllowExternalContacts { get; private set; }
        // Independent therapist accounts may belong to an organization and still
        // freelance. Only organization-created therapist_org identities are
        // restricted by the organization's external-contact permission.
        public bool ExternalContactsAllowed => !IsOrganizationTherapist || ManagedAllowExternalContacts;
        private int _userTypeRevision;
        private bool _legacyTherapistUpgradeInFlight;
        public DateTime? SubscriptionExpiresAt { get; private set; }
        public string AccessSource { get; private set; }
        public event Action OnAccountStatusChanged;
        private string RevenueCatUserId { get; set; }
        public string RevenueCatAppUserId =>
            !string.IsNullOrEmpty(RevenueCatUserId)
                ? RevenueCatUserId
                : (UserId > 0 && AccountRegion.Current == AccountRegion.HongKong ? $"sandtray_user_{UserId}" : "");
        public const string FeatureAiAnalysis = "ai_analysis";
        public const string FeaturePdfExport = "pdf_export";
        public const string FeatureHostSession = "host_session";

        /// <summary>Check if user has active subscription (admin-granted or RevenueCat).</summary>
        public bool IsSubscribed
        {
            get
            {
                if (!IsLoggedIn) return false;
                // An active admin grant or an active store entitlement provides VIP.
                if (SubscriptionExpiresAt.HasValue &&
                    DateTime.UtcNow < SubscriptionExpiresAt.Value)
                    return true;
                return RevenueCatManager.Instance != null && RevenueCatManager.Instance.IsSubscribed;
            }
        }

        private void Awake()
        {
            if (_instance != null && _instance != this) { Destroy(gameObject); return; }
            _instance = this;
            DontDestroyOnLoad(gameObject);
            LoadFromPrefs();
        }

        private void OnApplicationPause(bool paused)
        {
            if (!paused && IsLoggedIn && !RequiresSignIn)
                FetchMe(_ => InitializeAccountAccess(),
                    _ => { }); // Connectivity failure must not sign the user out.
        }

        private void Start()
        {
            // Resolve account access as soon as a saved session is restored.
            if (IsLoggedIn)
            {
                FetchMe(_ => InitializeAccountAccess(),
                    err => Debug.LogWarning($"[BackendClient] Failed to refresh subscription on launch: {err}"));
            }
        }

        private void LoadFromPrefs()
        {
            LoadCredentials();
            UserId = PlayerPrefs.GetInt(PrefKeyUserId, 0);
            RevenueCatUserId = PlayerPrefs.GetString(PrefKeyRevenueCatUserId, "");
            UserName = PlayerPrefs.GetString(PrefKeyName, "");
            UserAvatarUrl = PlayerPrefs.GetString("backend_avatar_url", "");
            UserEmail = PlayerPrefs.GetString(PrefKeyEmail, "");
            UserType = NormalizeAccountType(PlayerPrefs.GetString(PrefKeyUserType, ""));
            IsManagedTherapist = false;
            ManagedAllowExternalContacts = PlayerPrefs.GetInt(PrefKeyManagedExternalContacts, 0) == 1;

            var expiresStr = PlayerPrefs.GetString(PrefKeySubscriptionExpires, "");
            if (!string.IsNullOrEmpty(expiresStr) && DateTime.TryParse(expiresStr, out DateTime expires))
                SubscriptionExpiresAt = expires;
            else
                SubscriptionExpiresAt = null;
        }

        private void SaveToPrefs()
        {
            InvalidateAccess();
            Sandplay.Data.LocalAccountStorage.ObserveIdentity();
            SaveCredentials();
            PlayerPrefs.SetInt(PrefKeyUserId, UserId);
            PlayerPrefs.SetString(PrefKeyRevenueCatUserId, RevenueCatUserId ?? "");
            PlayerPrefs.SetString(PrefKeyName, UserName ?? "");
            PlayerPrefs.SetString("backend_avatar_url", UserAvatarUrl ?? "");
            PlayerPrefs.SetString(PrefKeyEmail, UserEmail ?? "");
            PlayerPrefs.SetString(PrefKeyUserType, UserType ?? "");
            PlayerPrefs.SetInt(PrefKeyManagedTherapist, IsManagedTherapist ? 1 : 0);
            PlayerPrefs.SetInt(PrefKeyManagedExternalContacts, ManagedAllowExternalContacts ? 1 : 0);
            PlayerPrefs.SetString(PrefKeySubscriptionExpires,
                SubscriptionExpiresAt?.ToString("o") ?? "");
            PlayerPrefs.Save();
        }

        private void LoadCredentials()
        {
            string legacyAccess = PlayerPrefs.GetString(PrefKeyToken, "");
            string legacyRefresh = PlayerPrefs.GetString(PrefKeyRefreshToken, "");
            bool readAccess = SecureCredentialStore.TryRead(PrefKeyToken, out string secureAccess);
            bool readRefresh = SecureCredentialStore.TryRead(PrefKeyRefreshToken, out string secureRefresh);

            if (readAccess && readRefresh &&
                (!string.IsNullOrEmpty(secureAccess) || !string.IsNullOrEmpty(secureRefresh)))
            {
                AccessToken = secureAccess;
                RefreshToken = secureRefresh;
            }
            else if (readAccess && readRefresh &&
                     (!string.IsNullOrEmpty(legacyAccess) || !string.IsNullOrEmpty(legacyRefresh)))
            {
                bool migratedAccess = SecureCredentialStore.TryWrite(PrefKeyToken, legacyAccess);
                bool migratedRefresh = SecureCredentialStore.TryWrite(PrefKeyRefreshToken, legacyRefresh);
                if (migratedAccess && migratedRefresh)
                {
                    AccessToken = legacyAccess;
                    RefreshToken = legacyRefresh;
                }
                else
                {
                    SecureCredentialStore.TryDelete(PrefKeyToken);
                    SecureCredentialStore.TryDelete(PrefKeyRefreshToken);
                    AccessToken = RefreshToken = "";
                    Debug.LogWarning("[BackendClient] Secure credential migration failed. Please sign in again.");
                }
            }
            else
            {
                AccessToken = RefreshToken = "";
                if (!readAccess || !readRefresh)
                    Debug.LogWarning("[BackendClient] Secure credentials could not be read. Please sign in again.");
            }

            // Tokens must never remain in plaintext, even when native storage fails.
            if (PlayerPrefs.HasKey(PrefKeyToken) || PlayerPrefs.HasKey(PrefKeyRefreshToken))
            {
                PlayerPrefs.DeleteKey(PrefKeyToken);
                PlayerPrefs.DeleteKey(PrefKeyRefreshToken);
                PlayerPrefs.Save();
            }
        }

        private void SaveCredentials()
        {
            bool savedAccess = SecureCredentialStore.TryWrite(PrefKeyToken, AccessToken ?? "");
            bool savedRefresh = SecureCredentialStore.TryWrite(PrefKeyRefreshToken, RefreshToken ?? "");
            if (!savedAccess || !savedRefresh)
            {
                SecureCredentialStore.TryDelete(PrefKeyToken);
                SecureCredentialStore.TryDelete(PrefKeyRefreshToken);
                Debug.LogWarning("[BackendClient] Credentials are available for this session only; secure persistence failed.");
            }

            PlayerPrefs.DeleteKey(PrefKeyToken);
            PlayerPrefs.DeleteKey(PrefKeyRefreshToken);
        }

        private int _loginAttempt;

        public void SignOut()
        {
            if (!Sandplay.Data.LocalAccountStorage.SaveBeforeIdentityChange()) return;
            ++_loginAttempt;
            Sandplay.UI.AccountAvatar.RefreshPhotos();
            MobilePushClient.Instance.Revoke();
            CancelSocialLogin();
            RevenueCatManager.Instance?.ClearUserIdentity();
            AccessToken = RefreshToken = UserName = UserEmail = UserType = "";
            UserAvatarUrl = "";
            UserId = 0;
            RevenueCatUserId = "";
            SubscriptionExpiresAt = null;
            AccessSource = "";
            StoreSubscriptionState = null;
            IsManagedTherapist = MustChangePassword = false;
            ManagedOrganizationId = ManagedOrganizationName = "";
            ActiveHostingOrganizationId = "";
            ManagedCanCreateClients = ManagedCanCreateSchedules = ManagedCanHostSessions =
                ManagedCanCreateReports = ManagedCanInviteClients = ManagedAllowExternalContacts = false;
            SaveToPrefs();
            OnAccountStatusChanged?.Invoke();
        }

        /// <summary>Clear the local identity after the server has permanently erased it.</summary>
        public void ForgetDeletedAccount()
        {
            ++_loginAttempt;
            Sandplay.UI.AccountAvatar.RefreshPhotos();
            MobilePushClient.Instance.Revoke();
            CancelSocialLogin();
            RevenueCatManager.Instance?.ClearUserIdentity();
            AccessToken = RefreshToken = UserName = UserEmail = UserType = "";
            UserAvatarUrl = "";
            UserId = 0;
            RevenueCatUserId = "";
            SubscriptionExpiresAt = null;
            AccessSource = "";
            StoreSubscriptionState = null;
            IsManagedTherapist = MustChangePassword = false;
            ManagedOrganizationId = ManagedOrganizationName = "";
            ActiveHostingOrganizationId = "";
            ManagedCanCreateClients = ManagedCanCreateSchedules = ManagedCanHostSessions =
                ManagedCanCreateReports = ManagedCanInviteClients = ManagedAllowExternalContacts = false;
            SaveToPrefs();
            OnAccountStatusChanged?.Invoke();
        }

        // ── Public API calls ──────────────────────────────────────────────────

        [Serializable] private class RegionResult { public string region; }

        private void ResolveAccountRegion(string login, Action<string> resolved, Action<string> failure)
        {
            int attempt = _loginAttempt;
            string digest = AccountRegion.LoginDigest(login);
            void Select(string region)
            {
                if (_loginAttempt != attempt) return;
                if (region == AccountRegion.HongKong || region == AccountRegion.Hangzhou) resolved(region);
                else failure?.Invoke("Could not select the account region. Please try again.");
            }
            string directory = AccountRegion.ApiFor(AccountRegion.HongKong) + "/auth/account-region/";
            StartCoroutine(Post(directory, "{\"digest\":\"" + digest + "\"}", null,
                json => Select(JsonUtility.FromJson<RegionResult>(json)?.region), failure, false));
        }

        public void Login(string email, string password,
            Action<string> onSuccess, Action<string> onError, Action<Action> confirmSwitch = null,
            string verifiedRegion = null)
        {
            int attempt = ++_loginAttempt;
            if (verifiedRegion == AccountRegion.HongKong || verifiedRegion == AccountRegion.Hangzhou)
            {
                LoginInRegion(verifiedRegion, email, password, attempt, onSuccess, onError, confirmSwitch);
                return;
            }
            if (RequiresSignIn && string.Equals(email.Trim(), UserEmail, StringComparison.OrdinalIgnoreCase))
            {
                LoginInRegion(AccountRegion.Current, email, password, attempt, onSuccess, onError, confirmSwitch);
                return;
            }
            ResolveAccountRegion(email, region =>
            {
                if (attempt == _loginAttempt) LoginInRegion(region, email, password, attempt, onSuccess, onError, confirmSwitch);
            }, error => { if (attempt == _loginAttempt) onError?.Invoke(error); });
        }

        private void LoginInRegion(string region, string email, string password, int attempt,
            Action<string> onSuccess, Action<string> onError, Action<Action> confirmSwitch)
        {
            var body = $"{{\"email\":\"{Escape(email)}\",\"password\":\"{Escape(password)}\"}}";
            StartCoroutine(Post($"{AccountRegion.ApiFor(region)}/auth/login/", body, null, json =>
            {
                if (attempt != _loginAttempt) return;
                var resp = JsonUtility.FromJson<TokenResponse>(json);
                if (string.IsNullOrEmpty(resp.access))
                {
                    onError?.Invoke("Invalid response from server.");
                    return;
                }
                CompleteEmailLogin(region, resp.access, resp.refresh, attempt, onSuccess, onError, confirmSwitch);
            }, error => { if (attempt == _loginAttempt) onError?.Invoke(error); }));
        }

        public void Register(string email, string password, bool marketingEmailConsent,
            Action<string> onSuccess, Action<string> onError, Action<string> onRegionConflict, string region = null)
        {
            // The registration API requires a display name. Use the same generic name as social sign-in.
            var body = $"{{\"email\":\"{Escape(email)}\",\"name\":\"Sandtray user\"," +
                       $"\"password\":\"{Escape(password)}\",\"user_type\":\"psychologist\"," +
                       $"\"language\":\"{(Localization.UsesChinese ? "zh" : "en")}\"," +
                       $"\"marketing_email_consent\":{(marketingEmailConsent ? "true" : "false")}}}";
            string signupRegion = region ?? AccountRegion.Current;
            long responseCode = 0;
            StartCoroutine(Post($"{AccountRegion.ApiFor(signupRegion)}/auth/register/", body, null, json =>
            {
                // No tokens until email ownership has been verified.
                onSuccess?.Invoke(email);
            }, error =>
            {
                if (responseCode != 409)
                {
                    onError?.Invoke(error);
                    return;
                }
                // Use the existing sign-in directory so the region named in the form matches the login route.
                ResolveAccountRegion(email,
                    home => onRegionConflict(home == signupRegion ? null : home),
                    _ => onRegionConflict(null));
            }, onHttpStatus: code => responseCode = code));
        }

        private void FetchMe(Action<string> onSuccess, Action<string> onError)
        {
            FetchMeInternal(onSuccess, onError, true);
        }

        /// <summary>Updates the signed-in account, not a device-only preference.</summary>
        [Serializable] private class AccountProfileUpdate { public string name,email; }
        [Serializable]
        public class PersonalProfileData
        {
            public string name = "", email = "", preferred_name = "", age = "", gender = "", pronouns = "";
            public string languages = "", country = "", city = "", occupation = "", phone = "";
            public string emergency_contact = "", goals = "", accessibility = "", image_data = "";
            public bool marketing_email_consent;
        }

        public void PersonalProfile(PersonalProfileData data, Action<PersonalProfileData> success, Action<string> failure) =>
            StartCoroutine(PersonalProfileRequest(data, success, failure));

        internal void LoadAccountAvatar(int userId, Action<byte[]> done)
        {
            if (!IsLoggedIn || userId <= 0) { done(null); return; }
            string scope = ProfileImageCache.AccountScope;
            ProfileImageCache.Shared.Get(scope, "account-avatar:" + userId, complete =>
            {
                if (Application.isPlaying) StartCoroutine(AccountAvatarRequest(userId, complete));
                else complete(null, 30);
            }, bytes => { if (scope == ProfileImageCache.AccountScope) done(bytes); });
        }

        private IEnumerator AccountAvatarRequest(int userId, Action<byte[], double> complete)
        {
            var current = CaptureCredentialGuard();
            using var request = UnityWebRequest.Get(BaseUrl + "/auth/avatars/" + userId + "/");
            request.timeout = 10;
            request.redirectLimit = 0;
            request.SetRequestHeader("Authorization", "Bearer " + AccessToken);
            if (UnityRequestLifetime.IsStopping) yield break;
            using var lifetime = UnityRequestLifetime.Track(request, this);
            yield return request.SendWebRequest();
            if (!current()) { complete(null, 0); yield break; }
            if (request.result == UnityWebRequest.Result.Success && request.downloadedBytes <= 1024 * 1024)
                complete(request.downloadHandler.data, ProfileImageCache.Lifetime(request.GetResponseHeader("Cache-Control"), request.GetResponseHeader("Age")));
            else complete(null, 30);
        }

        private IEnumerator PersonalProfileRequest(PersonalProfileData data, Action<PersonalProfileData> success, Action<string> failure)
        {
            if (!IsLoggedIn) { failure("Please sign in first."); yield break; }
            var guard = CaptureCredentialGuard();
            using var request = new UnityWebRequest(BaseUrl + "/auth/personal-profile/", data == null ? "GET" : "PATCH");
            request.downloadHandler = new DownloadHandlerBuffer(); request.timeout = 30;
            request.SetRequestHeader("Authorization", "Bearer " + AccessToken);
            if (data != null)
            {
                request.uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(JsonUtility.ToJson(data)));
                request.SetRequestHeader("Content-Type", "application/json");
            }
            if(Sandplay.Core.UnityRequestLifetime.IsStopping){request.Dispose();yield break;}
            using var requestLifetime=Sandplay.Core.UnityRequestLifetime.Track(request,this);
            yield return request.SendWebRequest();
            if (!guard()) yield break;
            if (request.result != UnityWebRequest.Result.Success)
            {
                failure(request.responseCode == 404 ? "Profile editing needs the updated server. Please try again after deployment." : ExtractError(request.downloadHandler.text, request.responseCode));
                yield break;
            }
            PersonalProfileData profile = null;
            try { profile = JsonUtility.FromJson<PersonalProfileData>(request.downloadHandler.text); } catch (Exception) { }
            if (profile == null) { failure("Unable to read profile."); yield break; }
            if (data != null)
            {
                UserName = profile.name; UserEmail = profile.email; SaveToPrefs();
                Sandplay.UI.AccountAvatar.RefreshPhotos();
            }
            success(profile);
        }

        public void UpdateAccountProfile(string name,string email,Action success,Action<string> failure)
        {
            if(!IsLoggedIn){failure?.Invoke("Please sign in first.");return;}
            StartCoroutine(UpdateAccountProfileRequest(JsonUtility.ToJson(new AccountProfileUpdate{name=name,email=email}),UserId,true,success,failure));
        }
        private IEnumerator UpdateAccountProfileRequest(string body,int user,bool refresh,Action success,Action<string> failure)
        {
            if(!IsLoggedIn||UserId!=user){failure?.Invoke("Account changed. Please sign in again.");yield break;}
            using(var request=new UnityWebRequest($"{BaseUrl}/auth/me/","PATCH"))
            {
                request.uploadHandler=new UploadHandlerRaw(Encoding.UTF8.GetBytes(body));
                request.downloadHandler=new DownloadHandlerBuffer();request.timeout=30;
                request.SetRequestHeader("Content-Type","application/json");
                request.SetRequestHeader("Authorization","Bearer "+AccessToken);
                var requestGuard = CaptureCredentialGuard();
            int requestEpoch = Sandplay.Data.LocalAccountStorage.Epoch;
                if(Sandplay.Core.UnityRequestLifetime.IsStopping){request.Dispose();yield break;}
                using var requestLifetime=Sandplay.Core.UnityRequestLifetime.Track(request,this);
                yield return request.SendWebRequest();
                if (requestEpoch != Sandplay.Data.LocalAccountStorage.Epoch || !requestGuard()) yield break;
                if(!IsLoggedIn||UserId!=user){failure?.Invoke("Account changed. Please sign in again.");yield break;}
                if(request.responseCode==401&&refresh)
                {RefreshAccessToken(()=>StartCoroutine(UpdateAccountProfileRequest(body,user,false,success,failure)),failure);yield break;}
                if(request.result!=UnityWebRequest.Result.Success)
                {failure?.Invoke(ExtractError(request.downloadHandler.text,request.responseCode));yield break;}
                MeResponse response=null;
                try{response=JsonUtility.FromJson<MeResponse>(request.downloadHandler.text);}catch(Exception){}
                if(response==null||response.id!=user||string.IsNullOrEmpty(response.name)||string.IsNullOrEmpty(response.email))
                {failure?.Invoke("Unexpected account response. Please try again.");yield break;}
                UserName=response.name;UserEmail=response.email;SaveToPrefs();success?.Invoke();
            }
        }

        private void UpgradeLegacyPersonalAccount()
        {
            // Compatibility while either region is still running the previous API.
            if (!Application.isPlaying || !CanUseCloudSession || UserType != "normal" || _legacyTherapistUpgradeInFlight ||
                Sandplay.Core.UnityRequestLifetime.IsStopping) return;
            _legacyTherapistUpgradeInFlight = true;
            StartCoroutine(UpgradeLegacyPersonalAccountRequest());
        }

        private IEnumerator UpgradeLegacyPersonalAccountRequest()
        {
            int accountId = UserId;
            var requestGuard = CaptureCredentialGuard();
            int requestEpoch = Sandplay.Data.LocalAccountStorage.Epoch;
            try
            {
                using var request = new UnityWebRequest($"{BaseUrl}/auth/me/", "PATCH");
                request.uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes("{\"user_type\":\"psychologist\"}"));
                request.downloadHandler = new DownloadHandlerBuffer();
                request.SetRequestHeader("Content-Type", "application/json");
                request.SetRequestHeader("Authorization", "Bearer " + AccessToken);
                request.timeout = 30;
                using var requestLifetime = Sandplay.Core.UnityRequestLifetime.Track(request, this);
                yield return request.SendWebRequest();
                if (requestEpoch != Sandplay.Data.LocalAccountStorage.Epoch || !requestGuard() || UserType != "normal" ||
                    request.result != UnityWebRequest.Result.Success) yield break;
                MeResponse response = null;
                try { response = JsonUtility.FromJson<MeResponse>(request.downloadHandler.text); }
                catch (ArgumentException) { }
                if (response == null || response.id != accountId || response.user_type != "psychologist") yield break;
                _userTypeRevision++;
                ApplyAccountResponse(response, _userTypeRevision, null);
            }
            finally { _legacyTherapistUpgradeInFlight = false; }
        }

        private void FetchMeInternal(Action<string> onSuccess, Action<string> onError,
            bool allowRefresh)
        {
            int userTypeRevision = _userTypeRevision;
            var credentialsCurrent = CaptureCredentialGuard();
            StartCoroutine(Get($"{BaseUrl}/auth/me/", AccessToken, json =>
            {
                if (!credentialsCurrent()) return;
                var me = JsonUtility.FromJson<MeResponse>(json);
                ApplyAccountResponse(me, userTypeRevision, onSuccess);
            }, error =>
            {
                if (!credentialsCurrent()) return;
                if (allowRefresh && IsAuthenticationError(error))
                {
                    RefreshAccessToken(
                        () => FetchMeInternal(onSuccess, onError, false),
                        onError);
                    return;
                }
                onError?.Invoke(error);
            }));
        }

        private void ApplyAccountResponse(MeResponse me, int userTypeRevision, Action<string> onSuccess)
        {
            UserId = me.id;
            RevenueCatUserId = me.revenuecatAppUserId;
            StoreSubscriptionState = me.subscriptionState;
            AccessSource = me.access_source ?? "";
            UserName = me.name;
            UserAvatarUrl = me.profile?.avatar_url ?? "";
            UserEmail = me.email;
            MustChangePassword = me.must_change_password;
            IsManagedTherapist = false;
            ManagedOrganizationId = me.managed_therapist?.organization_id ?? "";
            ManagedOrganizationName = me.managed_therapist?.organization_name ?? "";
            ManagedCanCreateClients = me.managed_therapist?.can_create_clients ?? false;
            ManagedCanCreateSchedules = me.managed_therapist?.can_create_schedules ?? false;
            ManagedCanHostSessions = me.managed_therapist?.can_host_sessions ?? false;
            ManagedCanCreateReports = me.managed_therapist?.can_create_reports ?? false;
            ManagedCanInviteClients = me.managed_therapist?.can_invite_clients ?? false;
            ManagedAllowExternalContacts = me.managed_therapist?.allow_external_contacts ?? false;
            // A profile GET started before a legacy upgrade can still carry the old role.
            if (userTypeRevision == _userTypeRevision) UserType = NormalizeAccountType(me.user_type);

            // Parse subscription expiration if present
            if (!string.IsNullOrEmpty(me.subscriptionExpireDate))
            {
                if (DateTime.TryParse(me.subscriptionExpireDate, out DateTime expires))
                    SubscriptionExpiresAt = expires;
                else
                    SubscriptionExpiresAt = null;
            }
            else
            {
                SubscriptionExpiresAt = null;
            }

            SaveToPrefs();
            RevenueCatManager.Instance?.IdentifyUser(RevenueCatAppUserId);
            OnAccountStatusChanged?.Invoke();
            UpgradeLegacyPersonalAccount();
            onSuccess?.Invoke(UserName);
        }

        /// <summary>
        /// Fetches all objects from all public catalogs. No auth required.
        /// </summary>
        public void FetchPublicCatalog(
            Action<Sandplay.Objects.NetworkCatalogItem[]> onSuccess,
            Action<string> onError)
        {
            StartCoroutine(Get($"{BaseUrl}/catalogs/public/", null, json =>
            {
                var items = Sandplay.Objects.ObjectSizing.ParseCatalog(json);
                onSuccess?.Invoke(Sandplay.Objects.SmartLinearCatalog.WithDefaults(items));
            }, onError));
        }

        /// <summary>
        /// Fetches the signed-in user's complete usable library: official/public,
        /// their own catalogs, and active therapist-clinic catalogs.
        /// </summary>
        public void FetchLibraryCatalog(
            Action<Sandplay.Objects.NetworkCatalogItem[]> onSuccess,
            Action<string> onError)
        {
            if (!IsLoggedIn)
            {
                FetchPublicCatalog(onSuccess, onError);
                return;
            }

            StartCoroutine(Get($"{BaseUrl}/catalogs/library/", AccessToken, json =>
            {
                var items = Sandplay.Objects.ObjectSizing.ParseCatalog(json);
                onSuccess?.Invoke(Sandplay.Objects.SmartLinearCatalog.WithDefaults(items));
            }, onError));
        }

        /// <summary>
        /// Generate an AI-assisted reflection through the authenticated backend.
        /// The Bailian API key and safety prompt stay on the server.
        /// </summary>
        public void RequestAiReflection(Sandplay.AI.AnalysisPayload payload,
            string screenshotB64, string language,
            Action<string, string> onSuccess, Action<string> onError)
        {
            if (!IsLoggedIn) { onError?.Invoke("Not logged in"); return; }

            string sessionJson = payload == null ? "{}" : JsonUtility.ToJson(payload);
            var body = "{" +
                "\"language\":\"" + EscapeForJson(language) + "\"," +
                "\"session_data\":" + sessionJson + "," +
                "\"screenshot_base64\":\"" + EscapeForJson(screenshotB64) + "\"" +
                "}";

            int requestUser = UserId; string requestToken = AccessToken;
            string key = ReflectionRequestKey(requestUser, requestToken, body);
            string operationId = GetReflectionOperationId(key);
            body = "{\"operation_id\":\"" + operationId + "\"," + body.Substring(1);
            bool Current() => UserId == requestUser && AccessToken == requestToken;
            StartCoroutine(Post($"{BaseUrl}/analysis/reflect/", body, requestToken, json =>
            {
                if (!Current()) return;
                var response = JsonUtility.FromJson<AiReflectionResponse>(json);
                if (response == null || string.IsNullOrEmpty(response.reflection))
                {
                    onError?.Invoke("The reflection service returned an empty response.");
                    return;
                }
                ForgetReflectionOperation(key);
                onSuccess?.Invoke(response.reflection, response.model);
            }, error =>
            {
                if (!Current()) return;
                // Known terminal failures can start a new operation. Ambiguous
                // network failures retain the ID so retry cannot charge twice.
                if (ReflectionFailureFinalized(error))
                    ForgetReflectionOperation(key);
                onError?.Invoke(error);
            }));
        }

        /// <summary>
        /// Save an AI-assisted reflection record to the cloud. Returns the new record UUID via onSuccess.
        /// </summary>
        public void RequireRichReportServer(Action ready, Action<string> unavailable)
        {
            if (!IsLoggedIn) { unavailable?.Invoke("Sign in before exporting a report."); return; }
            string token = AccessToken; int user = UserId;
            int epoch = Sandplay.Data.LocalAccountStorage.Epoch;
            bool Current() => IsLoggedIn && UserId == user && Sandplay.Data.LocalAccountStorage.Epoch == epoch;
            StartCoroutine(Get(BaseUrl + "/analysis/report-editor/", token, json =>
            {
                if (!Current()) return;
                if (ParseField(json, "document_format") == "html-v1") ready?.Invoke();
                else unavailable?.Invoke("The server needs the report-editor update before it can preserve report formatting and images.");
            }, _ => { if (Current()) unavailable?.Invoke("Formatted report export is not available on this server yet. Your report is saved on this device."); }));
        }

        public void SaveAnalysisRecord(string resultText, string screenshotB64, string modelUsed,
            Action<string> onSuccess, Action<string> onError, string richHtml = null)
        {
            SaveAnalysisRecord(resultText, screenshotB64, modelUsed, null, null, null, null,
                onSuccess, onError, richHtml);
        }

        public void SaveAnalysisRecord(string resultText, string screenshotB64, string modelUsed,
            string organizationId, string organizationClientId, string operationId, string tableName,
            Action<string> onSuccess, Action<string> onError, string richHtml = null)
        {
            if (!IsLoggedIn) { onError?.Invoke("Not logged in"); return; }

            // screenshot_b64 is pure base64 (no quoting issues); result text needs full escape
            var body = "{" +
                "\"model_used\":\"" + EscapeForJson(modelUsed) + "\"," +
                "\"prompt_snapshot\":\"" + EscapeForJson(resultText) + "\"," +
                "\"raw_response\":\"" + EscapeForJson(resultText) + "\"," +
                "\"parsed_result\":" + (string.IsNullOrEmpty(richHtml) ? "{}" : "{\"rich_html\":\"" + EscapeForJson(richHtml) + "\"}") + "," +
                "\"tokens_used\":0," +
                "\"cost_fen\":0," +
                "\"screenshot_b64\":\"" + (screenshotB64 ?? "") + "\"" +
                (string.IsNullOrEmpty(operationId) ? "" :
                    ",\"operation_id\":\"" + EscapeForJson(operationId) + "\"") +
                (string.IsNullOrEmpty(tableName) ? "" :
                    ",\"table_name\":\"" + EscapeForJson(tableName) + "\"") +
                (string.IsNullOrEmpty(organizationId) ? "" :
                    ",\"organization_id\":\"" + EscapeForJson(organizationId) + "\"," +
                    "\"organization_client_id\":\"" + EscapeForJson(organizationClientId) + "\"") +
                "}";

            StartCoroutine(Post($"{BaseUrl}/analysis/", body, AccessToken, json =>
            {
                var id = ParseField(json, "id");
                onSuccess?.Invoke(id ?? "");
            }, onError));
        }

        /// <summary>
        /// Download the PDF report for an analysis record. Returns raw PDF bytes via onSuccess.
        /// </summary>
        public void DownloadReceivedReportPdf(string reportId, Action<byte[]> onSuccess, Action<string> onError)
        {
            if (!Guid.TryParse(reportId, out _)) { onError?.Invoke("Invalid report ID"); return; }
            StartCoroutine(GetBytes($"{BaseUrl}/community/reports/received/{reportId}/pdf/", AccessToken, onSuccess, onError));
        }

        public void DownloadAnalysisPdf(string analysisId,
            Action<byte[]> onSuccess, Action<string> onError)
        {
            StartCoroutine(GetBytes($"{BaseUrl}/analysis/{analysisId}/pdf/", AccessToken,
                onSuccess, onError));
        }

        /// <summary>
        /// Render the current reflection directly. The server atomically enforces
        /// PDF allowance and does not require a cloud AnalysisRecord first.
        /// </summary>
        public void ExportReflectionPdf(string operationId, string reportText,
            string screenshotB64, string tableName, string modelUsed,
            Action<byte[]> onSuccess, Action onLimitReached, Action<string> onError, string richHtml = null)
        {
            if (!IsLoggedIn) { onError?.Invoke("Not logged in"); return; }
            var body = "{" +
                "\"operation_id\":\"" + EscapeForJson(operationId) + "\"," +
                "\"report_text\":\"" + EscapeForJson(reportText ?? "") + "\"," +
                "\"rich_html\":\"" + EscapeForJson(richHtml ?? "") + "\"," +
                "\"screenshot_base64\":\"" + (screenshotB64 ?? "") + "\"," +
                "\"table_name\":\"" + EscapeForJson(tableName ?? "") + "\"," +
                "\"model_used\":\"" + EscapeForJson(modelUsed ?? "") + "\"" +
                "}";
            StartCoroutine(PostBytes($"{BaseUrl}/analysis/export-pdf/", body, AccessToken,
                onSuccess, onLimitReached, onError));
        }

        /// <summary>
        /// Compatibility notification for older flows. The server decides whether the operation was already metered.
        /// </summary>
        public void ConsumeFreeFeature(string feature, Action<int> onAllowed,
            Action onLimitReached, Action<string> onError)
        {
            if (!IsLoggedIn)
            {
                onError?.Invoke("Not logged in");
                return;
            }

            var body = $"{{\"feature\":\"{Escape(feature)}\"}}";
            StartCoroutine(Post($"{BaseUrl}/auth/usage/", body, AccessToken, json =>
            {
                var response = JsonUtility.FromJson<FreeTierConsumeResponse>(json);
                if (response != null && response.allowed)
                    onAllowed?.Invoke(response.remaining);
                else
                    onLimitReached?.Invoke();
            }, error =>
            {
                if (!string.IsNullOrEmpty(error) &&
                    (error.IndexOf("limit reached", StringComparison.OrdinalIgnoreCase) >= 0 ||
                     error.IndexOf("HTTP 403", StringComparison.OrdinalIgnoreCase) >= 0))
                    onLimitReached?.Invoke();
                else
                    onError?.Invoke(error);
            }));
        }

        /// <summary>
        /// Fetch an Agora RTC token for joining a voice/video channel.
        /// Returns token + appId via onSuccess.
        /// </summary>
        public void FetchAgoraToken(string channelName, string rtcGrant,
            Action<string, string> onSuccess, Action<string> onError)
        {
            FetchAgoraCredentials(channelName, rtcGrant, (token, app, _) => onSuccess?.Invoke(token, app), onError);
        }

        public void FetchAgoraCredentials(string channelName, string rtcGrant,
            Action<string, string, int> onSuccess, Action<string> onError)
        {
            if (!IsLoggedIn) { onError?.Invoke("Not logged in"); return; }
            var current = CaptureAccountGuard();
            Action<string> Guard(Action<string> callback) => GuardAgoraTokenResponse(current, callback, onError);
            var body = $"{{\"channel_name\":\"{Escape(channelName)}\",\"rtc_grant\":\"{Escape(rtcGrant)}\"}}";
            StartCoroutine(Post($"{BaseUrl}/boards/agora-token/", body, AccessToken,
                Guard(json => CompleteAgoraTokenResponse(json, onSuccess, onError)), Guard(onError)));
        }

        private static Action<string> GuardAgoraTokenResponse(Func<bool> current,
            Action<string> callback, Action<string> onError)
        {
            return response =>
            {
                if (!current()) { onError?.Invoke("Account changed. Please connect again."); return; }
                callback?.Invoke(response);
            };
        }

        private static void CompleteAgoraTokenResponse(string json, Action<string, string, int> onSuccess,
            Action<string> onError)
        {
            AgoraTokenResponse response;
            try { response = JsonUtility.FromJson<AgoraTokenResponse>(json); }
            catch (ArgumentException)
            {
                onError?.Invoke("Invalid token response from server.");
                return;
            }
            if (response == null || string.IsNullOrWhiteSpace(response.token) || string.IsNullOrWhiteSpace(response.app_id))
            {
                onError?.Invoke("Invalid token response from server.");
                return;
            }
            // Earlier servers issued a fixed 120-second token and only returned a UTC timestamp.
            onSuccess?.Invoke(response.token, response.app_id, response.expires_in > 0 ? response.expires_in : 120);
        }

        private sealed class RefreshWaiter
        {
            public Action Success;
            public Action<string> Error;
        }
        private Func<bool> _refreshCredentials;
        private List<RefreshWaiter> _refreshWaiters;

        private void RefreshAccessToken(Action onSuccess, Action<string> onError)
        {
            if (RequiresSignIn || string.IsNullOrEmpty(RefreshToken))
            {
                RequireCloudSignIn();
                onError?.Invoke("Session expired. Please sign in again.");
                return;
            }
            // Launch checks and foreground actions can expire together. Refresh once,
            // then complete every waiting action with the same credential result.
            if (_refreshCredentials != null && _refreshCredentials())
            {
                _refreshWaiters.Add(new RefreshWaiter { Success = onSuccess, Error = onError });
                return;
            }
            var current = CaptureCredentialGuard();
            var waiters = new List<RefreshWaiter> { new RefreshWaiter { Success = onSuccess, Error = onError } };
            _refreshCredentials = current;
            _refreshWaiters = waiters;
            void Complete(string error)
            {
                if (ReferenceEquals(_refreshWaiters, waiters))
                { _refreshCredentials = null; _refreshWaiters = null; }
                foreach (var waiter in waiters)
                {
                    try
                    {
                        if (error == null) waiter.Success?.Invoke();
                        else waiter.Error?.Invoke(error);
                    }
                    catch (Exception ex) { Debug.LogException(ex); }
                }
            }
            long refreshStatus = 0;
            var body = $"{{\"refresh\":\"{Escape(RefreshToken)}\"}}";
            StartCoroutine(Post($"{BaseUrl}/auth/token/refresh/", body, null, json =>
            {
                if (!current()) { Complete("Account changed. Please connect again."); return; }
                TokenResponse response;
                try { response = JsonUtility.FromJson<TokenResponse>(json); }
                catch (Exception) { Complete("Session service unavailable. Please try again."); return; }
                if (response == null || string.IsNullOrEmpty(response.access))
                { Complete("Session service unavailable. Please try again."); return; }
                AccessToken = response.access;
                if (!string.IsNullOrEmpty(response.refresh)) RefreshToken = response.refresh;
                _rejectedCredentials = null;
                SaveToPrefs();
                Complete(null);
            }, error => HandleRefreshFailure(current, Complete, refreshStatus),
                onHttpStatus: code => refreshStatus = code, refreshingToken: true));
        }

        private void HandleRefreshFailure(Func<bool> current, Action<string> complete, long status)
        {
            if (!current()) { complete("Account changed. Please connect again."); return; }
            // Only a definitive rejection of refresh credentials requires login.
            // DNS, offline, TLS, timeouts and server errors remain retryable.
            if (status == 401)
            {
                RequireCloudSignIn();
                complete("Session expired. Please sign in again.");
            }
            else complete("Session service unavailable. Please try again.");
        }

        private void CompleteEmailLogin(string region, string access, string refresh, int attempt,
            Action<string> success, Action<string> error, Action<Action> confirmSwitch)
        {
            var current = CaptureLoginContext();
            // Verify the replacement identity before publishing new credentials. A
            // temporary UserId=0 would invalidate the existing board workspace.
            StartCoroutine(Get($"{AccountRegion.ApiFor(region)}/auth/me/", access, json =>
            {
                if (attempt != _loginAttempt || !current()) return;
                MeResponse me;
                try { me = JsonUtility.FromJson<MeResponse>(json); }
                catch (Exception) { error?.Invoke("Invalid account response. Please retry."); return; }
                if (me == null || me.id <= 0) { error?.Invoke("Invalid account response. Please retry."); return; }
                FinishAuthenticatedLogin(region, access, refresh, me, current, success, error, confirmSwitch);
            }, message => { if (attempt == _loginAttempt && current()) error?.Invoke(message); }, false, verifyingLogin: true));
        }

        private void FinishAuthenticatedLogin(string region, string access, string refresh, MeResponse me, Func<bool> current,
            Action<string> success, Action<string> error, Action<Action> confirmSwitch)
        {
            void Finish(bool activateRegion)
            {
                if (activateRegion && !AccountRegion.ActivateAfterAuthentication(region))
                {
                    error?.Invoke("Save your current table before switching accounts.");
                    return;
                }
                AccessToken = access;
                RefreshToken = refresh ?? "";
                _rejectedCredentials = null;
                ApplyAccountResponse(me, _userTypeRevision, name =>
                { InitializeAccountAccess(); success?.Invoke(name); });
            }

            if (UserId > 0 && (region != AccountRegion.Current || !CanResumeCloudIdentity(UserId, me.id)))
            {
                if (confirmSwitch == null)
                {
                    error?.Invoke(Localization.Text("Please sign in with the original account. To switch accounts, sign out first.",
                        "请使用原账户重新登录。切换账户请先退出登录。"));
                    return;
                }
                confirmSwitch(() =>
                {
                    if (!current()) { error?.Invoke(Localization.Text("Account changed. Sign in again.", "账户已变更，请重新登录。")); return; }
                    SignOut();
                    if (UserId != 0) { error?.Invoke(Localization.Text("Save your open board before switching accounts.", "请先保存当前沙盘，再切换账户。")); return; }
                    Finish(true);
                });
                return;
            }
            Finish(!IsLoggedIn || UserId == 0);
        }

        internal static bool CanResumeCloudIdentity(int expected, int actual) => expected > 0 && expected == actual;

        private Func<bool> CaptureCredentialGuard()
        {
            int user = UserId;
            string access = AccessToken, refresh = RefreshToken;
            return () => this != null && UserId == user && AccessToken == access && RefreshToken == refresh;
        }

        // Public login and recovery requests belong to an identity, not an access-token lifetime.
        private Func<bool> CaptureLoginContext()
        {
            int user = UserId, attempt = _loginAttempt;
            string region = AccountRegion.Current;
            return () => this != null && UserId == user && _loginAttempt == attempt && AccountRegion.Current == region;
        }

        private Func<bool> CaptureAccountGuard()
        {
            int user = UserId;
            int epoch = Sandplay.Data.LocalAccountStorage.Epoch;
            return () => this != null && IsLoggedIn && user > 0 && UserId == user &&
                Sandplay.Data.LocalAccountStorage.Epoch == epoch;
        }

        // ── HTTP helpers ──────────────────────────────────────────────────────

        private const int DefaultRequestTimeoutSeconds = 30;
        private const int UploadRequestTimeoutSeconds = 180;
        // A 401 can be followed by token refresh and one retry of the upload.
        internal const int ScheduledTestUploadWatchdogSeconds = 2 * UploadRequestTimeoutSeconds + 15;
        private const int AiRequestTimeoutSeconds = 200;

        private static void ApplyRequestTimeout(UnityWebRequest request, string url, bool isUpload = false)
        {
            int timeout = isUpload ? UploadRequestTimeoutSeconds : DefaultRequestTimeoutSeconds;

            if (url.EndsWith("/analysis/reflect/", StringComparison.Ordinal))
                timeout = AiRequestTimeoutSeconds;
            else if (url.Contains("/auth/schedules/tests/") && url.EndsWith("/attempt/", StringComparison.Ordinal))
                timeout = UploadRequestTimeoutSeconds; // Full saved tables can be several megabytes.
            else if (url.EndsWith("/boards/agora-token/", StringComparison.Ordinal) ||
                     url.EndsWith("/voice/", StringComparison.Ordinal))
                timeout = 8;
            else if (url.Contains("/auth/relay/ticket/") || url.Contains("/auth/token/refresh/"))
                timeout = 4;
            else if (url.EndsWith("/auth/access/local-leases/", StringComparison.Ordinal) ||
                     url.Contains("/auth/social/"))
                timeout = 15;

            request.timeout = timeout;
        }

        private IEnumerator Post(string url, string jsonBody, string token,
            Action<string> onSuccess, Action<string> onError, bool allowTokenRefresh = true,
            Action<long> onHttpStatus = null, bool refreshingToken = false)
        {
            if (BlockRejectedSession(token, onError)) yield break;
            using var req = new UnityWebRequest(url, "POST");
            bool isLargeUpload = url.EndsWith("/analysis/", StringComparison.Ordinal) ||
                                 url.Contains("/cloud/v1/");
            ApplyRequestTimeout(req, url, isLargeUpload);
            req.uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(jsonBody));
            req.downloadHandler = new DownloadHandlerBuffer();
            req.SetRequestHeader("Content-Type", "application/json");
            if (!string.IsNullOrEmpty(token))
                req.SetRequestHeader("Authorization", "Bearer " + token);

            var requestGuard = string.IsNullOrEmpty(token) ? CaptureLoginContext() :
                UserId > 0 ? CaptureAccountGuard() : CaptureCredentialGuard();
            int requestEpoch = Sandplay.Data.LocalAccountStorage.Epoch;

            if(Sandplay.Core.UnityRequestLifetime.IsStopping){req.Dispose();yield break;}
            using var requestLifetime=Sandplay.Core.UnityRequestLifetime.Track(req,this);
            yield return req.SendWebRequest();

            if (!refreshingToken && (requestEpoch != Sandplay.Data.LocalAccountStorage.Epoch || !requestGuard())) yield break;
            onHttpStatus?.Invoke(req.responseCode);

            if (req.responseCode == 401 && allowTokenRefresh && !string.IsNullOrEmpty(token))
            {
                RetryWithFreshAccessToken(token,
                    () => StartCoroutine(Post(url, jsonBody, AccessToken, onSuccess, onError,
                        false, onHttpStatus)), onError);
                yield break;
            }

            if (req.responseCode == 401 && token == AccessToken && !string.IsNullOrEmpty(token))
                RequireCloudSignIn();
            if (req.result == UnityWebRequest.Result.Success ||
                req.responseCode == 201)
            {
                InvalidateAccess();
                onSuccess?.Invoke(req.downloadHandler.text);
            }
            else
            {
                string msg = RequestFailure(req);
                onError?.Invoke(msg);
            }
        }

        private IEnumerator Get(string url, string token,
            Action<string> onSuccess, Action<string> onError, bool allowTokenRefresh = true, bool verifyingLogin = false)
        {
            if (BlockRejectedSession(token, onError)) yield break;
            var req = UnityWebRequest.Get(url);
            ApplyRequestTimeout(req, url);
            req.SetRequestHeader("Content-Type", "application/json");
            if (!string.IsNullOrEmpty(token))
                req.SetRequestHeader("Authorization", "Bearer " + token);

            // A cached offline user can have an ID and no access token during sign-in.
            var requestGuard = verifyingLogin || string.IsNullOrEmpty(token) ? CaptureLoginContext() :
                UserId > 0 ? CaptureAccountGuard() : CaptureCredentialGuard();
            int requestEpoch = Sandplay.Data.LocalAccountStorage.Epoch;

            if(Sandplay.Core.UnityRequestLifetime.IsStopping){req.Dispose();yield break;}
            using var requestLifetime=Sandplay.Core.UnityRequestLifetime.Track(req,this);
            yield return req.SendWebRequest();

            if (requestEpoch != Sandplay.Data.LocalAccountStorage.Epoch || !requestGuard()) yield break;

            if (req.responseCode == 401 && allowTokenRefresh && !string.IsNullOrEmpty(token))
            {
                RetryWithFreshAccessToken(token,
                    () => StartCoroutine(Get(url, AccessToken, onSuccess, onError, false)), onError);
                yield break;
            }

            if (req.responseCode == 401 && token == AccessToken && !string.IsNullOrEmpty(token))
                RequireCloudSignIn();
            if (req.result == UnityWebRequest.Result.Success)
                onSuccess?.Invoke(req.downloadHandler.text);
            else
                onError?.Invoke(RequestFailure(req));
        }

        private void RetryWithFreshAccessToken(string rejectedToken, Action retry, Action<string> onError)
        {
            var current = CaptureAccountGuard();
            void Resume() { if (current()) retry(); }
            // Another request may already have renewed the same account's token.
            if (!RequiresSignIn && !string.IsNullOrEmpty(AccessToken) && AccessToken != rejectedToken)
                Resume();
            else
                RefreshAccessToken(Resume, error => { if (current()) onError?.Invoke(error); });
        }

        private IEnumerator GetBytes(string url, string token,
            Action<byte[]> onSuccess, Action<string> onError)
        {
            var req = UnityWebRequest.Get(url);
            ApplyRequestTimeout(req, url);
            if (!string.IsNullOrEmpty(token))
                req.SetRequestHeader("Authorization", "Bearer " + token);

            var requestGuard = CaptureCredentialGuard();
            int requestEpoch = Sandplay.Data.LocalAccountStorage.Epoch;

            if(Sandplay.Core.UnityRequestLifetime.IsStopping){req.Dispose();yield break;}
            using var requestLifetime=Sandplay.Core.UnityRequestLifetime.Track(req,this);
            yield return req.SendWebRequest();

            if (requestEpoch != Sandplay.Data.LocalAccountStorage.Epoch || !requestGuard()) yield break;

            if (req.result == UnityWebRequest.Result.Success)
                onSuccess?.Invoke(req.downloadHandler.data);
            else
                onError?.Invoke(RequestFailure(req));
        }

        private IEnumerator PostBytes(string url, string jsonBody, string token,
            Action<byte[]> onSuccess, Action onForbidden, Action<string> onError)
        {
            using var req = new UnityWebRequest(url, "POST");
            ApplyRequestTimeout(req, url, true);
            req.uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(jsonBody));
            req.downloadHandler = new DownloadHandlerBuffer();
            req.SetRequestHeader("Content-Type", "application/json");
            if (!string.IsNullOrEmpty(token))
                req.SetRequestHeader("Authorization", "Bearer " + token);

            var requestGuard = CaptureCredentialGuard();
            int requestEpoch = Sandplay.Data.LocalAccountStorage.Epoch;
            if(Sandplay.Core.UnityRequestLifetime.IsStopping){req.Dispose();yield break;}
            using var requestLifetime=Sandplay.Core.UnityRequestLifetime.Track(req,this);
            yield return req.SendWebRequest();
            if (requestEpoch != Sandplay.Data.LocalAccountStorage.Epoch || !requestGuard()) yield break;

            if (req.result == UnityWebRequest.Result.Success)
            {
                InvalidateAccess();
                onSuccess?.Invoke(req.downloadHandler.data);
            }
            else if (req.responseCode == 403)
                onForbidden?.Invoke();
            else
                onError?.Invoke(RequestFailure(req));
        }

        private static string RequestFailure(UnityWebRequest request)
        {
            if (request.responseCode > 0)
            {
                string body = request.downloadHandler.text;
                if (request.responseCode == 400 && request.method == "POST" &&
                    request.url.EndsWith("/cloud/v1/personal-clients/", StringComparison.Ordinal))
                    return ClientSyncValidationError(body) ?? ExtractError(body, request.responseCode);
                return ExtractError(body, request.responseCode);
            }
            string error = request.error ?? "";
            if (error.IndexOf("certificate", StringComparison.OrdinalIgnoreCase) >= 0 ||
                error.IndexOf("SSL", StringComparison.OrdinalIgnoreCase) >= 0 ||
                error.IndexOf("TLS", StringComparison.OrdinalIgnoreCase) >= 0)
                return Sandplay.Core.Localization.Text("The server's security certificate could not be verified. Check your network or proxy connection and retry.", "无法验证服务器的安全证书，请检查网络或代理连接后重试。");
            if (error.IndexOf("timed out", StringComparison.OrdinalIgnoreCase) >= 0 ||
                error.IndexOf("timeout", StringComparison.OrdinalIgnoreCase) >= 0)
                return Sandplay.Core.Localization.Text("The request timed out before a server response arrived. Please retry.", "请求超时，尚未收到服务器响应，请重试。");
            return Sandplay.Core.Localization.Text("Could not connect to the server. Check your connection and retry.", "无法连接服务器，请检查网络连接后重试。");
        }

        private static string ClientSyncValidationError(string body)
        {
            if (string.IsNullOrEmpty(body)) return null;
            try
            {
                if (!(Newtonsoft.Json.Linq.JToken.Parse(body) is Newtonsoft.Json.Linq.JObject fields)) return null;
                // A validation error may echo a rejected value. Use app copy for these private profile fields.
                if (fields["Name"] != null) return Localization.Get("clients.invalid_receiver_name");
                if (fields["Email"] != null) return Localization.Get("clients.invalid_receiver_email");
                if (fields["Phone"] != null) return Localization.Get("clients.invalid_receiver_phone");
                if (fields["Relationship"] != null) return Localization.Get("clients.invalid_receiver_relationship");
                if (fields["ReportReceiver"] != null || fields["ClientSelf"] != null || fields["IncludeClient"] != null)
                    return FriendsClient.Text("Check the client's report recipient settings.", "请检查来访者的报告接收人设置。");
                if (fields["record_json"] != null)
                    return FriendsClient.Text("The server rejected the client profile data.", "服务器拒绝了来访者资料。");
                if (fields["photo_base64"] != null)
                    return FriendsClient.Text("The server rejected the client photo.", "服务器拒绝了来访者照片。");
            }
            catch (Newtonsoft.Json.JsonException) { }
            return null;
        }

        private static string ExtractError(string body, long code)
        {
            if (!string.IsNullOrEmpty(body))
            {
                try
                {
                    var token = Newtonsoft.Json.Linq.JToken.Parse(body);
                    var rootMessage = ApiErrorText(token);
                    if (!string.IsNullOrEmpty(rootMessage)) return rootMessage;
                    if (!(token is Newtonsoft.Json.Linq.JObject fields)) return $"HTTP {code}";
                    foreach (string field in new[] { "detail", "non_field_errors" })
                    {
                        var message = ApiErrorText(fields[field]);
                        if (!string.IsNullOrEmpty(message)) return message;
                    }
                    // Only surface known validation fields. Unknown server fields may contain
                    // request data or tokens that should not be displayed in the UI.
                    foreach (string field in new[] { "email", "password", "name", "user_type", "language",
                        "marketing_email_consent", "new_password", "current_password", "action", "device_id",
                        "operation_id", "capability", "lease_id", "receipt", "therapist_code", "id",
                        "client_code", "organization_id", "organization_client_id", "starts_at",
                        "utc_offset_minutes", "nonce", "room", "room_code" })
                    {
                        var message = ApiErrorText(fields[field]);
                        if (string.IsNullOrEmpty(message)) continue;
                        if (field == "therapist_code") return message;
                        string label = field == "user_type" ? "Account type" : field.Replace('_', ' ');
                        return char.ToUpperInvariant(label[0]) + label.Substring(1) + ": " + message;
                    }
                }
                catch (Newtonsoft.Json.JsonException) { }
            }
            return $"HTTP {code}";
        }

        private static string ApiErrorText(Newtonsoft.Json.Linq.JToken value)
        {
            if (value == null) return null;
            if (value.Type == Newtonsoft.Json.Linq.JTokenType.String)
                return ((string)value)?.Trim();
            if (value is Newtonsoft.Json.Linq.JArray errors)
            {
                foreach (var error in errors)
                {
                    var message = ApiErrorText(error);
                    if (!string.IsNullOrEmpty(message)) return message;
                }
            }
            return null;
        }

        private static bool IsAuthenticationError(string error)
        {
            if (string.IsNullOrEmpty(error)) return false;
            return error.IndexOf("token", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   error.IndexOf("authentication credentials",
                       StringComparison.OrdinalIgnoreCase) >= 0 ||
                   error.IndexOf("HTTP 401", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        /// Minimal field extractor — avoids a full JSON library dependency.
        private static string ParseField(string json, string field)
        {
            if (string.IsNullOrEmpty(json) || string.IsNullOrEmpty(field)) return null;

            string key = $"\"{field}\"";
            int idx = json.IndexOf(key, StringComparison.Ordinal);
            if (idx < 0) return null;
            int colon = json.IndexOf(':', idx + key.Length);
            if (colon < 0) return null;
            int start = json.IndexOf('"', colon + 1);
            if (start < 0) return null;
            int end = json.IndexOf('"', start + 1);
            if (end < 0) return null;
            return json.Substring(start + 1, end - start - 1);
        }

        private static string Escape(string s) =>
            (s ?? "").Replace("\\", "\\\\").Replace("\"", "\\\"");

        /// Full JSON string escape (handles newlines and all control chars).
        private static string EscapeForJson(string s) =>
            (s ?? "").Replace("\\", "\\\\")
             .Replace("\"", "\\\"")
             .Replace("\n", "\\n")
             .Replace("\r", "\\r")
             .Replace("\t", "\\t");

        // ── Catalog Object Upload ─────────────────────────────────────────────

        /// <summary>
        /// Upload a file (GLB model or thumbnail image) to the backend.
        /// Returns a coroutine that yields FileUploadResult with the file URL on success.
        /// Backend endpoint: POST /api/catalogs/upload/
        /// Expected response: { "url": "https://..." }
        /// </summary>
        public FileUploadResult UploadFile(byte[] fileData, string fileName, string mimeType)
        {
            return new FileUploadResult(this, fileData, fileName, mimeType);
        }

        /// <summary>
        /// Create a new catalog object in the specified catalog.
        /// Returns a coroutine that yields CatalogObjectResult with the created object on success.
        /// Backend endpoint: POST /api/catalogs/{catalogId}/objects/
        /// </summary>
        public CatalogObjectResult CreateCatalogObject(string catalogId, UI.CatalogObjectCreateRequest objectData)
        {
            return new CatalogObjectResult(this, catalogId, objectData);
        }

        /// <summary>
        /// Fetch all catalogs owned by the current user.
        /// Backend endpoint: GET /api/catalogs/
        /// </summary>
        public UserCatalogsResult FetchUserCatalogs()
        {
            return new UserCatalogsResult(this);
        }

        /// <summary>
        /// Fetch all objects in a specific catalog.
        /// Backend endpoint: GET /api/catalogs/{catalogId}/objects/
        /// </summary>
        public CatalogObjectsResult FetchCatalogObjects(string catalogId)
        {
            return new CatalogObjectsResult(this, catalogId);
        }

        /// <summary>
        /// Delete a catalog object.
        /// Backend endpoint: DELETE /api/catalogs/{catalogId}/objects/{objectId}/
        /// </summary>
        public DeleteObjectResult DeleteCatalogObject(string catalogId, string objectId)
        {
            return new DeleteObjectResult(this, catalogId, objectId);
        }

        /// <summary>
        /// Create a new catalog for the current user.
        /// </summary>
        public CreateCatalogResult CreateCatalog(string catalogName, string visibility = "private")
        {
            return new CreateCatalogResult(this, catalogName, visibility);
        }

        public CatalogUpdateResult UpdateCatalogVisibility(string catalogId, string visibility)
        {
            return new CatalogUpdateResult(this, catalogId, visibility);
        }

        internal IEnumerator UploadFileCoroutine(byte[] fileData, string fileName, string mimeType,
            Action<string, string> onSuccess, Action<string> onError)
        {
            if (!IsLoggedIn)
            {
                onError?.Invoke("Not logged in");
                yield break;
            }

            if (fileData == null || fileData.Length == 0 || string.IsNullOrEmpty(fileName))
            {
                onError?.Invoke("Missing file data");
                yield break;
            }

            if (string.IsNullOrEmpty(mimeType))
                mimeType = "application/octet-stream";

            // Create multipart form data
            var form = new WWWForm();
            form.AddBinaryData("file", fileData, fileName, mimeType);

            string uploadUrl = $"{BaseUrl}/catalogs/upload/";
            var req = UnityWebRequest.Post(uploadUrl, form);
            ApplyRequestTimeout(req, uploadUrl, isUpload: true);
            req.SetRequestHeader("Authorization", "Bearer " + AccessToken);

            var requestGuard = CaptureCredentialGuard();
            int requestEpoch = Sandplay.Data.LocalAccountStorage.Epoch;

            if(Sandplay.Core.UnityRequestLifetime.IsStopping){req.Dispose();yield break;}
            using var requestLifetime=Sandplay.Core.UnityRequestLifetime.Track(req,this);
            yield return req.SendWebRequest();

            if (requestEpoch != Sandplay.Data.LocalAccountStorage.Epoch || !requestGuard()) yield break;

            if (req.result == UnityWebRequest.Result.Success || req.responseCode == 201)
            {
                var response = req.downloadHandler.text;
                var url = ParseField(response, "url");
                var sha256 = ParseField(response, "sha256");
                if (string.IsNullOrEmpty(url))
                {
                    onError?.Invoke("Upload succeeded but no URL returned");
                }
                else
                {
                    onSuccess?.Invoke(url, sha256 ?? "");
                }
            }
            else
            {
                string msg = RequestFailure(req);
                onError?.Invoke(msg);
            }
        }

        internal IEnumerator CreateCatalogObjectCoroutine(string catalogId, UI.CatalogObjectCreateRequest objectData,
            Action<string> onSuccess, Action<string> onError)
        {
            if (!IsLoggedIn)
            {
                onError?.Invoke("Not logged in");
                yield break;
            }

            if (string.IsNullOrEmpty(catalogId) || objectData == null)
            {
                onError?.Invoke("Missing catalog object data");
                yield break;
            }

            // Build JSON payload
            var tags = objectData.tags ?? Array.Empty<string>();
            var tagsJson = string.Join(",", tags.Select(t => $"\"{EscapeForJson(t)}\""));
            var json = $@"{{
                ""display_name"":""{EscapeForJson(objectData.display_name)}"",
                ""category"":""{EscapeForJson(objectData.category)}"",
                ""tags"":[{tagsJson}],
                ""description"":""{EscapeForJson(objectData.description)}"",
                ""model_url"":""{EscapeForJson(objectData.model_url)}"",
                ""thumbnail_url"":""{EscapeForJson(objectData.thumbnail_url)}"",
                ""model_hash"":""{EscapeForJson(objectData.model_hash)}""
            }}";

            string url = $"{BaseUrl}/catalogs/{catalogId}/objects/";
            var req = new UnityWebRequest(url, "POST");
            ApplyRequestTimeout(req, url);
            req.uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(json));
            req.downloadHandler = new DownloadHandlerBuffer();
            req.SetRequestHeader("Content-Type", "application/json");
            req.SetRequestHeader("Authorization", "Bearer " + AccessToken);

            var requestGuard = CaptureCredentialGuard();
            int requestEpoch = Sandplay.Data.LocalAccountStorage.Epoch;

            if(Sandplay.Core.UnityRequestLifetime.IsStopping){req.Dispose();yield break;}
            using var requestLifetime=Sandplay.Core.UnityRequestLifetime.Track(req,this);
            yield return req.SendWebRequest();

            if (requestEpoch != Sandplay.Data.LocalAccountStorage.Epoch || !requestGuard()) yield break;

            if (req.result == UnityWebRequest.Result.Success || req.responseCode == 201)
            {
                onSuccess?.Invoke(req.downloadHandler.text);
            }
            else
            {
                string msg = RequestFailure(req);
                onError?.Invoke(msg);
            }
        }

        internal IEnumerator FetchUserCatalogsCoroutine(Action<string> onSuccess, Action<string> onError)
        {
            if (!IsLoggedIn)
            {
                onError?.Invoke("Not logged in");
                yield break;
            }

            string url = $"{BaseUrl}/catalogs/";
            var req = UnityWebRequest.Get(url);
            ApplyRequestTimeout(req, url);
            req.SetRequestHeader("Authorization", "Bearer " + AccessToken);

            var requestGuard = CaptureCredentialGuard();
            int requestEpoch = Sandplay.Data.LocalAccountStorage.Epoch;

            if(Sandplay.Core.UnityRequestLifetime.IsStopping){req.Dispose();yield break;}
            using var requestLifetime=Sandplay.Core.UnityRequestLifetime.Track(req,this);
            yield return req.SendWebRequest();

            if (requestEpoch != Sandplay.Data.LocalAccountStorage.Epoch || !requestGuard()) yield break;

            if (req.result == UnityWebRequest.Result.Success)
            {
                onSuccess?.Invoke(req.downloadHandler.text);
            }
            else
            {
                string msg = RequestFailure(req);
                onError?.Invoke(msg);
            }
        }

        internal IEnumerator FetchCatalogObjectsCoroutine(string catalogId,
            Action<string> onSuccess, Action<string> onError)
        {
            if (!IsLoggedIn)
            {
                onError?.Invoke("Not logged in");
                yield break;
            }

            if (string.IsNullOrEmpty(catalogId))
            {
                onError?.Invoke("Missing catalog ID");
                yield break;
            }

            string url = $"{BaseUrl}/catalogs/{catalogId}/objects/";
            var req = UnityWebRequest.Get(url);
            ApplyRequestTimeout(req, url);
            req.SetRequestHeader("Authorization", "Bearer " + AccessToken);

            var requestGuard = CaptureCredentialGuard();
            int requestEpoch = Sandplay.Data.LocalAccountStorage.Epoch;

            if(Sandplay.Core.UnityRequestLifetime.IsStopping){req.Dispose();yield break;}
            using var requestLifetime=Sandplay.Core.UnityRequestLifetime.Track(req,this);
            yield return req.SendWebRequest();

            if (requestEpoch != Sandplay.Data.LocalAccountStorage.Epoch || !requestGuard()) yield break;

            if (req.result == UnityWebRequest.Result.Success)
            {
                onSuccess?.Invoke(req.downloadHandler.text);
            }
            else
            {
                string msg = RequestFailure(req);
                onError?.Invoke(msg);
            }
        }

        internal IEnumerator DeleteCatalogObjectCoroutine(string catalogId, string objectId,
            Action onSuccess, Action<string> onError)
        {
            if (!IsLoggedIn)
            {
                onError?.Invoke("Not logged in");
                yield break;
            }

            if (string.IsNullOrEmpty(catalogId) || string.IsNullOrEmpty(objectId))
            {
                onError?.Invoke("Missing catalog or object ID");
                yield break;
            }

            string url = $"{BaseUrl}/catalogs/{catalogId}/objects/{objectId}/";
            var req = UnityWebRequest.Delete(url);
            ApplyRequestTimeout(req, url);
            req.SetRequestHeader("Authorization", "Bearer " + AccessToken);

            var requestGuard = CaptureCredentialGuard();
            int requestEpoch = Sandplay.Data.LocalAccountStorage.Epoch;

            if(Sandplay.Core.UnityRequestLifetime.IsStopping){req.Dispose();yield break;}
            using var requestLifetime=Sandplay.Core.UnityRequestLifetime.Track(req,this);
            yield return req.SendWebRequest();

            if (requestEpoch != Sandplay.Data.LocalAccountStorage.Epoch || !requestGuard()) yield break;

            if (req.result == UnityWebRequest.Result.Success || req.responseCode == 204)
            {
                onSuccess?.Invoke();
            }
            else
            {
                string msg = RequestFailure(req);
                onError?.Invoke(msg);
            }
        }

        internal IEnumerator CreateCatalogCoroutine(string catalogName, string visibility,
            Action<string> onSuccess, Action<string> onError)
        {
            if (!IsLoggedIn)
            {
                onError?.Invoke("Not logged in");
                yield break;
            }

            // Create JSON payload
            string json = $"{{\"name\":\"{EscapeForJson(catalogName)}\",\"visibility\":\"{EscapeForJson(visibility)}\"}}";
            byte[] bodyRaw = System.Text.Encoding.UTF8.GetBytes(json);

            string url = $"{BaseUrl}/catalogs/";
            var req = UnityWebRequest.Put(url, bodyRaw);
            ApplyRequestTimeout(req, url);
            req.method = "POST";  // Override PUT with POST
            req.SetRequestHeader("Content-Type", "application/json");
            req.SetRequestHeader("Authorization", "Bearer " + AccessToken);

            var requestGuard = CaptureCredentialGuard();
            int requestEpoch = Sandplay.Data.LocalAccountStorage.Epoch;

            if(Sandplay.Core.UnityRequestLifetime.IsStopping){req.Dispose();yield break;}
            using var requestLifetime=Sandplay.Core.UnityRequestLifetime.Track(req,this);
            yield return req.SendWebRequest();

            if (requestEpoch != Sandplay.Data.LocalAccountStorage.Epoch || !requestGuard()) yield break;

            if (req.result == UnityWebRequest.Result.Success || req.responseCode == 201)
            {
                try
                {
                    string response = req.downloadHandler.text;
                    string catalogId = ParseField(response, "id");
                    if (string.IsNullOrEmpty(catalogId))
                    {
                        onError?.Invoke("Catalog created but no ID returned");
                    }
                    else
                    {
                        onSuccess?.Invoke(catalogId);
                    }
                }
                catch (Exception ex)
                {
                    onError?.Invoke($"Parse error: {ex.Message}");
                }
            }
            else
            {
                string msg = RequestFailure(req);
                onError?.Invoke(msg);
            }
        }

        internal IEnumerator UpdateCatalogVisibilityCoroutine(string catalogId, string visibility,
            Action onSuccess, Action<string> onError)
        {
            if (!IsLoggedIn)
            {
                onError?.Invoke("Not logged in");
                yield break;
            }

            var body = Encoding.UTF8.GetBytes(
                $"{{\"visibility\":\"{EscapeForJson(visibility)}\"}}");
            string url = $"{BaseUrl}/catalogs/{catalogId}/";
            var req = new UnityWebRequest(url, "PATCH");
            ApplyRequestTimeout(req, url);
            req.uploadHandler = new UploadHandlerRaw(body);
            req.downloadHandler = new DownloadHandlerBuffer();
            req.SetRequestHeader("Content-Type", "application/json");
            req.SetRequestHeader("Authorization", "Bearer " + AccessToken);
            var requestGuard = CaptureCredentialGuard();
            int requestEpoch = Sandplay.Data.LocalAccountStorage.Epoch;
            if(Sandplay.Core.UnityRequestLifetime.IsStopping){req.Dispose();yield break;}
            using var requestLifetime=Sandplay.Core.UnityRequestLifetime.Track(req,this);
            yield return req.SendWebRequest();
            if (requestEpoch != Sandplay.Data.LocalAccountStorage.Epoch || !requestGuard()) yield break;

            if (req.result == UnityWebRequest.Result.Success)
                onSuccess?.Invoke();
            else
                onError?.Invoke(RequestFailure(req));
        }

        public IEnumerator MutateCatalogCoroutine(string path, string method, string field, string value,
            Action onSuccess, Action<string> onError)
        {
            if (!IsLoggedIn) { onError?.Invoke("Not logged in"); yield break; }
            string url = $"{BaseUrl}/{path}";
            using (var req = new UnityWebRequest(url, method))
            {
                ApplyRequestTimeout(req, url);
                req.downloadHandler = new DownloadHandlerBuffer();
                if (field != null)
                {
                    string json = "{\"" + EscapeForJson(field) + "\":\"" + EscapeForJson(value) + "\"}";
                    req.uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(json));
                    req.SetRequestHeader("Content-Type", "application/json");
                }
                req.SetRequestHeader("Authorization", "Bearer " + AccessToken);
                var guard = CaptureCredentialGuard();
                int epoch = Sandplay.Data.LocalAccountStorage.Epoch;
                if(Sandplay.Core.UnityRequestLifetime.IsStopping){req.Dispose();yield break;}
                using var requestLifetime=Sandplay.Core.UnityRequestLifetime.Track(req,this);
                yield return req.SendWebRequest();
                if (epoch != Sandplay.Data.LocalAccountStorage.Epoch || !guard()) yield break;
                if (req.result == UnityWebRequest.Result.Success) onSuccess?.Invoke();
                else onError?.Invoke(RequestFailure(req));
            }
        }

        // ── Response DTOs ─────────────────────────────────────────────────────

        [Serializable] private class TokenResponse { public string access; public string refresh; }
        [Serializable]
        private class MeResponse
        {
            public ProfileResponse profile;
            public int id;
            public string revenuecatAppUserId;
            public string email;
            public string name;
            public string user_type;
            public string access_source;
            public SubscriptionState subscriptionState;
            public string subscriptionExpireDate;  // ISO 8601 datetime string or null
            public bool must_change_password;
            public ManagedTherapistResponse managed_therapist;
        }
        [Serializable] private class ManagedTherapistResponse
        {
            public string organization_id, organization_name;
            public bool can_create_clients, can_create_schedules, can_host_sessions,
                can_create_reports, can_invite_clients, allow_external_contacts;
        }
        [Serializable] private class ProfileResponse { public string avatar_url; }
        [Serializable]
        private class FreeTierConsumeResponse
        {
            public bool allowed;
            public bool is_vip;
            public int used;
            public int limit;
            public int remaining;
        }
        [Serializable]
        private class AiReflectionResponse
        {
            public string reflection;
            public string model;
            public int tokens_used;
        }
        [Serializable] private class AgoraTokenResponse { public string token; public string app_id; public int expires_at, expires_in; }
    }

    // ── Coroutine Result Classes ──────────────────────────────────────────────

    /// <summary>
    /// Coroutine result for file uploads. Yields until complete, then check Success/Error.
    /// </summary>
    public class FileUploadResult : CustomYieldInstruction
    {
        public bool Success { get; private set; }
        public string FileUrl { get; private set; }
        public string Sha256 { get; private set; }
        public string Error { get; private set; }
        private bool _done;

        public override bool keepWaiting => !_done;

        public FileUploadResult(BackendClient client, byte[] fileData, string fileName, string mimeType)
        {
            client.StartCoroutine(client.UploadFileCoroutine(fileData, fileName, mimeType,
                (url, sha256) =>
                {
                    Success = true;
                    FileUrl = url;
                    Sha256 = sha256;
                    _done = true;
                },
                err =>
                {
                    Success = false;
                    Error = err;
                    _done = true;
                }));
        }
    }

    /// <summary>
    /// Coroutine result for catalog object creation. Yields until complete, then check Success/Error.
    /// </summary>
    public class CatalogObjectResult : CustomYieldInstruction
    {
        public bool Success { get; private set; }
        public string ResponseJson { get; private set; }
        public string Error { get; private set; }
        private bool _done;

        public override bool keepWaiting => !_done;

        public CatalogObjectResult(BackendClient client, string catalogId, UI.CatalogObjectCreateRequest objectData)
        {
            client.StartCoroutine(client.CreateCatalogObjectCoroutine(catalogId, objectData,
                json =>
                {
                    Success = true;
                    ResponseJson = json;
                    _done = true;
                },
                err =>
                {
                    Success = false;
                    Error = err;
                    _done = true;
                }));
        }
    }

    /// <summary>
    /// Coroutine result for fetching user catalogs.
    /// </summary>
    public class UserCatalogsResult : CustomYieldInstruction
    {
        public bool Success { get; private set; }
        public List<UI.UserCatalog> Catalogs { get; private set; } = new List<UI.UserCatalog>();
        public string Error { get; private set; }
        private bool _done;

        public override bool keepWaiting => !_done;

        public UserCatalogsResult(BackendClient client)
        {
            client.StartCoroutine(client.FetchUserCatalogsCoroutine(
                json =>
                {
                    try
                    {
                        UI.UserCatalogsResponse response;
                        if (json.TrimStart().StartsWith("["))
                            response = JsonUtility.FromJson<UI.UserCatalogsResponse>($"{{\"catalogs\":{json}}}");
                        else
                        {
                            var page = JsonUtility.FromJson<UI.PaginatedUserCatalogsResponse>(json);
                            response = new UI.UserCatalogsResponse { catalogs = page?.results };
                        }
                        if (response != null && response.catalogs != null)
                        {
                            Catalogs = new List<UI.UserCatalog>(response.catalogs);
                        }
                        Success = true;
                    }
                    catch (Exception ex)
                    {
                        Success = false;
                        Error = $"Parse error: {ex.Message}";
                    }
                    _done = true;
                },
                err =>
                {
                    Success = false;
                    Error = err;
                    _done = true;
                }));
        }
    }

    /// <summary>
    /// Coroutine result for fetching catalog objects.
    /// </summary>
    public class CatalogObjectsResult : CustomYieldInstruction
    {
        public bool Success { get; private set; }
        public List<UI.CatalogObjectData> Objects { get; private set; } = new List<UI.CatalogObjectData>();
        public string Error { get; private set; }
        private bool _done;

        public override bool keepWaiting => !_done;

        public CatalogObjectsResult(BackendClient client, string catalogId)
        {
            client.StartCoroutine(client.FetchCatalogObjectsCoroutine(catalogId,
                json =>
                {
                    try
                    {
                        UI.CatalogObjectsResponse response;
                        if (json.TrimStart().StartsWith("["))
                            response = JsonUtility.FromJson<UI.CatalogObjectsResponse>($"{{\"objects\":{json}}}");
                        else
                        {
                            var page = JsonUtility.FromJson<UI.PaginatedCatalogObjectsResponse>(json);
                            response = new UI.CatalogObjectsResponse { objects = page?.results };
                        }
                        if (response != null && response.objects != null)
                        {
                            Objects = new List<UI.CatalogObjectData>(response.objects);
                        }
                        Success = true;
                    }
                    catch (Exception ex)
                    {
                        Success = false;
                        Error = $"Parse error: {ex.Message}";
                    }
                    _done = true;
                },
                err =>
                {
                    Success = false;
                    Error = err;
                    _done = true;
                }));
        }
    }

    /// <summary>
    /// Coroutine result for deleting catalog objects.
    /// </summary>
    public class DeleteObjectResult : CustomYieldInstruction
    {
        public bool Success { get; private set; }
        public string Error { get; private set; }
        private bool _done;

        public override bool keepWaiting => !_done;

        public DeleteObjectResult(BackendClient client, string catalogId, string objectId)
        {
            client.StartCoroutine(client.DeleteCatalogObjectCoroutine(catalogId, objectId,
                () =>
                {
                    Success = true;
                    _done = true;
                },
                err =>
                {
                    Success = false;
                    Error = err;
                    _done = true;
                }));
        }
    }

    /// <summary>
    /// Coroutine result for creating a catalog.
    /// </summary>
    public class CreateCatalogResult : CustomYieldInstruction
    {
        public bool Success { get; private set; }
        public string CatalogId { get; private set; }
        public string Error { get; private set; }
        private bool _done;

        public override bool keepWaiting => !_done;

        public CreateCatalogResult(BackendClient client, string catalogName, string visibility)
        {
            client.StartCoroutine(client.CreateCatalogCoroutine(catalogName, visibility,
                catalogId =>
                {
                    Success = true;
                    CatalogId = catalogId;
                    _done = true;
                },
                err =>
                {
                    Success = false;
                    Error = err;
                    _done = true;
                }));
        }
    }

    public class CatalogUpdateResult : CustomYieldInstruction
    {
        public bool Success { get; private set; }
        public string Error { get; private set; }
        private bool _done;
        public override bool keepWaiting => !_done;

        public CatalogUpdateResult(BackendClient client, string catalogId, string visibility)
        {
            client.StartCoroutine(client.UpdateCatalogVisibilityCoroutine(catalogId, visibility,
                () => { Success = true; _done = true; },
                error => { Error = error; Success = false; _done = true; }));
        }
    }
}
