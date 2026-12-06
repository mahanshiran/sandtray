using System;
using System.Reflection;
using System.Text;
using NUnit.Framework;
using Sandplay.Core;
using Sandplay.UI;
using UnityEngine;

namespace Sandplay.Tests
{
    public sealed class AgoraRecoveryTests
    {
        [Test]
        public void RenewsWithoutSdkWarningAndKeepsOldExpiryUntilSdkAccepts()
        {
            var lease = new AgoraTokenLease();
            lease.Accept(120, 0);
            Assert.IsFalse(lease.Begin(69, out _));
            Assert.IsTrue(lease.Begin(70, out int request));
            Assert.IsTrue(lease.IsFetching(request));
            Assert.IsFalse(lease.Begin(71, out _));
            lease.Applying(192);
            Assert.IsFalse(lease.IsFetching(request));
            Assert.AreEqual(120, lease.ExpiresAt);
            lease.Result(false, 72);
            Assert.AreEqual(120, lease.ExpiresAt);
            Assert.IsTrue(lease.Begin(75, out _));
            lease.Applying(195);
            Assert.AreEqual(120, lease.ExpiresAt);
            lease.Result(true, 76);
            Assert.AreEqual(195, lease.ExpiresAt);
            Assert.IsFalse(lease.Begin(100, out _));
        }

        [Test]
        public void MissingHttpCallbacksRecoverAndCannotCompleteNewRequests()
        {
            var lease = new AgoraTokenLease();
            Assert.IsTrue(lease.Begin(0, out int previous));
            for (int i = 1; i <= 6; i++)
            {
                double now = i * 40;
                Assert.IsFalse(lease.Begin(now - 3, out _), "Expired HTTP call enters a short backoff.");
                Assert.IsFalse(lease.IsFetching(previous));
                Assert.IsTrue(lease.Begin(now, out int next));
                Assert.AreNotEqual(previous, next);
                previous = next;
            }
            lease.Clear();
            Assert.IsFalse(lease.IsFetching(previous));
            lease.Result(true, 250);
            Assert.AreEqual(0, lease.ExpiresAt);
        }

        [TestCase(30)]
        [TestCase(0)] // server version with only the signed absolute expiration
        public void MembershipProofDoesNotDependOnTheDevicesWallClock(int relativeExpiry)
        {
            var go = new GameObject("RTC membership proof");
            try
            {
                var network = go.AddComponent<NetworkBootstrapper>();
                Field(network, "_isOnline").SetValue(network, true);
                Field(network, "_relayMode").SetValue(network, true);
                Field(network, "_roomCode").SetValue(network, "LIVE22");
                var json = "{\"profiles\":[],\"rtc_grant\":\"signed\",\"rtc_grant_expires_at\":1,\"rtc_grant_expires_in\":" + relativeExpiry + "}";
                Method(network, "ReceiveSessionProfiles").Invoke(network, new object[] { Encoding.UTF8.GetBytes(json) });
                string result = null;
                network.RequestRtcGrant(value => result = value, error => Assert.Fail(error));
                Assert.AreEqual("signed", result);
                Method(network, "DiscardRtcGrant").Invoke(network, new object[] { "older" });
                Assert.AreEqual("signed", Field(network, "_rtcGrant").GetValue(network));
                Method(network, "DiscardRtcGrant").Invoke(network, new object[] { "signed" });
                Assert.IsNull(Field(network, "_rtcGrant").GetValue(network));
                Field(network, "_isOnline").SetValue(network, false);
            }
            finally { UnityEngine.Object.DestroyImmediate(go); }
        }

        [Test]
        public void WatchedTestLeavesFailedAudioAndRetriesWithoutClicking()
        {
            var go = new GameObject("Scheduled test audio recovery");
            try
            {
                var manager = go.AddComponent<AgoraManager>();
                var controls = go.AddComponent<ScheduledTestVoiceControls>();
                Method(controls, "Bind").Invoke(controls, new object[] { manager });
                Field(manager, "_audioOnly").SetValue(manager, true);
                typeof(AgoraManager).GetProperty("ChannelName").SetValue(manager, "test_voice_scope");
                Field(controls, "_channel").SetValue(controls, "test_voice_scope");
                var lease = (AgoraTokenLease)Field(controls, "_lease").GetValue(controls);
                var now = Time.realtimeSinceStartupAsDouble;
                lease.Accept(now + 120, now);
                Method(manager, "ReportChannelFailure").Invoke(manager, new object[] { "Test RTC interruption" });
                Assert.IsNull(manager.ChannelName);
                Assert.AreEqual(0, lease.ExpiresAt);
                Assert.IsFalse(lease.Begin(now, out _));
                Assert.IsTrue(lease.Begin(now + 4, out _));
            }
            finally { UnityEngine.Object.DestroyImmediate(go); }
        }

        private const BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Instance;
        private static FieldInfo Field(object instance, string name) => instance.GetType().GetField(name, Private);
        private static MethodInfo Method(object instance, string name) => instance.GetType().GetMethod(name, Private);
    }
}
