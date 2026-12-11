using SharpWM.Common;
using SharpWM.Config;

namespace SharpWM.Core;

/// <summary>Behaviour settings of the window manager (from the <c>general</c> config section).</summary>
public sealed record WmSettings
{
    public AutoTilingMode AutoTiling { get; init; } = AutoTilingMode.Off;

    /// <summary>Share kept by the focused window when auto-tiling splits it (0.1–0.9).</summary>
    public double SplitRatio { get; init; } = 0.5;

    /// <summary>Builds the settings from the config. Throws <see cref="ConfigException"/> on invalid values.</summary>
    public static WmSettings From(WmConfig config) => new()
    {
        AutoTiling = ParseAutoTiling(config.General.AutoTiling, "general.auto_tiling") ?? AutoTilingMode.Off,
        SplitRatio = config.General.SplitRatio is >= 0.1 and <= 0.9
            ? config.General.SplitRatio
            : throw new ConfigException($"general.split_ratio must be between 0.1 and 0.9 (got {config.General.SplitRatio})"),
    };

    public static AutoTilingMode? ParseAutoTiling(string? value, string where) =>
        value?.Trim().ToLowerInvariant() switch
        {
            null or ""            => null,
            "off" or "false" or "none" => AutoTilingMode.Off,
            "dwindle"             => AutoTilingMode.Dwindle,
            "spiral" or "golden"  => AutoTilingMode.Spiral,
            var other => throw new ConfigException($"{where}: invalid value '{other}' (expected off, dwindle or spiral)")
        };
}
