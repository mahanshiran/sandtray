using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

#if UNITY_ANDROID && !UNITY_EDITOR
using UnityEngine.Android;
#endif

// ─────────────────────────────────────────────────────────────────────────────
// AgoraManager  — real-time voice + video for multi-user sessions.
//
// SETUP:
//   1. Import Agora Video SDK for Unity v4.x  (UPM or .unitypackage)
//   2. Add  AGORA_INSTALLED  to Project Settings → Player → Scripting Define Symbols
//      for iOS and Android.
//   3. Set AgoraAppId in the GameConfig ScriptableObject.
//
// Without the SDK the file compiles as a harmless no-op stub.
// ─────────────────────────────────────────────────────────────────────────────

namespace Sandplay.Core
{
    public class AgoraManager : MonoBehaviour
    {
        // ── Singleton ──────────────────────────────────────────────────────────
        public static AgoraManager Instance { get; private set; }

        // ── Public state ───────────────────────────────────────────────────────
        public bool IsInChannel { get; private set; }
        public bool MicMuted { get; private set; } = true;
        public bool VideoEnabled { get; private set; }
        public bool MicUnavailable { get; private set; }
        public bool CameraUnavailable { get; private set; }
        public bool LocalVideoReady { get; private set; }
        public bool IsAudioOnly => _audioOnly;
        public string ChannelName { get; private set; }

        public bool IsAvailable =>
#if AGORA_INSTALLED
            _engine != null;
#else
            false;
#endif

        // ── Events ─────────────────────────────────────────────────────────────
        public event System.Action OnStateChanged;
        /// Fired on the main thread after Agora confirms the local channel join.
        public event System.Action OnChannelJoined;
        public event System.Action<string> OnChannelFailed;
        /// Fired on the main thread when a remote user joins the channel.
        public event System.Action<uint> OnRemoteUserJoined;
        /// Fired on the main thread when a remote user leaves/drops.
        public event System.Action<uint> OnRemoteUserLeft;
        /// Fired when Agora asks for a fresh RTC token before the current one expires.
        public event System.Action OnTokenPrivilegeWillExpire;
        /// Result of a submitted renewal, including a missing SDK acknowledgement.
        public event System.Action<bool> OnTokenRenewalResult;
        /// Fired after Agora produces the first local camera frame.
        public event System.Action OnLocalVideoReady;
        /// Fired after Agora receives the first remote camera frame for a uid.
        public event System.Action<uint> OnRemoteVideoReady;
        public event System.Action<uint> OnRemoteVideoUnavailable;

        // ── Remote user tracking ───────────────────────────────────────────────
        private readonly HashSet<uint> _remoteUids = new HashSet<uint>();
        private readonly HashSet<uint> _readyRemoteVideos = new HashSet<uint>();
        private readonly HashSet<uint> _departedRemoteUids = new HashSet<uint>();
        public IReadOnlyCollection<uint> RemoteUids => _remoteUids;
        public bool IsRemoteVideoReady(uint uid) => _remoteUids.Contains(uid) && _readyRemoteVideos.Contains(uid);

        private void SetRemoteVideoReady(uint uid, bool ready)
        {
            if (_audioOnly || uid == 0 || _departedRemoteUids.Contains(uid)) return;
            // Some transports deliver a frame before the peer's membership callback.
            // Cache it, but only expose it once the peer is present.
            bool changed = ready ? _readyRemoteVideos.Add(uid) : _readyRemoteVideos.Remove(uid);
            if (!changed || !_remoteUids.Contains(uid)) return;
            if (ready) OnRemoteVideoReady?.Invoke(uid);
            else OnRemoteVideoUnavailable?.Invoke(uid);
        }

        private int _channelGeneration;
        private const double JoinTimeoutSeconds = 65;
        private const double ReconnectTimeoutSeconds = 90;
        private double _connectionDeadline;
        private string _renewingToken;
        private double _renewalDeadline;
        private bool _channelFailed;
        private bool _recreateEngineOnInitialize;
        private int _micRequestGeneration, _videoRequestGeneration;
        private bool _micPermissionPending, _videoPermissionPending;
#if AGORA_INSTALLED
        private bool _microphoneCaptureActive;
#endif

        private void CancelPendingMediaActions()
        {
            ++_micRequestGeneration;
            ++_videoRequestGeneration;
            _micPermissionPending = _videoPermissionPending = false;
        }

        internal int ChannelGeneration => System.Threading.Volatile.Read(ref _channelGeneration);

        internal bool IsCurrentChannel(string channel, int generation)
            => IsInChannel && IsCurrentJoinAttempt(channel, generation);

        internal bool IsCurrentJoinAttempt(string channel, int generation)
        {
            return this != null && !_channelFailed && generation == ChannelGeneration &&
                !string.IsNullOrEmpty(channel) && ChannelName == channel;
        }

