using SharpWM.Common;

namespace SharpWM.Core;

/// <summary>Moves the focus to the nearest window in the given direction.</summary>
public record FocusCommand(MoveDirection Direction) : ICommand;

/// <summary>Moves the focused window in the specified direction (swap with neighbour).</summary>
public record MoveWindowCommand(MoveDirection Direction) : ICommand;

/// <summary>Activate workspace with the specified name.</summary>
public record FocusWorkspaceCommand(string WorkspaceName) : ICommand;

/// <summary>Moves the focused window to another workspace.</summary>
public record MoveToWorkspaceCommand(string WorkspaceName) : ICommand;

/// <summary>
/// Changes the split direction used for the focused window: the next window
/// opened will be placed next to it in this direction.
/// </summary>
public record SetTilingDirectionCommand(Direction Direction) : ICommand;

/// <summary>Toggles the tiling direction of the focused window's container.</summary>
public record ToggleTilingDirectionCommand : ICommand;

/// <summary>Toggles floating mode for the focused window.</summary>
public record ToggleFloatingCommand : ICommand;

/// <summary>Closes the focused window.</summary>
public record CloseWindowCommand : ICommand;

/// <summary>Re-applies the layout and re-scans windows.</summary>
public record RedrawCommand : ICommand;

/// <summary>Exits the window manager (restoring all hidden windows).</summary>
public record ExitCommand : ICommand;
