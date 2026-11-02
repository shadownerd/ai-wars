using UnityEngine;

namespace AIWars
{
    /// <summary>Makes any scene playable: if no GameRunner exists after the scene loads, create one.</summary>
    public static class GameBootstrap
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Boot()
        {
            if (Object.FindFirstObjectByType<GameRunner>() != null) return;
            var go = new GameObject("AIWars");
            go.AddComponent<GameRunner>();
        }
    }
}
