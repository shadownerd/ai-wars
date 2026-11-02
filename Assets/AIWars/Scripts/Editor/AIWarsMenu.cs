using System.IO;
using UnityEditor;
using UnityEngine;

namespace AIWars.Editor
{
    public static class AIWarsMenu
    {
        private const string ResourcesDir = "Assets/AIWars/Resources";
        private const string ConfigPath = ResourcesDir + "/AIWarsConfig.asset";

        [MenuItem("AIWars/Create Config Asset")]
        public static void CreateConfigAsset()
        {
            var existing = AssetDatabase.LoadAssetAtPath<SimConfigAsset>(ConfigPath);
            if (existing != null)
            {
                Selection.activeObject = existing;
                EditorGUIUtility.PingObject(existing);
                return;
            }
            if (!Directory.Exists(ResourcesDir)) Directory.CreateDirectory(ResourcesDir);
            var asset = ScriptableObject.CreateInstance<SimConfigAsset>();
            AssetDatabase.CreateAsset(asset, ConfigPath);
            AssetDatabase.SaveAssets();
            Selection.activeObject = asset;
            EditorGUIUtility.PingObject(asset);
            Debug.Log($"AIWars: created {ConfigPath}. GameRunner loads it automatically on play.");
        }

        [MenuItem("AIWars/Add Game Runner To Scene")]
        public static void AddRunner()
        {
            var existing = Object.FindFirstObjectByType<GameRunner>();
            if (existing != null) { Selection.activeGameObject = existing.gameObject; return; }
            var go = new GameObject("AIWars");
            var runner = go.AddComponent<GameRunner>();
            runner.ConfigAsset = AssetDatabase.LoadAssetAtPath<SimConfigAsset>(ConfigPath);
            Undo.RegisterCreatedObjectUndo(go, "Add AIWars Game Runner");
            Selection.activeGameObject = go;
        }
    }
}
