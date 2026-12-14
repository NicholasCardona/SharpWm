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

    public static WmConfig LoadDefault() =>
        LoadOrCreate(DefaultPath, msg => Console.WriteLine($"[SharpWM] {msg}"));

    /// <summary>
    /// Loads <paramref name="path"/>, creating it with the default configuration when missing.
    /// A file that is an unmodified default of an older SharpWM version is replaced by the
    /// current default (the old file is kept as <c>config.yaml.bak</c>), so new default
    /// keybindings and settings are picked up. A customized file is never changed: the
    /// default keybindings it lacks are listed instead.
    /// </summary>
    public static WmConfig LoadOrCreate(string path, Action<string> log)
    {
        if (!File.Exists(path))
        {
            WriteDefaultConfig(path);
            log($"Default configuration created: {path}");
        }
        else if (PreviousDefaults.Contains(Fingerprint(File.ReadAllText(path))))
        {
            File.Copy(path, path + ".bak", overwrite: true);
            File.WriteAllText(path, DefaultConfig);
            log($"Configuration updated to the new defaults (it was the unmodified default of an older version; old file: {path}.bak)");
        }

        var config = Load(path);
        log($"Configuration loaded: {path}");

        var missing = MissingDefaultBindings(config);
        if (missing.Count > 0)
            log("Default keybindings not in your config (add them if you want them): "
                + string.Join(", ", missing.Select(m => $"{m.Binding} → {m.Command}")));
        return config;
    }

    /// <summary>Keys bound in the default configuration that are bound to nothing in <paramref name="config"/>.</summary>
    public static IReadOnlyList<(string Binding, string Command)> MissingDefaultBindings(WmConfig config)
    {
        var used = config.Keybindings.SelectMany(k => k.AllBindings).Select(NormalizeBinding).ToHashSet();
        var defaults = Deserializer.Deserialize<WmConfig>(DefaultConfig);
        return defaults.Keybindings
            .SelectMany(k => k.AllBindings.Select(b => (Binding: b, Command: string.Join("; ", k.AllCommands))))
            .Where(b => !used.Contains(NormalizeBinding(b.Binding)))
            .ToList();
    }

    private static string NormalizeBinding(string binding) =>
        string.Join("+", binding.ToLowerInvariant().Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Order());

    /// <summary>Identifies a configuration text regardless of line endings and trailing whitespace.</summary>
    public static string Fingerprint(string text) =>
        Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(
            System.Text.Encoding.UTF8.GetBytes(text.Replace("\r\n", "\n").TrimEnd())));

    /// <summary>Fingerprints of the default configurations written by previous versions.</summary>
    private static readonly HashSet<string> PreviousDefaults =
    [
        "7917c9a822344bc5b8b81e79cac42407dde956d23d7e81d083d2d75ea9d9413d",
        "6ed6db47f9701dfd452d59360c31ffdd13779e0cb7efec6ff1f8513a0943b23a",
        "bdcf051c7cc8738ac0de145b7572d215a8adede7f6b5ff0d3eee7465e988796a",
        "2236142868033b5738d7b10543fb2779852a4da7df370e512b5a7e57cfc06ed0",
        "88d759508d08d7f4a8f36f5a2d6b14713cce387cad15534bd1e6ea60fd6e5403",
        "9a7b2198dccd99b4fa9c50885b4a45627b5dbf9ebd002284e774c5854e0579fc",
        "b7f4f6ffaffc9494ff55def726bff513e399f1fa0033111d509ba557fa6c856f",
        "dff5226495d3b57db403738e9ea9d6c98af74db4c0ba26e3dae800192c0931c3",
        "077594b529700c5b9f4199aa50dc27b32f086cb7b9926557ec0ca2e9f3a17275",
        "0f77717c8fc769518f61c7f1abdaa2cb371652ed90215bf54b0aabcb66c34cba",
        "5d3c92178db70fe7401d6ada4e7e641617376502627a8e180511ba12821933a3",
        "24af2e055e04507b039109a3306c69dea2212b57d5fbc13ef4ad34ff68e626f0",
        "ad70539838af34f8b04c2d2b4318b39f7cf4b370676eff32391407fb3d3f2526",
        "e29e54ba15f34ddb5a12bc741df8f65e5fba76e2b116719bb1dd140b058581fc",
        "e01addd8cb0dccad4aa9f38923ae3cdc253db234e35a2e4d7c160f47bca8adc4",
    ];

    /// <summary>The configuration written on first start.</summary>
    public static string DefaultConfigText => DefaultConfig;

    private static void WriteDefaultConfig(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, DefaultConfig);
    }

    private const string DefaultConfig = """
        general:
          # How new windows are placed next to the focused one:
          #   off     - in the direction of its container (Alt+V decides)
          #   dwindle - split the focused window along its longer side
          #   spiral  - like dwindle, turning clockwise (a spiral of halves)
          auto_tiling: spiral
          # Share kept by the focused window when it is split: 0.5 = the new window
          # takes half of it (1/2, 1/4, 1/8…); 0.618 = golden ratio (the new one gets 38%).
          split_ratio: 0.5
          # Commands run when SharpWM starts / exits / reloads the config.
          # Zebar (status bar, https://github.com/glzr-io/zebar) is started and stopped with SharpWM;
          # remove these two lines if you don't use it.
          startup_commands: ["shell-exec zebar"]
          shutdown_commands: ["shell-exec taskkill /IM zebar.exe /F"]
          config_reload_commands: []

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
          # A single value (outer: 8) or one per side. The 40px on top leave room
          # for the status bar (Zebar).
          outer: { top: 40, right: 8, bottom: 8, left: 8 }

        # Rules applied to new windows. match_* fields are case-insensitive regular
        # expressions; action is ignore | float | tile; workspace sends the window there.
        window_rules:
          - match_process: "^(PowerToys.*|ScreenClippingHost|zebar)$"
            action: ignore
          - match_title: "^Picture[- ]in[- ]picture$"
            action: float
          # Explorer copy / move / delete progress, installer and credential dialogs.
          - match_class: "^(OperationStatusWindow|MsiDialog(No)?CloseClass|Credential Dialog Xaml Host)$"
            action: float
          # Installers and updaters (Visual Studio Installer, setup.exe, *Updater.exe, ...).
          - match_process: "(setup|install|updat)"
            action: float
          - match_title: "^Visual Studio Installer"
            action: float
          # The log line "Managed: 'title' [process] <class>" shows what to match.
        #  - match_process: "^Spotify$"
        #    workspace: "5"

        keybindings:
          # Workspaces (moving a window to a workspace also goes there; use only
          # "move --workspace N" to stay where you are)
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
            commands: ["move --workspace 1", "focus --workspace 1"]
          - binding: "alt+shift+2"
            commands: ["move --workspace 2", "focus --workspace 2"]
          - binding: "alt+shift+3"
            commands: ["move --workspace 3", "focus --workspace 3"]
          - binding: "alt+shift+4"
            commands: ["move --workspace 4", "focus --workspace 4"]
          - binding: "alt+shift+5"
            commands: ["move --workspace 5", "focus --workspace 5"]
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
          - bindings: ["alt+t", "alt+shift+space"]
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