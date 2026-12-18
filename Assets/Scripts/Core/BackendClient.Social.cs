using System;
using System.Collections;
using UnityEngine;
namespace Sandplay.Core
{
    public partial class BackendClient
    {
        [Serializable] public class SocialProviders { public bool google; public bool apple; public bool wechat_ios; }
        [Serializable] private class SocialStart
        {
            public string attempt_id, poll_secret, authorization_url, state, app_id, universal_link;
            public int expires_in;
        }
        [Serializable] private class WeChatIOSResult { public string state, code; public int error; }
        [Serializable] internal class WeChatSignupResult { public string status, proof, email, message; }
        [Serializable] private class SocialResult { public string status; public string error; public string access; public string refresh; public MeResponse user; }
        private Coroutine _socialRoutine;
        private SocialStart _socialAttempt;
        private string _socialAttemptApi;
        private string _wechatSignupProof;
        private WeChatIOSResult _wechatIOSResult;

#if UNITY_IOS && !UNITY_EDITOR
        [System.Runtime.InteropServices.DllImport("__Internal")]
        private static extern int SandtrayWeChatIOSAvailable();
        [System.Runtime.InteropServices.DllImport("__Internal")]
        private static extern void SandtrayWeChatIOSAuthorize(string receiver, string appId, string link, string state);
#endif

        internal static bool CanUseWeChatIOS
        {
            get
            {
#if UNITY_IOS && !UNITY_EDITOR
                return SandtrayWeChatIOSAvailable() != 0;
#else
                return false;
#endif
            }
        }

        public void FetchSocialProviders(Action<SocialProviders> done, string region = null)
        {
            StartCoroutine(Get(AccountRegion.ApiFor(region ?? AccountRegion.Current) + "/auth/social/providers/", null,
                json => done?.Invoke(JsonUtility.FromJson<SocialProviders>(json)),
                error => done?.Invoke(new SocialProviders())));
        }

        public void BeginSocialLogin(string provider, string suggestedRegion, Action<string> ready, Action<string> success,
            Action<string> error, Action<bool> mainlandEmail, string region = null, Action wechatSignup = null, Action<string, Action> confirmSwitch = null)
        {
            CancelSocialLogin();
            string targetRegion = region ?? AccountRegion.Current;
            if (provider != "google" && provider != "apple" &&
                (provider != "wechat-ios" || targetRegion != AccountRegion.Hangzhou || !CanUseWeChatIOS))
            {
                error?.Invoke(Localization.Get("social.failed"));
                return;
            }
            _socialRoutine = StartCoroutine(SocialLoginRoutine(targetRegion, provider, suggestedRegion, ready, success,
                error, mainlandEmail, wechatSignup, confirmSwitch));
        }

        public void CancelSocialLogin()
        {
            if (_socialRoutine != null) StopCoroutine(_socialRoutine);
            _socialRoutine = null;
            if (_socialAttempt != null)
            {
                string body = "{\"poll_secret\":\"" + Escape(_socialAttempt.poll_secret) + "\",\"cancel\":true}";
                StartCoroutine(Post(_socialAttemptApi + "/auth/social/attempts/" + _socialAttempt.attempt_id + "/", body, null, _ => { }, _ => { }));
            }
            _socialAttempt = null;
            _wechatIOSResult = null;
            _wechatSignupProof = null;
        }

        [UnityEngine.Scripting.Preserve]
        public void OnWeChatIOSResult(string json)
        {
            var result = JsonUtility.FromJson<WeChatIOSResult>(json);
            if (result != null && !string.IsNullOrEmpty(_socialAttempt?.state) && result.state == _socialAttempt.state)
                _wechatIOSResult = result;
        }

        internal void SubmitWeChatSignup(string email, string code, bool send, Action<WeChatSignupResult> done, Action<string> error)
        {
            var attempt = _socialAttempt;
            if (attempt == null || string.IsNullOrEmpty(_wechatSignupProof))
            {
                error(Localization.Get("social.expired"));
                return;
            }
            string body = $"{{\"proof\":\"{Escape(_wechatSignupProof)}\",\"action\":\"{(send ? "send" : "verify")}\","
                + $"\"email\":\"{Escape(email)}\",\"code\":\"{Escape(code)}\"}}";
            StartCoroutine(Post(_socialAttemptApi + "/auth/social/attempts/" + attempt.attempt_id + "/wechat-ios-signup/",
                body, null, json =>
                {
                    if (_socialAttempt != attempt) return;
                    var result = JsonUtility.FromJson<WeChatSignupResult>(json);
                    if (result == null) error(Localization.Get("social.failed")); else done(result);
                }, message => { if (_socialAttempt == attempt) error(message); }));
        }

        public static bool IsValidSocialAuthorizationUrl(string provider, string url)
        {
            if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != "https" || !string.IsNullOrEmpty(uri.UserInfo)) return false;
            return (provider == "google" && uri.Host == "accounts.google.com" && uri.AbsolutePath == "/o/oauth2/v2/auth") ||
                   (provider == "apple" && uri.Host == "appleid.apple.com" && uri.AbsolutePath == "/auth/authorize") ||
                   (provider == "wechat" && uri.Host == "open.weixin.qq.com" && uri.IsDefaultPort && uri.AbsolutePath == "/connect/qrconnect");
        }

