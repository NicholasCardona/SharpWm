using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using static SharpWM.Platform.NativeMethods;

namespace SharpWM.Platform;

/// <summary>An entry of the tray menu. <c>null</c> in the list is a separator.</summary>
public sealed record TrayMenuItem(string Text, Action? OnClick, bool Checked = false, bool Enabled = true);

/// <summary>
/// Notification-area (tray) icon with a menu, shown on left or right click.
/// The menu is built each time it opens, so it always reflects the current state.
/// Must be created on the thread that runs <see cref="MessageLoop"/>.
/// </summary>
[SupportedOSPlatform("windows10.0.17763.0")]
public sealed class TrayIcon : IDisposable
{
    private const string ClassName = "SharpWM.TrayIcon";
    private const uint CallbackMessage = WM_APP + 10;

    private readonly WndProc _wndProc; // keep the delegate alive (GC)
    private readonly nint _hInstance;
    private readonly uint _taskbarCreated;
    private readonly Func<IReadOnlyList<TrayMenuItem?>> _buildMenu;
    private nint _hwnd;
    private nint _hIcon;
    private string _tooltip;
    private bool _disposed;

    /// <param name="iconPath">.ico file; the default application icon is used when missing.</param>
    public TrayIcon(string iconPath, string tooltip, Func<IReadOnlyList<TrayMenuItem?>> buildMenu)
    {
        _buildMenu = buildMenu;
        _tooltip = tooltip;
        _wndProc = WindowProc;
        _hInstance = GetModuleHandle(null);
        // Explorer broadcasts this after it restarts: the icon must be added again.
        _taskbarCreated = RegisterWindowMessage("TaskbarCreated");

        var wc = new WNDCLASSEX
        {
            cbSize        = (uint)Marshal.SizeOf<WNDCLASSEX>(),
            lpfnWndProc   = _wndProc,
            hInstance     = _hInstance,
            lpszClassName = ClassName,
        };
        if (RegisterClassEx(ref wc) == 0)
            throw new InvalidOperationException($"RegisterClassEx failed ({Marshal.GetLastWin32Error()})");

        // Hidden top-level tool window (a menu needs a window that can be foreground).
        const uint WS_EX_TOOLWINDOW = 0x00000080;
        const uint WS_POPUP = 0x80000000;
        _hwnd = CreateWindowEx(WS_EX_TOOLWINDOW, ClassName, "SharpWM tray", WS_POPUP, 0, 0, 0, 0, 0, 0, _hInstance, 0);
        if (_hwnd == 0)
            throw new InvalidOperationException($"CreateWindowEx failed ({Marshal.GetLastWin32Error()})");

        if (File.Exists(iconPath))
            _hIcon = LoadImage(0, iconPath, IMAGE_ICON, GetSystemMetrics(SM_CXSMICON), GetSystemMetrics(SM_CYSMICON), LR_LOADFROMFILE);
        if (_hIcon == 0)
            _hIcon = LoadIcon(0, 32512); // IDI_APPLICATION

        Add();
    }

    /// <summary>Text shown when hovering the icon (max 127 characters).</summary>
    public string Tooltip
    {
        get => _tooltip;
        set
        {
            _tooltip = value.Length > 127 ? value[..127] : value;
            var data = Data(NIF_TIP);
            Shell_NotifyIcon(NIM_MODIFY, ref data);
        }
    }

    private NOTIFYICONDATAW Data(uint flags) => new()
    {
        cbSize = (uint)Marshal.SizeOf<NOTIFYICONDATAW>(),
        hWnd = _hwnd,
        uID = 1,
        uFlags = flags,
        uCallbackMessage = CallbackMessage,
        hIcon = _hIcon,
        szTip = _tooltip,
        szInfo = string.Empty,
        szInfoTitle = string.Empty,
    };

    private void Add()
    {
        var data = Data(NIF_MESSAGE | NIF_ICON | NIF_TIP);
        Shell_NotifyIcon(NIM_ADD, ref data);
    }

    private nint WindowProc(nint hwnd, uint msg, nuint wParam, nint lParam)
    {
        try
        {
            if (msg == CallbackMessage)
            {
                uint mouse = (uint)(lParam & 0xFFFF);
                if (mouse is WM_LBUTTONUP or WM_RBUTTONUP)
                    ShowMenu();
                return 0;
            }
            if (msg == _taskbarCreated && _taskbarCreated != 0)
            {
                Add();
                return 0;
            }
        }
        catch (Exception ex)
        {
            // Never let an exception unwind into native code.
            Console.Error.WriteLine($"[SharpWM] Tray error: {ex}");
            return 0;
        }
        return DefWindowProc(hwnd, msg, wParam, lParam);
    }

    private void ShowMenu()
    {
        var items = _buildMenu();
        var menu = CreatePopupMenu();
        try
        {
            for (int i = 0; i < items.Count; i++)
            {
                if (items[i] is not { } item)
                {
                    AppendMenu(menu, MF_SEPARATOR, 0, null);
                    continue;
                }
                uint flags = MF_STRING;
                if (item.Checked) flags |= MF_CHECKED;
                if (!item.Enabled || item.OnClick is null) flags |= MF_GRAYED;
                AppendMenu(menu, flags, (nuint)(i + 1), item.Text);
            }

            GetCursorPos(out var pt);
            // Required so the menu closes when clicking elsewhere.
            SetForegroundWindow(_hwnd);
            int chosen = TrackPopupMenu(menu, TPM_RIGHTBUTTON | TPM_RETURNCMD | TPM_NONOTIFY | TPM_BOTTOMALIGN,
                pt.x, pt.y, 0, _hwnd, 0);
            PostMessageW(_hwnd, WM_NULL, 0, 0);

            if (chosen > 0 && chosen <= items.Count)
                items[chosen - 1]?.OnClick?.Invoke();
        }
        finally
        {
            DestroyMenu(menu);
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        var data = Data(0);
        Shell_NotifyIcon(NIM_DELETE, ref data);
        if (_hwnd != 0) DestroyWindow(_hwnd);
        if (_hIcon != 0) DestroyIcon(_hIcon);
        UnregisterClass(ClassName, _hInstance);
    }
}