        // ── Internal ───────────────────────────────────────────────────────────
#if AGORA_INSTALLED
        private Agora.Rtc.IRtcEngine _engine;
        private string _appId;

        // Engine event handler — relays SDK callbacks to main-thread Unity events
        private class EngineHandler : Agora.Rtc.IRtcEngineEventHandler
        {
            private readonly AgoraManager _mgr;
            internal EngineHandler(AgoraManager mgr) { _mgr = mgr; }

            private void Enqueue(string channel, System.Action callback, bool allowWhileConnecting = false)
            {
                // Both the engine and the join can change before Unity handles a callback.
                int generation = _mgr.ChannelGeneration;
                UnityMainThreadDispatcher.Enqueue(() =>
                {
                    if (_mgr._handler == this && _mgr.IsCurrentJoinAttempt(channel, generation) &&
                        (allowWhileConnecting || _mgr.IsInChannel)) callback();
                });
            }

            public override void OnError(int err, string msg)
            {
                Debug.LogError($"[Agora] SDK error err={err} message={msg}");
            }

            public override void OnNetworkTypeChanged(Agora.Rtc.RtcConnection connection, Agora.Rtc.NETWORK_TYPE type)
                => Debug.Log($"[Agora] Media network changed: {type}.");

            public override void OnProxyConnected(string channel, uint uid, Agora.Rtc.PROXY_TYPE proxyType,
                string localProxyIp, int elapsed)
                => Debug.Log($"[Agora] Media transport fallback connected: {proxyType}, {elapsed} ms.");

            public override void OnConnectionStateChanged(Agora.Rtc.RtcConnection connection,
                Agora.Rtc.CONNECTION_STATE_TYPE state,
                Agora.Rtc.CONNECTION_CHANGED_REASON_TYPE reason)
            {
                Debug.Log($"[Agora] Connection state channel={connection.channelId} " +
                          $"uid={connection.localUid} state={state} reason={reason}");
                if (state == Agora.Rtc.CONNECTION_STATE_TYPE.CONNECTION_STATE_CONNECTED)
                    OnJoinChannelSuccess(connection, 0);
                else if (state == Agora.Rtc.CONNECTION_STATE_TYPE.CONNECTION_STATE_RECONNECTING)
                    Enqueue(connection.channelId, _mgr.MarkReconnecting, allowWhileConnecting: true);
                else if (state == Agora.Rtc.CONNECTION_STATE_TYPE.CONNECTION_STATE_FAILED ||
                    (state == Agora.Rtc.CONNECTION_STATE_TYPE.CONNECTION_STATE_DISCONNECTED &&
                     reason != Agora.Rtc.CONNECTION_CHANGED_REASON_TYPE.CONNECTION_CHANGED_LEAVE_CHANNEL))
                    Enqueue(connection.channelId, () => _mgr.ReportChannelFailure(reason.ToString()), allowWhileConnecting: true);
            }

            public override void OnRejoinChannelSuccess(Agora.Rtc.RtcConnection connection, int elapsed)
                => OnJoinChannelSuccess(connection, elapsed);

            public override void OnJoinChannelSuccess(Agora.Rtc.RtcConnection connection, int elapsed)
            {
                Enqueue(connection.channelId, () =>
                {
                    if (_mgr.IsInChannel) return;
                    _mgr.IsInChannel = true;
                    _mgr._connectionDeadline = 0;
                    Debug.Log($"[Agora] Channel join confirmed: {connection.channelId} " +
                              $"localUid={connection.localUid}");
                    _mgr.OnStateChanged?.Invoke();
                    _mgr.OnChannelJoined?.Invoke();
                }, allowWhileConnecting: true);
            }

            public override void OnUserJoined(Agora.Rtc.RtcConnection conn, uint uid, int elapsed)
            {
                Enqueue(conn.channelId, () =>
                {
                    if (uid == 0 || uid == conn.localUid) return;
                    _mgr._departedRemoteUids.Remove(uid);
                    if (!_mgr._remoteUids.Add(uid)) return;
                    // Ensure we actually subscribe to this peer's camera if they turn it on later.
                    if (!_mgr._audioOnly) _mgr._engine?.MuteRemoteVideoStream(uid, false);
                    _mgr.OnRemoteUserJoined?.Invoke(uid);
                    if (_mgr.IsRemoteVideoReady(uid)) _mgr.OnRemoteVideoReady?.Invoke(uid);
                    Debug.Log($"[Agora] Remote user joined: {uid}");
                }, allowWhileConnecting: true);
            }

            public override void OnUserOffline(Agora.Rtc.RtcConnection conn, uint uid,
                Agora.Rtc.USER_OFFLINE_REASON_TYPE reason)
            {
                Enqueue(conn.channelId, () =>
                {
                    _mgr._departedRemoteUids.Add(uid);
                    _mgr._readyRemoteVideos.Remove(uid);
                    if (!_mgr._remoteUids.Remove(uid)) return;
                    _mgr.OnRemoteUserLeft?.Invoke(uid);
                    Debug.Log($"[Agora] Remote user left: {uid}");
                }, allowWhileConnecting: true);
            }

