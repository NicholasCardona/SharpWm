using System.Diagnostics;
using SharpWM.Common;

namespace SharpWM.Platform;

/// <summary>Starts programs through the Windows shell (like the Run dialog).</summary>
public sealed class ProcessLauncher : IProcessLauncher
{
    /// <summary>
    /// Start programs with a hidden window (used for shutdown commands such as
    /// <c>taskkill</c>, so no console window flashes).
    /// </summary>
    public bool Hidden { get; set; }

    public void Launch(string file, string arguments)
    {
        var info = new ProcessStartInfo
        {
            FileName         = Environment.ExpandEnvironmentVariables(file),
            Arguments        = arguments,
            UseShellExecute  = true, // resolves App Paths, documents, URLs, protocols
            WorkingDirectory = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            WindowStyle      = Hidden ? ProcessWindowStyle.Hidden : ProcessWindowStyle.Normal,
        };
        using var _ = Process.Start(info);
    }
}
