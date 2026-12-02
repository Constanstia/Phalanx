// SPDX-License-Identifier: GPL-3.0-or-later
// Phalanx. Copyright (C) 2026 the Phalanx contributors.

namespace Phalanx;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        // Phalanx.exe --print <file>: checks itself, unpacks the engine and writes what Play and
        // Prebuild would start. Starts nothing.
        if (args.Length == 2 && args[0] == "--print")
        {
            try
            {
                Start.Check();
                var s = Settings.Load();
                string engine = Engine.Unpack();
                File.WriteAllText(args[1], "PLAY\r\n" + Start.Play(s, engine, Environment.ProcessorCount).AsText()
                    + "\r\nPREBUILD\r\n" + Start.Prebuild(s, engine, Environment.ProcessorCount).AsText());
                return 0;
            }
            catch (Exception e)
            {
                File.WriteAllText(args[1], "FAILED\r\n" + e);
                return 1;
            }
        }
        ApplicationConfiguration.Initialize();
        Application.SetColorMode(SystemColorMode.Dark);
        Application.Run(new MainForm());
        return 0;
    }
}
