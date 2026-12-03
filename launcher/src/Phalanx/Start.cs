// SPDX-License-Identifier: GPL-3.0-or-later
// Phalanx. Copyright (C) 2026 the Phalanx contributors.

using System.Diagnostics;

namespace Phalanx;

/// <summary>A start of the engine: its arguments and environment.</summary>
public sealed class Start
{
    public string Program { get; init; } = "";
    public List<string> Arguments { get; } = new();
    public Dictionary<string, string> Environment { get; } = new(StringComparer.OrdinalIgnoreCase);
    public List<string> Errors { get; } = new();

    /// <summary>The switches Phalanx plays with (Play-Phalanx-Release.ps1 and the hand-off notes say why).</summary>
    public static readonly string[] Defaults =
    [
        "VICTORY_PROMPTS=gamepad",
        "VICTORY_AMBIENT=0.4", "VICTORY_AMBIENT_FLOOR=0.02", "VICTORY_AMBIENT_REFLECT=1",
        "VICTORY_AMBIENT_REFLECT_IN=CS_TemporalResolve2_Opaque,CS_TemporalResolve1_Alpha",
        "VICTORY_LDS_WRITE_ONLY_OK=1",
        "VICTORY_TEXTURE_FIRST_UPLOAD_MB=0", "VICTORY_TEXTURE_ROOM_PERCENT=92",
        "VICTORY_CARD_ROOM_FOR_TARGETS_MB=1536", "VICTORY_FACE_HEADROOM_MB=0",
        "VICTORY_PORT_CONSTANTS=0", "VICTORY_ALIAS_TARGETS=0",
        // No VICTORY_SAMPLED_EVICT=1 (2026-12-02): sun shadows flickered once it started letting go
        // on a full card; the engine's own default (off) stands.
        "VICTORY_DYNAMIC_SLOTS=393216", "VICTORY_CHARACTER_WAIT=1",
        // Set 1 + 2 build (2026-12-02): big textures one level smaller, best-fit placement.
        "VICTORY_TEXTURE_QUALITY=high", "VICTORY_TEX_COMPACT=1",
    ];

    /// <summary>More worker threads, for processors of 24 threads and more.</summary>
    public static readonly string[] ManyThreads = ["VICTORY_LAND_THREADS=8", "VICTORY_THIN_THREADS=12", "VICTORY_UNDER_THREADS=8"];

    /// <summary>Upstream's speed switches of 2026-11-30, switched off: an empty value takes a default away.</summary>
    public static readonly string[] NewerSpeedOff =
    [
        "VICTORY_CARD_ALL=", "VICTORY_CARD_CPU_FILE=", "VICTORY_COMPILE_MEMORY=", "VICTORY_LAZY_COMPARE_MB=",
        "VICTORY_LAZY_NARROW=", "VICTORY_QUIET_WAITS=", "VICTORY_TABLE_SAME=0", "VICTORY_TEXTURE_SOFT_MB=",
        "VICTORY_UAV_FOLD=", "VICTORY_UNIFIED_BACK=", "VICTORY_WAIT_SHARE=", "VICTORY_WC_NO_BACK_MIN_BYTES=",
        "VICTORY_WC_NO_BACK_PC=", "VICTORY_WC_PIECES=",
    ];

    /// <summary>Every switch of a start, the user's own lines last (a name given there wins).</summary>
    public static List<string> Switches(Settings s, int processors, List<string> errors)
    {
        var extra = new List<string>();
        foreach (string raw in s.ExtraSwitches.Split('\n'))
        {
            string line = raw.Trim();
            if (line.Length == 0) continue;
            if (line.IndexOf('=') <= 0 || !line.StartsWith("VICTORY_", StringComparison.OrdinalIgnoreCase))
                errors.Add($"Not a switch (VICTORY_NAME=VALUE): {line}");
            else extra.Add(line);
        }
        static string Name(string sw) => sw[..sw.IndexOf('=')];
        var all = new List<string>(Defaults);
        if (processors >= 24) all.AddRange(ManyThreads);
        if (!s.NewerSpeedSwitches) all.AddRange(NewerSpeedOff);
        all.RemoveAll(d => extra.Any(e => Name(e).Equals(Name(d), StringComparison.OrdinalIgnoreCase)));
        all.AddRange(extra);
        return all;
    }

    private static Start Common(Settings s, string engine, int processors, out List<string> switches)
    {
        var start = new Start { Program = engine };
        if (s.GameExe.Trim().Length == 0) start.Errors.Add("Choose the game's exe first.");
        else if (!File.Exists(s.GameExe)) start.Errors.Add($"The game's exe is not there: {s.GameExe}");
        switches = Switches(s, processors, start.Errors);
        start.Environment["VICTORY_HOME"] = s.Home;
        if (s.DlssFolder.Trim().Length > 0) start.Environment["VICTORY_STREAMLINE_DIR"] = s.DlssFolder.Trim();
        return start;
    }

    /// <summary>Playing: <c>engine play &lt;game&gt; ...</c>.</summary>
    public static Start Play(Settings s, string engine, int processors)
    {
        var start = Common(s, engine, processors, out var switches);
        start.Arguments.AddRange(["play", s.GameExe]);
        if (s.Profile == "series-s") start.Arguments.Add("--series-s");
        else start.Arguments.AddRange(["--res", "1440"]);
        start.Arguments.AddRange(["--dlss", s.Dlss, "--fps", s.Fps.ToString()]);
        if (s.PrebuildAtStart) start.Arguments.Add("--preload");
        if (s.FrameGen >= 2) start.Arguments.AddRange(["--framegen", s.FrameGen.ToString()]);
        foreach (string sw in switches) start.Arguments.AddRange(["--set", sw]);
        return start;
    }

