namespace SharpWM.Config;

/// <summary>
/// A rule applied to new windows. Every <c>match_*</c> field that is set must match
/// (case-insensitive regular expressions); fields left empty match anything.
/// </summary>
public sealed class WindowRuleConfig
{
    /// <summary>Process name without ".exe", e.g. "Spotify".</summary>
    public string? MatchProcess { get; init; }

    /// <summary>Win32 window class, e.g. "CabinetWClass" (Explorer).</summary>
    public string? MatchClass { get; init; }

    /// <summary>Window title.</summary>
    public string? MatchTitle { get; init; }

    /// <summary>"ignore", "float" or "tile". Optional.</summary>
    public string? Action { get; init; }

    /// <summary>Name of the workspace the window is sent to. Optional.</summary>
    public string? Workspace { get; init; }
}
