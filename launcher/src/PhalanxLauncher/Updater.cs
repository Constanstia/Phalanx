// SPDX-License-Identifier: GPL-3.0-or-later
// Phalanx Launcher. Copyright (C) 2026 the Phalanx contributors.

using System.Diagnostics;
using System.Security.Cryptography;

namespace PhalanxLauncher;

/// <summary>
/// Updates: takes the Phalanx branch into the local repository (a fast-forward only, never a
/// merge of two lines of work), then makes <c>victory.exe</c> again with cargo. The exe in use
/// is renamed inside its folder before the build, so the new one never writes over it.
///
/// The trap this is written around: <c>target\release\victory.exe</c> is a hard link to the
/// file the linker writes (<c>target\release\deps\victory.exe</c>, or under
/// <c>target\release\build\</c> with a newer cargo): one file under two names. Renaming one
/// name keeps the link, so the linker's next write to the other name could change the renamed
/// "old" exe too. The renamed file is therefore made a file of its own before cargo runs,
/// wherever its other name is.
/// </summary>
public sealed class Updater(Settings settings, Action<string> say, Action<string>? status = null)
{
    public static readonly string[] BuildArguments = ["build", "--release", "--locked", "-p", "victory"];

    public sealed record RepoState(
        string Problem, string Branch, string Head, string ShortHead, bool Detached,
        List<string> Changed, int Untracked, string? InProgress, string? Remote)
    {
        public bool Usable => Problem.Length == 0;
        public bool Clean => Changed.Count == 0 && InProgress is null;
    }

    private string Repo => settings.Repository;
    private string? _git;

    private static readonly Dictionary<string, string?> GitEnvironment = new()
    {
        ["GIT_TERMINAL_PROMPT"] = "0",
        ["GCM_INTERACTIVE"] = "never",
        ["GIT_OPTIONAL_LOCKS"] = "0",
        ["LC_ALL"] = "C",
    };

    private Task<Proc.Result> Git(CancellationToken cancel, params string[] arguments) =>
        Proc.Run(_git!, new[] { "--no-optional-locks", "-C", Repo }.Concat(arguments), Repo, null, cancel, GitEnvironment);

    private async Task<Proc.Result> GitShown(CancellationToken cancel, params string[] arguments)
    {
        say("> git " + string.Join(' ', arguments));
        return await Proc.Run(_git!, new[] { "--no-optional-locks", "-C", Repo }.Concat(arguments), Repo, say, cancel, GitEnvironment);
    }

