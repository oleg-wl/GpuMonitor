using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace GpuMonitor;

/// <summary>Persistent settings stored in %LOCALAPPDATA%\GpuMonitor\settings.json.</summary>
public sealed class AppSettings
{
    private static string Dir => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GpuMonitor");
    private static string FilePath => Path.Combine(Dir, "settings.json");

    public int X { get; set; } = int.MinValue;   // int.MinValue = not saved yet
    public int Y { get; set; } = int.MinValue;
    public double BackgroundOpacity { get; set; } = 0.85; // 0.0 = invisible bg, 1.0 = opaque
    public bool TopMost { get; set; } = true;
    public bool Locked { get; set; } = false;
    public List<string> EnabledSensors { get; set; } = new List<string>(OverlayRenderer.DefaultSensorIds);

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(FilePath))
            {
                var s = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath));
                if (s != null) return s;
            }
        }
        catch { /* ignore */ }
        return new AppSettings();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Dir);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this));
        }
        catch { /* ignore */ }
    }
}
