using SharpWM.Common;

namespace SharpWM.Core;

/// <summary>Moves the focus to the nearest window in the given direction.</summary>
public record FocusCommand(MoveDirection Direction) : ICommand;

/// <summary>Moves the focused window in the specified direction (swap with neighbour).</summary>
public record MoveWindowCommand(MoveDirection Direction) : ICommand;

/// <summary>
/// Activate workspace with the specified name, or one of the special names
/// "next", "prev", "recent".
/// </summary>
public record FocusWorkspaceCommand(string WorkspaceName) : ICommand;

/// <summary>Moves the focused workspace (with its windows) to the adjacent monitor.</summary>
public record MoveWorkspaceCommand(MoveDirection Direction) : ICommand;

/// <summary>Moves the focused window to another workspace.</summary>
public record MoveToWorkspaceCommand(string WorkspaceName) : ICommand;

/// <summary>
/// Changes the split direction used for the focused window: the next window
/// opened will be placed next to it in this direction.
/// </summary>
public record SetTilingDirectionCommand(Direction Direction) : ICommand;

/// <summary>Toggles the tiling direction of the focused window's container.</summary>
public record ToggleTilingDirectionCommand : ICommand;

/// <summary>
/// Grows / shrinks the focused tiled window along an axis
/// (Horizontal = width, Vertical = height). Amount is a percentage of the
/// monitor working area, or pixels when <see cref="Pixels"/> is true.
/// </summary>
public record ResizeCommand(Direction Axis, double Amount, bool Pixels = false) : ICommand;

/// <summary>Resets all sizes in the focused window's workspace to equal shares.</summary>
public record BalanceCommand : ICommand;

/// <summary>Toggles floating mode for the focused window.</summary>
public record ToggleFloatingCommand : ICommand;

/// <summary>Toggles fullscreen (covering the monitor working area) for the focused window.</summary>
public record ToggleFullscreenCommand : ICommand;

/// <summary>Minimizes the focused window (restore it from the taskbar).</summary>
public record ToggleMinimizedCommand : ICommand;

/// <summary>Closes the focused window.</summary>
public record CloseWindowCommand : ICommand;

/// <summary>
/// Starts a program. <see cref="File"/> is the executable (or document / URL),
/// <see cref="Arguments"/> the rest of the command line.
/// </summary>
public record ExecCommand(string File, string Arguments) : ICommand;

/// <summary>Re-applies the layout and re-scans windows.</summary>
public record RedrawCommand : ICommand;

/// <summary>Reloads config.yaml (keybindings, gaps, window rules, workspaces).</summary>
public record ReloadConfigCommand : ICommand;

/// <summary>Exits the window manager (restoring all hidden windows).</summary>
public record ExitCommand : ICommand;
