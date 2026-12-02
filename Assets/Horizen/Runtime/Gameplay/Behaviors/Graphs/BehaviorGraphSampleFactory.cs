#if UNITY_EDITOR
using Unity.Behavior;

namespace Horizen.Gameplay.Behaviors.Graphs
{
    /// <summary>Constructs small native graph assets for the editor's sample qualification setup.</summary>
    public static class BehaviorGraphSampleFactory
    {
        public static RuntimeBlackboardAsset CreateSourceBlackboard(BehaviorGraph graph)
        {
            var adapter = new NativeBehaviorAdapter();
            var reference = graph.BlackboardReference;
            if (adapter.Read(reference, "m_Source") is RuntimeBlackboardAsset) return null;
            var source = UnityEngine.ScriptableObject.CreateInstance<RuntimeBlackboardAsset>();
            source.name = graph.name + " Blackboard";
            adapter.AssignId(source, "AssetID");
            adapter.Write(source, "m_Blackboard", reference.Blackboard);
            adapter.Write(reference, "m_Source", source);
            return source;
        }

        public static BehaviorGraph Create(string name, int frames, int result)
        {
            var adapter = new NativeBehaviorAdapter();
            var graph = adapter.CreateGraph(name, out var module, out var board);
            graph.hideFlags = UnityEngine.HideFlags.None;
            try
            {
                var score = new BlackboardVariable<int>(0) { Name = "score" };
                adapter.AssignId(score, "GUID");
                board.Blackboard.Variables.Add(score);
                var root = adapter.CreateNode("Unity.Behavior.Start", module);
                adapter.Write(root, "Repeat", false);
                var sequence = adapter.CreateNode("Unity.Behavior.SequenceComposite", module);
                var wait = adapter.CreateNode("WaitFramesAction", module);
                adapter.Write(wait, "NumFrames", new BlackboardVariable<int>(frames));
                var set = adapter.CreateNode("Unity.Behavior.SetVariableValueAction", module);
                adapter.Write(set, "Variable", score);
                adapter.Write(set, "Value", new BlackboardVariable<int>(result));
                adapter.Connect(sequence, wait);
                adapter.Connect(sequence, set);
                adapter.Connect(root, sequence);
                adapter.Write(module, "Root", root);
                return graph;
            }
            catch
            {
                NativeBehaviorAdapter.Destroy(graph);
                throw;
            }
        }
    }
}
#endif
