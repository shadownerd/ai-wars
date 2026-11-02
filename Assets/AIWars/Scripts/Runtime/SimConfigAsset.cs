using AIWars.Sim;
using UnityEngine;

namespace AIWars
{
    /// <summary>Inspector-tunable wrapper around the pure C# SimConfig. Create via AIWars > Create Config Asset.</summary>
    [CreateAssetMenu(fileName = "AIWarsConfig", menuName = "AIWars/Sim Config")]
    public class SimConfigAsset : ScriptableObject
    {
        public SimConfig Config = new SimConfig();
    }
}
