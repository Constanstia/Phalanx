// SPDX-License-Identifier: GPL-3.0-or-later
// Phalanx Launcher. Copyright (C) 2026 the Phalanx contributors.

using System.Text;

namespace PhalanxLauncher;

/// <summary>One VIper mod in the game's <c>mods</c> folder.</summary>
public sealed record ModEntry(string Stem, bool On, string File, long Size, DateTime ModifiedUtc, string? Settings, string? Page, string? Log, string Note);

/// <summary>
/// The game's <c>mods</c> folder as VIper reads it. VIper (https://github.com/viper-community/viper)
/// links every <c>*.dll</c> there into a copy of the game's executable, <c>&lt;game&gt;.viper</c>,
/// with each mod's settings (<c>&lt;name&gt;.toml</c>) embedded. Nothing of VIper's is copied here:
/// this lists the files, switches a mod off and on the way VIper's own launcher does (the file
/// becomes <c>&lt;name&gt;.dll.disabled</c>), and runs VIper's own <c>viper patch</c> to link them.
/// </summary>
public static class Mods
{
    public const string OffSuffix = ".disabled";

    public static string Folder(Settings s) => Path.Combine(s.GameDir, "mods");

    public static List<ModEntry> Scan(Settings s)
    {
        var mods = new List<ModEntry>();
        string folder = Folder(s);
        if (!Directory.Exists(folder)) return mods;
        var files = new DirectoryInfo(folder).GetFiles();
        var logs = files.Where(f => f.Extension.Equals(".log", StringComparison.OrdinalIgnoreCase)).ToList();

        foreach (var f in files.OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase))
        {
            if (f.Name.StartsWith('.')) continue; // VIper's own notes
            bool on = f.Name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase);
            bool off = f.Name.EndsWith(".dll" + OffSuffix, StringComparison.OrdinalIgnoreCase);
            if (!on && !off) continue;
            string stem = on ? f.Name[..^4] : f.Name[..^(4 + OffSuffix.Length)];
            string? Beside(string ending) => files.FirstOrDefault(x => x.Name.Equals(stem + ending, StringComparison.OrdinalIgnoreCase))?.FullName;
            // A mod logs under its package name, which has - where the file name has _.
            string plain = stem.Replace('-', '_');
            string? log = logs.FirstOrDefault(l => Path.GetFileNameWithoutExtension(l.Name).Replace('-', '_').Equals(plain, StringComparison.OrdinalIgnoreCase))?.FullName;
            string note = "";
            if (off && files.Any(x => x.Name.Equals(stem + ".dll", StringComparison.OrdinalIgnoreCase)))
                note = "also there switched on: this switched-off file is an older copy";
            mods.Add(new ModEntry(stem, on, f.FullName, f.Length, f.LastWriteTimeUtc, Beside(".toml"), Beside(".ui.html"), log, note));
        }
        return mods;
    }

    /// <summary>Switches a mod on or off by renaming its DLL. Returns what went wrong, or null.</summary>
    public static string? Switch(ModEntry mod, bool on)
    {
        if (mod.On == on) return null;
        string folder = Path.GetDirectoryName(mod.File)!;
        string target = Path.Combine(folder, on ? mod.Stem + ".dll" : mod.Stem + ".dll" + OffSuffix);
        if (File.Exists(target)) return $"{Path.GetFileName(target)} is already there: remove one of the two first.";
        try
        {
            File.Move(mod.File, target);
            return null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return $"could not rename {Path.GetFileName(mod.File)}: {e.Message}";
        }
    }

    /// <summary>What the link step would take in now: the switched-on DLLs and the settings beside them.</summary>
    public static string Fingerprint(Settings s)
    {
        var text = new StringBuilder();
        foreach (var m in Scan(s).Where(m => m.On))
        {
            text.Append($"{m.Stem}|{m.Size}|{m.ModifiedUtc.Ticks}");
            if (m.Settings is { } toml && File.Exists(toml))
            {
                var t = new FileInfo(toml);
                text.Append($"|{t.Length}|{t.LastWriteTimeUtc.Ticks}");
            }
            text.Append(';');
        }
        return text.ToString();
    }

    public enum CopyState
    {
        Missing,
        Current,
        Stale,
        Unknown,
    }

    /// <summary>Whether the modded copy beside the game matches the mods folder as it is now.</summary>
    public static (CopyState State, string Text) Copy(Settings s)
    {
        string copy = s.ModdedCopy;
        if (!File.Exists(copy)) return (CopyState.Missing, $"There is no modded copy yet ({Path.GetFileName(copy)}).");
        var made = File.GetLastWriteTime(copy);
        string when = $"{Path.GetFileName(copy)}, made {made:d MMM HH:mm}";
        var on = Scan(s).Where(m => m.On).ToList();
        var newer = on.Where(m => m.ModifiedUtc > made.ToUniversalTime()
                || (m.Settings is { } t && File.GetLastWriteTimeUtc(t) > made.ToUniversalTime()))
            .Select(m => m.Stem).ToList();
        if (newer.Count > 0) return (CopyState.Stale, $"{when}: older than {string.Join(", ", newer)}. Link the mods again.");
        if (s.LinkedMods.Length > 0)
            return s.LinkedMods == Fingerprint(s)
                ? (CopyState.Current, $"{when}: the mods switched on now are the ones linked into it.")
                : (CopyState.Stale, $"{when}: the mods were changed since this launcher linked them. Link the mods again.");
        return (CopyState.Unknown, $"{when}, not by this launcher. If mods were switched since, link them again.");
    }

    /// <summary>
    /// VIper's own link step: <c>viper patch &lt;game.exe&gt;</c> makes <c>&lt;game&gt;.viper</c> again
    /// from the mods folder and starts nothing.
    /// </summary>
    public static async Task<bool> Link(Settings s, Action<string> say, CancellationToken cancel = default)
    {
        if (string.IsNullOrWhiteSpace(s.ViperExe) || !File.Exists(s.ViperExe))
        {
            say($"VIper's program is not set or not there ({s.ViperExe}): name viper.exe on the Paths tab.");
            return false;
        }
        if (!File.Exists(s.GameExe))
        {
            say($"The game's executable is not there: {s.GameExe}");
            return false;
        }
        DateTime? before = File.Exists(s.ModdedCopy) ? File.GetLastWriteTimeUtc(s.ModdedCopy) : null;
        say($"> \"{s.ViperExe}\" patch \"{s.GameExe}\"");
        var done = await Proc.Run(s.ViperExe, ["patch", s.GameExe], s.GameDir, say, cancel);
        if (!done.Ok)
        {
            say($"VIper's link step ended with {done.ExitCode}. The modded copy was not made again.");
            return false;
        }
        if (!File.Exists(s.ModdedCopy))
        {
            say($"VIper ended without an error, but there is no {s.ModdedCopy}.");
            return false;
        }
        DateTime after = File.GetLastWriteTimeUtc(s.ModdedCopy);
        say(before == after
            ? "The modded copy was already up to date: VIper left it as it was."
            : $"The modded copy was made again: {s.ModdedCopy}");
        s.LinkedMods = Fingerprint(s);
        return true;
    }

    /// <summary>Copies a mod's DLL into the mods folder, with the settings and page beside it. Returns what went wrong, or null.</summary>
    public static string? Add(Settings s, string dll, bool replace)
    {
        string folder = Folder(s);
        string stem = Path.GetFileNameWithoutExtension(dll);
        try
        {
            Directory.CreateDirectory(folder);
            foreach (string ending in new[] { ".dll", ".toml", ".ui.html" })
            {
                string from = Path.Combine(Path.GetDirectoryName(dll)!, stem + ending);
                if (!File.Exists(from)) continue;
                string to = Path.Combine(folder, stem + ending);
                if (File.Exists(to) && !replace) return $"{Path.GetFileName(to)} is already in the mods folder.";
                File.Copy(from, to, true);
            }
            return null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return e.Message;
        }
    }
}
