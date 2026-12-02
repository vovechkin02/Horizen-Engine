namespace Horizen.Core
{
    /// <summary>Logging boundary for the game runtime and its tests.</summary>
    public interface IGameLog
    {
        void Info(string message);
        void Warning(string message);
        void Error(string message);
    }
}
