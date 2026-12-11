namespace SharpWM.Config;

public sealed class GeneralConfig
{
    /// <summary>"off" (default), "dwindle" or "spiral".</summary>
    public string? AutoTiling { get; init; }

    /// <summary>Share kept by the focused window when auto-tiling splits it. 0.618 = golden ratio.</summary>
    public double SplitRatio { get; init; } = 0.5;
}
