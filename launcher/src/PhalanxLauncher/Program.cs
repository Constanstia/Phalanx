// SPDX-License-Identifier: GPL-3.0-or-later
// Phalanx Launcher. Copyright (C) 2026 the Phalanx contributors.
//
// This program is free software: you can redistribute it and/or modify it under the terms of
// the GNU General Public License as published by the Free Software Foundation, either version
// 3 of the License, or (at your option) any later version. It is distributed in the hope that
// it will be useful, but WITHOUT ANY WARRANTY; without even the implied warranty of
// MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE. See the LICENSE file.

namespace PhalanxLauncher;

internal static class Program
{
    private const string Help = """
        Phalanx Launcher: starts the game with Phalanx's victory.exe, updates and rebuilds it,
        and lists the game's VIper mods.

          phalanx-launcher                     the window
          phalanx-launcher --paths             the files and folders it is set to use; runs nothing
          phalanx-launcher --print-command     the start it would make, as PowerShell lines; starts nothing
              [--preload]                       ... with a preload asked
          phalanx-launcher --runs              the newest runs and how each ended
          phalanx-launcher --mods              the mods folder and the modded copy
          phalanx-launcher --mod-off <name>    switch a mod off (its file becomes <name>.dll.disabled)
          phalanx-launcher --mod-on <name>     switch it on again
          phalanx-launcher --link-mods         run VIper's own link step (viper patch <game>)
          phalanx-launcher --check-update      compare with the Phalanx branch; changes nothing
          phalanx-launcher --update            take the Phalanx branch and make victory.exe again
              [--no-pull]                       ... only make the exe again
              [--dry-run]                       ... say every step, change nothing
          phalanx-launcher --license           the licence

        With any of them:
          --settings <file>     another settings file (default: %LOCALAPPDATA%\Phalanx\launcher-settings.json)
          --no-launch           the window's Play button shows the start and starts nothing
          --screenshot <png>    open the window, save a picture of it, close ( --tab <n> picks the tab;
                                for tests, --press read|check|try|update|rebuild|link presses that button first)
        """;

    /// <summary>Set by --no-launch: Play shows the command and starts nothing.</summary>
    public static bool NoLaunch { get; private set; }

