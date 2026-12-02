namespace Horizen.Core
{
    /// <summary>Observable application state, independent of Unity scene state.</summary>
    public enum GameState
    {
        Created,
        Starting,
        Running,
        Stopping,
        Stopped,
        Faulted
    }
}
