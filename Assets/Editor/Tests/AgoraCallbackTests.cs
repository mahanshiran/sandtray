#if AGORA_INSTALLED
using System;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UI;
using Sandplay.Core;
using Sandplay.UI;
using Agora.Rtc;
using TMPro;

namespace Sandplay.Tests
{
    public class AgoraCallbackTests
    {
        [Test]
        public void BackendTokenCallbacksRejectChangedCredentialsBeforeProcessingResponses()
        {
            var go = new GameObject("Backend token guard test");
            try
            {
                var backend = go.AddComponent<BackendClient>();
                foreach (string changed in new[] { "AccessToken", "RefreshToken", "UserId" })
                {
                    Set(backend, "AccessToken", "access"); Set(backend, "RefreshToken", "refresh"); Set(backend, "UserId", 1);
                    var current = (Func<bool>)typeof(BackendClient).GetMethod("CaptureCredentialGuard", PrivateInstance).Invoke(backend, null);
                    int processed = 0, errors = 0;
                    Action<string> BuildGuard() => (Action<string>)typeof(BackendClient)
                        .GetMethod("GuardAgoraTokenResponse", BindingFlags.NonPublic | BindingFlags.Static)
                        .Invoke(null, new object[] { current, (Action<string>)(_ => processed++),
                            (Action<string>)(_ => errors++) });
                    var success = BuildGuard(); var failure = BuildGuard();
                    success("current response"); Assert.AreEqual(1, processed);
                    Set(backend, changed, changed == "UserId" ? (object)2 : "replacement");
                    success("previous account token"); failure("401 authentication error");
                    Assert.AreEqual(1, processed, "Neither old token parsing nor authentication refresh may run.");
                    Assert.AreEqual(2, errors, "Discarded responses must finish the pending request through its error callback.");
                }
            }
            finally { UnityEngine.Object.DestroyImmediate(go); }
        }

        [Test]
        public void BackendTokenParsingReportsInvalidDataAndAcceptsValidCredentials()
        {
            var complete = typeof(BackendClient).GetMethod("CompleteAgoraTokenResponse", BindingFlags.NonPublic | BindingFlags.Static);
            int successes = 0, errors = 0;
            int reportedLifetime = 0;
            Action<string, string, int> success = (token, app, seconds) =>
            {
                Assert.AreEqual("token", token); Assert.AreEqual("app", app); successes++;
                reportedLifetime = seconds;
            };
            Action<string> failure = _ => errors++;
            foreach (string invalid in new[] { null, "", "{", "{}", "{\"token\":\" \",\"app_id\":\"app\"}" })
                complete.Invoke(null, new object[] { invalid, success, failure });
            Assert.AreEqual(0, successes); Assert.AreEqual(5, errors);
            complete.Invoke(null, new object[] { "{\"token\":\"token\",\"app_id\":\"app\"}", success, failure });
            Assert.AreEqual(1, successes); Assert.AreEqual(5, errors);
            Assert.AreEqual(120, reportedLifetime);
            complete.Invoke(null, new object[] { "{\"token\":\"token\",\"app_id\":\"app\",\"expires_in\":240}", success, failure });
            Assert.AreEqual(240, reportedLifetime);
        }

        [Test]
        public void JoinContinuationRejectsDepartedReplacedAndSupersededSessions()
        {
            var oldManager = AgoraManager.Instance;
            var oldNetwork = NetworkBootstrapper.Instance;
            var go = new GameObject("Join continuation test");
            var replacementGo = new GameObject("Replacement network");
            try
            {
                var manager = go.AddComponent<AgoraManager>();
                var network = go.AddComponent<NetworkBootstrapper>();
                var replacement = replacementGo.AddComponent<NetworkBootstrapper>();
                var scene = go.AddComponent<SceneBootstrapper>();
                typeof(AgoraManager).GetProperty("Instance").SetValue(null, manager);
                typeof(NetworkBootstrapper).GetProperty("Instance").SetValue(null, network);
                void SetNetwork(string name, object value) => typeof(NetworkBootstrapper).GetField(name, PrivateInstance).SetValue(network, value);
                SetNetwork("_isOnline", true); SetNetwork("_roomCode", "CURRENT");
                var generation = typeof(SceneBootstrapper).GetField("_agoraJoinGeneration", PrivateInstance);
                generation.SetValue(scene, 4);
                var guard = (Func<bool>)typeof(SceneBootstrapper).GetMethod("CaptureAgoraJoinGuard", PrivateInstance)
                    .Invoke(scene, new object[] { "CURRENT", 4 });
                Assert.IsTrue(guard());
                SetNetwork("_isOnline", false); Assert.IsFalse(guard());
                SetNetwork("_isOnline", true); SetNetwork("_roomCode", "OTHER"); Assert.IsFalse(guard());
                SetNetwork("_roomCode", "CURRENT"); Assert.IsTrue(guard());
                generation.SetValue(scene, 5); Assert.IsFalse(guard());
                generation.SetValue(scene, 4);
                typeof(NetworkBootstrapper).GetProperty("Instance").SetValue(null, replacement);
                Assert.IsFalse(guard());
                typeof(NetworkBootstrapper).GetProperty("Instance").SetValue(null, network);
                typeof(AgoraManager).GetProperty("Instance").SetValue(null, null);
                Assert.IsFalse(guard());
                // Entry validation must exit before requesting tokens or opening sign-in.
                typeof(SceneBootstrapper).GetMethod("JoinAgoraWithToken", PrivateInstance)
                    .Invoke(scene, new object[] { "CURRENT" });
                Assert.AreEqual(4, generation.GetValue(scene));
                Assert.IsNull(typeof(SceneBootstrapper).GetField("_agoraPendingChannel", PrivateInstance).GetValue(scene));
                SetNetwork("_isOnline", false);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go); UnityEngine.Object.DestroyImmediate(replacementGo);
                typeof(AgoraManager).GetProperty("Instance").SetValue(null, oldManager);
                typeof(NetworkBootstrapper).GetProperty("Instance").SetValue(null, oldNetwork);
            }
        }

