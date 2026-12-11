using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace SharpWM;

/// <summary>
/// SharpWM is a GUI (tray) application: there is no console of its own. Output goes
/// to <c>%USERPROFILE%\.sharpwm\sharpwm.log</c> and, when started from a terminal
/// (e.g. <c>dotnet run</c>), also to that terminal.
/// </summary>
[SupportedOSPlatform("windows10.0.17763.0")]
internal static class AppLog
{
    public static string Directory { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".sharpwm");

    public static string LogPath { get; } = Path.Combine(Directory, "sharpwm.log");

    public static void Initialize()
    {
        TextWriter? console = AttachToParentConsole();

        TextWriter? file = null;
        try
        {
            System.IO.Directory.CreateDirectory(Directory);
            if (File.Exists(LogPath))
                File.Copy(LogPath, LogPath + ".old", overwrite: true); // keep the previous run
            file = new StreamWriter(new FileStream(LogPath, FileMode.Create, FileAccess.Write, FileShare.ReadWrite),
                new UTF8Encoding(false)) { AutoFlush = true };
        }
        catch (IOException) { /* another instance holds it: console only */ }
        catch (UnauthorizedAccessException) { }

        Console.SetOut(TextWriter.Synchronized(new TeeWriter(console ?? Console.Out, file)));
        Console.SetError(TextWriter.Synchronized(new TeeWriter(console ?? Console.Error, file)));
    }

    /// <summary>
    /// Joins the console of the process that started us, so output is visible there and
    /// Ctrl+C reaches the WM. Returns a writer for that console when our standard output
    /// was not inherited already.
    /// </summary>
    private static TextWriter? AttachToParentConsole()
    {
        var stdout = GetStdHandle(STD_OUTPUT_HANDLE);
        bool hasStdout = stdout != 0 && stdout != -1;

        if (!AttachConsole(ATTACH_PARENT_PROCESS) || hasStdout)
            return null;

        var handle = CreateFileW("CONOUT$", GENERIC_WRITE, FILE_SHARE_WRITE, 0, OPEN_EXISTING, 0, 0);
        if (handle.IsInvalid) return null;
        return new StreamWriter(new FileStream(handle, FileAccess.Write), Console.OutputEncoding) { AutoFlush = true };
    }

    /// <summary>Writes to the console as-is and to the log file with a timestamp on each line.</summary>
    private sealed class TeeWriter(TextWriter console, TextWriter? file) : TextWriter
    {
        private bool _lineStart = true;

        public override Encoding Encoding => Encoding.UTF8;

        public override void Write(char value)
        {
            try { console.Write(value); } catch (IOException) { } catch (ObjectDisposedException) { }
            if (file is null) return;
            try
            {
                if (_lineStart && value != '\r' && value != '\n')
                    file.Write(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff "));
                file.Write(value);
                _lineStart = value == '\n';
            }
            catch (IOException) { }
            catch (ObjectDisposedException) { }
        }

        public override void Write(string? value)
        {
            if (value is null) return;
            foreach (var c in value) Write(c);
        }

        public override void WriteLine(string? value)
        {
            Write(value);
            Write(Environment.NewLine);
        }
    }

    private const int STD_OUTPUT_HANDLE = -11;
    private const uint ATTACH_PARENT_PROCESS = 0xFFFFFFFF;
    private const uint GENERIC_WRITE = 0x40000000, FILE_SHARE_WRITE = 0x2, OPEN_EXISTING = 3;

    [DllImport("kernel32.dll")]
    private static extern nint GetStdHandle(int nStdHandle);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool AttachConsole(uint dwProcessId);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFileW(string name, uint access, uint share, nint security,
        uint creation, uint flags, nint template);
}
