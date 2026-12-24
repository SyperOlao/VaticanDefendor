using System.IO;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;

public sealed class NetcodeBuildAssets : IPreprocessBuildWithReport
{
    internal const string TemporaryDirectory = "Assets/netcode-build-assets-temp";
    internal const string SortOrderAssetPath = TemporaryDirectory + "/script-order.asset";

    public int callbackOrder => 999;

    public void OnPreprocessBuild(BuildReport Report)
    {
        if (Report.summary.buildType == BuildType.AssetBundle)
        {
            return;
        }

        Directory.CreateDirectory(TemporaryDirectory);
        AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
    }
}

public sealed class NetcodeBuildAssetsValidation : IPreprocessBuildWithReport
{
    public int callbackOrder => 1001;

    public void OnPreprocessBuild(BuildReport Report)
    {
        if (Report.summary.buildType == BuildType.AssetBundle)
        {
            return;
        }

        var SortOrderAsset = AssetDatabase.LoadMainAssetAtPath(NetcodeBuildAssets.SortOrderAssetPath);
        int SortOrderCount = 0;
        foreach (var PreloadedAsset in PlayerSettings.GetPreloadedAssets())
        {
            if (PreloadedAsset != null && PreloadedAsset.GetType().FullName == "Unity.NetCode.GhostBehaviourSortOrder")
            {
                SortOrderCount++;
            }
        }

        if (SortOrderAsset == null || SortOrderCount != 1 ||
            System.Array.IndexOf(PlayerSettings.GetPreloadedAssets(), SortOrderAsset) < 0)
        {
            throw new BuildFailedException(
                "Netcode script-order.asset must exist and be the only preloaded GhostBehaviourSortOrder asset.");
        }
    }
}
