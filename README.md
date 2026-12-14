# SharpWM

A tiling window manager for Windows, written in C#. Inspired by [GlazeWM](https://github.com/glzr-io/glazewm).

![CI](https://github.com/NicholasCardona/SharpWM/actions/workflows/ci.yml/badge.svg)
![.NET](https://img.shields.io/badge/.NET-10.0-512BD4)
![Platform](https://img.shields.io/badge/platform-Windows-0078D4)
![License](https://img.shields.io/badge/license-GPL--3.0-blue)

> ⚠️ **Work in progress.**

## Features

- Tiling layout with nested horizontal / vertical splits
- Global keybindings (YAML-configurable)
- Workspaces (windows of inactive workspaces are hidden and restored on switch)
- Multi-monitor: one active workspace per monitor, focus/move across monitors
- Floating windows (dialogs and fixed-size windows float automatically)
- Drag a tiled window onto another one to swap them; resize it with the mouse to change the split ratio
- Per-monitor DPI aware, respects the taskbar (monitor working area)
- Monitors can be plugged / unplugged at runtime; resolution and taskbar changes re-tile automatically.
  When a monitor is unplugged its workspaces move (hidden) to the primary monitor, and they go
  back to it when it is plugged in again
- All hidden windows are restored when SharpWM exits (Ctrl+C, console closed, `exit` command)
- GlazeWM-compatible IPC server: [Zebar](https://github.com/glzr-io/zebar) and other GlazeWM status bars work unchanged

## Usage

Run `SharpWM.exe` (or `dotnet run --project src/SharpWM`). On first start a default
configuration is written to `%USERPROFILE%\.sharpwm\config.yaml`.

SharpWM runs in the background with an icon in the notification area (tray). Its menu:
reload the config, edit the config file, open the config folder, open the log,
**Start with Windows** and **Exit**. The output goes to `%USERPROFILE%\.sharpwm\sharpwm.log`
(the previous run is kept as `sharpwm.log.old`) and, when started from a terminal, to that terminal too.
Only one instance can run at a time. Each monitor's workspaces are printed at startup:
workspace 1 goes to the monitor Windows reports as primary (Settings → System → Display →
"Make this my main display").

### Install and start with Windows

Publish to a folder of its own (not `bin\Debug`, which every build overwrites), run it,
then tick **Start with Windows** in the tray menu:

```powershell
dotnet publish .\src\SharpWM -c Release -r win-x64 --self-contained false -o "$env:LOCALAPPDATA\SharpWM"
& "$env:LOCALAPPDATA\SharpWM\SharpWM.exe"
```

To update, exit SharpWM from the tray and publish again. `--self-contained true` makes a
build that does not need the .NET runtime installed.

### Commands

| Command | Description |
|---|---|
| `focus --workspace <name\|next\|prev\|recent>` | Switch to a workspace (`recent` = back and forth) |
| `focus --direction left\|right\|up\|down` | Focus the nearest window in that direction (crosses monitors) |
| `move --workspace <name\|next\|prev\|recent>` | Send the focused window to a workspace |
| `move-workspace --direction left\|right\|up\|down` | Move the focused workspace to the adjacent monitor |
| `move --direction left\|right\|up\|down` | Move the focused window in the layout: swap with the neighbour, leave its split, or — if the workspace is tiled the other way — take that whole side (two windows side by side + move up → one above the other). At the edge, move it to the monitor in that direction |
| `tiling-direction toggle\|horizontal\|vertical` | Change where the next window opens relative to the focused one |
| `resize --width\|--height <±N%\|±Npx>` | Grow / shrink the focused tiled window (% of the monitor) |
| `balance` | Reset all sizes in the workspace to equal shares |
| `toggle-floating` | Float / tile the focused window |
| `toggle-fullscreen` | Make the focused window cover the monitor (focusing another tiled window of the workspace leaves fullscreen) |
| `exec <program> [args]` | Start a program, document, URL or protocol (e.g. `exec wt`, `exec "C:\Tools\my app.exe" -x`, `exec ms-settings:`) |
| `toggle-minimized` | Minimize the focused window |
| `close` | Close the focused window |
| `redraw` | Re-apply the layout |
| `reload-config` | Reload `config.yaml` (keybindings, gaps, window rules, workspaces) without restarting; a broken file is reported and the running config is kept |
| `exit` | Quit SharpWM, restoring all windows |

### Keybindings

A keybinding can have several key combinations and run several commands in order
(the same format as GlazeWM, so an existing GlazeWM `keybindings` list can be pasted):

```yaml
keybindings:
  - bindings: ["alt+h", "alt+left"]
    commands: ["focus --direction left"]
  - bindings: ["alt+shift+1"]
    commands: ["move --workspace 1", "focus --workspace 1"]
```

GlazeWM command names are accepted too: `shell-exec`, `toggle-tiling-direction`,
`focus --next-workspace | --prev-workspace | --recent-workspace`, `toggle-tiling`,
`toggle-minimized`, `wm-exit`, `wm-reload-config`, `wm-redraw`. Not supported yet:
binding modes (`wm-enable-binding-mode`), `wm-cycle-focus`.

### Default keybindings

The default configuration is written to `%USERPROFILE%\.sharpwm\config.yaml` on first start.
If that file is still the unmodified default of an older SharpWM version, it is replaced by the
new default at startup (the old one is kept as `config.yaml.bak`). A customized file is never
changed: SharpWM prints the default keybindings it does not have, so you can add them.

| Keys | Action |
|---|---|
| `Alt+1..5` | Focus workspace |
| `Alt+Shift+1..5` | Move window to workspace and go there |
| `Alt+N` / `Alt+Shift+N` / `Alt+Backspace` | Next / previous / recent workspace |
| `Alt+Ctrl+Shift+H/L` | Move workspace to left / right monitor |
| `Alt+H/J/K/L` or `Alt+←↓↑→` | Focus left / down / up / right |
| `Alt+Shift+H/J/K/L` or `Alt+Shift+←↓↑→` | Move window left / down / up / right |
| `Alt+V` | Toggle tiling direction |
| `Alt+U` / `Alt+P` | Shrink / grow width |
| `Alt+I` / `Alt+O` | Shrink / grow height |
| `Alt+Shift+B` | Balance sizes |
| `Alt+F` | Toggle fullscreen |
| `Alt+T` or `Alt+Shift+Space` | Toggle floating (move the window freely) |
| `Alt+Enter` | Open Windows Terminal |
| `Alt+E` | Open File Explorer |
| `Alt+M` | Minimize window |
| `Alt+Shift+Q` | Close window |
| `Alt+Shift+R` | Reload config |
| `Alt+Shift+E` | Exit |

### Gaps

```yaml
gaps:
  inner: 8                 # between windows
  outer: 8                 # one value for all sides, or:
  # outer: { top: 40px, right: 5px, bottom: 5px, left: 5px }   # e.g. room for a status bar
```

Values are pixels (`8` or `'8px'`). GlazeWM's `inner_gap` / `outer_gap` keys work too.

### Auto-tiling (dwindle / golden spiral)

```yaml
general:
  auto_tiling: spiral   # off | dwindle | spiral
  split_ratio: 0.5      # share kept by the focused window (0.618 = golden ratio)
```

With `dwindle` or `spiral` every new window splits the focused one along its longer
side, so the direction alternates by itself; `spiral` also turns the new window
clockwise (right, below, left, above…). With `0.5` each new window takes half of the
focused one (1/2, 1/4, 1/8… of the screen); with `0.618` the focused one keeps the golden share.
A direction chosen explicitly with `tiling-direction` (Alt+V) is respected.
Each workspace can override it with `auto_tiling: off | dwindle | spiral`.

### Workspaces

```yaml
workspaces:
  - name: "1"
    display_name: "Web"     # shown in the log
  - name: "2"
    bind_to_monitor: 2      # 1-based, monitors counted left to right
```

Workspaces without `bind_to_monitor` are spread so every monitor gets one; the rest
go to the primary monitor. Focusing (or moving a window to) an empty, hidden workspace
without `bind_to_monitor` opens it on the focused monitor, like GlazeWM.

### Window rules

Rules in `window_rules` are applied to every new window (and to the windows found at startup).
`match_process`, `match_class` and `match_title` are case-insensitive regular expressions;
all the ones set must match. Rules are evaluated in order: the first rule that sets
`action` decides it, the first that sets `workspace` decides that.

```yaml
window_rules:
  - match_process: "^Spotify$"
    workspace: "5"          # always open Spotify on workspace 5
  - match_class: "^#32770$"
    action: float           # ignore | float | tile
  - match_title: "Picture in picture"
    action: float
```

Dialogs, owned windows and fixed-size windows float on their own. The default config also
floats Explorer's copy/move progress window (`OperationStatusWindow`), installer and credential
dialogs, and installers/updaters (process names containing `setup`, `install` or `updat`, and
the Visual Studio Installer). To find what to match for another window, look at the
`Managed: 'title' [process] <class>` line in the log (tray → Open log).

### Status bar (Zebar) — GlazeWM IPC

SharpWM speaks the GlazeWM IPC protocol (websocket on `ws://localhost:6123`), so
[Zebar](https://github.com/glzr-io/zebar) widgets using the `glazewm` provider work
without changes: workspaces, focused window, `runCommand("focus --workspace 2")`, …

```yaml
ipc:
  enabled: true
  port: 6123
```

- Close GlazeWM before starting SharpWM: both use port 6123.
- The default configuration starts Zebar with SharpWM and stops it on exit, and leaves
  40px on top for the bar (`outer: { top: 40, right: 8, bottom: 8, left: 8 }`):

```yaml
general:
  startup_commands: ["shell-exec zebar"]
  shutdown_commands: ["shell-exec taskkill /IM zebar.exe /F"]
  config_reload_commands: []
```
- Like in GlazeWM, a workspace is listed only while it is displayed, has windows,
  or has `keep_alive: true` in its configuration.
- Supported messages: `query monitors | workspaces | windows | focused | tiling-direction |
  binding-modes | paused | app-metadata`, `command <cmd>`, `sub --events <…|all>`, `unsub --id <id>`.
  Events: focus, workspace, window managed/unmanaged, tiling direction, monitor and exit events.
- Only local clients are accepted: connections from web pages other than `localhost`
  and desktop webviews are refused, so a web site cannot send commands.

### Known limitations

- Windows of elevated (administrator) processes cannot be moved unless SharpWM itself runs as administrator.
- A hotkey already registered by another program cannot be used (a message is printed at startup).
- IPC: binding modes and pause are not implemented (always empty / `false`); window title changes are
  not pushed to the bar until the next focus or workspace change.

## Architecture

```
SharpWM/
├── src/
│   ├── SharpWM.Common/     # Shared types: container tree, WmState, Rect
│   ├── SharpWM.Platform/   # Windows API interop (monitors, windows, hotkeys)
│   ├── SharpWM.Config/     # YAML config parsing
│   ├── SharpWM.Core/       # Commands, tiling engine, WindowManager (events → layout)
│   └── SharpWM/            # Entry point
└── tests/
    └── SharpWM.Tests/      # Unit tests (xUnit)
```

The WM state is represented as a **container tree**:

```
Root → Monitor → Workspace → SplitContainer → Window
```

All state mutations go through `WmState` in `SharpWM.Common`.

## Building

Requires [.NET 10 SDK](https://dotnet.microsoft.com/download) and Windows.

```powershell
git clone https://github.com/NicholasCardona/SharpWM.git
cd SharpWM
dotnet build
dotnet test
```

## Contributing

Contributions are welcome. See [CONTRIBUTING.md](CONTRIBUTING.md) for guidelines.

## License

[GPL-3.0](LICENSE)