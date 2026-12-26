using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;

namespace GpuMonitor;

public sealed class Sensor
{
    public string Id;
    public string Label;
    public string MenuLabel;
    public string Icon;
    public Sensor(string id, string label, string menuLabel, string icon) { Id = id; Label = label; MenuLabel = menuLabel; Icon = icon; }
}

public sealed class Row
{
    public string Icon;
    public string Label;
    public string Value;
    public string Tail;
    public Color ValueColor;
    public Color TailColor;
}

internal static class OverlayRenderer
{
    public const int BaseW = 244;
    public const int RowHeight = 20;
    public const int PadY = 16; // 8 top + 8 bottom

    public static int HeightFor(int rowCount) => rowCount * RowHeight + PadY;

    // Nerd Font (powerlevel10k "MesloLGS NF") glyph codepoints.
    public const string IconCpu = "\uF2DB";   // fa-microchip
    public const string IconGpu = "\uF108";   // fa-desktop
    public const string IconFan = "\uF110";   // fa-circle-o-notch (spinner)
    public const string IconPower = "\uF0E7"; // fa-bolt
    public const string IconTemp = "\uF2C9";  // fa-thermometer-half
    public const string IconClock = "\uF017"; // fa-clock-o
    public const string IconVram = "\uF1C0";  // fa-database
    public const string IconRam = "\uF233";   // fa-server
    public const string IconFps = "\uF0E4";   // fa-tachometer

    public static readonly Sensor[] Catalog =
    {
        new Sensor("cpu", "CPU", "CPU (нагрузка, темп.)", IconCpu),
        new Sensor("cpu_clk", "CClk", "CPU Clock (частота)", IconClock),
        new Sensor("cpu_power", "CPWR", "CPU Power (Вт)", IconPower),
        new Sensor("gpu", "GPU", "GPU (нагрузка, темп.)", IconGpu),
        new Sensor("gpu_hotspot", "Hot", "GPU Hot Spot (темп.)", IconTemp),
        new Sensor("gpu_mem_temp", "Junc", "GPU Mem Junction (темп.)", IconTemp),
        new Sensor("gpu_fan", "Fan", "GPU Fan (об/мин)", IconFan),
        new Sensor("gpu_power", "PWR", "GPU Power (Вт)", IconPower),
        new Sensor("gpu_core_clk", "Clk", "GPU Core Clock (частота)", IconClock),
        new Sensor("gpu_mem_clk", "MClk", "GPU Mem Clock (частота)", IconClock),
        new Sensor("vram", "VRAM", "VRAM (видеопамять)", IconVram),
        new Sensor("ram", "RAM", "RAM (оперативная память)", IconRam),
        new Sensor("fps", "FPS", "FPS (кадры в секунду)", IconFps),
    };

    public static readonly string[] DefaultSensorIds =
    {
        "cpu", "cpu_clk", "cpu_power",
        "gpu", "gpu_hotspot", "gpu_mem_temp", "gpu_fan", "gpu_power", "gpu_core_clk", "gpu_mem_clk",
        "vram", "ram", "fps",
    };

