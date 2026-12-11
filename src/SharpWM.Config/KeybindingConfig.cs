namespace SharpWM.Config;

/// <summary>
/// A keybinding. Several key combinations can trigger the same action
/// (<c>bindings</c>) and an action can run several commands in order
/// (<c>commands</c>). The single-value <c>binding</c> / <c>command</c> forms
/// are still accepted.
/// </summary>
public sealed class KeybindingConfig
{
    /// <summary>E.g. "alt+1", "alt+shift+q".</summary>
    public string Binding { get; init; } = string.Empty;

    /// <summary>E.g. ["alt+h", "alt+left"].</summary>
    public List<string> Bindings { get; init; } = [];

    /// <summary>E.g. "focus --workspace 1", "close".</summary>
    public string Command { get; init; } = string.Empty;

    /// <summary>E.g. ["move --workspace 2", "focus --workspace 2"].</summary>
    public List<string> Commands { get; init; } = [];

    /// <summary>All key combinations of this keybinding (binding + bindings).</summary>
    public IReadOnlyList<string> AllBindings =>
        (string.IsNullOrWhiteSpace(Binding) ? Bindings : Bindings.Prepend(Binding))
            .Where(b => !string.IsNullOrWhiteSpace(b))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

    /// <summary>All commands to run, in order (command + commands).</summary>
    public IReadOnlyList<string> AllCommands =>
        (string.IsNullOrWhiteSpace(Command) ? Commands : Commands.Prepend(Command))
            .Where(c => !string.IsNullOrWhiteSpace(c))
            .ToList();
}
