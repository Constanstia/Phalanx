// SPDX-License-Identifier: GPL-3.0-or-later
// Phalanx Launcher. Copyright (C) 2026 the Phalanx contributors.

using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace PhalanxLauncher;

public enum RunEnd
{
    Running,
    ClosedNormally,
    Restarted,
    DeviceLost,
    Panicked,
    NoClosingLine,
    Unreadable,
}

/// <summary>One run's log: when it began, how long it went and how it ended.</summary>
public sealed record RunInfo(string File, DateTime StartedUtc, int Pid, long Size, RunEnd End, string Outcome, TimeSpan? Length, List<string> Switches)
{
    public string Name => Path.GetFileName(File);
}

/// <summary>
/// Reads the run logs <c>victory play</c> writes under <c>VICTORY_HOME\logs</c>
/// (<c>victory-nvidia-play-&lt;date&gt;-&lt;time&gt;-&lt;pid&gt;.log</c>, the stamp in UTC). Only the
/// start and the end of each file are read: the logs run to tens of megabytes.
/// </summary>
public static partial class RunLog
{
    public const string Prefix = "victory-nvidia-play-";
    private const int HeadBytes = 64 * 1024;
    private const int TailBytes = 1024 * 1024;

    [GeneratedRegex(@"^victory-nvidia-play-(\d{8})-(\d{6})-(\d+)\.log$", RegexOptions.IgnoreCase)]
    private static partial Regex NamePattern();

    [GeneratedRegex(@"^(\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2})(?:\.\d+)?Z", RegexOptions.Multiline)]
    private static partial Regex StampPattern();

    [GeneratedRegex(@"^\S+Z\s+(?:TRACE|DEBUG|INFO|WARN|ERROR)\s+")]
    private static partial Regex LinePrefix();

    [GeneratedRegex(@"--set '((?:[^']|'')*)'")]
    private static partial Regex SetPattern();

    public static List<RunInfo> Scan(string logsDir, int most = 10)
    {
        var runs = new List<RunInfo>();
        if (!Directory.Exists(logsDir)) return runs;
        var files = new DirectoryInfo(logsDir).GetFiles(Prefix + "*.log")
            .OrderByDescending(f => f.Name, StringComparer.OrdinalIgnoreCase)
            .Take(most);
        foreach (var f in files) runs.Add(Read(f));
        return runs;
    }

