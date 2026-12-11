using System.Runtime.Versioning;
using SharpWM.Common;
using SharpWM.Config;
using SharpWM.Core;
using SharpWM.Core.Ipc;
using SharpWM.Platform;

[assembly: SupportedOSPlatform("windows10.0.17763.0")]

// Everything below runs on the main thread: hotkeys, WinEvent callbacks and the
// layout all depend on this thread pumping Win32 messages (see MessageLoop).

// No console of our own (tray application): log to file, and to the terminal we were started from.
SharpWM.AppLog.Initialize();

// Errors that stop SharpWM are also shown in a message box: there may be no console to read them.
int Fatal(string message)
{
    Console.Error.WriteLine($"[SharpWM] {message}");
    NativeDialogs.ShowError("SharpWM", message);
    return 1;
}

// One instance at a time (hotkeys and the IPC port can only be taken once).
using var instance = new Mutex(initiallyOwned: true, @"Local\SharpWM.Instance", out bool firstInstance);
if (!firstInstance)
    return Fatal("SharpWM is already running (see the tray icon).");

if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 17763))
{
    return Fatal("Windows 10 1809 or later is required.");
}

// ── 0. DPI awareness (must precede any windowing call) ───────────────────────

if (!MonitorService.EnableDpiAwareness())
    Console.Error.WriteLine("[SharpWM] Warning: could not enable per-monitor DPI awareness.");

// ── 1. Configuration ─────────────────────────────────────────────────────────

WmConfig config;
try
{
    config = ConfigLoader.LoadDefault();
}
catch (ConfigException ex)
{
    return Fatal($"Configuration error: {ex.Message}");
}

// ── 2. Monitors and state ────────────────────────────────────────────────────

var monitors = MonitorService.EnumerateMonitors();
Console.WriteLine($"[SharpWM] Monitors: {monitors.Count}");
foreach (var m in monitors)
    Console.WriteLine($"  {m.DeviceName} bounds={m.Bounds} work={m.WorkingArea} {(m.IsPrimary ? "(primary)" : "")}");

var state = new WmState();
try
{
    WmStartup.Initialize(state, config, monitors);
}
catch (Exception ex)
{
    return Fatal($"Initialization error: {ex.Message}");
}
foreach (var m in state.AllMonitors)
    Console.WriteLine($"  {m.DeviceName}{(m.IsPrimary ? " (primary)" : "")}: workspaces {string.Join(", ", m.Workspaces.OrderBy(w => w.Order).Select(w => w.Name))}");

WindowRules rules;
WmSettings settings;
TilingEngine tiling;
try
{
    settings = WmSettings.From(config);
    tiling = new TilingEngine(config.Gaps.InnerPixels(), config.Gaps.OuterEdges());
    rules = WindowRules.From(config.WindowRules);
    if (rules.Count > 0) Console.WriteLine($"[SharpWM] Window rules: {rules.Count}");
}
catch (ConfigException ex)
{
    return Fatal($"Configuration error: {ex.Message}");
}

var api      = new WindowService();
var launcher = new ProcessLauncher();
var wm       = new WindowManager(state, api, tiling, msg => Console.WriteLine($"[SharpWM] {msg}"), rules,
    launcher, settings);
var shutdownCommands = config.General.ShutdownCommands;

void RunCommands(string what, IEnumerable<string> commands)
{
    foreach (var commandText in commands)
    {
        try
        {
            var result = wm.ExecuteCommand(commandText);
            if (!result.Success)
                Console.Error.WriteLine($"[SharpWM] {what} '{commandText}' failed: {result.Error}");
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[SharpWM] {what} '{commandText}' failed: {ex.Message}");
        }
    }
}
var loop   = new MessageLoop();

wm.ExitRequested += loop.Quit;

// Events and hotkeys are queued and processed one at a time: moving or showing a
// window can pump messages and deliver new WinEvents while we are still handling
// the previous one, and the WM logic is not re-entrant.
var queue = new Queue<Action>();
bool draining = false;
GlazeIpc? ipc = null;
TrayIcon? tray = null;

void Enqueue(Action action)
{
    queue.Enqueue(action);
    if (draining) return;

    draining = true;
    try
    {
        while (queue.Count > 0)
        {
            var next = queue.Dequeue();
            try { next(); }
            catch (Exception ex) { Console.Error.WriteLine($"[SharpWM] Error: {ex}"); }
        }

        // Status bars learn about what changed during this batch.
        try { ipc?.PublishChanges(); }
        catch (Exception ex) { Console.Error.WriteLine($"[SharpWM] IPC error: {ex}"); }

        if (tray is not null)
        {
            var tip = $"SharpWM — workspace {state.FocusedWorkspace?.Label ?? "-"}";
            if (tray.Tooltip != tip) tray.Tooltip = tip;
        }
    }
    finally
    {
        draining = false;
    }
}

