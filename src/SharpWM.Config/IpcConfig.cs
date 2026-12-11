namespace SharpWM.Config;

/// <summary>
/// GlazeWM-compatible IPC server (websocket on localhost), used by status bars such as Zebar.
/// </summary>
public sealed class IpcConfig
{
    public bool Enabled { get; init; } = true;

    /// <summary>6123 is the port GlazeWM clients (Zebar) connect to.</summary>
    public int Port { get; init; } = 6123;
}
