using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Windows.Forms;
using Microsoft.Win32;

namespace GpuMonitor;

public sealed class OverlayForm : Form
{
    private readonly HardwareMonitor _hw;
    private readonly FpsMonitor _fps;
    private readonly System.Windows.Forms.Timer _timer;
    private readonly AppSettings _settings;

    private string _iconFont;
    private int _bgAlpha;                 // 0..255 (background alpha)
    private bool _locked;
    private bool _isAdmin;
    private bool _fpsAvailable;
    private readonly HashSet<string> _enabled = new();

    private Snapshot _snap = new();
    private int _fpsValue;
    private string _fpsApp = "";
    private List<Row> _rows = new();
    private int _resizedRowCount = -1;

    private bool _dragging;
    private Point _dragStart;

    public OverlayForm(HardwareMonitor hw, FpsMonitor fps, bool isAdmin, bool fpsAvailable)
    {
        _hw = hw;
        _fps = fps;
        _isAdmin = isAdmin;
        _fpsAvailable = fpsAvailable;
        _settings = AppSettings.Load();
        _locked = _settings.Locked;
        _bgAlpha = (int)Math.Round(Math.Clamp(_settings.BackgroundOpacity, 0.0, 1.0) * 255);
        _iconFont = OverlayRenderer.DetectIconFont();

        if (_settings.EnabledSensors == null || _settings.EnabledSensors.Count == 0)
            _enabled.UnionWith(OverlayRenderer.DefaultSensorIds);
        else
            _enabled.UnionWith(_settings.EnabledSensors);

        AutoScaleMode = AutoScaleMode.None;
        FormBorderStyle = FormBorderStyle.None;
        TopMost = _settings.TopMost;
        StartPosition = FormStartPosition.Manual;
        ShowInTaskbar = false;

        var wa = Screen.PrimaryScreen.WorkingArea;
        if (_settings.X != int.MinValue && _settings.Y != int.MinValue)
        {
            int x = Math.Max(wa.Left, Math.Min(_settings.X, wa.Right - 100));
            int y = Math.Max(wa.Top, Math.Min(_settings.Y, wa.Bottom - 40));
            Location = new Point(x, y);
        }
        else
        {
            Location = new Point(wa.Left + 12, wa.Top + 12);
        }

        _timer = new System.Windows.Forms.Timer { Interval = 1000 };
        _timer.Tick += (_, _) => Tick();
        _timer.Start();

        BuildMenu();

        MouseDown += (_, e) =>
        {
            if (e.Button == MouseButtons.Left && !_locked)
            {
                _dragging = true;
                _dragStart = e.Location;
            }
        };
        MouseMove += (_, e) =>
        {
            if (_dragging)
            {
                Location = new Point(Location.X + e.X - _dragStart.X, Location.Y + e.Y - _dragStart.Y);
                Render();
            }
        };
        MouseUp += (_, _) =>
        {
            if (_dragging)
            {
                _dragging = false;
                Save();
            }
        };

        FormClosing += (_, _) => Save();
    }

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= Win32.WS_EX_LAYERED;
            return cp;
        }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        Tick();
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        ResizeForDpi();
        Render();
    }

    private void ResizeForDpi()
    {
        float scale = DeviceDpi / 96f;
        int baseH = OverlayRenderer.HeightFor(_rows.Count);
        Size = new Size(Math.Max(1, (int)Math.Round(OverlayRenderer.BaseW * scale)),
                        Math.Max(1, (int)Math.Round(baseH * scale)));
    }

    private void Save()
    {
        _settings.X = Location.X;
        _settings.Y = Location.Y;
        _settings.BackgroundOpacity = _bgAlpha / 255.0;
        _settings.TopMost = TopMost;
        _settings.Locked = _locked;
        _settings.EnabledSensors = new List<string>(_enabled);
        _settings.Save();
    }

    private void BuildMenu()
    {
        var menu = new ContextMenuStrip();

        var topItem = new ToolStripMenuItem("Поверх всех окон") { Checked = TopMost };
        topItem.Click += (_, _) => { TopMost = !TopMost; topItem.Checked = TopMost; Save(); };
        menu.Items.Add(topItem);

        var lockItem = new ToolStripMenuItem("Зафиксировать положение") { Checked = _locked };
        lockItem.Click += (_, _) => { _locked = !_locked; lockItem.Checked = _locked; Save(); };
        menu.Items.Add(lockItem);

        var autoItem = new ToolStripMenuItem("Запускать при входе в Windows") { Checked = IsAutoStartEnabled() };
        autoItem.Click += (_, _) =>
        {
            SetAutoStart(!autoItem.Checked);
            autoItem.Checked = IsAutoStartEnabled();
        };
        menu.Items.Add(autoItem);

        var sensorsMenu = new ToolStripMenuItem("Сенсоры");
        foreach (var s in OverlayRenderer.Catalog)
        {
            string id = s.Id;
            bool avail = IsSensorAvailable(id);
            string label = s.MenuLabel;
            if (!avail)
                label += (id == "fps") ? "  (нужен админ/группа)" : "  (нужен админ)";
            var item = new ToolStripMenuItem(label) { Checked = _enabled.Contains(id), Enabled = avail };
            item.Click += (_, _) =>
            {
                if (_enabled.Contains(id)) _enabled.Remove(id); else _enabled.Add(id);
                item.Checked = _enabled.Contains(id);
                Save();
                RefreshLayout();
            };
            sensorsMenu.DropDownItems.Add(item);
        }
        menu.Items.Add(sensorsMenu);

        var opMenu = new ToolStripMenuItem("Прозрачность фона");
        var levels = new[] { 1.0, 0.9, 0.85, 0.8, 0.7, 0.6, 0.5, 0.4, 0.3, 0.25, 0.2, 0.15, 0.1, 0.05, 0.0 };
        foreach (var o in levels)
        {
            var item = new ToolStripMenuItem(((int)Math.Round(o * 100)) + "%") { Tag = o };
            item.Checked = Math.Abs(_bgAlpha / 255.0 - o) < 0.001;
            item.Click += (_, _) =>
            {
                _bgAlpha = (int)Math.Round(o * 255);
                foreach (ToolStripMenuItem mi in opMenu.DropDownItems)
                    mi.Checked = Math.Abs(_bgAlpha / 255.0 - (double)mi.Tag) < 0.001;
                Save();
                Render();
            };
            opMenu.DropDownItems.Add(item);
        }
        menu.Items.Add(opMenu);

        menu.Items.Add(new ToolStripSeparator());
        if (!_isAdmin)
        {
            menu.Items.Add("Разрешить FPS без админа", null, (_, _) => AddToPerfLogUsers());
            menu.Items.Add("Перезапустить от админа", null, (_, _) => RestartAsAdmin());
        }
        menu.Items.Add("Закрыть", null, (_, _) => Close());

        ContextMenuStrip = menu;
    }

    private void Tick()
    {
        try { _snap = _hw.Read(); } catch { /* keep last */ }

        if (_enabled.Contains("fps") && _fps.Available)
        {
            int pid = (int)Win32.GetForegroundProcessId();
            _fpsValue = _fps.GetFps(pid);
            _fpsApp = _fps.GetName(pid);
            if (_fpsApp.Length > 16) _fpsApp = _fpsApp.Substring(0, 16) + "…";
        }
        else
        {
            _fpsValue = 0;
            _fpsApp = "";
        }

        _rows = BuildCurrentRows();

        if (_rows.Count != _resizedRowCount)
        {
            _resizedRowCount = _rows.Count;
            ResizeForDpi();
        }

        Render();
    }

    private void RefreshLayout()
    {
        _rows = BuildCurrentRows();
        if (_rows.Count != _resizedRowCount)
        {
            _resizedRowCount = _rows.Count;
            ResizeForDpi();
        }
        Render();
    }

    /// <summary>A sensor can be shown only if it is available under the current
    /// privileges (admin-only sensors need elevation, FPS needs admin or the
    /// "Performance Log Users" group).</summary>
    private bool IsSensorAvailable(string id)
    {
        switch (id)
        {
            case "cpu_clk":
            case "cpu_power":
                return _isAdmin;
            case "fps":
                return _fpsAvailable;
            default:
                return true;
        }
    }

    private List<Row> BuildCurrentRows()
    {
        var enabled = new HashSet<string>();
        foreach (var id in _enabled)
            if (IsSensorAvailable(id))
                enabled.Add(id);
        return OverlayRenderer.BuildRows(_snap, enabled, _fpsValue, _fpsApp);
    }

    private void Render()
    {
        if (!IsHandleCreated) return;

        float scale = DeviceDpi / 96f;
        int baseH = OverlayRenderer.HeightFor(_rows.Count);
        int w = Math.Max(1, (int)Math.Round(OverlayRenderer.BaseW * scale));
        int h = Math.Max(1, (int)Math.Round(baseH * scale));

        using var bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            g.ScaleTransform(scale, scale);
            OverlayRenderer.Draw(g, _rows, _iconFont, _bgAlpha);
        }

        ApplyLayered(bmp);
    }

    private void ApplyLayered(Bitmap bmp)
    {
        IntPtr screenDc = Win32.GetDC(IntPtr.Zero);
        IntPtr memDc = Win32.CreateCompatibleDC(screenDc);
        IntPtr hBmp = bmp.GetHbitmap(Color.FromArgb(0));
        IntPtr old = Win32.SelectObject(memDc, hBmp);
        try
        {
            var size = new Size(bmp.Width, bmp.Height);
            var ptSrc = new Point(0, 0);
            var ptDst = new Point(Left, Top);
            var blend = new Win32.BLENDFUNCTION
            {
                BlendOp = 0,
                BlendFlags = 0,
                SourceConstantAlpha = 255,
                AlphaFormat = Win32.AC_SRC_ALPHA,
            };
            Win32.UpdateLayeredWindow(Handle, screenDc, ref ptDst, ref size, memDc, ref ptSrc, 0, ref blend, Win32.ULW_ALPHA);
        }
        finally
        {
            Win32.SelectObject(memDc, old);
            Win32.DeleteObject(hBmp);
            Win32.DeleteDC(memDc);
            Win32.ReleaseDC(IntPtr.Zero, screenDc);
        }
    }

    private void RestartAsAdmin()
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = Application.ExecutablePath,
                UseShellExecute = true,
                Verb = "runas",
            };
            Process.Start(psi);
            Close();
        }
        catch
        {
            // user cancelled the UAC prompt — stay as-is
        }
    }

    /// <summary>One-time setup: add the current user to the "Performance Log Users"
    /// group so PresentMon (FPS) can run without admin rights.</summary>
    private void AddToPerfLogUsers()
    {
        string user = Environment.UserName;

        if (Privileges.IsInPerfLogUsers(user))
        {
            MessageBox.Show(this,
                "Пользователь уже в группе «Performance Log Users».\n\nЕсли FPS всё ещё не показывается — выйдите из системы и зайдите снова.",
                "GpuMonitor", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        var res = MessageBox.Show(this,
            "Добавить пользователя в группу «Performance Log Users»?\n\n" +
            "Это одноразовая настройка, после которой FPS будет показываться без прав администратора.\n" +
            "Потребуется подтвердить запрос UAC, а затем выйти и снова зайти в систему.",
            "GpuMonitor", MessageBoxButtons.OKCancel, MessageBoxIcon.Question);
        if (res != DialogResult.OK) return;

        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = "cmd.exe",
                Arguments = $"/c net localgroup \"{Privileges.GetPerfLogUsersGroupName()}\" \"{user}\" /add",
                UseShellExecute = true,
                Verb = "runas",
                CreateNoWindow = true,
            };
            Process.Start(psi);
        }
        catch
        {
            MessageBox.Show(this, "Операция отменена (запрос UAC не подтверждён).", "GpuMonitor",
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        // The elevated command runs asynchronously; poll until the user shows up in the group.
        bool ok = false;
        for (int i = 0; i < 12; i++)
        {
            System.Threading.Thread.Sleep(500);
            if (Privileges.IsInPerfLogUsers(user)) { ok = true; break; }
        }

        if (ok)
            MessageBox.Show(this,
                "Готово! Пользователь добавлен в группу «Performance Log Users».\n\n" +
                "Чтобы FPS заработал без прав администратора — выйдите из системы и зайдите снова (или перезагрузите компьютер).",
                "GpuMonitor", MessageBoxButtons.OK, MessageBoxIcon.Information);
        else
            MessageBox.Show(this,
                "Не удалось подтвердить добавление в группу. Попробуйте ещё раз и подтвердите запрос UAC.",
                "GpuMonitor", MessageBoxButtons.OK, MessageBoxIcon.Warning);
    }

    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string RunValueName = "GpuMonitor";

    private static bool IsAutoStartEnabled()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, false);
            return key?.GetValue(RunValueName) != null;
        }
        catch { return false; }
    }

    private static void SetAutoStart(bool enable)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, true)
                ?? Registry.CurrentUser.CreateSubKey(RunKeyPath);
            if (key == null) return;

            if (enable)
                key.SetValue(RunValueName, $"\"{Application.ExecutablePath}\"");
            else
                key.DeleteValue(RunValueName, false);
        }
        catch { /* ignore */ }
    }
}