        [Test]
        public void SecondMediaToggleCancelsPendingActivationWithoutClearingNewRequest()
        {
            var go = new GameObject("Media toggle test");
            try
            {
                var manager = go.AddComponent<AgoraManager>();
                Set(manager, "ChannelName", "CURRENT"); Set(manager, "IsInChannel", true);
                foreach (bool microphone in new[] { true, false })
                {
                    string method = microphone ? "EnableMicWhenPermitted" : "EnableVideoWhenPermitted";
                    string field = microphone ? "_micPermissionPending" : "_videoPermissionPending";
                    System.Collections.IEnumerator Begin() => (System.Collections.IEnumerator)
                        typeof(AgoraManager).GetMethod(method, PrivateInstance).Invoke(manager, null);
                    void Toggle() { if (microphone) manager.ToggleMic(); else manager.ToggleVideo(); }
                    var first = Begin(); Assert.IsTrue(first.MoveNext());
                    Toggle();
                    Assert.IsFalse((bool)typeof(AgoraManager).GetField(field, PrivateInstance).GetValue(manager));
                    var second = Begin(); Assert.IsTrue(second.MoveNext());
                    Assert.IsFalse(first.MoveNext(), "Cancelled permission completion must exit before activation.");
                    Assert.IsTrue((bool)typeof(AgoraManager).GetField(field, PrivateInstance).GetValue(manager),
                        "An obsolete request must not clear the replacement's pending state.");
                    Toggle(); Assert.IsFalse(second.MoveNext());
                    Assert.IsTrue(manager.MicMuted); Assert.IsFalse(manager.VideoEnabled);
                }
            }
            finally { UnityEngine.Object.DestroyImmediate(go); }
        }

        [Test]
        public void MediaPermissionCompletionCannotEnableAfterLeaveOrOfflineToggle()
        {
            var go = new GameObject("Media leave test");
            try
            {
                var manager = go.AddComponent<AgoraManager>();
                Set(manager, "ChannelName", "SAME"); Set(manager, "IsInChannel", true);
                var mic = (System.Collections.IEnumerator)typeof(AgoraManager)
                    .GetMethod("EnableMicWhenPermitted", PrivateInstance).Invoke(manager, null);
                var video = (System.Collections.IEnumerator)typeof(AgoraManager)
                    .GetMethod("EnableVideoWhenPermitted", PrivateInstance).Invoke(manager, null);
                Assert.IsTrue(mic.MoveNext()); Assert.IsTrue(video.MoveNext());
                manager.LeaveChannel();
                manager.ToggleMic(); manager.ToggleVideo();
                Assert.IsFalse((bool)typeof(AgoraManager).GetField("_micPermissionPending", PrivateInstance).GetValue(manager));
                Assert.IsFalse((bool)typeof(AgoraManager).GetField("_videoPermissionPending", PrivateInstance).GetValue(manager));
                Set(manager, "ChannelName", "SAME"); Set(manager, "IsInChannel", true);
                Assert.IsFalse(mic.MoveNext()); Assert.IsFalse(video.MoveNext());
                Assert.IsTrue(manager.MicMuted); Assert.IsFalse(manager.VideoEnabled);
            }
            finally { UnityEngine.Object.DestroyImmediate(go); }
        }

        private UnityMainThreadDispatcher previousDispatcher;
        private GameObject testDispatcher;
        [SetUp]
        public void SetUp()
        {
            var field = typeof(UnityMainThreadDispatcher).GetField("_inst", BindingFlags.NonPublic | BindingFlags.Static);
            previousDispatcher = (UnityMainThreadDispatcher)field.GetValue(null);
            testDispatcher = new GameObject("Test dispatcher");
            field.SetValue(null, testDispatcher.AddComponent<UnityMainThreadDispatcher>());
        }
        [TearDown]
        public void TearDown()
        {
            Drain();
            UnityEngine.Object.DestroyImmediate(testDispatcher);
            typeof(UnityMainThreadDispatcher).GetField("_inst", BindingFlags.NonPublic | BindingFlags.Static)
                .SetValue(null, previousDispatcher);
        }

        private const BindingFlags PrivateInstance = BindingFlags.NonPublic | BindingFlags.Instance;
        private static void Set(object target, string property, object value) =>
            target.GetType().GetProperty(property, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance).SetValue(target, value);

        [TestCase(1280, 720)]
        [TestCase(390, 620)]
        public void CommunicationTilesSitDirectlyUnderTheHeader(int width, int height)
        {
            var go = new GameObject("Communication panel layout", typeof(RectTransform));
            try
            {
                ((RectTransform)go.transform).sizeDelta = new Vector2(width, height);
                var scene = go.AddComponent<SceneBootstrapper>();
                typeof(SceneBootstrapper).GetField("_sandboxUI", PrivateInstance).SetValue(scene, go);
                typeof(SceneBootstrapper).GetMethod("CreateAgoraCommunicationPanel", PrivateInstance).Invoke(scene, null);
                typeof(SceneBootstrapper).GetMethod("AddAgoraRemoteTile", PrivateInstance)
                    .Invoke(scene, new object[] { 42u });

                var panel = (RectTransform)go.transform.Find("AgoraCommunicationPanel");
                var header = (RectTransform)panel.Find("Header");
                var area = (RectTransform)panel.Find("TilesArea");
                var controls = (RectTransform)panel.Find("ControlBar");
                var scroll = area.GetComponentInChildren<ScrollRect>();
                var tile = (RectTransform)scroll.content.GetChild(0);
                Assert.That(panel.rect.height, Is.EqualTo(header.rect.height + area.rect.height + controls.rect.height));
                controls.gameObject.SetActive(false);
                panel.GetComponent<CommunicationTileLayout>().Refresh();

                Assert.That(header.rect.height, Is.EqualTo(36));
                Assert.That(area.offsetMax.y, Is.EqualTo(-header.rect.height));
                Assert.That(tile.anchoredPosition.y, Is.EqualTo(-2));
                Assert.That(tile.rect.width, Is.EqualTo(tile.rect.height));
                Assert.That(scroll.content.childCount, Is.EqualTo(2));
                Assert.That(panel.rect.height, Is.EqualTo(header.rect.height + area.rect.height));
                Assert.That(header.Find("Btn_ClosePanel").GetComponent<Button>().interactable, Is.True);
            }
            finally { UnityEngine.Object.DestroyImmediate(go); }
        }

