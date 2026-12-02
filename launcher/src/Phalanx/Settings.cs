// SPDX-License-Identifier: GPL-3.0-or-later
// Phalanx. Copyright (C) 2026 the Phalanx contributors.

using System.Text.Json;

namespace Phalanx;

/// <summary>What the window lets you choose, kept in %LOCALAPPDATA%\Phalanx\phalanx.json.</summary>
public sealed class Settings
{
    public string GameExe { get; set; } = "";
    /// <summary>series-s or series-x.</summary>
    public string Profile { get; set; } = "series-s";
    /// <summary>off, quality, balanced, performance.</summary>
    public string Dlss { get; set; } = "quality";
    /// <summary>0 (off) or 2.</summary>
    public int FrameGen { get; set; }
    /// <summary>1000 is no cap.</summary>
    public int Fps { get; set; } = 1000;
    public bool PrebuildAtStart { get; set; } = true;
    /// <summary>Saves, caches and logs. Empty: a folder of Phalanx's own.</summary>
    public string DataFolder { get; set; } = "";
    /// <summary>NVIDIA's DLSS files. Empty: where the engine looks by itself.</summary>
    public string DlssFolder { get; set; } = "";
    /// <summary>VICTORY_NAME=VALUE lines added to the start.</summary>
    public string ExtraSwitches { get; set; } = "";
    /// <summary>Upstream's 14 speed switches of 2026-11-30 (more flicker and long frames in play).</summary>
    public bool NewerSpeedSwitches { get; set; }

    public static string Where => Path.Combine(Engine.Root, "phalanx.json");
    public string Home => DataFolder.Trim().Length > 0 ? DataFolder.Trim() : Path.Combine(Engine.Root, "home");

    public static Settings Load()
    {
        try
        {
            if (File.Exists(Where)) return JsonSerializer.Deserialize<Settings>(File.ReadAllText(Where)) ?? new Settings();
            // The first start: what the earlier Phalanx Launcher knew of this PC.
            string old = Path.Combine(Engine.Root, "launcher-settings.json");
            if (File.Exists(old))
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(old));
                string Text(string name) => doc.RootElement.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
                return new Settings { GameExe = Text("GameExe"), DataFolder = Text("Home"), DlssFolder = Text("StreamlineDir") };
            }
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException)
        {
            // Unreadable settings are not worth stopping for: the defaults, and the next save writes them anew.
        }
        return new Settings();
    }

    public void Save()
    {
        Directory.CreateDirectory(Engine.Root);
        File.WriteAllText(Where, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
    }
}
