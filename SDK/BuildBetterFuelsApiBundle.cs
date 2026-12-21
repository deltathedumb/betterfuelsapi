#if UNITY_EDITOR
using System.IO;
using UnityEditor;
using UnityEngine;

// Place in Assets/Editor in a Unity project matching your installed game.
public static class BuildBetterFuelsApiBundle
{
    [MenuItem("Assets/BetterFuelsApi/Build selected prefab for Windows")]
    public static void Build()
    {
        string path=AssetDatabase.GetAssetPath(Selection.activeObject);
        if(!path.EndsWith(".prefab")) { Debug.LogError("Select a prefab in the Project window.");return; }
        string dir=EditorUtility.OpenFolderPanel("Choose an empty build folder","","");
        if(string.IsNullOrEmpty(dir))return;
        string name=Path.GetFileNameWithoutExtension(path).ToLowerInvariant()+".bundle";
        var map=new[]{new AssetBundleBuild{assetBundleName=name,assetNames=new[]{path}}};
        var manifest=BuildPipeline.BuildAssetBundles(dir,map,BuildAssetBundleOptions.ChunkBasedCompression,BuildTarget.StandaloneWindows64);
        if(manifest)Debug.Log("Bundle "+name+"   Prefab "+path.ToLowerInvariant());
        else Debug.LogError("Bundle build failed");
    }
}
#endif
