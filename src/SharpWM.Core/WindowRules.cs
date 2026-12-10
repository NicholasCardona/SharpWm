using System.Text.RegularExpressions;
using SharpWM.Common;
using SharpWM.Config;

namespace SharpWM.Core;

/// <summary>Result of evaluating the window rules for a window.</summary>
public readonly record struct RuleOutcome(WindowKind? Kind, string? Workspace);

/// <summary>
/// Compiled <c>window_rules</c> from the config. Rules are evaluated in order;
/// for each property (kind, workspace) the first matching rule that sets it wins.
/// </summary>
public sealed class WindowRules
{
    private sealed record Rule(Regex? Process, Regex? Class, Regex? Title, WindowKind? Kind, string? Workspace)
    {
        public bool Matches(string process, string cls, string title) =>
            IsMatch(Process, process) && IsMatch(Class, cls) && IsMatch(Title, title);

        private static bool IsMatch(Regex? regex, string value)
        {
            if (regex is null) return true;
            try { return regex.IsMatch(value); }
            catch (RegexMatchTimeoutException) { return false; }
        }
    }

    private readonly List<Rule> _rules;

    public static WindowRules Empty { get; } = new([]);

    public int Count => _rules.Count;

    private WindowRules(List<Rule> rules) => _rules = rules;

    /// <summary>Compiles the rules. Throws <see cref="ConfigException"/> on invalid rules.</summary>
    public static WindowRules From(IEnumerable<WindowRuleConfig> configs)
    {
        var rules = new List<Rule>();
        int index = 0;
        foreach (var c in configs)
        {
            index++;
            if (string.IsNullOrEmpty(c.MatchProcess) && string.IsNullOrEmpty(c.MatchClass) && string.IsNullOrEmpty(c.MatchTitle))
                throw new ConfigException($"window_rules[{index}]: at least one of match_process, match_class, match_title is required");

            WindowKind? kind = c.Action?.Trim().ToLowerInvariant() switch
            {
                null or "" => null,
                "ignore"   => WindowKind.Ignore,
                "float"    => WindowKind.Float,
                "tile"     => WindowKind.Tile,
                var other  => throw new ConfigException($"window_rules[{index}]: invalid action '{other}' (expected ignore, float or tile)")
            };

            if (kind is null && string.IsNullOrWhiteSpace(c.Workspace))
                throw new ConfigException($"window_rules[{index}]: the rule must set 'action' and/or 'workspace'");

            rules.Add(new Rule(
                Compile(c.MatchProcess, index), Compile(c.MatchClass, index), Compile(c.MatchTitle, index),
                kind, string.IsNullOrWhiteSpace(c.Workspace) ? null : c.Workspace.Trim()));
        }
        return new WindowRules(rules);
    }

    private static Regex? Compile(string? pattern, int index)
    {
        if (string.IsNullOrEmpty(pattern)) return null;
        try
        {
            return new Regex(pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(50));
        }
        catch (ArgumentException ex)
        {
            throw new ConfigException($"window_rules[{index}]: invalid regular expression '{pattern}': {ex.Message}", ex);
        }
    }

    public RuleOutcome Evaluate(string process, string className, string title)
    {
        WindowKind? kind = null;
        string? workspace = null;
        foreach (var rule in _rules)
        {
            if (!rule.Matches(process, className, title)) continue;
            kind ??= rule.Kind;
            workspace ??= rule.Workspace;
            if (kind is not null && workspace is not null) break;
        }
        return new RuleOutcome(kind, workspace);
    }
}
