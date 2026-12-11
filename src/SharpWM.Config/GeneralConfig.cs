namespace SharpWM.Config;

public sealed class GeneralConfig
{
    /// <summary>"off" (default), "dwindle" or "spiral".</summary>
    public string? AutoTiling { get; init; }

    /// <summary>Share kept by the focused window when auto-tiling splits it. 0.618 = golden ratio.</summary>
    public double SplitRatio { get; init; } = 0.5;

    /// <summary>Commands run once SharpWM has started (e.g. <c>shell-exec zebar</c>).</summary>
    public List<string> StartupCommands { get; init; } = [];

    /// <summary>Commands run when SharpWM exits (e.g. <c>shell-exec taskkill /IM zebar.exe /F</c>).</summary>
    public List<string> ShutdownCommands { get; init; } = [];

    /// <summary>Commands run after the configuration is reloaded.</summary>
    public List<string> ConfigReloadCommands { get; init; } = [];
}