    /// <summary>What the repository is at. Reads only: no fetch, nothing written, no lock taken.</summary>
    public async Task<RepoState> ReadState(CancellationToken cancel = default)
    {
        RepoState Bad(string problem) => new(problem, "", "", "", false, [], 0, null, null);

        _git ??= Proc.Git();
        if (_git is null) return Bad("git was not found (not in PATH, not in Program Files\\Git)");
        if (!Directory.Exists(Repo)) return Bad($"the repository folder is not there: {Repo}");
        var top = await Git(cancel, "rev-parse", "--show-toplevel");
        if (!top.Ok) return Bad($"not a git repository: {Repo} ({top.FirstLine})");

        string branch = (await Git(cancel, "rev-parse", "--abbrev-ref", "HEAD")).FirstLine;
        string head = (await Git(cancel, "rev-parse", "HEAD")).FirstLine;
        string shortHead = (await Git(cancel, "rev-parse", "--short=7", "HEAD")).FirstLine;

        string? inProgress = null;
        string gitDir = (await Git(cancel, "rev-parse", "--absolute-git-dir")).FirstLine;
        if (gitDir.Length > 0)
        {
            bool Has(string name) => File.Exists(Path.Combine(gitDir, name)) || Directory.Exists(Path.Combine(gitDir, name));
            inProgress = Has("MERGE_HEAD") ? "a merge"
                : Has("rebase-merge") || Has("rebase-apply") ? "a rebase"
                : Has("CHERRY_PICK_HEAD") ? "a cherry-pick"
                : Has("REVERT_HEAD") ? "a revert"
                : Has("BISECT_LOG") ? "a bisect"
                : Has("index.lock") ? "another git command (index.lock is there)"
                : null;
        }

        var changed = new List<string>();
        int untracked = 0;
        var statusResult = await Git(cancel, "status", "--porcelain=v1", "--untracked-files=normal");
        if (!statusResult.Ok) return Bad("git status failed: " + statusResult.FirstLine);
        foreach (string line in statusResult.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            if (line.StartsWith("??", StringComparison.Ordinal)) untracked++;
            else if (line.Length > 3) changed.Add(line.TrimEnd());
        }

        string? remote = null;
        foreach (string line in (await Git(cancel, "remote", "-v")).Output.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = line.Split(new[] { '\t', ' ' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length >= 2 && SameRemote(parts[1], settings.RemoteUrl))
            {
                remote = parts[0];
                break;
            }
        }
        return new RepoState("", branch, head, shortHead, branch == "HEAD", changed, untracked, inProgress, remote);
    }

    /// <summary>Whether two addresses name the same repository (https or ssh form, with or without .git).</summary>
    public static bool SameRemote(string a, string b)
    {
        static string Plain(string url)
        {
            url = url.Trim().Replace('\\', '/');
            foreach (string scheme in new[] { "https://", "http://", "ssh://", "git://" })
                if (url.StartsWith(scheme, StringComparison.OrdinalIgnoreCase)) url = url[scheme.Length..];
            int at = url.IndexOf('@');
            if (at >= 0 && at < url.IndexOf('/') || (at >= 0 && !url.Contains('/'))) url = url[(at + 1)..];
            // git@github.com:owner/name
            int colon = url.IndexOf(':');
            if (colon > 1 && !url[..colon].Contains('/')) url = url[..colon] + "/" + url[(colon + 1)..];
            url = url.TrimEnd('/');
            if (url.EndsWith(".git", StringComparison.OrdinalIgnoreCase)) url = url[..^4];
            return url.TrimEnd('/').ToLowerInvariant();
        }
        return Plain(a) == Plain(b);
    }

    private void Describe(RepoState state)
    {
        say($"repository   {Repo}");
        say($"branch       {(state.Detached ? "(none: a commit is checked out by itself)" : state.Branch)} at {state.ShortHead}");
        say($"update from  {(state.Remote is null ? settings.RemoteUrl : $"{state.Remote} ({settings.RemoteUrl})")}, branch {settings.Branch}");
        if (state.InProgress is not null) say($"in progress  {state.InProgress}");
        say(state.Changed.Count == 0
            ? $"working tree no uncommitted changes{(state.Untracked > 0 ? $" ({N(state.Untracked, "file")} git does not track)" : "")}"
            : $"working tree {N(state.Changed.Count, "file")} with uncommitted changes{(state.Untracked > 0 ? $", {state.Untracked} git does not track" : "")}");
    }

    /// <summary>Asks the Phalanx branch for its newest commit and compares. Writes nothing.</summary>
    public async Task<bool> Check(CancellationToken cancel = default)
    {
        var state = await ReadState(cancel);
        if (!state.Usable)
        {
            say("Cannot check: " + state.Problem);
            return false;
        }
        Describe(state);
        string source = state.Remote ?? settings.RemoteUrl;
        var listed = await GitShown(cancel, "ls-remote", source, "refs/heads/" + settings.Branch);
        string theirs = listed.FirstLine.Split(new[] { '\t', ' ' }, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "";
        if (!listed.Ok || theirs.Length < 40)
        {
            say($"Could not read branch {settings.Branch} of {source}.");
            return false;
        }
        if (theirs == state.Head)
        {
            say($"Up to date: the Phalanx branch is at {state.ShortHead} too.");
            return true;
        }
        if ((await Git(cancel, "cat-file", "-e", theirs + "^{commit}")).Ok)
        {
            var (ahead, behind) = await AheadBehind(theirs, cancel);
            if (behind == 0)
                say($"Nothing to take: this copy has all of the Phalanx branch ({theirs[..7]}){(ahead > 0 ? $" and {N(ahead, "commit")} of its own" : "")}.");
            else
                say($"The Phalanx branch ({theirs[..7]}) has {N(behind, "commit")} this copy lacks{(ahead > 0 ? $"; this copy has {ahead} the branch lacks, so an update would not go by itself" : "")}.");
        }
        else
        {
            say($"The Phalanx branch is at {theirs[..7]}, with commits this copy has not fetched yet.");
        }
        return true;
    }

    private async Task<(int Ahead, int Behind)> AheadBehind(string theirs, CancellationToken cancel)
    {
        var counts = (await Git(cancel, "rev-list", "--left-right", "--count", "HEAD..." + theirs)).FirstLine
            .Split(new[] { '\t', ' ' }, StringSplitOptions.RemoveEmptyEntries);
        return counts.Length == 2 && int.TryParse(counts[0], out int ahead) && int.TryParse(counts[1], out int behind) ? (ahead, behind) : (-1, -1);
    }

    /// <summary>
    /// The whole update. <paramref name="pull"/>: take the Phalanx branch first (else only make
    /// the exe again). <paramref name="dryRun"/>: say every step, change nothing.
    /// </summary>
    public async Task<bool> Run(bool pull, bool dryRun, CancellationToken cancel = default)
    {
        var clock = Stopwatch.StartNew();
        string what = pull ? "update" : "rebuild";
        if (dryRun) say("(dry run: every step is said, nothing is changed)");

        var games = Proc.RunningGames();
        if (games.Count > 0)
        {
            say($"Stopped: the game is running ({string.Join(", ", games.Select(g => $"{g.Name}.exe, process {g.Pid}"))}). Close it first; nothing was changed.");
            return false;
        }

        status?.Invoke("Reading the repository...");
        var state = await ReadState(cancel);
        if (!state.Usable)
        {
            say("Stopped: " + state.Problem);
            return false;
        }
        Describe(state);

        if (pull)
        {
            if (state.InProgress is not null)
            {
                say($"Stopped: {state.InProgress} is in progress in this repository. Finish it or abort it first. Nothing was pulled.");
                return false;
            }
            if (state.Changed.Count > 0)
            {
                say($"Stopped: the working tree has uncommitted changes in {N(state.Changed.Count, "file")}. Commit them or put them aside first. Nothing was pulled.");
                foreach (string line in state.Changed.Take(12)) say("    " + line);
                if (state.Changed.Count > 12) say($"    ... and {state.Changed.Count - 12} more");
                return false;
            }
            if (state.Detached)
            {
                say("Stopped: no branch is checked out, so there is nothing to move forward. Nothing was pulled.");
                return false;
            }

            string source = state.Remote ?? settings.RemoteUrl;
            string theirs;
            status?.Invoke("Asking the Phalanx branch...");
            if (dryRun)
            {
                var listed = await GitShown(cancel, "ls-remote", source, "refs/heads/" + settings.Branch);
                theirs = listed.FirstLine.Split(new[] { '\t', ' ' }, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "";
                if (!listed.Ok || theirs.Length < 40)
                {
                    say($"Stopped: could not read branch {settings.Branch} of {source}.");
                    return false;
                }
            }
            else
            {
                var fetched = await GitShown(cancel, "fetch", "--no-tags", source, settings.Branch);
                if (!fetched.Ok)
                {
                    say($"Stopped: could not fetch branch {settings.Branch} of {source}. Nothing was changed.");
                    return false;
                }
                theirs = (await Git(cancel, "rev-parse", "FETCH_HEAD^{commit}")).FirstLine;
            }

            if (theirs == state.Head)
            {
                say($"Already at the newest commit of the Phalanx branch ({state.ShortHead}).");
            }
            else if (dryRun && !(await Git(cancel, "cat-file", "-e", theirs + "^{commit}")).Ok)
            {
                say($"Would fetch {theirs[..7]} and move {state.Branch} forward to it, if this copy has no commits of its own.");
            }
            else
            {
                var (ahead, behind) = await AheadBehind(theirs, cancel);
                if (ahead < 0)
                {
                    say("Stopped: could not compare this copy with the Phalanx branch. Nothing was changed.");
                    return false;
                }
                if (behind == 0)
                {
                    say($"Nothing to pull: this copy has all of the Phalanx branch and {N(ahead, "commit")} of its own.");
                }
                else if (ahead > 0)
                {
                    say($"Stopped: {state.Branch} has {N(ahead, "commit")} the Phalanx branch lacks, and the branch has {behind} this copy lacks. That needs a merge, which is done by hand. Nothing was merged.");
                    return false;
                }
                else
                {
                    say($"{N(behind, "new commit")}:");
                    await GitShown(cancel, "log", "--oneline", "--no-decorate", "-n", "40", $"HEAD..{theirs}");
                    if (dryRun)
                    {
                        say($"Would move {state.Branch} forward from {state.ShortHead} to {theirs[..7]}.");
                    }
                    else
                    {
                        var merged = await GitShown(cancel, "merge", "--ff-only", theirs);
                        if (!merged.Ok)
                        {
                            say("Stopped: git would not move the branch forward (see above). The exe was not touched.");
                            return false;
                        }
                    }
                }
            }
        }

        // What the new exe is built from: the commit the tree is at now.
        string now = dryRun ? state.ShortHead : (await Git(cancel, "rev-parse", "--short=7", "HEAD")).FirstLine;
        return await Build(what, state.ShortHead, now, dryRun, clock, cancel);
    }

    /// <summary>A file's size and time, to know it again.</summary>
    private static string Stamp(string file)
    {
        var f = new FileInfo(file);
        return $"{f.Length}|{f.LastWriteTimeUtc.Ticks}";
    }

    private async Task<bool> Build(string what, string headBefore, string headNow, bool dryRun, Stopwatch clock, CancellationToken cancel)
    {
        string? cargo = Proc.Cargo();
        if (cargo is null)
        {
            say("Stopped: cargo was not found (not in PATH, not in .cargo\\bin of your profile). The exe was not touched.");
            return false;
        }
        string exe = Path.Combine(Repo, "target", "release", "victory.exe");
        string? kept = null;

        // The exe in use gets another name in its folder, and becomes a file of its own.
        if (File.Exists(exe))
        {
            // Named by the commit it was built from when this launcher built it (a failed build
            // leaves the tree ahead of the exe); else by the commit the tree was at.
            string builtFrom = settings.ExeBuiltFrom.Length > 0 && settings.ExeStamp == Stamp(exe) ? settings.ExeBuiltFrom : headBefore;
            kept = FreeName(Path.GetDirectoryName(exe)!, $"victory-before-{what}-{builtFrom}");
            if (dryRun)
            {
                say($"Would rename {exe} to {Path.GetFileName(kept)} (hard links now: {Proc.LinkCount(exe)}) and make it a file of its own.");
            }
            else
            {
                try
                {
                    File.Move(exe, kept);
                    if (Proc.LinkCount(kept) > 1)
                    {
                        // Still one file with deps\victory.exe: a copy takes its place, so the
                        // linker's write to that name cannot reach the kept exe.
                        string own = kept + ".own";
                        File.Copy(kept, own, true);
                        File.Delete(kept);
                        File.Move(own, kept);
                    }
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    say($"Stopped: the old exe could not be renamed ({e.Message}). Is it in use? Nothing was built.");
                    if (!File.Exists(exe) && File.Exists(kept)) File.Move(kept, exe);
                    return false;
                }
                say($"The exe in use is kept as {Path.GetFileName(kept)}.");
            }
        }
        else
        {
            say($"There is no {exe} yet: this is its first build.");
        }

        say($"> cargo {string.Join(' ', BuildArguments)}    (in {Repo})");
        if (dryRun)
        {
            say("Dry run: not built.");
            return true;
        }

        int compiled = 0;
        var errors = new List<string>();
        bool inError = false;
        void Line(string line)
        {
            say(line);
            string t = line.TrimStart();
            if (t.StartsWith("Compiling ", StringComparison.Ordinal))
            {
                compiled++;
                status?.Invoke($"Compiling {t["Compiling ".Length..]}  ({compiled} so far, {Minutes(clock.Elapsed)})");
            }
            else if (t.StartsWith("Downloading ", StringComparison.Ordinal) || t.StartsWith("Downloaded ", StringComparison.Ordinal) || t.StartsWith("Updating ", StringComparison.Ordinal))
            {
                status?.Invoke(t);
            }
            if (t.StartsWith("error", StringComparison.Ordinal)) inError = true;
            else if (t.Length == 0) inError = false;
            if (inError && errors.Count < 80) lock (errors) errors.Add(line);
        }

        status?.Invoke("Building victory.exe...");
        var built = await Proc.Run(cargo, BuildArguments, Repo, Line, cancel, new Dictionary<string, string?> { ["CARGO_TERM_COLOR"] = "never" });

        if (!built.Ok || !File.Exists(exe))
        {
            say("");
            say(built.ExitCode == -2 ? "The build was stopped." : $"The build failed (cargo ended with {built.ExitCode}).");
            if (errors.Count > 0)
            {
                say("Its errors:");
                foreach (string line in errors) say("    " + line);
            }
            if (kept is not null && File.Exists(kept))
            {
                try
                {
                    if (File.Exists(exe)) File.Delete(exe); // what a broken link step left
                    File.Move(kept, exe);
                    say("The old victory.exe is back under its name: the game starts as before.");
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    say($"The old exe could not be put back ({e.Message}); it is {kept}.");
                }
            }
            status?.Invoke("The build failed.");
            return false;
        }

        var made = new FileInfo(exe);
        settings.ExeBuiltFrom = headNow;
        settings.ExeStamp = Stamp(exe);
        try
        {
            settings.Save();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
        if (kept is not null && File.Exists(kept) && SameBytes(kept, exe))
        {
            File.Delete(kept);
            say("The build made the same victory.exe as before, byte for byte: no second copy is kept.");
        }
        else if (kept is not null)
        {
            say($"New victory.exe: {made.Length:N0} bytes. The one before it: {Path.GetFileName(kept)}.");
            say("The first start of a new build makes every shader before the game runs, once (a while).");
        }
        else
        {
            say($"victory.exe: {made.Length:N0} bytes.");
        }
        say($"Done in {Minutes(clock.Elapsed)}{(compiled > 0 ? $", {N(compiled, "crate")} compiled" : "")}.");
        status?.Invoke("Done.");
        return true;
    }

    private static string Minutes(TimeSpan t) => $"{(int)t.TotalMinutes}:{t.Seconds:00}";

    /// <summary>"1 commit", "3 commits".</summary>
    private static string N(int count, string thing) => count == 1 ? $"1 {thing}" : $"{count} {thing}s";

    private static string FreeName(string folder, string stem)
    {
        string path = Path.Combine(folder, stem + ".exe");
        for (int n = 2; File.Exists(path); n++) path = Path.Combine(folder, $"{stem}-{n}.exe");
        return path;
    }

    private static bool SameBytes(string a, string b)
    {
        if (new FileInfo(a).Length != new FileInfo(b).Length) return false;
        using var first = File.OpenRead(a);
        using var second = File.OpenRead(b);
        return SHA256.HashData(first).AsSpan().SequenceEqual(SHA256.HashData(second));
    }

    /// <summary>The exes kept beside the one in use, newest first.</summary>
    public static List<FileInfo> KeptExes(Settings settings)
    {
        string folder = Path.Combine(settings.Repository, "target", "release");
        if (!Directory.Exists(folder)) return [];
        return new DirectoryInfo(folder).GetFiles("victory*.exe")
            .Where(f => !f.Name.Equals("victory.exe", StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(f => f.LastWriteTimeUtc)
            .ToList();
    }
}