            // Fires when a remote starts/stops publishing VIDEO specifically.
            // If you don't see this log after a remote user joins, the other
            // side is not sending video (likely running an old build with
            // publishCameraTrack=false, or denied camera permission).
            public override void OnRemoteVideoStateChanged(Agora.Rtc.RtcConnection conn, uint uid,
                Agora.Rtc.REMOTE_VIDEO_STATE state, Agora.Rtc.REMOTE_VIDEO_STATE_REASON reason, int elapsed)
            {
                Debug.Log($"[Agora] Remote video state uid={uid} state={state} reason={reason}");
                // STARTING only means a packet arrived. Wait for a decoded frame.
                if (state == Agora.Rtc.REMOTE_VIDEO_STATE.REMOTE_VIDEO_STATE_STARTING) return;
                bool ready = state == Agora.Rtc.REMOTE_VIDEO_STATE.REMOTE_VIDEO_STATE_DECODING;
                Enqueue(conn.channelId, () => _mgr.SetRemoteVideoReady(uid, ready),
                    allowWhileConnecting: true);
            }

            public override void OnFirstRemoteVideoFrame(Agora.Rtc.RtcConnection conn, uint uid,
                int width, int height, int elapsed)
            {
                Debug.Log($"[Agora] First remote video frame uid={uid} {width}x{height}");
                Enqueue(conn.channelId, () => _mgr.SetRemoteVideoReady(uid, true),
                    allowWhileConnecting: true);
            }

            public override void OnFirstLocalVideoFrame(Agora.Rtc.VIDEO_SOURCE_TYPE source,
                int width, int height, int elapsed)
            {
                Debug.Log($"[Agora] First local video frame source={source} {width}x{height}");
                if (source == Agora.Rtc.VIDEO_SOURCE_TYPE.VIDEO_SOURCE_CAMERA_PRIMARY)
                    SetLocalFrameState(true);
            }

            private void SetLocalFrameState(bool ready)
            {
                int request = _mgr._videoRequestGeneration;
                Enqueue(_mgr.ChannelName, () =>
                {
                    if (request != _mgr._videoRequestGeneration || !_mgr.VideoEnabled ||
                        _mgr.LocalVideoReady == ready) return;
                    _mgr.LocalVideoReady = ready;
                    if (ready) _mgr.OnLocalVideoReady?.Invoke();
                    else _mgr.OnStateChanged?.Invoke();
                }, allowWhileConnecting: true);
            }

            public override void OnLocalVideoStateChanged(Agora.Rtc.VIDEO_SOURCE_TYPE source,
                Agora.Rtc.LOCAL_VIDEO_STREAM_STATE state, Agora.Rtc.LOCAL_VIDEO_STREAM_REASON reason)
            {
                Debug.Log($"[Agora] Local video state source={source} state={state} reason={reason}");
                if (source != Agora.Rtc.VIDEO_SOURCE_TYPE.VIDEO_SOURCE_CAMERA_PRIMARY) return;
                if (state == Agora.Rtc.LOCAL_VIDEO_STREAM_STATE.LOCAL_VIDEO_STREAM_STATE_ENCODING)
                    SetLocalFrameState(true);
                else if (state == Agora.Rtc.LOCAL_VIDEO_STREAM_STATE.LOCAL_VIDEO_STREAM_STATE_STOPPED ||
                    state == Agora.Rtc.LOCAL_VIDEO_STREAM_STATE.LOCAL_VIDEO_STREAM_STATE_FAILED)
                    SetLocalFrameState(false);
                if (state != Agora.Rtc.LOCAL_VIDEO_STREAM_STATE.LOCAL_VIDEO_STREAM_STATE_FAILED) return;
                switch (reason)
                {
                    case Agora.Rtc.LOCAL_VIDEO_STREAM_REASON.LOCAL_VIDEO_STREAM_REASON_DEVICE_NO_PERMISSION:
                    case Agora.Rtc.LOCAL_VIDEO_STREAM_REASON.LOCAL_VIDEO_STREAM_REASON_DEVICE_BUSY:
                    case Agora.Rtc.LOCAL_VIDEO_STREAM_REASON.LOCAL_VIDEO_STREAM_REASON_DEVICE_NOT_FOUND:
                    case Agora.Rtc.LOCAL_VIDEO_STREAM_REASON.LOCAL_VIDEO_STREAM_REASON_DEVICE_DISCONNECTED:
                    case Agora.Rtc.LOCAL_VIDEO_STREAM_REASON.LOCAL_VIDEO_STREAM_REASON_DEVICE_FATAL_ERROR:
                        int request = _mgr._videoRequestGeneration;
                        Enqueue(_mgr.ChannelName, () =>
                        {
                            if (request == _mgr._videoRequestGeneration && _mgr.VideoEnabled)
                                _mgr.SetVideoEnabled(false, unavailable: true);
                        });
                        break;
                }
            }