        private IEnumerator SocialLoginRoutine(string region, string provider, string suggestedRegion, Action<string> ready,
            Action<string> success, Action<string> error, Action<bool> mainlandEmail, Action wechatSignup, Action<string, Action> confirmSwitch)
        {
            ++_loginAttempt;
            var current = CaptureLoginContext();
            string json = null, failure = null;
            string api = AccountRegion.ApiFor(region);
            string startBody = suggestedRegion == AccountRegion.HongKong || suggestedRegion == AccountRegion.Hangzhou
                ? "{\"suggested_region\":\"" + suggestedRegion + "\"}" : "{}";
            yield return Post(api + "/auth/social/" + provider + "/start/", startBody, null, value => json = value, value => failure = value);
            if (failure != null) { _socialRoutine = null; error?.Invoke(Localization.Get("social.unavailable")); yield break; }
            var attempt = JsonUtility.FromJson<SocialStart>(json);
            bool nativeWeChat = provider == "wechat-ios";
            if (attempt == null || !Guid.TryParse(attempt.attempt_id, out _) || string.IsNullOrEmpty(attempt.poll_secret) ||
                !(nativeWeChat ? attempt.state?.Length == 48 && !string.IsNullOrEmpty(attempt.app_id) &&
                    !string.IsNullOrEmpty(attempt.universal_link) : IsValidSocialAuthorizationUrl(provider, attempt.authorization_url)))
            { _socialRoutine = null; error?.Invoke(Localization.Get("social.failed")); yield break; }
            _socialAttempt = attempt;
            _socialAttemptApi = api;
            float deadline = Time.realtimeSinceStartup + Mathf.Clamp(attempt.expires_in, 1, nativeWeChat ? 600 : 300);
            if (nativeWeChat)
            {
#if UNITY_IOS && !UNITY_EDITOR
                ready?.Invoke(null);
                SandtrayWeChatIOSAuthorize(gameObject.name, attempt.app_id, attempt.universal_link, attempt.state);
                while (_wechatIOSResult == null && Time.realtimeSinceStartup < deadline) yield return null;
                var response = _wechatIOSResult;
                _wechatIOSResult = null;
                if (response == null || response.error != 0 || string.IsNullOrEmpty(response.code))
                {
                    _socialRoutine = null;
                    CancelSocialLogin();
                    error?.Invoke(Localization.Get(response == null ? "social.expired" : response.error == -2 ? "social.cancelled" : "social.failed"));
                    yield break;
                }
                string body = $"{{\"poll_secret\":\"{Escape(attempt.poll_secret)}\",\"state\":\"{Escape(response.state)}\","
                    + $"\"code\":\"{Escape(response.code)}\"}}";
                json = null;
                yield return Post(api + "/auth/social/attempts/" + attempt.attempt_id + "/wechat-ios-complete/",
                    body, null, value => json = value, value => failure = value);
                var completed = json == null ? null : JsonUtility.FromJson<WeChatSignupResult>(json);
                if (completed == null || (completed.status != "complete" &&
                    (completed.status != "signup" || string.IsNullOrEmpty(completed.proof) || wechatSignup == null)))
                {
                    _socialRoutine = null;
                    CancelSocialLogin();
                    error?.Invoke(failure ?? Localization.Get("social.failed"));
                    yield break;
                }
                if (completed.status == "signup")
                {
                    _wechatSignupProof = completed.proof;
                    wechatSignup();
                }
#else
                _socialRoutine = null;
                CancelSocialLogin();
                error?.Invoke(Localization.Get("social.unavailable"));
                yield break;
#endif
            }
            else ready?.Invoke(attempt.authorization_url);
            while (Time.realtimeSinceStartup < deadline)
            {
                yield return new WaitForSecondsRealtime(3);
                json = null; failure = null;
                yield return Post(api + "/auth/social/attempts/" + attempt.attempt_id + "/",
                    "{\"poll_secret\":\"" + Escape(attempt.poll_secret) + "\"}", null, value => json = value, value => failure = value);
                if (failure != null) continue; // brief offline/background transitions can recover
                var result = JsonUtility.FromJson<SocialResult>(json);
                if (result == null || result.status == "pending") continue;
                _socialRoutine = null; _socialAttempt = null;
                _wechatSignupProof = null;
                if (!current()) { error?.Invoke(Localization.Get("social.cancelled")); yield break; }
                if (result.status == "failed" && (result.error == "mainland_signup" || result.error == "mainland_signin"))
                {
                    mainlandEmail(result.error == "mainland_signup");
                    yield break;
                }
                if (result.status != "complete" || string.IsNullOrEmpty(result.access) || string.IsNullOrEmpty(result.refresh) ||
                    result.user == null || result.user.id <= 0)
                {
                    error?.Invoke(Localization.Get(result.error == "existing_account" ? "social.existing" :
                        result.status == "expired" ? "social.expired" : result.error == "cancelled" ? "social.cancelled" : "social.failed"));
                    yield break;
                }
                FinishAuthenticatedLogin(region, result.access, result.refresh, result.user, current, success, error,
                    confirmSwitch == null ? (Action<Action>)null : proceed => confirmSwitch(result.user.email ?? result.user.name, proceed));
                yield break;
            }
            _socialRoutine = null; _socialAttempt = null;
            _wechatSignupProof = null;
            error?.Invoke(Localization.Get("social.expired"));
        }
    }
}
