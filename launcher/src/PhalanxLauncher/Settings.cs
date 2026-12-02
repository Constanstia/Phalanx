// SPDX-License-Identifier: GPL-3.0-or-later
// Phalanx Launcher. Copyright (C) 2026 the Phalanx contributors.

using System.Text.Json;
using System.Text.Json.Serialization;

namespace PhalanxLauncher;

/// <summary>One switch of the default list: passed as <c>--set NAME=VALUE</c> while it is on.</summary>
public sealed class DefaultSwitch
{
    public string Name { get; set; } = "";
    public string Value { get; set; } = "";
    public bool On { get; set; } = true;

    /// <summary>Why it is set. Not saved: it comes from <see cref="Settings.BuiltInDefaults"/>.</summary>
    [JsonIgnore]
    public string Why { get; set; } = "";
}

/// <summary>Everything the launcher remembers, kept as JSON.</summary>
public sealed class Settings
{
    // Where things are.
    public string GameExe { get; set; } = "";
    public string Repository { get; set; } = "";
    /// <summary>Empty: <c>target\release\victory.exe</c> in the repository.</summary>
    public string VictoryExe { get; set; } = "";
    public string Home { get; set; } = "";
    public string StreamlineDir { get; set; } = @"C:\dev\sdk\streamline-sdk-v2.14.16\bin\x64";

    // The start.
    public string Profile { get; set; } = "series-s";
    public string Resolution { get; set; } = "1440";
    public string Dlss { get; set; } = "quality";
    public int FrameGen { get; set; } = 2;
    public int Fps { get; set; } = 1000;
    public bool RayTracing { get; set; }
    public bool Research { get; set; }
    public bool Modded { get; set; }
    public List<DefaultSwitch> Defaults { get; set; } = new();
    /// <summary>One NAME=VALUE on a line; a line that begins with # is left out.</summary>
    public string ExtraSwitches { get; set; } = "";
    /// <summary>stay, minimize or close.</summary>
    public string AfterStart { get; set; } = "stay";

    // Updates.
    public string RemoteUrl { get; set; } = "https://github.com/Constanstia/Phalanx.git";
    public string Branch { get; set; } = "main";

    /// <summary>The commit the exe in use was built from, when this launcher built it, and that exe's size and time.</summary>
    public string ExeBuiltFrom { get; set; } = "";
    public string ExeStamp { get; set; } = "";

    // Mods.
    public string ViperExe { get; set; } = "";
    /// <summary>What was linked the last time this launcher ran VIper's patch step.</summary>
    public string LinkedMods { get; set; } = "";

    [JsonIgnore]
    public string FilePath { get; private set; } = "";

    public static readonly string[] Profiles = ["series-s", "series-x"];
    public static readonly string[] Resolutions = ["1440", "1080to1440", "4k"];
    public static readonly string[] DlssModes = ["off", "dlaa", "quality", "balanced", "performance", "ultraperformance"];
    public static readonly int[] FrameGens = [0, 2, 3, 4, 5, 6];

    /// <summary>
    /// The switches play-nvidia-test.ps1 sets at every start, and why (from that script's notes).
    /// </summary>
    public static List<DefaultSwitch> BuiltInDefaults() =>
    [
        new()
        {
            Name = "VICTORY_AMBIENT", Value = "0.4",
            Why = "The stand-in for indirect light, in place of the fork's 0.8. At 0.8 the picture blew out to white while driving, and rooms had white frost on floors and a glowing table.",
        },
        new()
        {
            Name = "VICTORY_AMBIENT_FLOOR", Value = "0.02",
            Why = "A least light level for nights: without it a bedroom at night was all black but the face a phone lit. 0 turns it off.",
        },
        new()
        {
            Name = "VICTORY_AMBIENT_REFLECT", Value = "1",
            Why = "Holds reflections to the light around them right after their two temporal resolves. It took the white frost off floors and furniture, the glowing table and terrarium and the white specks in the air of Jason's house. 0 turns it off. The log says \"the reflection hold is enabled\" when it runs.",
        },
        new()
        {
            Name = "VICTORY_AMBIENT_REFLECT_IN", Value = "CS_TemporalResolve2_Opaque,CS_TemporalResolve1_Alpha",
            Why = "The two resolves the reflection hold runs after. Goes with VICTORY_AMBIENT_REFLECT.",
        },
        new()
        {
            Name = "VICTORY_LDS_WRITE_ONLY_OK", Value = "1",
            Why = "Without it the shader translator refuses eight of the title's compute programs on a card of 32-lane waves (NVIDIA), and what they make is missing: a garbled face, black blocks on water, black shadowed walls.",
        },
        new()
        {
            Name = "VICTORY_TEXTURE_FIRST_UPLOAD_MB", Value = "0",
            Why = "The strict memory line: the whole of the card's use is weighed before a texture's first upload. Without it, with frame generation on this 12 GB card, the card ran out of memory (13.1 GB in use on a budget of 10.9): DLSS lost upscalings, frame generation switched off and on, 11 fps.",
        },
        new()
        {
            Name = "VICTORY_TEXTURE_ROOM_PERCENT", Value = "92",
            Why = "How much of the card's budget textures may fill, in place of the 80 the fork sets with frame generation on. At 80, 2.0 to 2.5 GB was never used while thousands of textures waited: white foliage and roads. 92 leaves about a GB under the budget.",
        },
    ];

    /// <summary>The switches under test on this PC on 2026-11-29, as a first content of the free list.</summary>
    public const string FirstExtras =
        "VICTORY_CARD_ROOM_FOR_TARGETS_MB=1536\r\nVICTORY_FACE_HEADROOM_MB=0\r\nVICTORY_ALIAS_TARGETS=0\r\n";

