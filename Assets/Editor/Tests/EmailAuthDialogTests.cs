using System.Linq;
using System.Reflection;
using NUnit.Framework;
using Sandplay.UI;
using Sandplay.Core;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
namespace Sandplay.Tests
{
    public class EmailAuthDialogTests
    {
        const BindingFlags Flags=BindingFlags.Instance|BindingFlags.NonPublic;
        GameObject root;
        LoginScreen screen;
        [SetUp] public void SetUp()
        {
            root=new GameObject("EmailTest",typeof(RectTransform),typeof(Canvas));
            root.GetComponent<RectTransform>().sizeDelta=new Vector2(1000,800);
            screen=root.AddComponent<LoginScreen>();
            var source=new GameObject("SourceEmail",typeof(RectTransform)).AddComponent<TMP_InputField>();
            source.transform.SetParent(root.transform);source.text="owner@example.test";
            typeof(LoginScreen).GetField("_emailField",Flags).SetValue(screen,source);
        }
        [TearDown] public void TearDown()=>Object.DestroyImmediate(root);
        void Open(bool reset)=>typeof(LoginScreen).GetMethod("ShowEmailFlow",Flags).Invoke(screen,new object[]{reset});
        GameObject Overlay=>(GameObject)typeof(LoginScreen).GetField("_emailFlow",Flags).GetValue(screen);
        [Test] public void VerificationHasEmailAndCodeAndCanReopen()
        {
            Open(false);var first=Overlay;Open(true);Assert.AreSame(first,Overlay);
            var fields=Overlay.GetComponentsInChildren<TMP_InputField>();Assert.AreEqual(2,fields.Length);
            Assert.AreEqual("owner@example.test",fields[0].text);Assert.AreEqual(6,fields[1].characterLimit);
            Overlay.GetComponentsInChildren<Button>().Single(b=>b.name=="Close").onClick.Invoke();
            Assert.IsNull(Overlay);Open(false);Assert.IsNotNull(Overlay);
        }
        [Test] public void ResetMasksPasswordsAndRejectsMismatchBeforeNetwork()
        {
            Open(true);var fields=Overlay.GetComponentsInChildren<TMP_InputField>();Assert.AreEqual(4,fields.Length);
            Assert.AreEqual(TMP_InputField.InputType.Password,fields[2].inputType);
            Assert.AreEqual(TMP_InputField.InputType.Password,fields[3].inputType);
            fields[2].text="Different!123";fields[3].text="Mismatch!123";
            Overlay.GetComponentsInChildren<Button>().Single(b=>b.name=="Confirm").onClick.Invoke();
            Assert.AreEqual(FriendsClient.Text("Passwords must match.","两次输入的密码必须一致。"),Overlay.GetComponentsInChildren<TMP_Text>().Single(t=>t.name=="Status").text);
        }

        [TestCase("hk", "login.region_hong_kong")]
        [TestCase("hz", "login.region_hangzhou")]
        [TestCase(null, null)]
        public void RegistrationConflictPreservesEmailAndOffersSignIn(string home, string regionLabel)
        {
            typeof(LoginScreen).GetMethod("BuildAuthForm", Flags).Invoke(screen, null);
            var registerMode = typeof(LoginScreen).GetField("_isRegisterMode", Flags);
            registerMode.SetValue(screen, true);
            typeof(LoginScreen).GetMethod("ApplyAuthModeLayout", Flags).Invoke(screen, null);
            var password = (TMP_InputField)typeof(LoginScreen).GetField("_passwordField", Flags).GetValue(screen);
            password.text = "New-registration-password";
            var pendingPassword = typeof(LoginScreen).GetField("_pendingRegistrationPassword", Flags);
            pendingPassword.SetValue(screen, password.text);

            typeof(LoginScreen).GetMethod("OnRegistrationRegionConflict", Flags)
                .Invoke(screen, new object[] { "existing@example.test", home });

            Assert.That(pendingPassword.GetValue(screen), Is.Null);
            Assert.That(registerMode.GetValue(screen), Is.EqualTo(home == null));
            var status = (TMP_Text)typeof(LoginScreen).GetField("_statusText", Flags).GetValue(screen);
            if (home == null)
                Assert.That(status.text, Does.Contain(Localization.Get("login.registration_conflict")));
            else
            {
                var email = (TMP_InputField)typeof(LoginScreen).GetField("_emailField", Flags).GetValue(screen);
                Assert.That(email.text, Is.EqualTo("existing@example.test"));
                Assert.That(password.text, Is.Empty);
                Assert.That(status.text, Is.EqualTo(Localization.Get("login.registration_region_conflict", Localization.Get(regionLabel))));
                Assert.That(root.transform.Find("Card/ForgotPassword").gameObject.activeSelf, Is.True);
            }
        }

    }
}
