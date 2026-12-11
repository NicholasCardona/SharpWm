using System.Diagnostics;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace SharpWM.Config;

public static class ConfigLoader
{
    private static readonly IDeserializer Deserializer =
        new DeserializerBuilder()
            .WithNamingConvention(UnderscoredNamingConvention.Instance)
            .IgnoreUnmatchedProperties()
            .Build();

    /// <summary>
    /// Load config from specified path.
    /// Throws <see cref="ConfigException"/> file not existing or not right-formatted.
    /// </summary>
    public static WmConfig Load(string path)
    {
        if (!File.Exists(path))
            throw new ConfigException($"File di configurazione non trovato: {path}");

        try
        {
            var yaml = File.ReadAllText(path);
            return Deserializer.Deserialize<WmConfig>(yaml) ?? new WmConfig();
        }
        catch (Exception ex) when (ex is not ConfigException)
        {
            throw new ConfigException($"Errore nel parsing della configurazione: {ex.Message}", ex);
        }
    }

    /// <summary>
    /// Load config from default path:
    /// %USERPROFILE%\.glzr\sharpwm\config.yaml
    /// </summary>
    /// <summary>%USERPROFILE%\.sharpwm\config.yaml</summary>
    public static string DefaultPath { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
        ".sharpwm", "config.yaml");

    public static WmConfig LoadDefault()
    {
        var path = DefaultPath;

        if (!File.Exists(path))
        {
            WriteDefaultConfig(path);
        }
        var config = Load(path);
        Console.WriteLine($"[SharpWM] Configuration loaded: {path}");
        return config;
    }

    private static void WriteDefaultConfig(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, DefaultConfig);
        Console.WriteLine($"[SharpWM] Default configuration created: {path}");
    }

    private const string DefaultConfig = """
        general:
          # How new windows are placed next to the focused one:
          #   off     - in the direction of its container (Alt+V decides)
          #   dwindle - split the focused window along its longer side
          #   spiral  - like dwindle, turning clockwise (golden spiral with 0.618)
          auto_tiling: spiral
          # Share kept by the focused window when it is split (0.618 = golden ratio).
          split_ratio: 0.618

        # Websocket server speaking the GlazeWM IPC protocol, so Zebar and other
        # GlazeWM status bars work with SharpWM. Close GlazeWM first: same port.
        ipc:
          enabled: true
          port: 6123

        workspaces:
          - name: "1"
          - name: "2"
          - name: "3"
          - name: "4"
          - name: "5"

        gaps:
          inner: 8
          # A single value, or one per side (e.g. room for a status bar on top):
          # outer: { top: 40px, right: 8px, bottom: 8px, left: 8px }
          outer: 8

        # Rules applied to new windows. match_* fields are case-insensitive regular
        # expressions; action is ignore | float | tile; workspace sends the window there.
        window_rules:
          - match_process: "^(PowerToys.*|ScreenClippingHost)$"
            action: ignore
          - match_title: "^Picture[- ]in[- ]picture$"
            action: float
        #  - match_process: "^Spotify$"
        #    workspace: "5"

        keybindings:
          # Workspaces
          - binding: "alt+1"
            command: "focus --workspace 1"
          - binding: "alt+2"
            command: "focus --workspace 2"
          - binding: "alt+3"
            command: "focus --workspace 3"
          - binding: "alt+4"
            command: "focus --workspace 4"
          - binding: "alt+5"
            command: "focus --workspace 5"
          - binding: "alt+shift+1"
            command: "move --workspace 1"
          - binding: "alt+shift+2"
            command: "move --workspace 2"
          - binding: "alt+shift+3"
            command: "move --workspace 3"
          - binding: "alt+shift+4"
            command: "move --workspace 4"
          - binding: "alt+shift+5"
            command: "move --workspace 5"
          - binding: "alt+n"
            command: "focus --workspace next"
          - binding: "alt+shift+n"
            command: "focus --workspace prev"
          - binding: "alt+backspace"
            command: "focus --workspace recent"
          - binding: "alt+shift+ctrl+l"
            command: "move-workspace --direction right"
          - binding: "alt+shift+ctrl+h"
            command: "move-workspace --direction left"
          # Focus
          - bindings: ["alt+h", "alt+left"]
            command: "focus --direction left"
          - bindings: ["alt+j", "alt+down"]
            command: "focus --direction down"
          - bindings: ["alt+k", "alt+up"]
            command: "focus --direction up"
          - bindings: ["alt+l", "alt+right"]
            command: "focus --direction right"
          # Move
          - bindings: ["alt+shift+h", "alt+shift+left"]
            command: "move --direction left"
          - bindings: ["alt+shift+j", "alt+shift+down"]
            command: "move --direction down"
          - bindings: ["alt+shift+k", "alt+shift+up"]
            command: "move --direction up"
          - bindings: ["alt+shift+l", "alt+shift+right"]
            command: "move --direction right"
          # Layout
          - binding: "alt+v"
            command: "tiling-direction toggle"
          - binding: "alt+u"
            command: "resize --width -2%"
          - binding: "alt+p"
            command: "resize --width +2%"
          - binding: "alt+o"
            command: "resize --height +2%"
          - binding: "alt+i"
            command: "resize --height -2%"
          - binding: "alt+shift+b"
            command: "balance"
          - binding: "alt+f"
            command: "toggle-fullscreen"
          - binding: "alt+shift+space"
            command: "toggle-floating"
          - binding: "alt+shift+r"
            command: "reload-config"
          # Programs
          - binding: "alt+enter"
            command: "exec wt"
          - binding: "alt+e"
            command: "exec explorer"
          # Windows / WM
          - binding: "alt+m"
            command: "toggle-minimized"
          - binding: "alt+shift+q"
            command: "close"
          - binding: "alt+shift+e"
            command: "exit"
        """;
}