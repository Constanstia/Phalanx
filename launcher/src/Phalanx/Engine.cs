// SPDX-License-Identifier: GPL-3.0-or-later
// Phalanx. Copyright (C) 2026 the Phalanx contributors.

using System.Reflection;
using System.Security.Cryptography;

namespace Phalanx;

/// <summary>The engine packed inside this exe, unpacked once per version to the user's own folder.</summary>
public static class Engine
{
    public static string Root => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Phalanx");

    /// <summary>Where the engine is, unpacking it if this version is not there yet.</summary>
    public static string Unpack()
    {
        using Stream packed = Assembly.GetExecutingAssembly().GetManifestResourceStream("engine.exe")
            ?? throw new InvalidOperationException("This Phalanx.exe was built without its engine.");
        string version = Convert.ToHexString(SHA256.HashData(packed))[..12].ToLowerInvariant();
        packed.Position = 0;
        string folder = Path.Combine(Root, "engine", version);
        string exe = Path.Combine(folder, "phalanx-engine.exe");
        if (File.Exists(exe) && new FileInfo(exe).Length == packed.Length) return exe;
        Directory.CreateDirectory(folder);
        // Written beside it and renamed, so a start that is cut short leaves no half file under the name.
        string part = exe + ".part";
        using (var to = File.Create(part)) packed.CopyTo(to);
        File.Move(part, exe, overwrite: true);
        return exe;
    }
}