    /// <summary>
    /// Prebuilding without playing: <c>engine preload &lt;game folder&gt;</c>, with the switches in
    /// its environment as a start has them (the shader cache is kept by them).
    /// </summary>
    public static Start Prebuild(Settings s, string engine, int processors)
    {
        var start = Common(s, engine, processors, out var switches);
        start.Arguments.AddRange(["preload", Path.GetDirectoryName(s.GameExe) ?? ""]);
        foreach (string sw in switches)
        {
            int eq = sw.IndexOf('=');
            start.Environment[sw[..eq]] = sw[(eq + 1)..];
        }
        return start;
    }

    /// <summary>Where the engine's <c>get-dlss</c> puts NVIDIA's files, and where <c>play</c> then finds them.</summary>
    public static string FetchedDlss(Settings s) => Path.Combine(s.Home, "nvidia-sdk", "Streamline", "bin", "x64");

    /// <summary>DLSS or frame generation is chosen and NVIDIA's files are in neither folder the engine looks in.</summary>
    public static bool NeedsDlssFiles(Settings s)
    {
        static bool Has(string dir) => dir.Length > 0 && File.Exists(Path.Combine(dir, "sl.interposer.dll"));
        return (s.Dlss != "off" || s.FrameGen >= 2) && !Has(s.DlssFolder.Trim()) && !Has(FetchedDlss(s));
    }

    /// <summary>Fetching NVIDIA's files: <c>engine get-dlss</c>, into the data folder.</summary>
    public static Start GetDlss(Settings s, string engine)
    {
        var start = new Start { Program = engine };
        start.Arguments.Add("get-dlss");
        start.Environment["VICTORY_HOME"] = s.Home;
        return start;
    }

    public ProcessStartInfo Info()
    {
        // The engine is a console program: it gets a window of its own that shows what it is doing.
        var info = new ProcessStartInfo(Program) { WorkingDirectory = Path.GetDirectoryName(Program) ?? "", UseShellExecute = false };
        foreach (string a in Arguments) info.ArgumentList.Add(a);
        foreach (var (name, value) in Environment) info.Environment[name] = value;
        return info;
    }

    public string AsText() =>
        string.Join("\r\n", Environment.Select(e => $"{e.Key}={e.Value}")) + "\r\n" + Program + "\r\n" + string.Join("\r\n", Arguments) + "\r\n";

    /// <summary>The self-check (<c>Phalanx.exe --print</c> runs it): throws on a wrong start.</summary>
    public static void Check()
    {
        static void Must(bool what, string name) { if (!what) throw new InvalidOperationException("self-check: " + name); }
        var s = new Settings { GameExe = @"C:\nowhere\game.exe", ExtraSwitches = "VICTORY_AMBIENT=0.9\r\nnonsense\r\nVICTORY_MESH_COUNTS=1" };
        var play = Play(s, "engine.exe", 32);
        Must(play.Errors.Count == 2, "a missing game and a line that is no switch are both said");
        Must(play.Arguments.Take(3).SequenceEqual(["play", s.GameExe, "--series-s"]), "play <game> --series-s");
        Must(play.Arguments.Contains("--preload") && !play.Arguments.Contains("--framegen"), "at first prebuild is on and frame generation off");
        s.FrameGen = 2;
        var twice = Play(s, "engine.exe", 32).Arguments;
        Must(twice.IndexOf("--framegen") is var fg and >= 0 && twice[fg + 1] == "2", "frame generation 2x when chosen");
        Must(play.Arguments.Count(a => a.StartsWith("VICTORY_AMBIENT=")) == 1 && play.Arguments.Contains("VICTORY_AMBIENT=0.9"), "the user's line wins");
        Must(play.Arguments.Contains("VICTORY_WC_PIECES=") && play.Arguments.Contains("VICTORY_THIN_THREADS=12"), "newer speed off, many threads");
        Must(!Play(s, "engine.exe", 8).Arguments.Contains("VICTORY_THIN_THREADS=12"), "few threads on a small processor");
        var pre = Prebuild(s, "engine.exe", 32);
        Must(pre.Arguments.SequenceEqual(["preload", @"C:\nowhere"]), "preload <game folder>");
        int sets = play.Arguments.Count(a => a == "--set");
        Must(pre.Environment.Count == sets + 1 && pre.Environment["VICTORY_WC_PIECES"] == "" && pre.Environment["VICTORY_MESH_COUNTS"] == "1",
            "a prebuild has every switch of a start in its environment");
        s.DataFolder = @"C:\nowhere\home";
        Must(NeedsDlssFiles(s) && GetDlss(s, "engine.exe").Environment["VICTORY_HOME"] == s.Home, "no files yet: they are fetched into the data folder");
        s.Dlss = "off";
        Must(NeedsDlssFiles(s), "frame generation alone needs them too");
        s.NewerSpeedSwitches = true; s.FrameGen = 0;
        Must(!NeedsDlssFiles(s), "nothing is fetched with DLSS and frame generation off"); s.PrebuildAtStart = false; s.Profile = "series-x";
        var bare = Play(s, "engine.exe", 32);
        Must(!bare.Arguments.Contains("VICTORY_WC_PIECES=") && !bare.Arguments.Contains("--framegen") && !bare.Arguments.Contains("--preload")
            && !bare.Arguments.Contains("--series-s"), "what is switched off is left out");
    }
}
