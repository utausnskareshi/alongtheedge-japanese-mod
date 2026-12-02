using System.Diagnostics;

namespace AlongTheEdgeJP.Core.Patching;

public interface IGameProcessDetector
{
    bool IsGameRunning(GameLocation game);
}

/// <summary>Detects a running Along-the-Edge.exe (files may be locked while the game runs).</summary>
public sealed class GameProcessDetector : IGameProcessDetector
{
    public bool IsGameRunning(GameLocation game)
    {
        var processes = Process.GetProcessesByName(GameConstants.ProcessName);
        try
        {
            return processes.Length > 0;
        }
        finally
        {
            foreach (var p in processes)
            {
                p.Dispose();
            }
        }
    }
}
