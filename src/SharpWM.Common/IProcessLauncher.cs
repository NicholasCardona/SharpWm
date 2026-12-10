namespace SharpWM.Common;

/// <summary>Starts external programs (used by the <c>exec</c> command).</summary>
public interface IProcessLauncher
{
    /// <summary>
    /// Starts <paramref name="file"/> (an executable, a document, a URL or a
    /// protocol such as "ms-settings:") with the given arguments.
    /// Throws when the program cannot be started.
    /// </summary>
    void Launch(string file, string arguments);
}
