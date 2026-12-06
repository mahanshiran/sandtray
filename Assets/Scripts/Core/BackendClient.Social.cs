using System;
using System.Collections;
using UnityEngine;
namespace Sandplay.Core
{
    public partial class BackendClient
    {
        [Serializable] public class SocialProviders { public bool google; public bool apple; }
        [Serializable] private class SocialStart { public string attempt_id; public string poll_secret; public string authorization_url; public int expires_in; }
        [Serializable] private class SocialResult { public string status; public string error; public string access; public string refresh; public MeResponse user; }
        private Coroutine _socialRoutine;
        private SocialStart _socialAttempt;
        private string _socialAttemptApi;

        public void FetchSocialProviders(Action<SocialProviders> done, string region = null)
        {
            StartCoroutine(Get(AccountRegion.ApiFor(region ?? AccountRegion.Current) + "/auth/social/providers/", null,
                json => done?.Invoke(JsonUtility.FromJson<SocialProviders>(json)),
                error => done?.Invoke(new SocialProviders())));
        }

        public void BeginSocialLogin(string provider, string suggestedRegion, Action<string> ready, Action<string> success, Action<string> error, Action<bool> mainlandEmail, string region = null)
        {
            CancelSocialLogin();
            if (provider != "google" && provider != "apple") { error?.Invoke(Localization.Get("social.failed")); return; }
            _socialRoutine = StartCoroutine(SocialLoginRoutine(region ?? AccountRegion.Current, provider, suggestedRegion, ready, success, error, mainlandEmail));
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
        }

        public static bool IsValidSocialAuthorizationUrl(string provider, string url)
        {
            if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != "https" || !string.IsNullOrEmpty(uri.UserInfo)) return false;
            return (provider == "google" && uri.Host == "accounts.google.com" && uri.AbsolutePath == "/o/oauth2/v2/auth") ||
                   (provider == "apple" && uri.Host == "appleid.apple.com" && uri.AbsolutePath == "/auth/authorize");
        }

        private IEnumerator SocialLoginRoutine(string region, string provider, string suggestedRegion, Action<string> ready, Action<string> success, Action<string> error, Action<bool> mainlandEmail)
        {
            string json = null, failure = null;
            string api = AccountRegion.ApiFor(region);
            string startBody = suggestedRegion == AccountRegion.HongKong || suggestedRegion == AccountRegion.Hangzhou
                ? "{\"suggested_region\":\"" + suggestedRegion + "\"}" : "{}";
            yield return Post(api + "/auth/social/" + provider + "/start/", startBody, null, value => json = value, value => failure = value);
            if (failure != null) { _socialRoutine = null; error?.Invoke(Localization.Get("social.unavailable")); yield break; }
            var attempt = JsonUtility.FromJson<SocialStart>(json);
            if (attempt == null || !Guid.TryParse(attempt.attempt_id, out _) || string.IsNullOrEmpty(attempt.poll_secret) ||
                !IsValidSocialAuthorizationUrl(provider, attempt.authorization_url))
            { _socialRoutine = null; error?.Invoke(Localization.Get("social.failed")); yield break; }
            _socialAttempt = attempt;
            _socialAttemptApi = api;
            ready?.Invoke(attempt.authorization_url);
            float deadline = Time.realtimeSinceStartup + Mathf.Clamp(attempt.expires_in, 1, 300);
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
                if (IsLoggedIn && BaseUrl != api) { error?.Invoke(Localization.Get("social.cancelled")); yield break; }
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
                if (RequiresSignIn && UserId > 0 && result.user.id != UserId)
                {
                    error?.Invoke(Localization.Get("social.existing"));
                    yield break;
                }
                if (!AccountRegion.ActivateAfterAuthentication(region))
                { error?.Invoke("Save your current table before switching accounts."); yield break; }
                AccessToken = result.access; RefreshToken = result.refresh;
                ApplyAccountResponse(result.user, _userTypeRevision, name =>
                {
                    InitializeAccountAccess();
                    success?.Invoke(name);
                });
                yield break;
            }
            _socialRoutine = null; _socialAttempt = null;
            error?.Invoke(Localization.Get("social.expired"));
        }
    }
}
