using UnityEditor;
using UnityEngine;

/// <summary>
/// Editor utility to generate a reusable PixelFireEffect prefab for pillaging and destructible buildings.
/// </summary>
public static class PixelFirePrefabCreator
{
    [MenuItem("Tools/Zoutrijk/Create Pixel Fire Prefab")]
    public static void CreatePixelFirePrefab()
    {
        const string folderPath = "Assets/Prefabs/FX";
        if (!AssetDatabase.IsValidFolder(folderPath))
        {
            AssetDatabase.CreateFolder("Assets/Prefabs", "FX");
        }

        GameObject root = new GameObject("PixelFireEffect");
        PixelFireEffect effect = root.AddComponent<PixelFireEffect>();
        effect.EnsureInitialized();

        string prefabPath = AssetDatabase.GenerateUniqueAssetPath($"{folderPath}/PixelFireEffect.prefab");
        GameObject saved = PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
        Object.DestroyImmediate(root);

        Selection.activeObject = saved;
        EditorGUIUtility.PingObject(saved);
        Debug.Log($"Created PixelFireEffect prefab at {prefabPath}");
    }
}
