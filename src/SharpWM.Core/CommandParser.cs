using SharpWM.Common;

namespace SharpWM.Core;

/// <summary>
/// Converts a command string (e.g. "focus --workspace 1") into an <see cref="ICommand"/>.
/// </summary>
public static class CommandParser
{
    public static ICommand Parse(string raw)
    {
        var parts = raw.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0)
            throw new ArgumentException($"Empty command: '{raw}'");

        // exec takes the rest of the line verbatim (paths and arguments may contain spaces).
        // "shell-exec" is the GlazeWM name of the same command.
        foreach (var name in new[] { "exec", "shell-exec" })
            if (parts[0].Equals(name, StringComparison.OrdinalIgnoreCase))
                return ParseExec(raw.Trim()[name.Length..]);

        return parts[0].ToLowerInvariant() switch
        {
            "focus"            => ParseFocus(parts),
            "move"             => ParseMove(parts),
            "close"            => new CloseWindowCommand(),
            "move-workspace"   => ParseMoveWorkspace(parts),
            "tiling-direction" => ParseTilingDirection(parts),
            "toggle-floating"  => new ToggleFloatingCommand(),
            "toggle-fullscreen" => new ToggleFullscreenCommand(),
            "resize"           => ParseResize(parts),
            "balance"          => new BalanceCommand(),
            "redraw"           => new RedrawCommand(),
            "reload-config"    => new ReloadConfigCommand(),
            "exit"             => new ExitCommand(),
            "toggle-minimized" => new ToggleMinimizedCommand(),

            // GlazeWM-compatible names, so an existing GlazeWM keybinding list works as is.
            "toggle-tiling-direction" => new ToggleTilingDirectionCommand(),
            "set-tiling-direction"    => ParseTilingDirection(parts),
            "toggle-tiling"    => new ToggleFloatingCommand(),
            "wm-exit"          => new ExitCommand(),
            "wm-reload-config" => new ReloadConfigCommand(),
            "wm-redraw"        => new RedrawCommand(),
            _ => throw new ArgumentException($"Unknown command: '{parts[0]}'")
        };
    }

    /// <summary>
    /// Splits a command line in file + arguments. The file may be quoted:
    /// <c>"C:\Program Files\App\app.exe" --flag</c>.
    /// </summary>
    private static ExecCommand ParseExec(string commandLine)
    {
        var line = commandLine.Trim();
        if (line.Length == 0)
            throw new ArgumentException("exec: missing program");

        string file, args;
        if (line[0] == '"')
        {
            int end = line.IndexOf('"', 1);
            if (end < 0)
                throw new ArgumentException($"exec: unterminated quote in '{commandLine.Trim()}'");
            file = line[1..end];
            args = line[(end + 1)..].Trim();
        }
        else
        {
            int space = line.IndexOf(' ');
            file = space < 0 ? line : line[..space];
            args = space < 0 ? string.Empty : line[(space + 1)..].Trim();
        }

        if (file.Length == 0)
            throw new ArgumentException("exec: missing program");
        return new ExecCommand(file, args);
    }

    /// <summary>GlazeWM-style flags without value: --next-workspace, --prev-workspace, --recent-workspace.</summary>
    private static string? WorkspaceShortcut(string[] parts) =>
        parts.Length == 2
            ? parts[1].ToLowerInvariant() switch
            {
                "--next-workspace"   => "next",
                "--prev-workspace"   => "prev",
                "--recent-workspace" => "recent",
                _ => null
            }
            : null;

    private static ICommand ParseFocus(string[] parts)
    {
        if (WorkspaceShortcut(parts) is { } ws)
            return new FocusWorkspaceCommand(ws);

        var (flag, value) = GetFlagValue(parts);
        return flag switch
        {
            "--workspace" => new FocusWorkspaceCommand(value),
            "--direction" => new FocusCommand(ParseMoveDirection(value)),
            _ => throw new ArgumentException($"Invalid flag for focus: '{flag}'")
        };
    }

    private static ICommand ParseMove(string[] parts)
    {
        if (WorkspaceShortcut(parts) is { } ws)
            return new MoveToWorkspaceCommand(ws);

        var (flag, value) = GetFlagValue(parts);
        return flag switch
        {
            "--workspace" => new MoveToWorkspaceCommand(value),
            "--direction" => new MoveWindowCommand(ParseMoveDirection(value)),
            _ => throw new ArgumentException($"Invalid flag for move: '{flag}'")
        };
    }

    private static ICommand ParseMoveWorkspace(string[] parts)
    {
        var (flag, value) = GetFlagValue(parts);
        return flag == "--direction"
            ? new MoveWorkspaceCommand(ParseMoveDirection(value))
            : throw new ArgumentException($"Invalid flag for move-workspace: '{flag}'");
    }

    private static ICommand ParseTilingDirection(string[] parts)
    {
        // Accepts "tiling-direction toggle", "tiling-direction vertical",
        // "tiling-direction --direction vertical".
        if (parts.Length < 2)
            throw new ArgumentException($"Incomplete command: '{string.Join(' ', parts)}'");

        var value = parts.Length >= 3 ? parts[2] : parts[1];
        return value.ToLowerInvariant() switch
        {
            "toggle"     => new ToggleTilingDirectionCommand(),
            "horizontal" => new SetTilingDirectionCommand(Direction.Horizontal),
            "vertical"   => new SetTilingDirectionCommand(Direction.Vertical),
            _ => throw new ArgumentException($"Invalid tiling direction: '{value}'")
        };
    }

    private static ICommand ParseResize(string[] parts)
    {
        // resize --width +5%   |   resize --height -40px
        var (flag, value) = GetFlagValue(parts);
        var axis = flag switch
        {
            "--width"  => Direction.Horizontal,
            "--height" => Direction.Vertical,
            _ => throw new ArgumentException($"Invalid flag for resize: '{flag}' (expected --width or --height)")
        };

        var v = value.Trim().ToLowerInvariant();
        bool pixels = v.EndsWith("px");
        var number = pixels ? v[..^2] : v.TrimEnd('%');
        if (!double.TryParse(number, System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out var amount) || amount == 0)
            throw new ArgumentException($"Invalid resize amount: '{value}' (e.g. +5%, -10%, +50px)");

        return new ResizeCommand(axis, amount, pixels);
    }

    private static (string Flag, string Value) GetFlagValue(string[] parts)
    {
        if (parts.Length < 3)
            throw new ArgumentException($"Incomplete command: '{string.Join(' ', parts)}'");
        return (parts[1].ToLowerInvariant(), parts[2]);
    }

    private static MoveDirection ParseMoveDirection(string value) =>
        value.ToLowerInvariant() switch
        {
            "left"  => MoveDirection.Left,
            "right" => MoveDirection.Right,
            "up"    => MoveDirection.Up,
            "down"  => MoveDirection.Down,
            _ => throw new ArgumentException($"Invalid direction: '{value}'")
        };
}