    [STAThread]
    private static int Main(string[] args)
    {
        string? Value(string name)
        {
            int at = Array.IndexOf(args, name);
            return at >= 0 && at + 1 < args.Length ? args[at + 1] : null;
        }
        bool Has(string name) => args.Contains(name);

        NoLaunch = Has("--no-launch");
        bool commandLine = args.Any(a => a is "--paths" or "--print-command" or "--runs" or "--mods" or "--mod-on" or "--mod-off" or "--link-mods" or "--check-update" or "--update" or "--license" or "--help" or "-h" or "/?");
        if (commandLine) Proc.UseParentConsole();

        if (Has("--help") || Has("-h") || Has("/?"))
        {
            Console.WriteLine(Help);
            return 0;
        }
        if (Has("--license"))
        {
            using var licence = typeof(Program).Assembly.GetManifestResourceStream("LICENSE")!;
            Console.WriteLine(new StreamReader(licence).ReadToEnd());
            return 0;
        }

        var settings = Settings.Load(Value("--settings"), out string? unreadable);
        if (unreadable is not null)
        {
            // Never go on with the defaults in place of a file that was named or damaged: the
            // defaults point at the real repository and game.
            if (commandLine || Has("--settings") || Has("--screenshot"))
            {
                Proc.UseParentConsole();
                Console.Error.WriteLine("Stopped: " + unreadable);
                return 2;
            }
            ApplicationConfiguration.Initialize();
            settings.KeepFileAsItIs = true;
            if (MessageBox.Show(unreadable + "\r\n\r\nStart with the launcher's defaults? The unreadable file is kept beside the new one as .unreadable.",
                    "Phalanx Launcher", MessageBoxButtons.OKCancel, MessageBoxIcon.Warning) != DialogResult.OK)
                return 2;
            try
            {
                File.Copy(settings.FilePath, settings.FilePath + ".unreadable", true);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
            }
            settings.KeepFileAsItIs = false;
        }

        if (Has("--paths"))
        {
            Console.WriteLine($"settings file  {settings.FilePath}");
            Console.WriteLine($"game           {settings.GameExe}");
            Console.WriteLine($"repository     {settings.Repository}");
            Console.WriteLine($"victory.exe    {settings.VictoryExePath}");
            Console.WriteLine($"home           {settings.Home}");
            Console.WriteLine($"streamline     {settings.StreamlineDir}");
            Console.WriteLine($"update from    {settings.RemoteUrl}  branch {settings.Branch}");
            Console.WriteLine($"viper          {settings.ViperExe}");
            return 0;
        }
        if (Has("--print-command"))
        {
            var command = PlayCommand.Build(settings, Has("--preload"));
            Console.WriteLine(command.AsPowerShell());
            Console.WriteLine($"# working directory: {command.WorkingDirectory}");
            foreach (string note in command.Notes) Console.WriteLine("# note: " + note);
            foreach (string error in command.Errors) Console.WriteLine("# STOPS THE START: " + error);
            return command.Errors.Count == 0 ? 0 : 1;
        }
        if (Has("--runs"))
        {
            foreach (var run in RunLog.Scan(settings.LogsDir))
                Console.WriteLine($"{run.StartedUtc.ToLocalTime():yyyy-MM-dd HH:mm:ss}  {RunLog.Describe(run.Length),-12} {run.Size / 1e6,7:F1} MB  {run.Outcome}\n    {run.Name}\n    switches: {string.Join(' ', run.Switches)}");
            return 0;
        }
        if (Has("--mods"))
        {
            Console.WriteLine($"mods folder: {Mods.Folder(settings)}");
            foreach (var mod in Mods.Scan(settings))
                Console.WriteLine($"  [{(mod.On ? "on " : "off")}] {mod.Stem,-28} {mod.Size,9:N0} bytes  {mod.ModifiedUtc.ToLocalTime():yyyy-MM-dd HH:mm}  settings: {(mod.Settings is null ? "no " : "yes")}  {mod.Note}");
            Console.WriteLine(Mods.Copy(settings).Text);
            return 0;
        }
        if (Has("--mod-on") || Has("--mod-off"))
        {
            bool on = Has("--mod-on");
            string name = Value(on ? "--mod-on" : "--mod-off") ?? "";
            if (name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)) name = name[..^4];
            var mod = Mods.Scan(settings).FirstOrDefault(m => m.Stem.Equals(name, StringComparison.OrdinalIgnoreCase) && m.On != on)
                ?? Mods.Scan(settings).FirstOrDefault(m => m.Stem.Equals(name, StringComparison.OrdinalIgnoreCase));
            if (mod is null)
            {
                Console.WriteLine($"no mod named {name} in {Mods.Folder(settings)}");
                return 1;
            }
            if (Proc.RunningGames().Count > 0)
            {
                Console.WriteLine("The game is running: switch mods once it is closed.");
                return 1;
            }
            if (Mods.Switch(mod, on) is { } problem)
            {
                Console.WriteLine(problem);
                return 1;
            }
            Console.WriteLine($"{mod.Stem} is switched {(on ? "on" : "off")}. Link the mods again for it to count.");
            return 0;
        }
        if (Has("--link-mods"))
        {
            bool linked = Mods.Link(settings, Console.WriteLine).GetAwaiter().GetResult();
            if (linked) settings.Save();
            return linked ? 0 : 1;
        }
        if (Has("--check-update") || Has("--update"))
        {
            var updater = new Updater(settings, Console.WriteLine);
            bool ok = Has("--check-update")
                ? updater.Check().GetAwaiter().GetResult()
                : updater.Run(pull: !Has("--no-pull"), dryRun: Has("--dry-run")).GetAwaiter().GetResult();
            return ok ? 0 : 1;
        }

        ApplicationConfiguration.Initialize();
        using var form = new MainForm(settings, Value("--screenshot"), int.TryParse(Value("--tab"), out int tab) ? tab : 0,
            Has("--screenshot") ? Value("--press") : null);
        Application.Run(form);
        return 0;
    }
}