    public static List<Row> BuildRows(Snapshot snap, IReadOnlyCollection<string> enabled, int fpsValue, string fpsApp)
    {
        var rows = new List<Row>();
        foreach (var s in Catalog)
        {
            if (enabled == null || !enabled.Contains(s.Id)) continue;

            switch (s.Id)
            {
                case "cpu":
                    rows.Add(new Row { Icon = s.Icon, Label = s.Label, Value = Fmt(snap.CpuLoad, "%"), Tail = Fmt(snap.CpuTemp, "°C"), ValueColor = LoadColor(snap.CpuLoad), TailColor = TempColor(snap.CpuTemp) });
                    break;
                case "gpu":
                    rows.Add(new Row { Icon = s.Icon, Label = s.Label, Value = Fmt(snap.GpuLoad, "%"), Tail = Fmt(snap.GpuTemp, "°C"), ValueColor = LoadColor(snap.GpuLoad), TailColor = TempColor(snap.GpuTemp) });
                    break;
                case "gpu_fan":
                    rows.Add(new Row { Icon = s.Icon, Label = s.Label, Value = Fmt(snap.GpuFanRpm, " RPM"), Tail = "", ValueColor = Color.LightSkyBlue, TailColor = Color.White });
                    break;
                case "gpu_power":
                    rows.Add(new Row { Icon = s.Icon, Label = s.Label, Value = Fmt(snap.GpuPowerW, " W"), Tail = "", ValueColor = Color.Gold, TailColor = Color.White });
                    break;
                case "gpu_hotspot":
                    rows.Add(new Row { Icon = s.Icon, Label = s.Label, Value = Fmt(snap.GpuHotSpot, "°C"), Tail = "", ValueColor = HotSpotColor(snap.GpuHotSpot), TailColor = Color.White });
                    break;
                case "gpu_mem_temp":
                    rows.Add(new Row { Icon = s.Icon, Label = s.Label, Value = Fmt(snap.GpuMemoryJunction, "°C"), Tail = "", ValueColor = JunctionColor(snap.GpuMemoryJunction), TailColor = Color.White });
                    break;
                case "gpu_core_clk":
                    rows.Add(new Row { Icon = s.Icon, Label = s.Label, Value = FmtClock(snap.GpuCoreClockMhz), Tail = "", ValueColor = Color.White, TailColor = Color.White });
                    break;
                case "gpu_mem_clk":
                    rows.Add(new Row { Icon = s.Icon, Label = s.Label, Value = FmtClock(snap.GpuMemoryClockMhz), Tail = "", ValueColor = Color.White, TailColor = Color.White });
                    break;
                case "cpu_clk":
                    rows.Add(new Row { Icon = s.Icon, Label = s.Label, Value = FmtClock(snap.CpuClockMhz), Tail = "", ValueColor = Color.White, TailColor = Color.White });
                    break;
                case "cpu_power":
                    rows.Add(new Row { Icon = s.Icon, Label = s.Label, Value = Fmt(snap.CpuPackagePowerW, " Вт"), Tail = "", ValueColor = Color.Gold, TailColor = Color.White });
                    break;
                case "vram":
                    rows.Add(new Row { Icon = s.Icon, Label = s.Label, Value = VramText(snap), Tail = "", ValueColor = Color.LightSteelBlue, TailColor = Color.White });
                    break;
                case "ram":
                    rows.Add(new Row { Icon = s.Icon, Label = s.Label, Value = Fmt(snap.RamLoad, "%"), Tail = RamText(snap), ValueColor = LoadColor(snap.RamLoad), TailColor = Color.LightGray });
                    break;
                case "fps":
                    rows.Add(new Row { Icon = s.Icon, Label = s.Label, Value = fpsValue > 0 ? fpsValue.ToString() : "—", Tail = fpsApp, ValueColor = Color.Cyan, TailColor = Color.DimGray });
                    break;
            }
        }
        return rows;
    }

    /// <summary>Draws the overlay into a Graphics already scaled for the target DPI.
    /// Draw in logical (96-DPI) coordinates; width is BaseW, height fits the rows.</summary>
    public static void Draw(Graphics g, IReadOnlyList<Row> rows, string iconFont, int bgAlpha)
    {
        int h = HeightFor(rows.Count);
        DrawBackground(g, bgAlpha, h);

        using var labelFont = new Font("Segoe UI", 9.5f);
        using var valueFont = new Font("Segoe UI Semibold", 9.5f);
        using var iconFontObj = iconFont != null ? new Font(iconFont, 11f) : null;

        float y = 8f;
        foreach (var r in rows)
            DrawRow(g, iconFontObj, labelFont, valueFont, ref y, r);
    }

    private static void DrawBackground(Graphics g, int bgAlpha, int h)
    {
        using var path = RoundedRect(0.5f, 0.5f, BaseW - 1, h - 1, 8);
        using var bg = new SolidBrush(Color.FromArgb(bgAlpha, 8, 10, 12));
        g.FillPath(bg, path);

        int borderAlpha = Math.Min(255, bgAlpha + 40);
        using var pen = new Pen(Color.FromArgb(borderAlpha, 70, 80, 90), 1f);
        g.DrawPath(pen, path);
    }

