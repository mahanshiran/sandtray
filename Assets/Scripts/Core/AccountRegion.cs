using System;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using UnityEngine;

namespace Sandplay.Core
{
    internal static class AccountRegion
    {
        internal const string HongKong = "hk";
        internal const string Hangzhou = "hz";
        const string Preference = "sandtray_account_region";

        private static string current;
        internal static string Current => current ??= PlayerPrefs.GetString(Preference, HongKong) == Hangzhou ? Hangzhou : HongKong;
        private static string HostFor(string region) => region == Hangzhou ? "sandtray-api.mahanshiran.com" : "api.sandtraypro.com";
        internal static string Host => HostFor(Current);
        internal static string ApiFor(string region) => "https://" + HostFor(region) + "/api";
        internal static string Api => ApiFor(Current);
        internal static string LoginDigest(string login)
        {
            string canonical = login.Trim().ToLowerInvariant().Normalize(NormalizationForm.FormC);
            using var sha = SHA256.Create();
            return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(canonical))).Replace("-", "").ToLowerInvariant();
        }


        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void Reset() => current = null;

        internal static string Suggest(string country)
        {
            if (string.IsNullOrEmpty(country) || country.Length != 2 ||
                string.Equals(country, "IV", StringComparison.OrdinalIgnoreCase))
                return null;
            return string.Equals(country, "CN", StringComparison.OrdinalIgnoreCase) ? Hangzhou : HongKong;
        }

        internal static string DeviceSuggestion()
        {
            try { return Suggest(RegionInfo.CurrentRegion.TwoLetterISORegionName); }
            catch (ArgumentException) { return null; }
        }

        internal static bool ActivateAfterAuthentication(string region)
        {
            if (region != HongKong && region != Hangzhou) return false;
            if (Current != region && BackendClient.Instance.IsLoggedIn) return false;
            if (!Sandplay.Data.LocalAccountStorage.SaveBeforeIdentityChange()) return false;
            if (Current == region) return true;
            current = region;
            PlayerPrefs.SetString(Preference, region);
            PlayerPrefs.Save();
            return true;
        }
    }
}
