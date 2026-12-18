// Assets/Editor/iOSPostBuild.cs
// Automatically configures the Xcode project after every iOS build.
// Adds the In-App Purchase capability so RevenueCat works without manual Xcode steps.

#if UNITY_EDITOR
using UnityEditor;
using UnityEditor.Callbacks;
using UnityEngine;

#if UNITY_IOS
using UnityEditor.iOS.Xcode;
using System.IO;
#endif

public static class iOSPostBuild
{
#if UNITY_IOS
    private const string WeChatAppId = "wx823c1b6d8841944f";
    private const string WeChatLinkHost = "sandtray-api.mahanshiran.com";

    [PostProcessBuild(120)]
    public static void OnPostProcessBuild(BuildTarget target, string buildPath)
    {
        if (target != BuildTarget.iOS) return;

        string pbxProjectPath = PBXProject.GetPBXProjectPath(buildPath);
        var project = new PBXProject();
        project.ReadFromFile(pbxProjectPath);

        string mainTargetGuid  = project.GetUnityMainTargetGuid();
        string frameworkTargetGuid = project.GetUnityFrameworkTargetGuid();

        // Enable In-App Purchase capability on the main target
        project.AddCapability(mainTargetGuid, PBXCapabilityType.InAppPurchase);
        project.AddFrameworkToProject(frameworkTargetGuid, "Security.framework", false);

        project.WriteToFile(pbxProjectPath);

        string entitlements = project.GetBuildPropertyForAnyConfig(mainTargetGuid, "CODE_SIGN_ENTITLEMENTS");
        if (string.IsNullOrEmpty(entitlements)) entitlements = "Sandtray.entitlements";
        var capabilities = new ProjectCapabilityManager(pbxProjectPath, entitlements, null, mainTargetGuid);
        capabilities.AddAssociatedDomains(new[] { "applinks:" + WeChatLinkHost });
        capabilities.WriteToFile();

        string plistPath = Path.Combine(buildPath, "Info.plist");
        var plist = new PlistDocument();
        plist.ReadFromFile(plistPath);
        plist.root.SetString("SandtrayWeChatAppId", WeChatAppId);
        plist.root.SetString("SandtrayWeChatUniversalLink", "https://" + WeChatLinkHost + "/wechat/ios/");
        var types = plist.root.values.TryGetValue("CFBundleURLTypes", out var urlTypes)
            ? urlTypes.AsArray() : plist.root.CreateArray("CFBundleURLTypes");
        bool hasScheme = types.values.Exists(value => value.AsDict().values.TryGetValue("CFBundleURLSchemes", out var schemes)
            && schemes.AsArray().values.Exists(scheme => scheme.AsString() == WeChatAppId));
        if (!hasScheme)
        {
            var type = types.AddDict();
            type.SetString("CFBundleURLName", "WeChat sign-in");
            type.CreateArray("CFBundleURLSchemes").AddString(WeChatAppId);
        }
        var queries = plist.root.values.TryGetValue("LSApplicationQueriesSchemes", out var querySchemes)
            ? querySchemes.AsArray() : plist.root.CreateArray("LSApplicationQueriesSchemes");
        foreach (string scheme in new[] { "weixin", "weixinULAPI", "weixinURLParamsAPI" })
            if (!queries.values.Exists(value => value.AsString() == scheme)) queries.AddString(scheme);
        plist.WriteToFile(plistPath);
    }
#endif
}
#endif