        [Test]
        public void LiveMediaButtonsTrackPublishStateAndDisconnect()
        {
            var previous = AgoraManager.Instance;
            var go = new GameObject("Live media control test", typeof(RectTransform));
            try
            {
                var manager = go.AddComponent<AgoraManager>();
                typeof(AgoraManager).GetProperty("Instance").SetValue(null, manager);
                Set(manager, "ChannelName", "CALL");
                Set(manager, "IsInChannel", true);
                Set(manager, "MicMuted", true);
                var scene = go.AddComponent<SceneBootstrapper>();
                typeof(SceneBootstrapper).GetField("_sandboxUI", PrivateInstance).SetValue(scene, go);
                typeof(SceneBootstrapper).GetMethod("CreateAgoraCommunicationPanel", PrivateInstance).Invoke(scene, null);

                var mic = go.transform.Find("AgoraCommunicationPanel/ControlBar/Btn_Mic");
                var camera = go.transform.Find("AgoraCommunicationPanel/ControlBar/Btn_Cam");
                var micLabel = mic.GetComponentInChildren<TextMeshProUGUI>(true);
                var cameraLabel = camera.GetComponentInChildren<TextMeshProUGUI>(true);
                var micGlyph = mic.GetComponentInChildren<MeetingHudGlyph>(true);
                var cameraGlyph = camera.GetComponentInChildren<MeetingHudGlyph>(true);
                var offTint = micLabel.color;
                var offFill = camera.GetComponent<Image>().color;

                Assert.AreEqual(Localization.Get("agora.mic_off"), micLabel.text);
                Assert.AreEqual(Localization.Get("agora.cam_off"), cameraLabel.text);
                Assert.AreEqual(MeetingHudGlyph.Kind.MicrophoneOff, micGlyph.Icon);
                Assert.AreEqual(MeetingHudGlyph.Kind.CameraOff, cameraGlyph.Icon);
                Assert.Greater(offTint.r, offTint.g);

                typeof(AgoraManager).GetMethod("SetMicMuted", PrivateInstance)
                    .Invoke(manager, new object[] { false, false });
                Assert.AreEqual(Localization.Get("agora.mic_on"), micLabel.text);
                Assert.AreEqual(MeetingHudGlyph.Kind.Microphone, micGlyph.Icon);
                Assert.Greater(micLabel.color.g, micLabel.color.r);
                Assert.AreEqual(micLabel.color, micGlyph.color);
                Assert.AreEqual(offFill, camera.GetComponent<Image>().color);

                typeof(AgoraManager).GetMethod("SetVideoEnabled", PrivateInstance)
                    .Invoke(manager, new object[] { true, false });
                Assert.AreEqual(Localization.Get("agora.cam_on"), cameraLabel.text);
                Assert.AreEqual(MeetingHudGlyph.Kind.Camera, cameraGlyph.Icon);
                Assert.AreEqual(micLabel.color, cameraLabel.color);
                Assert.AreEqual(cameraLabel.color, cameraGlyph.color);
                Assert.AreNotEqual(offFill, camera.GetComponent<Image>().color);

                var onTint = cameraLabel.color;
                typeof(AgoraManager).GetMethod("MarkReconnecting", PrivateInstance).Invoke(manager, null);
                Assert.IsFalse(mic.GetComponent<Button>().interactable);
                Assert.IsFalse(camera.GetComponent<Button>().interactable);
                Assert.AreEqual(Localization.Get("agora.mic_on"), micLabel.text);
                Assert.AreEqual(Localization.Get("agora.cam_on"), cameraLabel.text);
                Assert.AreNotEqual(onTint, cameraLabel.color);
                Handler(manager).OnRejoinChannelSuccess(new RtcConnection { channelId = "CALL", localUid = 1 }, 0);
                Drain();
                Assert.IsTrue(camera.GetComponent<Button>().interactable);
                Assert.AreEqual(onTint, cameraLabel.color);

                manager.ToggleMic();
                manager.ToggleVideo();
                Assert.AreEqual(offTint, micLabel.color);
                Assert.AreEqual(offFill, camera.GetComponent<Image>().color);
                Assert.AreEqual(MeetingHudGlyph.Kind.MicrophoneOff, micGlyph.Icon);
                Assert.AreEqual(MeetingHudGlyph.Kind.CameraOff, cameraGlyph.Icon);

                typeof(AgoraManager).GetMethod("SetVideoEnabled", PrivateInstance)
                    .Invoke(manager, new object[] { false, true });
                Assert.AreNotEqual(offTint, cameraLabel.color);
                Assert.IsTrue(camera.GetComponent<Button>().interactable);
                manager.LeaveChannel();
                Assert.IsFalse(camera.GetComponent<Button>().interactable);
                Assert.IsFalse(mic.GetComponent<Button>().interactable);
                Assert.AreEqual(Localization.Get("agora.cam_off"), cameraLabel.text);
                Assert.AreEqual(Localization.Get("agora.mic_off"), micLabel.text);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
                typeof(AgoraManager).GetProperty("Instance").SetValue(null, previous);
            }
        }

        private static IRtcEngineEventHandler Handler(AgoraManager manager)
        {
            var handler = (IRtcEngineEventHandler)Activator.CreateInstance(
                typeof(AgoraManager).GetNestedType("EngineHandler", BindingFlags.NonPublic),
                PrivateInstance, null, new object[] { manager }, null);
            typeof(AgoraManager).GetField("_handler", PrivateInstance).SetValue(manager, handler);
            return handler;
        }
        private static void Drain()
        {
            var dispatcher = typeof(UnityMainThreadDispatcher).GetField("_inst", BindingFlags.NonPublic | BindingFlags.Static).GetValue(null);
            typeof(UnityMainThreadDispatcher).GetMethod("Update", PrivateInstance).Invoke(dispatcher, null);
        }