            public override void OnLocalAudioStateChanged(Agora.Rtc.RtcConnection connection,
                Agora.Rtc.LOCAL_AUDIO_STREAM_STATE state, Agora.Rtc.LOCAL_AUDIO_STREAM_REASON reason)
            {
                if (state != Agora.Rtc.LOCAL_AUDIO_STREAM_STATE.LOCAL_AUDIO_STREAM_STATE_FAILED) return;
                Debug.LogWarning($"[Agora] Local audio failed: {reason}.");
                switch (reason)
                {
                    case Agora.Rtc.LOCAL_AUDIO_STREAM_REASON.LOCAL_AUDIO_STREAM_REASON_DEVICE_NO_PERMISSION:
                    case Agora.Rtc.LOCAL_AUDIO_STREAM_REASON.LOCAL_AUDIO_STREAM_REASON_DEVICE_BUSY:
                    case Agora.Rtc.LOCAL_AUDIO_STREAM_REASON.LOCAL_AUDIO_STREAM_REASON_NO_RECORDING_DEVICE:
                    case Agora.Rtc.LOCAL_AUDIO_STREAM_REASON.LOCAL_AUDIO_STREAM_REASON_RECORD_FAILURE:
                    case Agora.Rtc.LOCAL_AUDIO_STREAM_REASON.LOCAL_AUDIO_STREAM_REASON_RECORD_INVALID_ID:
                        int request = _mgr._micRequestGeneration;
                        Enqueue(connection.channelId, () =>
                        {
                            if (request == _mgr._micRequestGeneration && !_mgr.MicMuted)
                                _mgr.SetMicMuted(true, unavailable: true);
                        });
                        break;
                }
            }

            public override void OnTokenPrivilegeWillExpire(Agora.Rtc.RtcConnection connection, string token)
            {
                Enqueue(connection.channelId, () =>
                {
                    Debug.Log("[Agora] Token privilege will expire; requesting renewal.");
                    _mgr.OnTokenPrivilegeWillExpire?.Invoke();
                }, allowWhileConnecting: true);
            }

            public override void OnRenewTokenResult(Agora.Rtc.RtcConnection connection, string token,
                Agora.Rtc.RENEW_TOKEN_ERROR_CODE code)
            {
                Enqueue(connection.channelId, () =>
                {
                    if (string.IsNullOrEmpty(token) || token != _mgr._renewingToken) return;
                    bool success = code == Agora.Rtc.RENEW_TOKEN_ERROR_CODE.RENEW_TOKEN_SUCCESS;
                    if (success) Debug.Log("[Agora] Token renewal confirmed.");
                    else Debug.LogWarning($"[Agora] Token renewal rejected: {code}.");
                    _mgr.CompleteTokenRenewal(success);
                }, allowWhileConnecting: true);
            }

            public override void OnRequestToken(Agora.Rtc.RtcConnection connection)
            {
                Enqueue(connection.channelId,
                    () => _mgr.ReportChannelFailure("RTC token expired."), allowWhileConnecting: true);
            }
        }
        private EngineHandler _handler;
#endif

        // ── Lifecycle ──────────────────────────────────────────────────────────
        private void Awake()
        {
            if (Instance != null && Instance != this) { Destroy(gameObject); return; }
            Instance = this;
            MicMuted = true;
            VideoEnabled = false;
            DontDestroyOnLoad(gameObject);
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
            CleanupEngine();
        }

        private void OnApplicationQuit() => CleanupEngine();

        // ── Public API ─────────────────────────────────────────────────────────

        public void Initialize(string appId)
        {
            if (string.IsNullOrEmpty(appId))
            {
                Debug.Log("[Agora] Waiting for server App ID and RTC token; engine initializes when joining a session.");
                return;
            }

#if AGORA_INSTALLED
            if (_engine != null)
            {
                if (!_recreateEngineOnInitialize && string.Equals(_appId, appId, System.StringComparison.OrdinalIgnoreCase))
                    return;
                LeaveChannel();
                CleanupEngine();
            }
            _engine = Agora.Rtc.RtcEngine.CreateAgoraRtcEngine();
            var ctx = new Agora.Rtc.RtcEngineContext
            {
                appId          = appId,
                channelProfile = Agora.Rtc.CHANNEL_PROFILE_TYPE.CHANNEL_PROFILE_COMMUNICATION,
            };
            int ret = _engine.Initialize(ctx);
            if (ret == 0)
            {
                _handler = new EngineHandler(this);
                ret = _engine.InitEventHandler(_handler);
            }
            if (ret != 0)
            {
                Debug.LogError($"[Agora] Engine or event handler initialization failed: {ret}");
                _engine.Dispose();
                _engine = null;
                _handler = null;
                return;
            }
            _appId = appId;
            _recreateEngineOnInitialize = false;
            _engine.EnableAudio();
            _engine.EnableVideo();          // engine-wide video on, local camera starts after permission.
#if UNITY_EDITOR_OSX || (UNITY_STANDALONE_OSX && !UNITY_EDITOR)
            int orientationRet = _engine.RegisterVideoFrameObserver(new MacCameraFrameOrientation(),
                Agora.Rtc.VIDEO_OBSERVER_FRAME_TYPE.FRAME_TYPE_YUV420,
                Agora.Rtc.VIDEO_MODULE_POSITION.POSITION_POST_CAPTURER,
                Agora.Rtc.OBSERVER_MODE.INTPTR);
            Debug.Log($"[Agora] Mac camera source rotation registration: {orientationRet}");
#endif
            _engine.EnableLocalVideo(false);
            ApplyVideoOrientation();
            string appIdTag = appId.Length <= 6 ? appId : appId.Substring(appId.Length - 6);
            Debug.Log($"[Agora] Engine initialized (App ID suffix={appIdTag}).");
#else
            Debug.Log("[Agora] AGORA_INSTALLED not defined — stub active.");
#endif
            MicMuted = true;
            VideoEnabled = false;
        }

