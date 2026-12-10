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

        return parts[0].ToLowerInvariant() switch
        {
            "focus"            => ParseFocus(parts),
            "move"             => ParseMove(parts),
            "close"            => new CloseWindowCommand(),
            "move-workspace"   => ParseMoveWorkspace(parts),
            "tiling-direction" => ParseTilingDirection(parts),
            "toggle-floating"  => new ToggleFloatingCommand(),
            "resize"           => ParseResize(parts),
            "balance"          => new BalanceCommand(),
            "redraw"           => new RedrawCommand(),
            "exit"             => new ExitCommand(),
            _ => throw new ArgumentException($"Unknown command: '{parts[0]}'")
        };
    }

    private static ICommand ParseFocus(string[] parts)
    {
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