    public static RunInfo Read(FileInfo f)
    {
        DateTime started = f.CreationTimeUtc;
        int pid = 0;
        if (NamePattern().Match(f.Name) is { Success: true } m)
        {
            DateTime.TryParseExact(m.Groups[1].Value + m.Groups[2].Value, "yyyyMMddHHmmss", CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out started);
            int.TryParse(m.Groups[3].Value, out pid);
        }

        string head, tail;
        long size;
        try
        {
            using var stream = new FileStream(f.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            size = stream.Length;
            head = ReadPart(stream, 0, HeadBytes);
            tail = size > HeadBytes ? ReadPart(stream, Math.Max(0, size - TailBytes), TailBytes) : head;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return new RunInfo(f.FullName, started, pid, f.Exists ? f.Length : 0, RunEnd.Unreadable, "the log could not be read: " + e.Message, null, []);
        }

        // The switches of the start, from the log's first line (VICTORY_MENU_ARGS=play ... --set 'X=Y' ...).
        var switches = new List<string>();
        int args = head.IndexOf("VICTORY_MENU_ARGS=", StringComparison.Ordinal);
        if (args >= 0)
        {
            int end = head.IndexOf(" VICTORY_MENU_CONSOLE=", args, StringComparison.Ordinal);
            int line = head.IndexOf('\n', args);
            if (end < 0 || (line >= 0 && line < end)) end = line < 0 ? head.Length : line;
            foreach (Match set in SetPattern().Matches(head[args..end])) switches.Add(set.Groups[1].Value.Replace("''", "'"));
        }

        DateTime? first = Stamp(StampPattern().Match(head));
        DateTime? last = null;
        foreach (Match stamp in StampPattern().Matches(tail)) last = Stamp(stamp) ?? last;
        TimeSpan? length = last is { } l ? l - (first ?? started) : null;
        if (length < TimeSpan.Zero) length = null;

        var (end2, outcome) = Classify(tail, pid, started);
        return new RunInfo(f.FullName, started, pid, size, end2, outcome, length, switches);
    }

    private static (RunEnd, string) Classify(string tail, int pid, DateTime startedUtc)
    {
        static bool Has(string text, string what) => text.Contains(what, StringComparison.OrdinalIgnoreCase);

        if (Has(tail, "device removed") || Has(tail, "device was removed") || Has(tail, "device lost"))
            return (RunEnd.DeviceLost, "device lost: " + LineWith(tail, ["device removed", "device was removed", "device lost"]));
        if (Has(tail, "panicked at"))
            return (RunEnd.Panicked, "stopped by an error in the layer: " + LineWith(tail, ["panicked at"]));
        if (Has(tail, "settings menu: restarting"))
            return (RunEnd.Restarted, "restarted from the F1 menu");
        if (Has(tail, "window closed: suspending the title"))
            return (RunEnd.ClosedNormally, "closed normally (the window was closed)");
        if (Has(tail, "title suspended; ending the title"))
            return (RunEnd.ClosedNormally, "closed normally (the title ended)");
        if (StillRunning(pid, startedUtc))
            return (RunEnd.Running, "running now");
        return (RunEnd.NoClosingLine, "stopped without a closing line (a crash, or the process was ended)");
    }

    /// <summary>The last line of <paramref name="text"/> with one of <paramref name="words"/> in it, shortened.</summary>
    private static string LineWith(string text, string[] words)
    {
        int at = -1;
        foreach (string w in words) at = Math.Max(at, text.LastIndexOf(w, StringComparison.OrdinalIgnoreCase));
        if (at < 0) return "";
        int from = text.LastIndexOf('\n', at) + 1;
        int to = text.IndexOf('\n', at);
        string line = text[from..(to < 0 ? text.Length : to)].Trim();
        // Without the time and the level, which the list already shows.
        line = LinePrefix().Replace(line, "");
        return line.Length > 220 ? line[..220] + "..." : line;
    }

    private static bool StillRunning(int pid, DateTime startedUtc)
    {
        if (pid <= 0) return false;
        try
        {
            using var p = Process.GetProcessById(pid);
            // The same number may have gone to another program since: it must be a victory that
            // began no later than its log.
            return p.ProcessName.Contains("victory", StringComparison.OrdinalIgnoreCase)
                && p.StartTime.ToUniversalTime() <= startedUtc.AddMinutes(1);
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return false;
        }
    }

    private static DateTime? Stamp(Match m) =>
        m.Success && DateTime.TryParseExact(m.Groups[1].Value, "yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var t)
            ? t
            : null;

    private static string ReadPart(FileStream stream, long from, int most)
    {
        stream.Position = from;
        var bytes = new byte[(int)Math.Min(most, stream.Length - from)];
        int read = 0;
        while (read < bytes.Length)
        {
            int n = stream.Read(bytes, read, bytes.Length - read);
            if (n == 0) break;
            read += n;
        }
        return Encoding.UTF8.GetString(bytes, 0, read);
    }

    /// <summary>The last lines of a log, each cut to a readable width.</summary>
    public static string LastLines(string file, int lines = 60, int width = 400)
    {
        try
        {
            using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            string tail = ReadPart(stream, Math.Max(0, stream.Length - 256 * 1024), 256 * 1024);
            var all = tail.Split('\n');
            return string.Join("\r\n", all.Skip(Math.Max(0, all.Length - lines - 1))
                .Select(l => l.TrimEnd('\r'))
                .Select(l => l.Length > width ? l[..width] + " ..." : l));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return "The log could not be read: " + e.Message;
        }
    }

    public static string Describe(TimeSpan? length) => length switch
    {
        null => "",
        { TotalHours: >= 1 } t => $"{(int)t.TotalHours} h {t.Minutes} min",
        { TotalMinutes: >= 1 } t => $"{(int)t.TotalMinutes} min {t.Seconds} s",
        { } t => $"{t.Seconds} s",
    };
}