        private bool _audioOnly;

        private void MarkReconnecting()
        {
            if (!IsInChannel) return;
            IsInChannel = false;
            CancelPendingMediaActions();
            _connectionDeadline = Time.realtimeSinceStartupAsDouble + ReconnectTimeoutSeconds;
            OnStateChanged?.Invoke();
        }

        private void ReportChannelFailure(string reason)
        {
            if (_channelFailed) return;
            _channelFailed = true;
            _connectionDeadline = 0;
            _renewingToken = null;
            _renewalDeadline = 0;
            CancelPendingMediaActions();
            IsInChannel = false;
            OnStateChanged?.Invoke();
            OnChannelFailed?.Invoke(reason);
        }

        private void Update()
        {
            double now = Time.realtimeSinceStartupAsDouble;
            if (_connectionDeadline > 0 && now >= _connectionDeadline)
            {
                _recreateEngineOnInitialize = true;
                ReportChannelFailure("RTC connection timed out.");
            }
            if (_renewalDeadline > 0 && now >= _renewalDeadline)
            {
                Debug.LogWarning("[Agora] Timed out waiting for SDK token renewal confirmation.");
                CompleteTokenRenewal(false);
            }
        }

        /// <summary>Join an authorized RTC channel.</summary>
        public void JoinChannel(string channelName, string token = null, uint uid = 0, bool audioOnly = false)
        {
            if (ChannelName == channelName && (IsInChannel || _connectionDeadline > 0)) return;
            if (!string.IsNullOrEmpty(ChannelName)) LeaveChannel();
            StartCoroutine(JoinChannelRoutine(channelName, token, uid, audioOnly));
        }

        private IEnumerator JoinChannelRoutine(string channelName, string token, uint uid, bool audioOnly)
        {
            System.Threading.Interlocked.Increment(ref _channelGeneration);
            ChannelName = channelName;
            _audioOnly = audioOnly;
            _channelFailed = false;
#if AGORA_INSTALLED
            if (_engine == null)
            {
                ReportChannelFailure("RTC engine unavailable.");
                yield break;
            }
            // Allow time for the SDK's automatic transport fallback before retrying.
            _connectionDeadline = Time.realtimeSinceStartupAsDouble + JoinTimeoutSeconds;
            // Joining must never publish audio or prompt for permission. Only
            // the explicit Mic On action may enable the microphone.
            MicMuted = true;
            VideoEnabled = false;

            _engine.EnableLocalAudio(false);
            _microphoneCaptureActive = false;
            _engine.EnableLocalVideo(false);
            _engine.MuteLocalVideoStream(true);
            _engine.MuteAllRemoteVideoStreams(audioOnly);

            var opts = new Agora.Rtc.ChannelMediaOptions();
            opts.publishMicrophoneTrack.SetValue(false);
            opts.publishCameraTrack.SetValue(false);
            opts.autoSubscribeAudio.SetValue(true);
            opts.autoSubscribeVideo.SetValue(!audioOnly);
            opts.channelProfile.SetValue(Agora.Rtc.CHANNEL_PROFILE_TYPE.CHANNEL_PROFILE_COMMUNICATION);
            opts.clientRoleType.SetValue(Agora.Rtc.CLIENT_ROLE_TYPE.CLIENT_ROLE_BROADCASTER);
            int ret = _engine.JoinChannel(token ?? "", channelName, uid, opts);
            if (ret != 0)
            {
                Debug.LogError($"[Agora] JoinChannel failed: {ret}");
                ReportChannelFailure($"RTC join returned {ret}.");
                yield break;
            }
            Debug.Log($"[Agora] Join requested: {channelName} (camera off by default)");
            OnStateChanged?.Invoke();
#else
            MicMuted = true;
            VideoEnabled = false;
            ReportChannelFailure("RTC support is unavailable on this build.");
#endif
            yield break;
        }