        [Test]
        public void AudioOnlyJoinCanConfirmBeforeTheChannelIsMarkedConnected()
        {
            var go = new GameObject("Agora pending audio join test");
            try
            {
                var manager = go.AddComponent<AgoraManager>();
                Set(manager, "ChannelName", "TEST_VOICE");
                typeof(AgoraManager).GetField("_audioOnly", PrivateInstance).SetValue(manager, true);
                var handler = Handler(manager);
                int confirmed = 0;
                manager.OnChannelJoined += () => confirmed++;

                handler.OnJoinChannelSuccess(new RtcConnection { channelId = "PREVIOUS" }, 0);
                Drain();
                Assert.IsFalse(manager.IsInChannel);
                Assert.AreEqual(0, confirmed);

                var joined = new RtcConnection { channelId = "TEST_VOICE" };
                handler.OnConnectionStateChanged(joined, CONNECTION_STATE_TYPE.CONNECTION_STATE_CONNECTED,
                    CONNECTION_CHANGED_REASON_TYPE.CONNECTION_CHANGED_JOIN_SUCCESS);
                handler.OnJoinChannelSuccess(joined, 0);
                Drain();
                Assert.IsTrue(manager.IsInChannel);
                Assert.AreEqual(1, confirmed);
                Assert.IsTrue(manager.MicMuted);
                Assert.IsFalse(manager.VideoEnabled);
            }
            finally { UnityEngine.Object.DestroyImmediate(go); }
        }

        [Test]
        public void LiveMediaSurvivesBoardResyncAndClearsTimedOutCredentialsForRetry()
        {
            var oldManager = AgoraManager.Instance;
            var oldNetwork = NetworkBootstrapper.Instance;
            var go = new GameObject("Live media retry test");
            try
            {
                var manager = go.AddComponent<AgoraManager>();
                var network = go.AddComponent<NetworkBootstrapper>();
                var scene = go.AddComponent<SceneBootstrapper>();
                typeof(AgoraManager).GetProperty("Instance").SetValue(null, manager);
                typeof(NetworkBootstrapper).GetProperty("Instance").SetValue(null, network);
                void SetNetwork(string name, object value) =>
                    typeof(NetworkBootstrapper).GetField(name, PrivateInstance).SetValue(network, value);
                FieldInfo Field(string name) => typeof(SceneBootstrapper).GetField(name, PrivateInstance);
                void Tick() => typeof(SceneBootstrapper).GetMethod("UpdateAgoraLiveConnection", PrivateInstance).Invoke(scene, null);
                SetNetwork("_isOnline", true);
                SetNetwork("_relayMode", true);
                SetNetwork("_roomCode", "LIVE22");
                SetNetwork("_isHost", true);
                Tick();
                Assert.IsNull(Field("_agoraLiveChannel").GetValue(scene), "Media waits for the first guest.");
                SetNetwork("_connectedClients", 1);
                Field("_agoraLiveChannel").SetValue(scene, "LIVE22");
                Set(manager, "ChannelName", "LIVE22");
                Set(manager, "IsInChannel", true);
                Tick();
                Assert.IsTrue(manager.IsInChannel, "Board resynchronization should leave live media connected.");
                SetNetwork("_connectedClients", 0);
                Tick();
                Assert.IsTrue(manager.IsInChannel, "A temporary zero guest count should leave live media connected.");
                Assert.AreEqual("LIVE22", Field("_agoraLiveChannel").GetValue(scene));

                manager.LeaveChannel();
                SetNetwork("_snapshotReady", true);
                Field("_agoraAttempts").SetValue(scene, 1);
                Field("_agoraPendingChannel").SetValue(scene, "LIVE22");
                Field("_agoraRequestDeadline").SetValue(scene, -1d);
                Tick();
                Assert.That(Field("_agoraPendingChannel").GetValue(scene), Is.Null);
                Assert.That((double)Field("_agoraRetryAt").GetValue(scene), Is.GreaterThan(Time.realtimeSinceStartupAsDouble));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
                typeof(AgoraManager).GetProperty("Instance").SetValue(null, oldManager);
                typeof(NetworkBootstrapper).GetProperty("Instance").SetValue(null, oldNetwork);
            }
        }

        [TestCase(true, true, "session-a", false, false, true, true)]
        [TestCase(true, false, "session-a", false, false, true, false)]
        [TestCase(false, true, "session-a", false, false, false, true)]
        [TestCase(false, false, "session-a", false, false, false, false)]
        [TestCase(true, true, "session-b", false, false, false, false)]
        [TestCase(true, true, "session-a", true, false, false, false)]
        [TestCase(true, true, "session-a", false, true, false, false)]
        public void RelayRecoveryScopesPublishingChoicesToCurrentCall(bool mic, bool camera, string nextSession,
            bool leave, bool otherAccount, bool expectMic, bool expectCamera)
        {
            var oldManager = AgoraManager.Instance;
            var oldNetwork = NetworkBootstrapper.Instance;
            var go = new GameObject("Interrupted live call");
            try
            {
                var manager = go.AddComponent<AgoraManager>();
                var network = go.AddComponent<NetworkBootstrapper>();
                var scene = go.AddComponent<SceneBootstrapper>();
                typeof(AgoraManager).GetProperty("Instance").SetValue(null, manager);
                typeof(NetworkBootstrapper).GetProperty("Instance").SetValue(null, network);
                FieldInfo Field(string name) => typeof(SceneBootstrapper).GetField(name, PrivateInstance);
                void Invoke(string name) => typeof(SceneBootstrapper).GetMethod(name, PrivateInstance).Invoke(scene, null);
                void Network(string name, object value) => typeof(NetworkBootstrapper).GetField(name, PrivateInstance).SetValue(network, value);
                Field("_agoraLiveChannel").SetValue(scene, "ROOM01");
                Field("_agoraSessionId").SetValue(scene, "session-a");
                Field("_agoraAccountEpoch").SetValue(scene, Sandplay.Data.LocalAccountStorage.Epoch - (otherAccount ? 1 : 0));
                Set(manager, "ChannelName", "ROOM01");
                Set(manager, "MicMuted", !mic);
                Set(manager, "VideoEnabled", camera);
                Invoke("InterruptAgoraSession");
                Invoke("InterruptAgoraSession");
                if (leave) Invoke("LeaveAgoraSession");
                // The relay may assign another room code to the same scheduled appointment.
                Network("_roomCode", "ROOM02");
                Network("_relayMode", true);
                Network("_isOnline", true);
                typeof(NetworkBootstrapper).GetProperty("RelayScheduledSessionId", PrivateInstance).SetValue(network, nextSession);
                Set(manager, "ChannelName", "ROOM02");
                Invoke("UpdateAgoraLiveConnection");
                Assert.That(Field("_agoraRestoreMic").GetValue(scene), Is.EqualTo(expectMic));
                Assert.That(Field("_agoraRestoreVideo").GetValue(scene), Is.EqualTo(expectCamera));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
                typeof(AgoraManager).GetProperty("Instance").SetValue(null, oldManager);
                typeof(NetworkBootstrapper).GetProperty("Instance").SetValue(null, oldNetwork);
            }
        }

