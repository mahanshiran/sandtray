using System.Reflection;
using NUnit.Framework;
using Sandplay.Core;
using Sandplay.UI;
using UnityEngine;
using UnityEngine.UI;

namespace Sandplay.Tests
{
    public class SocialLoginTests
    {
        [Test] public void Avatar_OnlyAllowsGoogleHttpsPhotos()
        {
            Assert.IsTrue(Sandplay.UI.AccountAvatar.IsGooglePhoto("https://lh3.googleusercontent.com/photo"));
            Assert.IsFalse(Sandplay.UI.AccountAvatar.IsGooglePhoto("http://lh3.googleusercontent.com/photo"));
            Assert.IsFalse(Sandplay.UI.AccountAvatar.IsGooglePhoto("https://googleusercontent.com.evil.com/photo"));
            Assert.IsFalse(Sandplay.UI.AccountAvatar.IsGooglePhoto("https://user@lh3.googleusercontent.com/photo"));
            Assert.IsFalse(Sandplay.UI.AccountAvatar.IsGooglePhoto(null));
        }
        [TestCase(false, false, false)]
        [TestCase(false, true, false)]
        [TestCase(true, false, false)]
        [TestCase(true, true, false)]
        [TestCase(false, false, true)]
        [TestCase(true, true, true)]
        public void SignupShowsOnlyAvailableProviders(bool googleEnabled, bool appleEnabled, bool wechatEnabled)
        {
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            var root = new GameObject("SocialTest", typeof(RectTransform));
            try
            {
                var screen = root.AddComponent<LoginScreen>();
                var type = typeof(LoginScreen);
                type.GetField("_isRegisterMode", flags).SetValue(screen, true);
                type.GetMethod("BuildAuthForm", flags).Invoke(screen, null);

                var card = (RectTransform)root.transform.Find("Card");
                var row = (RectTransform)card.Find("SocialSignInRow");
                Assert.That(row.gameObject.activeSelf, Is.False);

                type.GetField("_googleEnabled", flags).SetValue(screen, googleEnabled);
                type.GetField("_appleEnabled", flags).SetValue(screen, appleEnabled);
                type.GetField("_wechatEnabled", flags).SetValue(screen, wechatEnabled);
                type.GetMethod("ApplyAuthModeLayout", flags).Invoke(screen, null);

                int providerCount = (googleEnabled ? 1 : 0) + (appleEnabled ? 1 : 0) + (wechatEnabled ? 1 : 0);
                bool hasProviders = providerCount > 0;
                Assert.That(row.gameObject.activeSelf, Is.EqualTo(hasProviders));
                Assert.That(card.sizeDelta.y, Is.EqualTo(hasProviders ? 758f : 688f));
                var toggle = (RectTransform)card.Find("ToggleBtn");
                Assert.That(toggle.offsetMax.y, Is.EqualTo(hasProviders ? -701f : -631f));
                float expected = -(providerCount - 1) * 42f;
                foreach (var (provider, enabled) in new[] { ("Google", googleEnabled), ("Apple", appleEnabled), ("WeChat", wechatEnabled) })
                {
                    var button = row.Find(provider + "SignIn").GetComponent<Button>();
                    Assert.That(button.gameObject.activeInHierarchy, Is.EqualTo(enabled));
                    Assert.That(button.interactable, Is.EqualTo(enabled));
                    Assert.That(button.GetComponentInChildren<TMPro.TMP_Text>(true), Is.Null);
                    var image = (RawImage)button.targetGraphic;
                    Assert.That(image.texture, Is.Not.Null);
                    Assert.That(image.texture.width, Is.EqualTo(image.texture.height));
                    if (enabled)
                    {
                        var rect = (RectTransform)button.transform;
                        float center = row.InverseTransformPoint(rect.TransformPoint(rect.rect.center)).x;
                        Assert.That(center, Is.EqualTo(expected).Within(0.01f));
                        expected += 84f;
                    }
                }
            }
            finally { Object.DestroyImmediate(root); }
        }

        [Test] public void GoogleAuthorizationUrl_AllowsOnlyExpectedHttpsEndpoint()
        {
            Assert.IsTrue(BackendClient.IsValidSocialAuthorizationUrl("google", "https://accounts.google.com/o/oauth2/v2/auth?state=test"));
            Assert.IsFalse(BackendClient.IsValidSocialAuthorizationUrl("google", "http://accounts.google.com/o/oauth2/v2/auth"));
            Assert.IsFalse(BackendClient.IsValidSocialAuthorizationUrl("google", "https://accounts.google.com.evil.example/o/oauth2/v2/auth"));
            Assert.IsFalse(BackendClient.IsValidSocialAuthorizationUrl("google", "https://evil@accounts.google.com/o/oauth2/v2/auth"));
            Assert.IsFalse(BackendClient.IsValidSocialAuthorizationUrl("google", "javascript:alert(1)"));
        }
        [Test] public void AppleAuthorizationUrl_RejectsOtherProvidersAndPaths()
        {
            Assert.IsTrue(BackendClient.IsValidSocialAuthorizationUrl("apple", "https://appleid.apple.com/auth/authorize?state=test"));
            Assert.IsFalse(BackendClient.IsValidSocialAuthorizationUrl("apple", "https://appleid.apple.com/other"));
            Assert.IsFalse(BackendClient.IsValidSocialAuthorizationUrl("apple", "https://accounts.google.com/o/oauth2/v2/auth"));
            Assert.IsFalse(BackendClient.IsValidSocialAuthorizationUrl("other", "https://appleid.apple.com/auth/authorize"));
            Assert.IsFalse(BackendClient.IsValidSocialAuthorizationUrl("apple", null));
        }

        [Test] public void WeChatAuthorizationUrl_RequiresOfficialHttpsQrEndpoint()
        {
            Assert.IsTrue(BackendClient.IsValidSocialAuthorizationUrl("wechat", "https://open.weixin.qq.com/connect/qrconnect?state=test#wechat_redirect"));
            Assert.IsFalse(BackendClient.IsValidSocialAuthorizationUrl("wechat", "https://open.weixin.qq.com.evil.example/connect/qrconnect"));
            Assert.IsFalse(BackendClient.IsValidSocialAuthorizationUrl("wechat", "https://open.weixin.qq.com:444/connect/qrconnect"));
            Assert.IsFalse(BackendClient.IsValidSocialAuthorizationUrl("wechat", "https://open.weixin.qq.com/connect/oauth2/authorize"));
        }
    }
}