        public void LeaveChannel()
        {
            System.Threading.Interlocked.Increment(ref _channelGeneration);
            _connectionDeadline = 0;
            _renewingToken = null;
            _renewalDeadline = 0;
            _channelFailed = false;
            CancelPendingMediaActions();
            StopAllCoroutines(); // Cancel pending permission prompts/actions too.
#if AGORA_INSTALLED
            if (_engine != null && !string.IsNullOrEmpty(ChannelName))
            {
                if (VideoEnabled) _engine.StopPreview();
                if (_microphoneCaptureActive) _engine.EnableLocalAudio(false);
                _microphoneCaptureActive = false;
                _engine.EnableLocalVideo(false);
                _engine.LeaveChannel();
            }
#endif
            IsInChannel = false;
            VideoEnabled = false;
            MicMuted = true;
            MicUnavailable = CameraUnavailable = false;
            foreach (var uid in new System.Collections.Generic.List<uint>(_remoteUids))
                OnRemoteUserLeft?.Invoke(uid);
            _remoteUids.Clear();
            _readyRemoteVideos.Clear();
            _departedRemoteUids.Clear();
            LocalVideoReady = false;
            ChannelName = null;
            _audioOnly = false;
            Debug.Log("[Agora] Left channel.");
            OnStateChanged?.Invoke();
        }

        /// True means the SDK accepted the request. OnTokenRenewalResult reports its outcome.
        public bool RenewToken(string token)
        {
            if (string.IsNullOrEmpty(token) || string.IsNullOrEmpty(ChannelName) || _channelFailed) return false;
#if AGORA_INSTALLED
            int ret = _engine?.RenewToken(token) ?? -1;
            if (ret != 0)
            {
                Debug.LogWarning($"[Agora] RenewToken returned: {ret}");
                return false;
            }
            _renewingToken = token;
            _renewalDeadline = Time.realtimeSinceStartupAsDouble + 10;
            return true;
#else
            return false;
#endif
        }

        private void CompleteTokenRenewal(bool success)
        {
            _renewingToken = null;
            _renewalDeadline = 0;
            OnTokenRenewalResult?.Invoke(success);
        }

        internal void RestorePublishing(bool mic, bool camera)
        {
            if (!IsInChannel) return;
            if (mic && MicMuted && HasMicrophonePermission()) SetMicMuted(false);
            if (camera && !_audioOnly && !VideoEnabled && HasCameraPermission()) SetVideoEnabled(true);
        }

        public void ToggleMic()
        {
            if (!IsInChannel) return;
            if (_micPermissionPending)
            {
                ++_micRequestGeneration;
                _micPermissionPending = false;
                SetMicMuted(true);
                return;
            }
            if (MicMuted)
            {
                StartCoroutine(EnableMicWhenPermitted());
                return;
            }

            SetMicMuted(true);
        }

        private IEnumerator EnableMicWhenPermitted()
        {
            int request = ++_micRequestGeneration;
            int generation = ChannelGeneration;
            string channel = ChannelName;
            _micPermissionPending = true;
            yield return EnsureMicrophonePermission();

            if (request != _micRequestGeneration || !IsCurrentChannel(channel, generation)) yield break;
            _micPermissionPending = false;
            if (!HasMicrophonePermission())
            {
                Debug.LogWarning("[Agora] Microphone permission denied; mic remains muted.");
                SetMicMuted(true, unavailable: true);
                yield break;
            }

            SetMicMuted(false);
        }

        private void SetMicMuted(bool muted, bool unavailable = false)
        {
            MicMuted = muted;
            MicUnavailable = unavailable;
#if AGORA_INSTALLED
            if (_engine != null)
            {
                if (!muted && !_microphoneCaptureActive)
                {
                    int capture = _engine.EnableLocalAudio(true);
                    if (capture != 0)
                    {
                        Debug.LogWarning($"[Agora] Microphone capture could not start: {capture}");
                        SetMicMuted(true, unavailable: true);
                        return;
                    }
                    _microphoneCaptureActive = true;
                }
                var opts = new Agora.Rtc.ChannelMediaOptions();
                opts.publishMicrophoneTrack.SetValue(!MicMuted);
                int publish = _engine.UpdateChannelMediaOptions(opts);
                int stream = _engine.MuteLocalAudioStream(MicMuted);
                // A failed device needs capture restarted on the next explicit retry.
                // Ordinary mute keeps capture initialized so remote playback is uninterrupted.
                if (unavailable && _microphoneCaptureActive)
                {
                    _engine.EnableLocalAudio(false);
                    _microphoneCaptureActive = false;
                }
                if (!muted && (publish != 0 || stream != 0))
                {
                    Debug.LogWarning($"[Agora] Microphone could not publish: options={publish}, stream={stream}");
                    SetMicMuted(true, unavailable: true);
                    return;
                }
            }
#endif
            OnStateChanged?.Invoke();
        }

