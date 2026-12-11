using System.Runtime.Versioning;
using Microsoft.Win32;

namespace SharpWM.Platform;

/// <summary>"Start with Windows": the per-user Run key (no administrator rights needed).</summary>
[SupportedOSPlatform("windows10.0.17763.0")]
public static class StartupRegistration
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "SharpWM";

    /// <summary>Program registered to start with Windows, or null.</summary>
    public static string? RegisteredPath()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKey);
        return (key?.GetValue(ValueName) as string)?.Trim().Trim('"');
    }

    public static bool IsEnabled(string exePath) =>
        string.Equals(RegisteredPath(), exePath, StringComparison.OrdinalIgnoreCase);

    public static void Set(bool enabled, string exePath)
    {
        using var key = Registry.CurrentUser.CreateSubKey(RunKey);
        if (enabled) key.SetValue(ValueName, $"\"{exePath}\"");
        else key.DeleteValue(ValueName, throwOnMissingValue: false);
    }
}
