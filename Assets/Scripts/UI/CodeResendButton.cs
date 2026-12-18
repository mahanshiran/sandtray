using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Sandplay.UI
{
    // The server limits these flows per account and purpose (or per WeChat attempt).
    internal sealed class CodeResendButton : MonoBehaviour
    {
        static readonly Dictionary<string, DateTime> deadlines = new();
        string scope, readyTitle;
        Func<bool> available;
        Button button;
        TMP_Text label;
        int displayed = -1;

        public static CodeResendButton Attach(Button button, string scope, Func<bool> available)
        {
            var timer = button.gameObject.AddComponent<CodeResendButton>();
            timer.button = button;
            timer.label = button.GetComponentInChildren<TMP_Text>();
            timer.readyTitle = timer.label.text;
            timer.scope = scope;
            timer.available = available;
            timer.Refresh();
            return timer;
        }

        public void Sent()
        {
            var now = DateTime.UtcNow;
            foreach (var key in new List<string>(deadlines.Keys))
                if (deadlines[key] <= now) deadlines.Remove(key);
            deadlines[scope] = now.AddSeconds(60);
            readyTitle = Sandplay.Core.FriendsClient.Text("Resend code", "重新发送");
            Refresh();
        }

        void Update() => Refresh();

        public void Refresh()
        {
            if (button == null) return;
            int seconds = deadlines.TryGetValue(scope, out var until)
                ? Math.Max(0, (int)Math.Ceiling((until - DateTime.UtcNow).TotalSeconds)) : 0;
            button.interactable = seconds == 0 && available();
            if (displayed == seconds) return;
            displayed = seconds;
            label.text = seconds == 0 ? readyTitle : string.Format(
                Sandplay.Core.FriendsClient.Text("Resend in {0}s", "{0} 秒后重发"), seconds);
        }
    }
}