        public void ToggleVideo()
        {
            if (!IsInChannel || _audioOnly) return;
            if (_videoPermissionPending)
            {
                ++_videoRequestGeneration;
                _videoPermissionPending = false;
                SetVideoEnabled(false);
                return;
            }
            if (!VideoEnabled)
            {
                StartCoroutine(EnableVideoWhenPermitted());
                return;
            }

            SetVideoEnabled(false);
        }

        private IEnumerator EnableVideoWhenPermitted()
        {
            int request = ++_videoRequestGeneration;
            int generation = ChannelGeneration;
            string channel = ChannelName;
            _videoPermissionPending = true;
            yield return EnsureCameraPermission();

            if (request != _videoRequestGeneration || !IsCurrentChannel(channel, generation)) yield break;
            _videoPermissionPending = false;
            if (!HasCameraPermission())
            {
                Debug.LogWarning("[Agora] Camera permission denied; video remains off.");
                SetVideoEnabled(false, unavailable: true);
                yield break;
            }

            SetVideoEnabled(true);
        }

        private void SetVideoEnabled(bool enabled, bool unavailable = false)
        {
            VideoEnabled = enabled;
            CameraUnavailable = unavailable;
            LocalVideoReady = false;
#if AGORA_INSTALLED
            if (_engine != null)
            {
                // Toggle only the local camera capture + publish.
                // Engine-wide video stays enabled so we keep receiving remote streams.
                if (VideoEnabled)
                {
                    ApplyVideoOrientation();
                    int captureRet = _engine.EnableLocalVideo(true);
                    int unmuteRet = _engine.MuteLocalVideoStream(false);
                    int previewRet = _engine.StartPreview();
                    Debug.Log($"[Agora] Camera start: capture={captureRet}, unmute={unmuteRet}, preview={previewRet}");
                    if (captureRet != 0 || unmuteRet != 0 || previewRet != 0)
                    {
                        Debug.LogWarning("[Agora] Camera could not start. Check camera permission and whether another app is using it.");
                        SetVideoEnabled(false, unavailable: true);
                        return;
                    }
                }
                else
                {
                    _engine.StopPreview();
                    _engine.MuteLocalVideoStream(true);
                    _engine.EnableLocalVideo(false);
                }
                var opts = new Agora.Rtc.ChannelMediaOptions();
                opts.publishCameraTrack.SetValue(VideoEnabled);
                int pubRet = _engine.UpdateChannelMediaOptions(opts);
                Debug.Log($"[Agora] SetVideoEnabled={VideoEnabled} publishCameraTrack ret={pubRet}");
                if (enabled && pubRet != 0)
                {
                    SetVideoEnabled(false, unavailable: true);
                    return;
                }
            }
#endif
            OnStateChanged?.Invoke();
        }

        /// <summary>
        /// iOS front-camera frames land upside-down in landscape without an
        /// explicit capture orientation. Keep encoder fixed to landscape too.
        /// </summary>
        private void ApplyVideoOrientation()
        {
#if AGORA_INSTALLED
            if (_engine == null) return;

            var enc = new Agora.Rtc.VideoEncoderConfiguration
            {
                dimensions = new Agora.Rtc.VideoDimensions(640, 360),
                frameRate = 15,
                bitrate = (int)Agora.Rtc.BITRATE.STANDARD_BITRATE,
                orientationMode = Agora.Rtc.ORIENTATION_MODE.ORIENTATION_MODE_FIXED_LANDSCAPE,
                mirrorMode = Agora.Rtc.VIDEO_MIRROR_MODE_TYPE.VIDEO_MIRROR_MODE_AUTO,
            };
            _engine.SetVideoEncoderConfiguration(enc);

#if UNITY_IOS && !UNITY_EDITOR
            // LandscapeLeft (project default) needs 180°; LandscapeRight needs 0.
            var orient = Screen.orientation == ScreenOrientation.LandscapeRight
                ? Agora.Rtc.VIDEO_ORIENTATION.VIDEO_ORIENTATION_0
                : Agora.Rtc.VIDEO_ORIENTATION.VIDEO_ORIENTATION_180;
            _engine.SetCameraDeviceOrientation(
                Agora.Rtc.VIDEO_SOURCE_TYPE.VIDEO_SOURCE_CAMERA_PRIMARY, orient);
#endif
#endif
        }

