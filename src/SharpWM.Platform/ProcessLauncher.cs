using System.Diagnostics;
using SharpWM.Common;

namespace SharpWM.Platform;

/// <summary>Starts programs through the Windows shell (like the Run dialog).</summary>
public sealed class ProcessLauncher : IProcessLauncher
{
    public void Launch(string file, string arguments)
    {
        var info = new ProcessStartInfo
        {
            FileName         = Environment.ExpandEnvironmentVariables(file),
            Arguments        = arguments,
            UseShellExecute  = true, // resolves App Paths, documents, URLs, protocols
            WorkingDirectory = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
        };
        using var _ = Process.Start(info);
    }
}
