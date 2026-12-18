// Assets/Editor/macOSPostBuild.cs
// Automatically patches the macOS app's Info.plist after every Standalone macOS build.
// Adds camera/microphone descriptions and the Sandtray link scheme.

#if UNITY_EDITOR
using System.IO;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Callbacks;
using UnityEngine;

public static class macOSPostBuild
{
    [PostProcessBuild(50)]
    public static void OnPostProcessBuild(BuildTarget target, string buildPath)
    {
        if (target != BuildTarget.StandaloneOSX) return;

        // buildPath is the .app bundle path
        string infoPlistPath = Path.Combine(buildPath, "Contents", "Info.plist");
        if (!File.Exists(infoPlistPath))
        {
            Debug.LogWarning("[macOSPostBuild] Info.plist not found at: " + infoPlistPath);
            return;
        }

        string content = File.ReadAllText(infoPlistPath);
        bool changed = false;

        if (!content.Contains("NSMicrophoneUsageDescription"))
        {
            content = content.Replace(
                "</dict>\n</plist>",
                "\t<key>NSMicrophoneUsageDescription</key>\n\t<string>Required for voice chat in multiplayer sessions.</string>\n</dict>\n</plist>"
            );
            changed = true;
        }

        if (!content.Contains("NSCameraUsageDescription"))
        {
            content = content.Replace(
                "</dict>\n</plist>",
                "\t<key>NSCameraUsageDescription</key>\n\t<string>Required for video calls in multiplayer sessions.</string>\n</dict>\n</plist>"
            );
            changed = true;
        }

        if (!content.Contains("<string>sandtray</string>"))
        {
            content = content.Replace(
                "</dict>\n</plist>",
                "\t<key>CFBundleURLTypes</key>\n\t<array>\n\t\t<dict>\n\t\t\t<key>CFBundleURLName</key>\n\t\t\t<string>Sandtray links</string>\n\t\t\t<key>CFBundleURLSchemes</key>\n\t\t\t<array>\n\t\t\t\t<string>sandtray</string>\n\t\t\t</array>\n\t\t</dict>\n\t</array>\n</dict>\n</plist>"
            );
            changed = true;
        }

        if (changed)
        {
            File.WriteAllText(infoPlistPath, content);
            Debug.Log("[macOSPostBuild] Ensured permissions and Sandtray links in Info.plist.");
        }
        BuildNativePlugins(buildPath);
    }

    private static void BuildNativePlugins(string buildPath)
    {
        string plugins = Path.GetFullPath(Path.Combine(buildPath, "Contents", "PlugIns"));
        Directory.CreateDirectory(plugins);
        BuildNativePlugin(plugins, "SandtrayChatNotifications.m", "libSandtrayDesktopChat.dylib", "UserNotifications");
        BuildNativePlugin(plugins, "SandtrayFilePicker.m", "libSandtrayFilePicker.dylib", "UniformTypeIdentifiers");
        if (Directory.Exists(Path.Combine(plugins, "AgoraRtcWrapperUnity.bundle")))
        {
            string signNested = Path.Combine(Application.dataPath, "Editor", "MacStoreSignNested.sh");
            RunBuildTool("/bin/bash", $"\"{signNested}\"", ("EXPANDED_CODE_SIGN_IDENTITY", "-"),
                ("TARGET_BUILD_DIR", Path.GetFullPath(buildPath)), ("PLUGINS_FOLDER_PATH", "Contents/PlugIns"));
        }
        string identity = "-";
        string identityFile = null;
        bool manual = PlayerSettings.GetApplicationIdentifier(BuildTargetGroup.Standalone) == "com.mahanshiran.sandtray.manualtest";
        if (manual)
        {
            identityFile = Path.Combine(System.Environment.GetFolderPath(System.Environment.SpecialFolder.Personal),
                "Library", "Application Support", "Sandtray Build", "mac-signing-identity.txt");
            identity = System.Environment.GetEnvironmentVariable("SANDTRAY_MAC_SIGN_IDENTITY")
                ?? (File.Exists(identityFile) ? File.ReadAllText(identityFile).Trim() : "-");
            if (identity == "-") Debug.LogWarning("Set SANDTRAY_MAC_SIGN_IDENTITY to keep Keychain access across local test builds.");
        }
        RunBuildTool("/usr/bin/codesign", $"--force --sign \"{identity}\" --preserve-metadata=identifier,entitlements,flags \"{buildPath}\"");
        if (manual && identity != "-" && !string.IsNullOrEmpty(System.Environment.GetEnvironmentVariable("SANDTRAY_MAC_SIGN_IDENTITY")))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(identityFile));
            File.WriteAllText(identityFile, identity);
        }
    }

    private static void BuildNativePlugin(string plugins, string sourceName, string libraryName, string framework)
    {
        string source = Path.Combine(Application.dataPath, "Editor", "Native~", sourceName);
        string library = Path.Combine(plugins, libraryName);
        RunBuildTool("/usr/bin/xcrun", "clang -dynamiclib -arch arm64 -arch x86_64 -mmacosx-version-min=11.0 -fobjc-arc " +
            $"-framework AppKit -framework {framework} -o \"{library}\" \"{source}\"");
        RunBuildTool("/usr/bin/codesign", $"--force --sign - \"{library}\"");
    }

    private static void RunBuildTool(string tool, string arguments, params (string name, string value)[] environment)
    {
        var start = new System.Diagnostics.ProcessStartInfo(tool)
        {
            UseShellExecute = false,
            RedirectStandardError = true,
            Arguments = arguments
        };
        foreach (var (name, value) in environment) start.EnvironmentVariables[name] = value;
        using var process = System.Diagnostics.Process.Start(start);
        string errors = process.StandardError.ReadToEnd();
        process.WaitForExit();
        if (process.ExitCode != 0) throw new BuildFailedException($"{tool} failed while packaging macOS plug-ins. {errors}");
    }
}
#endif