try
{
    // ── 3. Keybindings ───────────────────────────────────────────────────────

    using var keyboard = new KeyboardHook();
    keyboard.OnError += msg => Console.Error.WriteLine($"[SharpWM] {msg}");
    loop.HotKey += id => Enqueue(() => keyboard.HandleHotKey(id));

    void RegisterKeybindings(WmConfig cfg)
    {
        int registered = 0, total = 0;
        foreach (var kb in cfg.Keybindings)
        {
            var commands = kb.AllCommands;
            var label = string.Join("; ", commands);
            bool repeat;
            try
            {
                if (commands.Count == 0)
                    throw new ConfigException("no command");
                var parsed = commands.Select(CommandParser.Parse).ToList(); // validate early
                // Holding the keys keeps resizing; every other command runs once per press.
                repeat = parsed.All(c => c is ResizeCommand);
            }
            catch (Exception ex) when (ex is ConfigException or ArgumentException)
            {
                Console.Error.WriteLine($"[SharpWM] Keybinding ignored '{string.Join(", ", kb.AllBindings)}' → '{label}': {ex.Message}");
                continue;
            }

            void Run()
            {
                foreach (var commandText in commands)
                {
                    var result = wm.ExecuteCommand(commandText);
                    if (!result.Success)
                    {
                        Console.Error.WriteLine($"[SharpWM] '{commandText}' failed: {result.Error}");
                        break;
                    }
                }
            }

            foreach (var binding in kb.AllBindings)
            {
                total++;
                try
                {
                    var (modifiers, vk) = KeybindingParser.Parse(binding);
                    if (keyboard.Register(modifiers, vk, Run, binding, repeat))
                        registered++;
                }
                catch (ConfigException ex)
                {
                    Console.Error.WriteLine($"[SharpWM] Keybinding ignored '{binding}' → '{label}': {ex.Message}");
                }
            }
        }
        Console.WriteLine($"[SharpWM] {registered}/{total} keybindings registered.");
    }

    RegisterKeybindings(config);

    // reload-config: everything is validated before anything is changed, so a
    // broken file leaves the running configuration untouched.
    wm.ReloadConfig = () =>
    {
        WmConfig newConfig;
        WindowRules newRules;
        WmSettings newSettings;
        TilingEngine newTiling;
        try
        {
            newConfig = ConfigLoader.Load(ConfigLoader.DefaultPath);
            newRules = WindowRules.From(newConfig.WindowRules);
            newSettings = WmSettings.From(newConfig);
            newTiling = new TilingEngine(newConfig.Gaps.InnerPixels(), newConfig.Gaps.OuterEdges());
            WmStartup.ValidateWorkspaces(newConfig);
        }
        catch (ConfigException ex)
        {
            return CommandResult.Fail($"Config not reloaded: {ex.Message}");
        }

        keyboard.UnregisterAll();
        RegisterKeybindings(newConfig);

        foreach (var name in WmStartup.SyncWorkspaces(state, newConfig))
            Console.WriteLine($"[SharpWM] Workspace '{name}' is no longer configured but kept (visible or not empty).");

        wm.Reconfigure(newTiling, newRules, newSettings);
        shutdownCommands = newConfig.General.ShutdownCommands;
        Console.WriteLine($"[SharpWM] Configuration reloaded ({newRules.Count} window rules).");
        RunCommands("config_reload_commands:", newConfig.General.ConfigReloadCommands);
        return CommandResult.Ok();
    };

    // ── 4. Window events ─────────────────────────────────────────────────────

    using var winEvents = new WinEventHook();
    winEvents.OnWindowEvent += args => Enqueue(() =>
    {
        var kind = args.Event switch
        {
            WinEvent.WindowShown or WinEvent.WindowUncloaked => WindowEventKind.Shown,
            WinEvent.WindowHidden    => WindowEventKind.Hidden,
            WinEvent.WindowDestroyed => WindowEventKind.Destroyed,
            WinEvent.WindowFocused   => WindowEventKind.Focused,
            WinEvent.MinimizeStart   => WindowEventKind.MinimizeStart,
            WinEvent.MinimizeEnd     => WindowEventKind.MinimizeEnd,
            WinEvent.MoveSizeEnd     => WindowEventKind.MoveSizeEnd,
            _ => (WindowEventKind?)null
        };
        if (kind is not null)
            wm.HandleEvent(kind.Value, args.Handle);
    });
    winEvents.Install();

    // ── 5. Display changes (monitor plugged/unplugged, resolution, taskbar) ──

    using var displays = new DisplayChangeListener();
    displays.DisplayChanged += () => Enqueue(() => wm.UpdateMonitors(MonitorService.EnumerateMonitors()));

    // ── 6. Adopt existing windows ────────────────────────────────────────────

    Enqueue(() => wm.ManageExisting(WindowService.EnumerateWindows(), WindowService.GetForeground()));
    Console.WriteLine($"[SharpWM] Managing {state.AllWindows.Count()} windows.");

    // ── 7. IPC server for status bars (GlazeWM protocol, e.g. Zebar) ─────────

    WebSocketServer? ipcServer = null;
    if (config.Ipc.Enabled)
    {
        var glaze = new GlazeIpc(wm, api);
        ipcServer = new WebSocketServer(config.Ipc.Port,
            onMessage: (client, text) => loop.Post(() => Enqueue(() => client.Send(glaze.Handle(client, text)))),
            onClosed: client => loop.Post(() => glaze.RemoveClient(client)),
            log: msg => Console.Error.WriteLine($"[SharpWM] {msg}"));
        try
        {
            ipcServer.Start();
            ipc = glaze;
            Console.WriteLine($"[SharpWM] IPC server on ws://localhost:{ipcServer.Port} (GlazeWM protocol).");
        }
        catch (System.Net.Sockets.SocketException ex)
        {
            Console.Error.WriteLine($"[SharpWM] IPC server not started on port {config.Ipc.Port}: {ex.Message} (is GlazeWM running?)");
            ipcServer.Dispose();
            ipcServer = null;
        }
    }

    // ── 8. Startup commands (e.g. start the status bar) ──────────────────────

    Enqueue(() => RunCommands("startup_commands:", config.General.StartupCommands));

    // ── 9. Tray icon ─────────────────────────────────────────────────────────

    var exePath = Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "SharpWM.exe");

    void Open(string path)
    {
        try
        {
            using var _ = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path) { UseShellExecute = true });
        }
        catch (System.ComponentModel.Win32Exception)
        {
            // No program associated with the file type (e.g. .yaml): use Notepad.
            using var _ = System.Diagnostics.Process.Start("notepad.exe", $"\"{path}\"");
        }
    }

    IReadOnlyList<TrayMenuItem?> TrayMenu() =>
    [
        new TrayMenuItem($"SharpWM — running (workspace {state.FocusedWorkspace?.Label ?? "-"})", null),
        null,
        new TrayMenuItem("Reload config", () => Enqueue(() =>
        {
            var result = wm.ExecuteCommand("reload-config");
            if (!result.Success)
            {
                Console.Error.WriteLine($"[SharpWM] {result.Error}");
                NativeDialogs.ShowError("SharpWM", result.Error ?? "Config not reloaded.");
            }
        })),
        new TrayMenuItem("Edit config file", () => Open(ConfigLoader.DefaultPath)),
        new TrayMenuItem("Open config folder", () => Open(Path.GetDirectoryName(ConfigLoader.DefaultPath)!)),
        new TrayMenuItem("Open log", () => Open(SharpWM.AppLog.LogPath)),
        null,
        new TrayMenuItem("Start with Windows", () =>
        {
            bool enable = !StartupRegistration.IsEnabled(exePath);
            try
            {
                Console.WriteLine($"[SharpWM] {StartupRegistration.Set(enable, exePath)}");
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"[SharpWM] Start with Windows: {ex.Message}");
                NativeDialogs.ShowError("SharpWM", $"Could not change 'Start with Windows': {ex.Message}");
            }
            if (StartupRegistration.IsEnabled(exePath) != enable)
                NativeDialogs.ShowError("SharpWM", "The 'Start with Windows' setting did not stick: see the log.");
        }, Checked: StartupRegistration.IsEnabled(exePath)),
        null,
        new TrayMenuItem("Exit", loop.Quit),
    ];

    try
    {
        tray = new TrayIcon(Path.Combine(AppContext.BaseDirectory, "Assets", "sharpwm.ico"), "SharpWM", TrayMenu);
    }
    catch (InvalidOperationException ex)
    {
        Console.Error.WriteLine($"[SharpWM] Tray icon not available: {ex.Message}");
    }

    Console.WriteLine($"[SharpWM] Start with Windows: {(StartupRegistration.IsEnabled(exePath) ? "on" : "off")} " +
                      $"(registered: {StartupRegistration.RegisteredPath() ?? "none"}; this program: {exePath})");
    Console.WriteLine($"[SharpWM] Running — exit from the tray icon, Alt+Shift+E or Ctrl+C. Log: {SharpWM.AppLog.LogPath}");
    using (tray)
    using (ipcServer)
    {
        loop.Run();
        ipc?.PublishExiting();
        ipc = null;
        Thread.Sleep(50); // let the exit event reach the bars
    }
}
finally
{
    // Shutdown commands (e.g. stop the status bar), without console windows flashing.
    launcher.Hidden = true;
    RunCommands("shutdown_commands:", shutdownCommands);

    // Never leave windows hidden on inactive workspaces.
    wm.RestoreAll();

    Console.WriteLine("[SharpWM] Exited, all windows restored.");
    loop.MarkFinished();
}

return 0;
