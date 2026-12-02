using UnityEngine;

namespace Horizen.Core
{
    /// <summary>Routes engine and Lua diagnostics to Unity's logging system.</summary>
    public sealed class UnityGameLog : IGameLog
    {
        public void Info(string message) => Debug.Log($"[Horizen] {message}");
        public void Warning(string message) => Debug.LogWarning($"[Horizen] {message}");
        public void Error(string message) => Debug.LogError($"[Horizen] {message}");
    }
}