        /// <summary>
        /// Attach a VideoSurface to a tile GameObject for rendering.
        /// isLocal=true → local camera preview; isLocal=false → remote stream for uid.
        /// No-op when AGORA_INSTALLED is not defined.
        /// </summary>
        public void SetupVideoSurface(GameObject tileGo, uint uid, bool isLocal)
        {
#if AGORA_INSTALLED
            if (_engine == null) return;
            var rawImage = tileGo.GetComponent<RawImage>() ?? tileGo.AddComponent<RawImage>();

            // Use the plain RGBA VideoSurface. VideoSurfaceYUV needs the
            // custom "UI/RendererShader601" shader and renders blank on some
            // desktop configs; the RGBA path uses the default UI shader.
            Agora.Rtc.VideoSurface surface = null;
            foreach (var s in tileGo.GetComponents<Agora.Rtc.VideoSurface>())
            {
                if (s.GetType() == typeof(Agora.Rtc.VideoSurface)) surface = s;
                else Destroy(s); // drop stale YUV surfaces from earlier binds
            }
            if (surface == null)
            {
                // A surface may be rebound before its first texture attaches.
                // Only set the initial tint once, or a later bind can leave real frames black.
                rawImage.color = Color.black;
                surface = tileGo.AddComponent<Agora.Rtc.VideoSurface>();
                surface.OnTextureSizeModify += (w, h) =>
                {
                    if (rawImage != null) rawImage.color = Color.white;
                };
            }
            if (isLocal)
                surface.SetForUser(0, "", Agora.Rtc.VIDEO_SOURCE_TYPE.VIDEO_SOURCE_CAMERA_PRIMARY);
            else
                surface.SetForUser(uid, ChannelName ?? "",
                    Agora.Rtc.VIDEO_SOURCE_TYPE.VIDEO_SOURCE_REMOTE);
            surface.SetEnable(true);
#endif
        }

        // ── Helpers ────────────────────────────────────────────────────────────
        private void CleanupEngine()
        {
            System.Threading.Interlocked.Increment(ref _channelGeneration);
            CancelPendingMediaActions();
#if AGORA_INSTALLED
            _handler = null;
            if (_engine != null)
            {
                if (!string.IsNullOrEmpty(ChannelName)) _engine.LeaveChannel();
                _engine.InitEventHandler(null);
                _engine.Dispose();
                _engine = null;
            }
#endif
            IsInChannel = false;
            VideoEnabled = false;
            MicMuted = true;
        }

        private IEnumerator EnsureMediaPermissions()
        {
            yield return EnsureMicrophonePermission();
            yield return EnsureCameraPermission();
        }

        private IEnumerator EnsureMicrophonePermission()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            yield return EnsureAndroidPermission(Permission.Microphone);
#elif UNITY_EDITOR_OSX || ((UNITY_IOS || UNITY_STANDALONE_OSX) && !UNITY_EDITOR)
            if (!Application.HasUserAuthorization(UserAuthorization.Microphone))
                yield return Application.RequestUserAuthorization(UserAuthorization.Microphone);
#else
            yield return null;
#endif
        }

        private IEnumerator EnsureCameraPermission()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            yield return EnsureAndroidPermission(Permission.Camera);
#elif UNITY_EDITOR_OSX || ((UNITY_IOS || UNITY_STANDALONE_OSX) && !UNITY_EDITOR)
            if (!Application.HasUserAuthorization(UserAuthorization.WebCam))
                yield return Application.RequestUserAuthorization(UserAuthorization.WebCam);
#else
            yield return null;
#endif
        }

#if UNITY_ANDROID && !UNITY_EDITOR
        private static IEnumerator EnsureAndroidPermission(string permission)
        {
            if (Permission.HasUserAuthorizedPermission(permission)) yield break;

            // A system dialog can stay open as long as the user needs. Completion
            // follows their answer, rather than a frame budget. Callers recheck
            // channel/request generations before enabling capture after approval.
            bool answered = false;
            System.Action<string> onAnswered = _ => answered = true;
            var callbacks = new PermissionCallbacks();
            callbacks.PermissionGranted += onAnswered;
            callbacks.PermissionDenied += onAnswered;
            callbacks.PermissionDeniedAndDontAskAgain += onAnswered;
            try
            {
                Permission.RequestUserPermission(permission, callbacks);
                while (!answered && !Permission.HasUserAuthorizedPermission(permission))
                    yield return null;
            }
            finally
            {
                callbacks.PermissionGranted -= onAnswered;
                callbacks.PermissionDenied -= onAnswered;
                callbacks.PermissionDeniedAndDontAskAgain -= onAnswered;
            }
        }
#endif

        private bool HasMicrophonePermission()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            return Permission.HasUserAuthorizedPermission(Permission.Microphone);
#elif UNITY_EDITOR_OSX || ((UNITY_IOS || UNITY_STANDALONE_OSX) && !UNITY_EDITOR)
            return Application.HasUserAuthorization(UserAuthorization.Microphone);
#else
            return true;
#endif
        }

        private bool HasCameraPermission()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            return Permission.HasUserAuthorizedPermission(Permission.Camera);
#elif UNITY_EDITOR_OSX || ((UNITY_IOS || UNITY_STANDALONE_OSX) && !UNITY_EDITOR)
            return Application.HasUserAuthorization(UserAuthorization.WebCam);
#else
            return true;
#endif
        }
    }
}