    private static void DrawRow(Graphics g, Font iconFont, Font labelFont, Font valueFont, ref float y, Row r)
    {
        float x = 7f;
        if (iconFont != null)
        {
            using var ib = new SolidBrush(Color.FromArgb(235, 120, 175, 205));
            g.DrawString(r.Icon, iconFont, ib, x, y - 1f);
            x = 30f;
        }

        using (var lb = new SolidBrush(Color.FromArgb(225, 168, 178, 184)))
            g.DrawString(r.Label, labelFont, lb, x, y);
        x += 46f;

        using (var vb = new SolidBrush(r.ValueColor))
            g.DrawString(r.Value, valueFont, vb, x, y);

        if (r.Tail.Length > 0)
        {
            float vw = g.MeasureString(r.Value, valueFont).Width;
            using var tb = new SolidBrush(r.TailColor);
            g.DrawString(r.Tail, valueFont, tb, x + vw + 10, y);
        }

        y += RowHeight;
    }

    private static GraphicsPath RoundedRect(float x, float y, float w, float h, float r)
    {
        var p = new GraphicsPath();
        float d = r * 2;
        p.AddArc(x, y, d, d, 180, 90);
        p.AddArc(x + w - d, y, d, d, 270, 90);
        p.AddArc(x + w - d, y + h - d, d, d, 0, 90);
        p.AddArc(x, y + h - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    public static string Fmt(float? v, string suffix) =>
        v.HasValue ? v.Value.ToString("0") + suffix : "—";

    public static string FmtClock(float? mhz)
    {
        if (!mhz.HasValue) return "—";
        float v = mhz.Value;
        if (v >= 1000) return $"{v / 1000.0:0.0} ГГц";
        return $"{v:0} МГц";
    }

    public static string VramText(Snapshot snap)
    {
        if (!snap.GpuMemoryUsedMb.HasValue) return "—";
        double used = snap.GpuMemoryUsedMb.Value / 1024.0;
        if (snap.GpuMemoryTotalMb.HasValue)
        {
            double total = snap.GpuMemoryTotalMb.Value / 1024.0;
            return $"{used:0.0}/{total:0.0} ГБ";
        }
        return $"{used:0.0} ГБ";
    }

    public static string RamText(Snapshot snap)
    {
        if (snap.RamUsedGb.HasValue && snap.RamTotalGb.HasValue)
            return $"{snap.RamUsedGb.Value:0.0}/{snap.RamTotalGb.Value:0.0} ГБ";
        return "";
    }

    public static Color LoadColor(float? v) => ScaleColor(v, 60, 85);

    /// <summary>CPU temperature and average GPU temperature.</summary>
    public static Color TempColor(float? v) => ScaleColor(v, 65, 80);

    /// <summary>GPU hot spot — runs hotter than the average core temp.</summary>
    public static Color HotSpotColor(float? v) => ScaleColor(v, 85, 95);

    /// <summary>GPU memory junction (VRAM) — GDDR6X runs even hotter.</summary>
    public static Color JunctionColor(float? v) => ScaleColor(v, 90, 100);

    private static Color ScaleColor(float? v, float yellowAt, float redAt)
    {
        if (!v.HasValue) return Color.Gray;
        if (v.Value < yellowAt) return Color.LimeGreen;
        if (v.Value < redAt) return Color.Yellow;
        return Color.OrangeRed;
    }

    public static string DetectIconFont()
    {
        try
        {
            foreach (var fam in FontFamily.Families)
                if (fam.Name.Equals("MesloLGS NF", StringComparison.OrdinalIgnoreCase))
                    return "MesloLGS NF";
            foreach (var fam in FontFamily.Families)
                if (fam.Name.IndexOf("Nerd Font", StringComparison.OrdinalIgnoreCase) >= 0)
                    return fam.Name;
        }
        catch { /* ignore */ }
        return null;
    }
}