    public static string DefaultPath() =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Phalanx", "launcher-settings.json");

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    /// <summary>
    /// Reads the settings. A file that is there but cannot be read is never passed over in
    /// silence: <paramref name="problem"/> says so, and the caller decides (the defaults name
    /// the real repository, which a start with a mistyped test file must not reach).
    /// </summary>
    public static Settings Load(string? path, out string? problem)
    {
        path ??= DefaultPath();
        problem = null;
        Settings? s = null;
        bool fresh = true;
        if (File.Exists(path))
        {
            try
            {
                s = JsonSerializer.Deserialize<Settings>(File.ReadAllText(path), Json);
                fresh = s is null;
                if (s is null) problem = $"the settings file is empty of settings: {path}";
            }
            catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException)
            {
                problem = $"the settings file could not be read: {path}\r\n{e.Message}";
            }
        }
        s ??= new Settings();
        s.FilePath = path;
        if (fresh) s.ExtraSwitches = FirstExtras;
        s.FillIn();
        return s;
    }

    /// <summary>Puts in what is missing: paths found from where the launcher is, and the default switches.</summary>
    public void FillIn()
    {
        string root = FindRoot();
        if (string.IsNullOrWhiteSpace(GameExe)) GameExe = Path.Combine(root, "GTA6.Xbox", "game_scarlett_master.exe");
        if (string.IsNullOrWhiteSpace(Repository)) Repository = Path.Combine(root, "third-party", "VIctory-NVIDIA");
        if (string.IsNullOrWhiteSpace(Home)) Home = Path.Combine(root, "nvidia-test", "home");
        if (string.IsNullOrWhiteSpace(ViperExe))
        {
            string beside = Path.Combine(Path.GetDirectoryName(GameExe) ?? root, "viper.exe");
            if (File.Exists(beside)) ViperExe = beside;
        }
        // One spelling of each path (C:/a/b and C: are the same place).
        GameExe = Whole(GameExe);
        Repository = Whole(Repository);
        VictoryExe = Whole(VictoryExe);
        Home = Whole(Home);
        StreamlineDir = Whole(StreamlineDir);
        ViperExe = Whole(ViperExe);
        if (!Profiles.Contains(Profile)) Profile = "series-s";
        if (!Resolutions.Contains(Resolution)) Resolution = "1440";
        if (!DlssModes.Contains(Dlss)) Dlss = "quality";
        if (!FrameGens.Contains(FrameGen)) FrameGen = 2;
        Fps = Math.Clamp(Fps, 1, 1000);
        if (AfterStart is not ("stay" or "minimize" or "close")) AfterStart = "stay";

        // The built-in list in its order; what was saved keeps its value and whether it is on.
        var merged = BuiltInDefaults();
        foreach (var d in merged)
            if (Defaults.FirstOrDefault(x => x.Name.Equals(d.Name, StringComparison.OrdinalIgnoreCase)) is { } saved)
            {
                d.Value = saved.Value;
                d.On = saved.On;
            }
        Defaults = merged;
    }

    private static string Whole(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return "";
        try
        {
            return Path.GetFullPath(path.Trim().Trim('"'));
        }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return path;
        }
    }

    /// <summary>
    /// The folder that holds the game, the repository and the test home: the nearest one above
    /// this program with <c>GTA6.Xbox</c> or <c>third-party\VIctory-NVIDIA</c> in it.
    /// </summary>
    public static string FindRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
            if (Directory.Exists(Path.Combine(dir.FullName, "GTA6.Xbox")) || Directory.Exists(Path.Combine(dir.FullName, "third-party", "VIctory-NVIDIA")))
                return dir.FullName;
        return @"A:\GTA VI";
    }

    /// <summary>Set when the file was unreadable: nothing is written over it until the user agreed.</summary>
    [JsonIgnore]
    public bool KeepFileAsItIs { get; set; }

    public void Save()
    {
        if (FilePath.Length == 0 || KeepFileAsItIs) return;
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        string temp = FilePath + ".new";
        File.WriteAllText(temp, JsonSerializer.Serialize(this, Json));
        File.Move(temp, FilePath, true);
    }

    [JsonIgnore]
    public string VictoryExePath => string.IsNullOrWhiteSpace(VictoryExe) ? Path.Combine(Repository, "target", "release", "victory.exe") : VictoryExe;

    [JsonIgnore]
    public string GameDir => Path.GetDirectoryName(GameExe) ?? "";

    [JsonIgnore]
    public string LogsDir => Path.Combine(Home, "logs");

    /// <summary>The modded copy VIper writes beside the game: the same name ending in <c>.viper</c>.</summary>
    [JsonIgnore]
    public string ModdedCopy => Path.Combine(GameDir, Path.GetFileNameWithoutExtension(GameExe) + ".viper");

    /// <summary>The free list as NAME=VALUE items, and the lines that are not that.</summary>
    public (List<string> Switches, List<string> Problems) Extras()
    {
        var switches = new List<string>();
        var problems = new List<string>();
        foreach (string raw in ExtraSwitches.Split('\n'))
        {
            string line = raw.Trim();
            if (line.Length == 0 || line[0] == '#') continue;
            int eq = line.IndexOf('=');
            if (eq <= 0 || line[..eq].Any(char.IsWhiteSpace))
                problems.Add($"not NAME=VALUE: {line}");
            else
                switches.Add(line);
        }
        return (switches, problems);
    }
}
