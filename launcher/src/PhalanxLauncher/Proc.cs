// SPDX-License-Identifier: GPL-3.0-or-later
// Phalanx Launcher. Copyright (C) 2026 the Phalanx contributors.

using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace PhalanxLauncher;

/// <summary>Runs command-line programs (git, cargo, VIper's patch step) without a window, line by line.</summary>
public static class Proc
{
    public sealed record Result(int ExitCode, string Output)
    {
        public bool Ok => ExitCode == 0;
        public string FirstLine => Output.Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.Length > 0) ?? "";
    }

    /// <summary>
    /// Runs <paramref name="file"/> and waits for it. Each line it writes (either stream) goes to
    /// <paramref name="onLine"/>, from a worker thread. Cancelling ends it and what it started.
    /// </summary>
    public static async Task<Result> Run(string file, IEnumerable<string> arguments, string workingDirectory,
        Action<string>? onLine = null, CancellationToken cancel = default, IDictionary<string, string?>? environment = null)
    {
        var info = new ProcessStartInfo(file)
        {
            WorkingDirectory = workingDirectory,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (string a in arguments) info.ArgumentList.Add(a);
        if (environment is not null)
            foreach (var (name, value) in environment)
            {
                if (value is null) info.Environment.Remove(name);
                else info.Environment[name] = value;
            }

        var all = new StringBuilder();
        using var process = new Process { StartInfo = info };
        void Line(string? line)
        {
            if (line is null) return;
            lock (all) all.Append(line).Append('\n');
            onLine?.Invoke(line);
        }
        process.OutputDataReceived += (_, e) => Line(e.Data);
        process.ErrorDataReceived += (_, e) => Line(e.Data);
        try
        {
            process.Start();
        }
        catch (System.ComponentModel.Win32Exception e)
        {
            return new Result(-1, $"could not start {file}: {e.Message}");
        }
        process.StandardInput.Close();
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        try
        {
            await process.WaitForExitAsync(cancel);
        }
        catch (OperationCanceledException)
        {
            try { process.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
            await process.WaitForExitAsync(CancellationToken.None);
            lock (all) return new Result(-2, all + "stopped\n");
        }
        lock (all) return new Result(process.ExitCode, all.ToString());
    }

    /// <summary>The full path of a program: as given if it has a folder, else looked for in PATH, else in <paramref name="otherPlaces"/>.</summary>
    public static string? Find(string name, params string[] otherPlaces)
    {
        if (name.Contains('\\') || name.Contains('/')) return File.Exists(name) ? name : null;
        foreach (string dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            try
            {
                string candidate = Path.Combine(dir.Trim('"'), name);
                if (File.Exists(candidate)) return candidate;
            }
            catch (ArgumentException)
            {
            }
        }
        return otherPlaces.FirstOrDefault(File.Exists);
    }

    public static string? Git() => Find("git.exe",
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Git", "cmd", "git.exe"),
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Git", "cmd", "git.exe"));

    public static string? Cargo() => Find("cargo.exe",
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".cargo", "bin", "cargo.exe"));

    /// <summary>The running programs whose name has "victory" in it: the game, under any build of the layer.</summary>
    public static List<(int Pid, string Name)> RunningGames()
    {
        var found = new List<(int, string)>();
        foreach (var p in Process.GetProcesses())
        {
            try
            {
                if (p.ProcessName.Contains("victory", StringComparison.OrdinalIgnoreCase)) found.Add((p.Id, p.ProcessName));
            }
            catch (InvalidOperationException)
            {
            }
            finally
            {
                p.Dispose();
            }
        }
        return found;
    }

    // BY_HANDLE_FILE_INFORMATION: thirteen 32-bit fields, the three times as two each.
    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    private struct FileInformation
    {
        public uint Attributes;
        public uint CreationLow, CreationHigh, AccessLow, AccessHigh, WriteLow, WriteHigh;
        public uint VolumeSerialNumber, FileSizeHigh, FileSizeLow, NumberOfLinks, FileIndexHigh, FileIndexLow;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetFileInformationByHandle(Microsoft.Win32.SafeHandles.SafeFileHandle file, out FileInformation information);

    /// <summary>How many names a file has (its hard links). 1 when it cannot be asked.</summary>
    public static int LinkCount(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            return GetFileInformationByHandle(stream.SafeFileHandle, out var info) ? (int)info.NumberOfLinks : 1;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return 1;
        }
    }

    [DllImport("kernel32.dll")]
    private static extern bool AttachConsole(int processId);

    /// <summary>For the command-line uses of this window program: write into the console it was started from.</summary>
    public static void UseParentConsole()
    {
        // With the output already going to a file or a pipe there is nothing to do.
        try
        {
            if (Console.IsOutputRedirected) return;
        }
        catch (IOException)
        {
        }
        if (AttachConsole(-1))
        {
            Console.SetOut(new StreamWriter(Console.OpenStandardOutput()) { AutoFlush = true });
            Console.SetError(new StreamWriter(Console.OpenStandardError()) { AutoFlush = true });
        }
    }
}
