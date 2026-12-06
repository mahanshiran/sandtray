using System;
using Sandplay.Core;
using Sandplay.Data;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Sandplay.UI
{
    public sealed class ScheduledTestVoiceControls : MonoBehaviour
    {
        [Serializable]
        private sealed class VoiceToken
        {
            public string token, app_id, channel;
            public int uid, expires_in;
        }
        [Serializable] private sealed class VoiceRequest { }

        private readonly AgoraTokenLease _lease = new AgoraTokenLease();
        private string _testId, _channel;
        private Button _button;
        private TMP_Text _label;
        private AgoraManager _manager;
        private Action _requestLogin;
        private bool _retryAvailable, _restoreMic;
        private bool OwnsChannel => _manager != null && _channel != null && _manager.IsAudioOnly &&
            _manager.ChannelName == _channel;

        public void Initialize(string testId, Button button, Action requestLogin = null)
        {
            _testId = testId;
            _requestLogin = requestLogin;
            _button = button;
            _label = button.GetComponentInChildren<TMP_Text>();
            _button.onClick.AddListener(() =>
            {
                if (OwnsChannel && _manager.IsInChannel) _manager.ToggleMic();
                else if (!BackendClient.Instance.CanUseCloudSession) _requestLogin?.Invoke();
                else if (_retryAvailable) _lease.RequestSoon(Time.realtimeSinceStartupAsDouble);
            });
        }

        private void Bind(AgoraManager manager)
        {
            if (_manager != null)
            {
                _manager.OnTokenPrivilegeWillExpire -= RenewSoon;
                _manager.OnTokenRenewalResult -= RenewalResult;
                _manager.OnChannelFailed -= ConnectionFailed;
                _manager.OnChannelJoined -= Joined;
            }
            _manager = manager;
            if (_manager != null)
            {
                _manager.OnTokenPrivilegeWillExpire += RenewSoon;
                _manager.OnTokenRenewalResult += RenewalResult;
                _manager.OnChannelFailed += ConnectionFailed;
                _manager.OnChannelJoined += Joined;
            }
        }

        private void RenewSoon()
        {
            if (OwnsChannel) _lease.RequestSoon(Time.realtimeSinceStartupAsDouble);
        }

        private void RenewalResult(bool accepted)
        {
            if (OwnsChannel) _lease.Result(accepted, Time.realtimeSinceStartupAsDouble);
        }

        private void Joined()
        {
            if (!OwnsChannel) return;
            if (_restoreMic && _manager.MicMuted) _manager.ToggleMic();
            _restoreMic = _retryAvailable = false;
        }

        private void ConnectionFailed(string error)
        {
            if (!OwnsChannel) return;
            _restoreMic |= !_manager.MicMuted;
            LeaveAudio();
            Retry(error);
        }

        private void Retry(string error)
        {
            Debug.LogWarning($"[Agora] Test voice failed, retrying: {error}");
            _retryAvailable = true;
            _lease.Retry(Time.realtimeSinceStartupAsDouble);
        }

        private void Update()
        {
            if (_button == null || string.IsNullOrEmpty(_testId)) return;
            if (_manager != AgoraManager.Instance) Bind(AgoraManager.Instance);
            double now = Time.realtimeSinceStartupAsDouble;
            if (OwnsChannel && _lease.ExpiresAt > 0 && now >= _lease.ExpiresAt)
                ConnectionFailed("RTC credentials expired before renewal completed.");
            bool ready = OwnsChannel && _manager.IsInChannel;
            var backend = BackendClient.Instance;
            bool needsLogin = !ready && !backend.CanUseCloudSession;
            _button.interactable = ready || _retryAvailable || needsLogin;
            string text = needsLogin ? FriendsClient.Text("Sign in for audio", "登录后连接语音") :
                !ready ? (_retryAvailable ? FriendsClient.Text("Retry audio", "重试语音") :
                FriendsClient.Text("Connecting audio…", "正在连接语音…")) :
                _manager.MicUnavailable ? FriendsClient.Text("Retry mic", "重试麦克风") :
                _manager.MicMuted ? FriendsClient.Text("Turn mic on", "开启麦克风") :
                    FriendsClient.Text("Mute mic", "关闭麦克风");
            if (_label.text != text) _label.text = text;
            if (!backend.CanUseCloudSession || _manager == null || (_manager.ChannelName != null && !OwnsChannel) ||
                !_lease.Begin(now, out int request)) return;

            _retryAvailable = false;
            int epoch = LocalAccountStorage.Epoch;
            bool Current() => this != null && isActiveAndEnabled && _lease.IsFetching(request) &&
                epoch == LocalAccountStorage.Epoch && _manager != null && _manager == AgoraManager.Instance;
            backend.Schedules("tests/" + _testId + "/voice/", new VoiceRequest(), json =>
            {
                if (!Current()) return;
                VoiceToken response;
                try { response = JsonUtility.FromJson<VoiceToken>(json); }
                catch (ArgumentException) { Retry("Invalid token response."); return; }
                if (response == null || response.expires_in <= 0 || response.uid <= 0 ||
                    string.IsNullOrWhiteSpace(response.token) || string.IsNullOrWhiteSpace(response.app_id) ||
                    string.IsNullOrWhiteSpace(response.channel))
                { Retry("Incomplete test voice credentials."); return; }

                double expiry = now + response.expires_in;
                if (expiry <= Time.realtimeSinceStartupAsDouble) { Retry("Expired test voice credentials."); return; }
                if (OwnsChannel && _channel == response.channel)
                {
                    _lease.Applying(expiry);
                    if (!_manager.RenewToken(response.token)) RenewalResult(false);
                }
                else
                {
                    if (_manager.ChannelName != null && !OwnsChannel) { Retry("Media in use."); return; }
                    _manager.Initialize(response.app_id);
                    if (!_manager.IsAvailable) { Retry("RTC engine unavailable."); return; }
                    _channel = response.channel;
                    _lease.Accept(expiry, Time.realtimeSinceStartupAsDouble);
                    _manager.JoinChannel(_channel, response.token, (uint)response.uid, audioOnly: true);
                }
            }, error => { if (Current()) Retry(error); });
        }

        private void LeaveAudio()
        {
            if (OwnsChannel) _manager.LeaveChannel();
            _channel = null;
            _lease.Clear();
        }

        private void OnApplicationPause(bool paused)
        {
            if (!paused && isActiveAndEnabled) _lease.RequestSoon(Time.realtimeSinceStartupAsDouble);
        }

        private void OnDisable()
        {
            LeaveAudio();
            Bind(null);
            _retryAvailable = _restoreMic = false;
        }
    }
}
