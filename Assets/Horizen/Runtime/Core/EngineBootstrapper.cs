using UnityEngine;

namespace Horizen.Core
{
    /// <summary>Creates exactly one persistent engine host before the first scene is loaded.</summary>
    public static class EngineBootstrapper
    {
        public static EngineRuntime Current { get; private set; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void Reset()
        {
            // Unity may retain static fields when domain reload is disabled.
            Current = null;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Initialize()
        {
            if (Current != null)
            {
                return;
            }

            var root = new GameObject("Horizen Engine");
            Object.DontDestroyOnLoad(root);
            Current = root.AddComponent<EngineRuntime>();
            Current.Initialize();
        }

        internal static void Release(EngineRuntime runtime)
        {
            if (Current == runtime)
            {
                Current = null;
            }
        }
    }
}
