#if UNITY_STANDALONE_OSX && !UNITY_EDITOR
using System;
using System.Collections;
using System.Runtime.InteropServices;
using System.Threading;
using UnityEngine;

namespace Sandplay.UI
{
    internal static class MacFilePicker
    {
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate void FilePanelCompletion(IntPtr path);

        private sealed class Selection
        {
            internal string Path;
            internal volatile bool Complete;
        }

        private static Selection _pending;
        private static readonly FilePanelCompletion Completion = OnComplete;

        [DllImport("@executable_path/../PlugIns/libSandtrayFilePicker.dylib", CallingConvention = CallingConvention.Cdecl)]
        private static extern void SandtrayShowFilePanel(
            [MarshalAs(UnmanagedType.LPUTF8Str)] string title,
            [MarshalAs(UnmanagedType.LPUTF8Str)] string extensions,
            [MarshalAs(UnmanagedType.LPUTF8Str)] string saveName,
            FilePanelCompletion completion);

        internal static IEnumerator Pick(string title, string extensions, Action<string> complete, string saveName = null)
        {
            var selection = new Selection();
            if (Interlocked.CompareExchange(ref _pending, selection, null) != null)
            {
                complete(null);
                yield break;
            }

            try
            {
                SandtrayShowFilePanel(title, extensions, saveName, Completion);
            }
            catch (Exception error) when (error is DllNotFoundException || error is EntryPointNotFoundException)
            {
                Debug.LogException(error);
                OnComplete(IntPtr.Zero);
            }

            // AppKit completes on its main queue. The caller resumes on Unity's thread.
            while (!selection.Complete) yield return null;
            complete(selection.Path);
        }

        [AOT.MonoPInvokeCallback(typeof(FilePanelCompletion))]
        private static void OnComplete(IntPtr path)
        {
            var selection = Interlocked.Exchange(ref _pending, null);
            if (selection == null) return;
            selection.Path = Marshal.PtrToStringUTF8(path);
            selection.Complete = true;
        }
    }
}
#endif
