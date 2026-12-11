using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace SharpWM.Platform;

[SupportedOSPlatform("windows10.0.17763.0")]
public static class NativeDialogs
{
    private const uint MB_OK = 0x0, MB_ICONERROR = 0x10, MB_SETFOREGROUND = 0x10000;

    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "MessageBoxW")]
    private static extern int MessageBox(nint hWnd, string text, string caption, uint type);

    public static void ShowError(string title, string message) =>
        MessageBox(0, message, title, MB_OK | MB_ICONERROR | MB_SETFOREGROUND);
}