        [Test]
        public void TimedOutJoinRecreatesMediaEngineAndRejectsItsLateCallbacks()
        {
            var go = new GameObject("RTC engine timeout");
            try
            {
                var manager = go.AddComponent<AgoraManager>();
                var oldHandler = Handler(manager);
                Set(manager, "ChannelName", "ROOM12");
                var expired = Time.realtimeSinceStartupAsDouble - .01;
                typeof(AgoraManager).GetField("_connectionDeadline", PrivateInstance).SetValue(manager, expired);
                string failure = null;
                manager.OnChannelFailed += reason => failure = reason;
                typeof(AgoraManager).GetMethod("Update", PrivateInstance).Invoke(manager, null);
                Assert.That(failure, Does.Contain("timed out"));
                Assert.IsTrue((bool)typeof(AgoraManager).GetField("_recreateEngineOnInitialize", PrivateInstance).GetValue(manager));

                manager.LeaveChannel();
                Set(manager, "ChannelName", "ROOM12");
                var currentHandler = Handler(manager);
                var connection = new RtcConnection { channelId = "ROOM12" };
                oldHandler.OnJoinChannelSuccess(connection, 0);
                Drain();
                Assert.IsFalse(manager.IsInChannel);
                currentHandler.OnJoinChannelSuccess(connection, 0);
                Drain();
                Assert.IsTrue(manager.IsInChannel);
            }
            finally { UnityEngine.Object.DestroyImmediate(go); }
        }

