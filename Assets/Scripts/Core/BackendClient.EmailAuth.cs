using System;
using UnityEngine;
namespace Sandplay.Core
{
    public partial class BackendClient
    {
        [Serializable] public class EmailAuthData
        {
            public string email = "", code = "", current_password = "", new_password = "";
        }
        [Serializable] private class EmailAuthResult { public string detail; }
        public void EmailAuth(string operation, EmailAuthData data, bool authenticated, Action<string> done, Action<string> failed, string registrationRegion = null)
        {
            var guard = CaptureAccountGuard();
            int epoch = Sandplay.Data.LocalAccountStorage.Epoch;
            void Submit(string region) => StartCoroutine(Post(AccountRegion.ApiFor(region) + "/auth/" + operation + "/", JsonUtility.ToJson(data), authenticated ? AccessToken : null,
                json =>
                {
                    if (authenticated && (!guard() || epoch != Sandplay.Data.LocalAccountStorage.Epoch)) return;
                    done?.Invoke(JsonUtility.FromJson<EmailAuthResult>(json)?.detail ?? "Done.");
                }, error => { if (!authenticated || guard()) failed?.Invoke(error); }));
            if (!authenticated && operation.StartsWith("email-verification/", StringComparison.Ordinal) &&
                (registrationRegion == AccountRegion.Hangzhou || registrationRegion == AccountRegion.HongKong))
                Submit(registrationRegion);
            else if (!authenticated && !string.IsNullOrWhiteSpace(data.email))
                ResolveAccountRegion(data.email, Submit, failed);
            else
                Submit(AccountRegion.Current);
        }
    }
}
