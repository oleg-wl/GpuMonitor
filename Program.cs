using System;
using System.IO;
using System.Text;
using System.Windows.Forms;

namespace GpuMonitor;

internal static class Program
{
    public static string PresentMonPath { get; private set; } = "";

    [STAThread]
    private static void Main(string[] args)
    {
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);

        PresentMonPath = EnsurePresentMon();

        if (args.Length > 0 && args[0] == "--dump")
        {
            RunDump();
            return;
        }

        if (args.Length > 0 && args[0] == "--shot")
        {
            RunShot(args.Length > 1 ? args[1] : Path.Combine(AppContext.BaseDirectory, "shot.png"));
            return;
        }

        if (args.Length > 0 && args[0] == "--sensors")
        {
            RunSensors();
            return;
        }

        bool isAdmin = Privileges.IsAdministrator();
        bool fpsAvailable = Privileges.CanCaptureFps();

        using var hw = new HardwareMonitor();
        using var fps = new FpsMonitor();
        if (fpsAvailable)
            fps.Start(PresentMonPath);

        Application.Run(new OverlayForm(hw, fps, isAdmin, fpsAvailable));
    }

    private static void RunDump()
    {
        var sb = new StringBuilder();
        try
        {
            using var hw = new HardwareMonitor();
            var s = hw.Read();
            sb.AppendLine($"isAdmin={Privileges.IsAdministrator()} fpsAvailable={Privileges.CanCaptureFps()}");
            sb.AppendLine($"CPU load={Fmt(s.CpuLoad)}% temp={Fmt(s.CpuTemp)}C");
            sb.AppendLine($"GPU name={s.GpuName} load={Fmt(s.GpuLoad)}% temp={Fmt(s.GpuTemp)}C");
            sb.AppendLine($"VRAM used={Fmt(s.GpuMemoryUsedMb)}MB total={Fmt(s.GpuMemoryTotalMb)}MB");
            sb.AppendLine($"GPU fan={Fmt(s.GpuFanRpm)}RPM power={Fmt(s.GpuPowerW)}W");
            sb.AppendLine($"GPU hotspot={Fmt(s.GpuHotSpot)}C junction={Fmt(s.GpuMemoryJunction)}C clk={Fmt(s.GpuCoreClockMhz)}MHz mclk={Fmt(s.GpuMemoryClockMhz)}MHz");
            sb.AppendLine($"CPU clk={Fmt(s.CpuClockMhz)}MHz power={Fmt(s.CpuPackagePowerW)}W");
            sb.AppendLine($"RAM load={Fmt(s.RamLoad)}% used={Fmt(s.RamUsedGb)}GB total={Fmt(s.RamTotalGb)}GB");
        }
        catch (Exception ex)
        {
            sb.AppendLine("ERROR: " + ex);
        }

        string path = Path.Combine(AppContext.BaseDirectory, "dump.txt");
        File.WriteAllText(path, sb.ToString());
        Console.WriteLine(path);
    }

    private static void RunShot(string path)
    {
        try
        {
            Snapshot snap;
            using (var hw = new HardwareMonitor())
                snap = hw.Read();

            string iconFont = OverlayRenderer.DetectIconFont();
            const int bgAlpha = 170;
            const int scale = 2;
            const int pad = 24;
            var rows = OverlayRenderer.BuildRows(snap, OverlayRenderer.DefaultSensorIds, 144, "game.exe");
            int w = OverlayRenderer.BaseW * scale + pad * 2;
            int h = OverlayRenderer.HeightFor(rows.Count) * scale + pad * 2;

            using var bmp = new Bitmap(w, h, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            using (var g = System.Drawing.Graphics.FromImage(bmp))
            {
                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                g.Clear(Color.Transparent);

                g.TranslateTransform(pad, pad);
                g.ScaleTransform(scale, scale);
                OverlayRenderer.Draw(g, rows, iconFont, bgAlpha);
            }
            bmp.Save(path, System.Drawing.Imaging.ImageFormat.Png);
        }
        catch (Exception ex)
        {
            string p2 = Path.Combine(AppContext.BaseDirectory, "shot-error.txt");
            File.WriteAllText(p2, ex.ToString());
        }
    }

    private static void RunSensors()
    {
        try
        {
            using var hw = new HardwareMonitor();
            string path = Path.Combine(AppContext.BaseDirectory, "sensors.txt");
            File.WriteAllText(path, hw.DumpAllSensors());
        }
        catch (Exception ex)
        {
            File.WriteAllText(Path.Combine(AppContext.BaseDirectory, "sensors-error.txt"), ex.ToString());
        }
    }

    private static string Fmt(float? v) => v.HasValue ? v.Value.ToString("0.#") : "n/a";

    private static string EnsurePresentMon()
    {
        string sidecar = Path.Combine(AppContext.BaseDirectory, "PresentMon.exe");
        if (File.Exists(sidecar)) return sidecar;

        string dir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "GpuMonitor");
        string path = Path.Combine(dir, "PresentMon.exe");

        try
        {
            if (!File.Exists(path))
            {
                Directory.CreateDirectory(dir);
                using var s = typeof(Program).Assembly.GetManifestResourceStream("PresentMon.exe");
                if (s == null) return "";
                using var f = File.Create(path);
                s.CopyTo(f);
            }
            return path;
        }
        catch
        {
            return "";
        }
    }
}