        [Test]
        public void LiveMediaWaitsForSdkConfirmationAndRecoversAfterRejoin()
        {
            var go = new GameObject("Live media reconnect test");
            try
            {
                var manager = go.AddComponent<AgoraManager>();
                Set(manager, "ChannelName", "LIVE");
                var handler = Handler(manager);
                var connection = new RtcConnection { channelId = "LIVE", localUid = 12 };
                int joins = 0, failures = 0;
                manager.OnChannelJoined += () => joins++;
                manager.OnChannelFailed += _ => failures++;

                handler.OnConnectionStateChanged(connection, CONNECTION_STATE_TYPE.CONNECTION_STATE_CONNECTING, default);
                Drain();
                Assert.IsFalse(manager.IsInChannel);
                handler.OnConnectionStateChanged(connection, CONNECTION_STATE_TYPE.CONNECTION_STATE_CONNECTED,
                    CONNECTION_CHANGED_REASON_TYPE.CONNECTION_CHANGED_JOIN_SUCCESS);
                handler.OnJoinChannelSuccess(connection, 0);
                Drain();
                Assert.IsTrue(manager.IsInChannel);
                Assert.AreEqual(1, joins);

                handler.OnConnectionStateChanged(connection, CONNECTION_STATE_TYPE.CONNECTION_STATE_RECONNECTING,
                    CONNECTION_CHANGED_REASON_TYPE.CONNECTION_CHANGED_INTERRUPTED);
                Drain();
                Assert.IsFalse(manager.IsInChannel);
                handler.OnRejoinChannelSuccess(connection, 0);
                Drain();
                Assert.IsTrue(manager.IsInChannel);
                Assert.AreEqual(2, joins);

                handler.OnRequestToken(connection);
                Drain();
                Assert.IsFalse(manager.IsInChannel);
                Assert.AreEqual(1, failures);
            }
            finally { UnityEngine.Object.DestroyImmediate(go); }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void TokenCallbacksDuringReconnectionApplyOnlyToThePendingRenewal(bool audioOnly)
        {
            var go = new GameObject("RTC renewal during interruption");
            try
            {
                var manager = go.AddComponent<AgoraManager>();
                Set(manager, "ChannelName", "CURRENT");
                Set(manager, "IsInChannel", true);
                typeof(AgoraManager).GetField("_audioOnly", PrivateInstance).SetValue(manager, audioOnly);
                var handler = Handler(manager);
                var current = new RtcConnection { channelId = "CURRENT", localUid = 5 };
                int warnings = 0;
                var results = new System.Collections.Generic.List<bool>();
                manager.OnTokenPrivilegeWillExpire += () => warnings++;
                manager.OnTokenRenewalResult += results.Add;

                handler.OnConnectionStateChanged(current, CONNECTION_STATE_TYPE.CONNECTION_STATE_RECONNECTING,
                    CONNECTION_CHANGED_REASON_TYPE.CONNECTION_CHANGED_INTERRUPTED);
                handler.OnTokenPrivilegeWillExpire(current, "original");
                Drain();
                Assert.IsFalse(manager.IsInChannel);
                Assert.AreEqual(1, warnings);

                var pending = typeof(AgoraManager).GetField("_renewingToken", PrivateInstance);
                pending.SetValue(manager, "replacement");
                handler.OnRenewTokenResult(current, "earlier-replacement", RENEW_TOKEN_ERROR_CODE.RENEW_TOKEN_FAILURE);
                handler.OnRenewTokenResult(new RtcConnection { channelId = "OTHER" }, "replacement",
                    RENEW_TOKEN_ERROR_CODE.RENEW_TOKEN_SUCCESS);
                handler.OnRenewTokenResult(current, "replacement", RENEW_TOKEN_ERROR_CODE.RENEW_TOKEN_TOKEN_EXPIRED);
                Drain();
                CollectionAssert.AreEqual(new[] { false }, results);
                pending.SetValue(manager, "next");
                handler.OnRenewTokenResult(current, "next", RENEW_TOKEN_ERROR_CODE.RENEW_TOKEN_SUCCESS);
                handler.OnRenewTokenResult(current, "next", RENEW_TOKEN_ERROR_CODE.RENEW_TOKEN_SUCCESS);
                handler.OnConnectionStateChanged(current, CONNECTION_STATE_TYPE.CONNECTION_STATE_CONNECTED,
                    CONNECTION_CHANGED_REASON_TYPE.CONNECTION_CHANGED_RENEW_TOKEN);
                Drain();
                CollectionAssert.AreEqual(new[] { false, true }, results);
                Assert.IsTrue(manager.IsInChannel);
            }
            finally { UnityEngine.Object.DestroyImmediate(go); }
        }

        [TestCase(true)]
        [TestCase(false)]
        public void TerminalDisconnectAndExpiryTriggerOneRecoveryPerJoin(bool audioOnly)
        {
            var go = new GameObject("RTC disconnect and expiry");
            try
            {
                var manager = go.AddComponent<AgoraManager>();
                Set(manager, "ChannelName", "CALL");
                Set(manager, "IsInChannel", true);
                typeof(AgoraManager).GetField("_audioOnly", PrivateInstance).SetValue(manager, audioOnly);
                var handler = Handler(manager);
                var connection = new RtcConnection { channelId = "CALL" };
                int failures = 0;
                manager.OnChannelFailed += _ => failures++;
                handler.OnConnectionStateChanged(connection, CONNECTION_STATE_TYPE.CONNECTION_STATE_DISCONNECTED,
                    CONNECTION_CHANGED_REASON_TYPE.CONNECTION_CHANGED_LOST);
                handler.OnRequestToken(connection);
                handler.OnConnectionStateChanged(connection, CONNECTION_STATE_TYPE.CONNECTION_STATE_FAILED,
                    CONNECTION_CHANGED_REASON_TYPE.CONNECTION_CHANGED_TOKEN_EXPIRED);
                handler.OnJoinChannelSuccess(connection, 0);
                Drain();
                Assert.AreEqual(1, failures);
                Assert.IsFalse(manager.IsInChannel);
                Assert.IsFalse(manager.RenewToken("new-token"));
            }
            finally { UnityEngine.Object.DestroyImmediate(go); }
        }

        [Test]
        public void MissingNativeAcknowledgementSignalsRetryOnceAndIgnoresLateSuccess()
        {
            var go = new GameObject("RTC missing renewal callback");
            try
            {
                var manager = go.AddComponent<AgoraManager>();
                Set(manager, "ChannelName", "CALL");
                Set(manager, "IsInChannel", true);
                var now = Time.realtimeSinceStartupAsDouble;
                typeof(AgoraManager).GetField("_renewingToken", PrivateInstance).SetValue(manager, "replacement");
                typeof(AgoraManager).GetField("_renewalDeadline", PrivateInstance).SetValue(manager, now);
                var results = new System.Collections.Generic.List<bool>();
                manager.OnTokenRenewalResult += results.Add;
                var update = typeof(AgoraManager).GetMethod("Update", PrivateInstance);
                update.Invoke(manager, null);
                update.Invoke(manager, null);
                Handler(manager).OnRenewTokenResult(new RtcConnection { channelId = "CALL" }, "replacement",
                    RENEW_TOKEN_ERROR_CODE.RENEW_TOKEN_SUCCESS);
                Drain();
                CollectionAssert.AreEqual(new[] { false }, results);
                Assert.IsTrue(manager.IsInChannel);
            }
            finally { UnityEngine.Object.DestroyImmediate(go); }
        }

        [Test]
        public void FailedCaptureMarksOnlyTheAffectedActiveDeviceForRetry()
        {
            var go = new GameObject("RTC device failure");
            try
            {
                var manager = go.AddComponent<AgoraManager>();
                Set(manager, "ChannelName", "CALL");
                Set(manager, "IsInChannel", true);
                Set(manager, "MicMuted", false);
                Set(manager, "VideoEnabled", true);
                var handler = Handler(manager);
                var current = new RtcConnection { channelId = "CALL" };
                handler.OnLocalAudioStateChanged(current, LOCAL_AUDIO_STREAM_STATE.LOCAL_AUDIO_STREAM_STATE_FAILED,
                    LOCAL_AUDIO_STREAM_REASON.LOCAL_AUDIO_STREAM_REASON_NO_PLAYOUT_DEVICE);
                handler.OnLocalVideoStateChanged(VIDEO_SOURCE_TYPE.VIDEO_SOURCE_CAMERA_PRIMARY,
                    LOCAL_VIDEO_STREAM_STATE.LOCAL_VIDEO_STREAM_STATE_FAILED,
                    LOCAL_VIDEO_STREAM_REASON.LOCAL_VIDEO_STREAM_REASON_CAPTURE_INBACKGROUND);
                Drain();
                Assert.IsFalse(manager.MicMuted);
                Assert.IsTrue(manager.VideoEnabled);

                handler.OnLocalAudioStateChanged(current, LOCAL_AUDIO_STREAM_STATE.LOCAL_AUDIO_STREAM_STATE_FAILED,
                    LOCAL_AUDIO_STREAM_REASON.LOCAL_AUDIO_STREAM_REASON_DEVICE_BUSY);
                Drain();
                Assert.IsTrue(manager.MicUnavailable && manager.MicMuted);
                Assert.IsTrue(manager.VideoEnabled);
                handler.OnLocalVideoStateChanged(VIDEO_SOURCE_TYPE.VIDEO_SOURCE_CAMERA_PRIMARY,
                    LOCAL_VIDEO_STREAM_STATE.LOCAL_VIDEO_STREAM_STATE_FAILED,
                    LOCAL_VIDEO_STREAM_REASON.LOCAL_VIDEO_STREAM_REASON_DEVICE_DISCONNECTED);
                Drain();
                Assert.IsTrue(manager.CameraUnavailable);
                Assert.IsFalse(manager.VideoEnabled);
                Assert.IsTrue(manager.IsInChannel);
                manager.LeaveChannel();
                Assert.IsFalse(manager.CameraUnavailable || manager.MicUnavailable);
            }
            finally { UnityEngine.Object.DestroyImmediate(go); }
        }

        [Test]
        public void EarlyRemoteFrameSurvivesJoinAndStopsOnCameraOffOrDeparture()
        {
            var go = new GameObject("RTC display lifecycle");
            try
            {
                var manager = go.AddComponent<AgoraManager>();
                Set(manager, "ChannelName", "CALL");
                var connection = new RtcConnection { channelId = "CALL", localUid = 5 };
                var handler = Handler(manager);
                int ready = 0, off = 0;
                manager.OnRemoteVideoReady += _ => ready++;
                manager.OnRemoteVideoUnavailable += _ => off++;
                handler.OnFirstRemoteVideoFrame(connection, 7, 32, 32, 0);
                Drain();
                Assert.IsFalse(manager.IsRemoteVideoReady(7));
                handler.OnUserJoined(connection, 7, 0);
                handler.OnJoinChannelSuccess(connection, 0);
                Drain();
                Assert.IsTrue(manager.IsRemoteVideoReady(7));
                Assert.AreEqual(1, ready);

                handler.OnRemoteVideoStateChanged(connection, 7, REMOTE_VIDEO_STATE.REMOTE_VIDEO_STATE_STOPPED, default, 0);
                handler.OnRemoteVideoStateChanged(connection, 7, REMOTE_VIDEO_STATE.REMOTE_VIDEO_STATE_STARTING, default, 0);
                Drain();
                Assert.IsFalse(manager.IsRemoteVideoReady(7));
                Assert.AreEqual(1, off);
                handler.OnRemoteVideoStateChanged(connection, 7, REMOTE_VIDEO_STATE.REMOTE_VIDEO_STATE_DECODING, default, 0);
                handler.OnConnectionStateChanged(connection, CONNECTION_STATE_TYPE.CONNECTION_STATE_RECONNECTING,
                    CONNECTION_CHANGED_REASON_TYPE.CONNECTION_CHANGED_INTERRUPTED);
                handler.OnUserOffline(connection, 7, default);
                handler.OnFirstRemoteVideoFrame(connection, 7, 32, 32, 0);
                handler.OnUserJoined(connection, 8, 0);
                Drain();
                Assert.AreEqual(2, ready);
                Assert.IsFalse(manager.IsRemoteVideoReady(7));
                CollectionAssert.AreEquivalent(new uint[] { 8 }, manager.RemoteUids);
                handler.OnUserJoined(connection, 7, 0);
                Drain();
                Assert.IsFalse(manager.IsRemoteVideoReady(7), "A departed user's late frame must not reveal the next call.");
            }
            finally { UnityEngine.Object.DestroyImmediate(go); }
        }

        [Test]
        public void LocalPreviewWaitsForThePrimaryCamerasFramesAndClearsOnStop()
        {
            var go = new GameObject("RTC local preview lifecycle");
            try
            {
                var manager = go.AddComponent<AgoraManager>();
                Set(manager, "ChannelName", "CALL");
                Set(manager, "IsInChannel", true);
                Set(manager, "VideoEnabled", true);
                var handler = Handler(manager);
                handler.OnFirstLocalVideoFrame(VIDEO_SOURCE_TYPE.VIDEO_SOURCE_SCREEN_PRIMARY, 32, 32, 0);
                Drain();
                Assert.IsFalse(manager.LocalVideoReady);
                handler.OnFirstLocalVideoFrame(VIDEO_SOURCE_TYPE.VIDEO_SOURCE_CAMERA_PRIMARY, 32, 32, 0);
                Drain();
                Assert.IsTrue(manager.LocalVideoReady);
                handler.OnLocalVideoStateChanged(VIDEO_SOURCE_TYPE.VIDEO_SOURCE_CAMERA_PRIMARY,
                    LOCAL_VIDEO_STREAM_STATE.LOCAL_VIDEO_STREAM_STATE_STOPPED,
                    LOCAL_VIDEO_STREAM_REASON.LOCAL_VIDEO_STREAM_REASON_OK);
                Drain();
                Assert.IsFalse(manager.LocalVideoReady);
            }
            finally { UnityEngine.Object.DestroyImmediate(go); }
        }

        [Test]
        public void ReopeningCommunicationPanelRestoresFallbackFromLatestFrameState()
        {
            var previous = AgoraManager.Instance;
            var go = new GameObject("RTC panel state");
            try
            {
                var manager = go.AddComponent<AgoraManager>();
                typeof(AgoraManager).GetProperty("Instance").SetValue(null, manager);
                var scene = go.AddComponent<SceneBootstrapper>();
                var panel = new GameObject("Panel");
                panel.transform.SetParent(go.transform);
                var tile = new GameObject("Remote");
                tile.transform.SetParent(panel.transform);
                var fallback = new GameObject("VideoFallback");
                fallback.transform.SetParent(tile.transform);
                typeof(SceneBootstrapper).GetField("_agoraPanelGo", PrivateInstance).SetValue(scene, panel);
                var tiles = (System.Collections.Generic.List<(uint, GameObject)>)
                    typeof(SceneBootstrapper).GetField("_agoraUserTiles", PrivateInstance).GetValue(scene);
                tiles.Add((7, tile));
                Set(manager, "ChannelName", "DISPLAY");
                Set(manager, "IsInChannel", true);
                var conn = new RtcConnection { channelId = "DISPLAY", localUid = 5 };
                var handler = Handler(manager);
                void Reopen()
                {
                    panel.SetActive(true);
                    typeof(SceneBootstrapper).GetMethod("RefreshAllAgoraTileVideos", PrivateInstance).Invoke(scene, null);
                }
                panel.SetActive(false);
                handler.OnUserJoined(conn, 7, 0);
                handler.OnFirstRemoteVideoFrame(conn, 7, 32, 32, 0);
                Drain();
                Reopen();
                Assert.IsFalse(fallback.activeSelf);
                panel.SetActive(false);
                handler.OnRemoteVideoStateChanged(conn, 7, REMOTE_VIDEO_STATE.REMOTE_VIDEO_STATE_STOPPED, default, 0);
                Drain();
                Reopen();
                Assert.IsTrue(fallback.activeSelf);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
                typeof(AgoraManager).GetProperty("Instance").SetValue(null, previous);
            }
        }

        [Test]
        public void RemoteCallbacksRejectOtherChannelsAndDuplicateDepartures()
        {
            var go = new GameObject("Agora callback test");
            try
            {
                var manager = go.AddComponent<AgoraManager>();
                Set(manager, "ChannelName", "CURRENT"); Set(manager, "IsInChannel", true);
                var handler = Handler(manager);
                var current = new RtcConnection { channelId = "CURRENT", localUid = 1 };
                var old = new RtcConnection { channelId = "OLD", localUid = 1 };
                int joins = 0, leaves = 0, frames = 0, renewals = 0;
                manager.OnRemoteUserJoined += _ => joins++;
                manager.OnRemoteUserLeft += _ => leaves++;
                manager.OnRemoteVideoReady += _ => frames++;
                manager.OnTokenPrivilegeWillExpire += () => renewals++;
                handler.OnUserJoined(current, 7, 0);
                handler.OnUserJoined(current, 7, 0);
                handler.OnUserJoined(current, 1, 0);
                Drain();
                Assert.AreEqual(1, joins);
                handler.OnUserOffline(old, 7, default);
                handler.OnFirstRemoteVideoFrame(old, 7, 32, 32, 0);
                handler.OnRemoteVideoStateChanged(old, 7, REMOTE_VIDEO_STATE.REMOTE_VIDEO_STATE_DECODING, default, 0);
                handler.OnTokenPrivilegeWillExpire(old, "unused");
                Drain();
                Assert.AreEqual(0, leaves); Assert.AreEqual(0, frames); Assert.AreEqual(0, renewals);
                Assert.AreEqual(1, manager.RemoteUids.Count);
                handler.OnFirstRemoteVideoFrame(current, 7, 32, 32, 0);
                handler.OnTokenPrivilegeWillExpire(current, "unused");
                Drain();
                Assert.AreEqual(1, frames); Assert.AreEqual(1, renewals);
                handler.OnUserOffline(current, 7, default);
                handler.OnUserOffline(current, 7, default);
                handler.OnFirstRemoteVideoFrame(current, 7, 32, 32, 0);
                Drain();
                Assert.AreEqual(1, leaves); Assert.AreEqual(1, frames);
                Assert.AreEqual(0, manager.RemoteUids.Count);
            }
            finally { UnityEngine.Object.DestroyImmediate(go); }
        }

        [Test]
        public void QueuedCallbacksCannotAffectRejoinedSameChannel()
        {
            var go = new GameObject("Agora generation test");
            try
            {
                var manager = go.AddComponent<AgoraManager>();
                Set(manager, "ChannelName", "SAME"); Set(manager, "IsInChannel", true);
                Set(manager, "VideoEnabled", true);
                var handler = Handler(manager);
                var connection = new RtcConnection { channelId = "SAME", localUid = 1 };
                int events = 0;
                manager.OnRemoteUserJoined += _ => events++;
                manager.OnChannelJoined += () => events++;
                manager.OnTokenPrivilegeWillExpire += () => events++;
                manager.OnLocalVideoReady += () => events++;
                handler.OnUserJoined(connection, 7, 0);
                handler.OnJoinChannelSuccess(connection, 0);
                handler.OnTokenPrivilegeWillExpire(connection, "unused");
                handler.OnFirstLocalVideoFrame(default, 32, 32, 0);
                manager.LeaveChannel();
                Set(manager, "ChannelName", "SAME"); Set(manager, "IsInChannel", true);
                Set(manager, "VideoEnabled", true);
                Drain();
                Assert.AreEqual(0, events);
                Assert.AreEqual(0, manager.RemoteUids.Count);
                handler.OnUserJoined(connection, 8, 0);
                Drain();
                Assert.AreEqual(1, events);
            }
            finally { UnityEngine.Object.DestroyImmediate(go); }
        }

        [Test]
        public void TokenRenewalGuardRejectsAccountAndCallChanges()
        {
            var oldManager = AgoraManager.Instance;
            var backendField = typeof(BackendClient).GetField("_instance", BindingFlags.NonPublic | BindingFlags.Static);
            var oldBackend = backendField.GetValue(null);
            var go = new GameObject("Agora renewal test");
            try
            {
                var manager = go.AddComponent<AgoraManager>();
                var backend = go.AddComponent<BackendClient>();
                var scene = go.AddComponent<SceneBootstrapper>();
                typeof(AgoraManager).GetProperty("Instance").SetValue(null, manager);
                backendField.SetValue(null, backend);
                Set(manager, "ChannelName", "SAME"); Set(manager, "IsInChannel", true);
                Set(backend, "AccessToken", "test-token"); Set(backend, "UserId", 1);
                Func<bool> Capture() => (Func<bool>)typeof(SceneBootstrapper)
                    .GetMethod("CaptureAgoraRenewalGuard", PrivateInstance).Invoke(scene, null);
                var guard = Capture(); Assert.IsTrue(guard());
                Set(backend, "AccessToken", "replacement");
                Assert.IsTrue(guard(), "Refreshing a JWT for the same account must preserve its pending RTC renewal.");
                guard = Capture(); Set(backend, "UserId", 2); Assert.IsFalse(guard());
                guard = Capture(); manager.LeaveChannel(); Assert.IsFalse(guard());
                Set(manager, "ChannelName", "SAME"); Set(manager, "IsInChannel", true);
                Assert.IsFalse(guard(), "Rejoining the same room must not revive an old renewal.");
                guard = Capture(); Set(manager, "ChannelName", "OTHER"); Assert.IsFalse(guard());
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
                typeof(AgoraManager).GetProperty("Instance").SetValue(null, oldManager);
                backendField.SetValue(null, oldBackend);
            }
        }
    }
}
#endif
