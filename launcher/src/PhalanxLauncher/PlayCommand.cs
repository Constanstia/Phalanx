// SPDX-License-Identifier: GPL-3.0-or-later
// Phalanx Launcher. Copyright (C) 2026 the Phalanx contributors.

using System.Diagnostics;
using System.Text;

namespace PhalanxLauncher;

/// <summary>
/// The start of the game: <c>victory.exe play ...</c> with its arguments and environment, made
/// the way <c>play-nvidia-test.ps1</c> makes it.
/// </summary>
public sealed class PlayCommand
{
    public string Program { get; init; } = "";
    public List<string> Arguments { get; } = new();
    /// <summary>Variables to set (a value) or to take out of the child's environment (null).</summary>
    public Dictionary<string, string?> Environment { get; } = new(StringComparer.OrdinalIgnoreCase);
    public string WorkingDirectory { get; init; } = "";
    /// <summary>What stops the start.</summary>
    public List<string> Errors { get; } = new();
    /// <summary>What the user should know, without stopping the start.</summary>
    public List<string> Notes { get; } = new();

    public static PlayCommand Build(Settings s, bool preload)
    {
        string program = s.VictoryExePath;
        string game = s.Modded ? s.ModdedCopy : s.GameExe;
        var c = new PlayCommand
        {
            Program = program,
            WorkingDirectory = Path.GetDirectoryName(program) ?? "",
        };

        if (!File.Exists(program)) c.Errors.Add($"not built yet: {program}");
        if (!File.Exists(s.GameExe)) c.Errors.Add($"the game's executable is not there: {s.GameExe}");
        if (s.Modded && !File.Exists(game)) c.Errors.Add($"there is no modded copy yet ({game}): link the mods on the Mods tab first");

        // Its own cache, settings, saves and logs.
        c.Environment["VICTORY_HOME"] = s.Home;
        if (!Directory.Exists(s.Home)) c.Notes.Add($"the home folder does not exist yet and will be made: {s.Home}");
        // NVIDIA's DLSS files.
        if (!string.IsNullOrWhiteSpace(s.StreamlineDir))
        {
            c.Environment["VICTORY_STREAMLINE_DIR"] = s.StreamlineDir;
            if (!Directory.Exists(s.StreamlineDir) && (s.Dlss != "off" || s.FrameGen >= 2))
                c.Notes.Add($"NVIDIA's Streamline folder is not there, DLSS and frame generation need it: {s.StreamlineDir}");
        }
        // A modded copy is not the retail file by its hash; this lets the DLSS path be patched into it.
        c.Environment["VICTORY_ALLOW_MODDED"] = s.Modded ? "1" : null;

        c.Arguments.Add("play");
        c.Arguments.Add(game);
        if (s.Profile == "series-s") c.Arguments.Add("--series-s");
        else c.Arguments.AddRange(["--res", s.Resolution]);
        c.Arguments.AddRange(["--dlss", s.Dlss, "--fps", s.Fps.ToString()]);
        if (preload) c.Arguments.Add("--preload");
        if (s.FrameGen >= 2) c.Arguments.AddRange(["--framegen", s.FrameGen.ToString()]);

        var (extras, problems) = s.Extras();
        c.Errors.AddRange(problems.Select(p => "extra switches: " + p));
        static string Name(string sw) => sw[..sw.IndexOf('=')];

        bool rayTracing = s.RayTracing || s.Research;
        if (s.Research && !extras.Any(e => Name(e).Equals("VICTORY_BVH_SIZE_COPY", StringComparison.OrdinalIgnoreCase)))
            extras.Add("VICTORY_BVH_SIZE_COPY=1");
        if (rayTracing) c.Arguments.AddRange(["--set", "VICTORY_BVH_BUILDER=1"]);

        // The defaults first, each only while the free list does not name it: a name given there wins.
        foreach (var d in s.Defaults.Where(d => d.On))
            if (!extras.Any(e => Name(e).Equals(d.Name, StringComparison.OrdinalIgnoreCase)))
                c.Arguments.AddRange(["--set", $"{d.Name}={d.Value}"]);
        foreach (string e in extras) c.Arguments.AddRange(["--set", e]);

        if (s.Modded && File.Exists(program) && !BuildKnows(program, "VICTORY_ALLOW_MODDED"))
            c.Notes.Add("this victory.exe does not know VICTORY_ALLOW_MODDED: it will start the modded copy, but may leave the game's own upscaling in place of DLSS. A build of the current Phalanx source knows it.");
        if (s.Profile == "series-s" && s.Dlss == "dlaa")
            c.Notes.Add("DLAA on Series S is run as quality: the game stops at DLAA's scene size.");
        if (rayTracing && !preload)
            c.Notes.Add("the first start with ray tracing needs a preload: the shaders are translated differently with it.");
        return c;
    }

    private static readonly Dictionary<string, bool> Known = new();

    /// <summary>Whether <paramref name="exe"/> has <paramref name="word"/> in it as plain text (a switch it reads).</summary>
    public static bool BuildKnows(string exe, string word)
    {
        try
        {
            var info = new FileInfo(exe);
            string key = $"{exe}|{info.Length}|{info.LastWriteTimeUtc.Ticks}|{word}";
            lock (Known)
                if (Known.TryGetValue(key, out bool known))
                    return known;
            // Opened so that nothing else is kept from writing or replacing the file meanwhile (a build).
            byte[] bytes;
            using (var stream = new FileStream(exe, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                bytes = new byte[stream.Length];
                stream.ReadExactly(bytes);
            }
            bool found = bytes.AsSpan().IndexOf(Encoding.ASCII.GetBytes(word)) >= 0;
            lock (Known) Known[key] = found;
            return found;
        }
        catch (IOException)
        {
            return true; // not readable right now: say nothing of it
        }
        catch (UnauthorizedAccessException)
        {
            return true;
        }
    }

    public ProcessStartInfo StartInfo()
    {
        var info = new ProcessStartInfo(Program)
        {
            WorkingDirectory = WorkingDirectory,
            // A console program: it gets a console window of its own, as from a double click.
            UseShellExecute = false,
            CreateNoWindow = false,
        };
        foreach (string a in Arguments) info.ArgumentList.Add(a);
        foreach (var (name, value) in Environment)
        {
            if (value is null) info.Environment.Remove(name);
            else info.Environment[name] = value;
        }
        return info;
    }

    /// <summary>The same start as lines to paste into PowerShell.</summary>
    public string AsPowerShell()
    {
        var text = new StringBuilder();
        foreach (var (name, value) in Environment)
            if (value is not null)
                text.Append($"$env:{name} = {Quote(value)}\r\n");
        text.Append("& ").Append(Quote(Program));
        foreach (string a in Arguments) text.Append(' ').Append(Plain(a) ? a : Quote(a));
        return text.ToString();
    }

    private static bool Plain(string a) => a.Length > 0 && a.All(ch => char.IsAsciiLetterOrDigit(ch) || ch is '-' or '_' or '.' or '=' or ':' or '\\' or '/');

    private static string Quote(string a) => "'" + a.Replace("'", "''") + "'";
}
