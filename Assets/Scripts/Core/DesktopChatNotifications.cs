using System;
using System.Runtime.InteropServices;

namespace Sandplay.Core
{
    internal static class DesktopChatNotifications
    {
        internal static void Show(string title, string body)
        {
#if UNITY_STANDALONE_OSX && !UNITY_EDITOR
            SandtrayDesktopChatShow(title, body);
#elif UNITY_STANDALONE_WIN && !UNITY_EDITOR
            using var process = System.Diagnostics.Process.GetCurrentProcess();
            var window = process.MainWindowHandle;
            if (window == IntPtr.Zero) return;
            var data = CreateIconData(window);
            data.Flags = 0x01 | 0x02 | 0x04 | 0x10; // Callback, icon, tooltip, and notification.
            data.Icon = LoadIconW(IntPtr.Zero, new IntPtr(32512));
            data.Callback = 0x8000 + 174;
            data.Tooltip = title;
            data.Title = title;
            data.Message = body;
            data.InfoFlags = 0x01 | 0x80; // Information, respecting Windows quiet time.
            if (!Shell_NotifyIconW(1, ref data)) Shell_NotifyIconW(0, ref data);
            currentWindow = window;
#endif
        }

        internal static void SetBadge(int count)
        {
#if UNITY_STANDALONE_OSX && !UNITY_EDITOR
            SandtrayDesktopChatBadge(count);
#endif
            if (count == 0) Clear();
        }

        internal static void Clear()
        {
#if UNITY_STANDALONE_OSX && !UNITY_EDITOR
            SandtrayDesktopChatClear();
#elif UNITY_STANDALONE_WIN && !UNITY_EDITOR
            if (currentWindow == IntPtr.Zero) return;
            var data = CreateIconData(currentWindow);
            Shell_NotifyIconW(2, ref data);
            currentWindow = IntPtr.Zero;
#endif
        }

#if UNITY_STANDALONE_OSX && !UNITY_EDITOR
        private const string MacPlugin = "@executable_path/../PlugIns/libSandtrayDesktopChat.dylib";
        [DllImport(MacPlugin)]
        private static extern void SandtrayDesktopChatShow([MarshalAs(UnmanagedType.LPUTF8Str)] string title,
            [MarshalAs(UnmanagedType.LPUTF8Str)] string body);
        [DllImport(MacPlugin)] private static extern void SandtrayDesktopChatBadge(int count);
        [DllImport(MacPlugin)] private static extern void SandtrayDesktopChatClear();
#elif UNITY_STANDALONE_WIN && !UNITY_EDITOR
        private static IntPtr currentWindow;

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct IconData
        {
            public uint Size;
            public IntPtr Window;
            public uint Id, Flags, Callback;
            public IntPtr Icon;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Tooltip;
            public uint State, StateMask;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string Message;
            public uint Version;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string Title;
            public uint InfoFlags;
            public Guid Item;
            public IntPtr BalloonIcon;
        }

        private static IconData CreateIconData(IntPtr window) => new IconData
        {
            Size = (uint)Marshal.SizeOf<IconData>(), Window = window, Id = 1,
            Tooltip = "", Message = "", Title = ""
        };

        [DllImport("shell32.dll", ExactSpelling = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool Shell_NotifyIconW(uint action, ref IconData data);
        [DllImport("user32.dll", ExactSpelling = true)]
        private static extern IntPtr LoadIconW(IntPtr module, IntPtr iconName);
#endif
    }
}
