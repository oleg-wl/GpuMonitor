using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;

namespace GpuMonitor;

/// <summary>
/// Runs PresentMon in the background, parses its CSV output and reports the
/// frames-per-second of any captured process (frames presented during the
/// last second).
/// </summary>
public sealed class FpsMonitor : IDisposable
{
    private const int WindowMs = 1000;

    private Process _process;
    private readonly object _lock = new();
    private readonly Dictionary<int, Queue<long>> _frames = new();
    private readonly Dictionary<int, string> _names = new();
    private bool _headerParsed;
    private int _pidIdx = -1;
    private int _appIdx = -1;
    private volatile bool _started;
    private string _lastError = "";

    public bool Available => _started;
    public string LastError => _lastError;

    public void Start(string presentMonPath)
    {
        if (_started) return;
        if (string.IsNullOrEmpty(presentMonPath) || !File.Exists(presentMonPath))
        {
            _lastError = "PresentMon.exe не найден";
            return;
        }

        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = presentMonPath,
                Arguments = "--output_stdout --exclude_dropped --no_console_stats --stop_existing_session",
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
                WorkingDirectory = Path.GetDirectoryName(presentMonPath) ?? "",
            };

            var p = new Process { StartInfo = psi, EnableRaisingEvents = true };
            p.OutputDataReceived += OnOutput;
            p.ErrorDataReceived += OnError;
            p.Start();
            p.BeginOutputReadLine();
            p.BeginErrorReadLine();
            _process = p;
            _started = true;
        }
        catch (Exception ex)
        {
            _lastError = ex.Message;
        }
    }

    private void OnError(object sender, DataReceivedEventArgs e)
    {
        if (!string.IsNullOrEmpty(e.Data)) _lastError = e.Data;
    }

    private void OnOutput(object sender, DataReceivedEventArgs e)
    {
        if (e.Data != null) ProcessLine(e.Data);
    }

    private void ProcessLine(string line)
    {
        if (line.Length == 0) return;
        string[] cols = line.Split(',');

        if (!_headerParsed)
        {
            for (int i = 0; i < cols.Length; i++)
            {
                string c = cols[i].Trim().Trim('"');
                if (c.Equals("ProcessID", StringComparison.OrdinalIgnoreCase)) _pidIdx = i;
                else if (c.Equals("Application", StringComparison.OrdinalIgnoreCase)) _appIdx = i;
            }
            _headerParsed = true;
            return;
        }

        if (_pidIdx < 0 || _pidIdx >= cols.Length) return;
        if (!int.TryParse(cols[_pidIdx].Trim(), out int pid)) return;

        string name = (_appIdx >= 0 && _appIdx < cols.Length)
            ? cols[_appIdx].Trim().Trim('"')
            : pid.ToString();

        long now = Environment.TickCount64;
        lock (_lock)
        {
            if (!_frames.TryGetValue(pid, out var q))
            {
                q = new Queue<long>();
                _frames[pid] = q;
            }
            q.Enqueue(now);
            while (q.Count > 0 && now - q.Peek() > WindowMs) q.Dequeue();
            _names[pid] = name;
        }
    }

    public int GetFps(int pid)
    {
        lock (_lock)
        {
            if (!_frames.TryGetValue(pid, out var q)) return 0;
            long now = Environment.TickCount64;
            while (q.Count > 0 && now - q.Peek() > WindowMs) q.Dequeue();
            return q.Count;
        }
    }

    public string GetName(int pid)
    {
        lock (_lock)
            return _names.TryGetValue(pid, out var n) ? n : "";
    }

    public void Dispose()
    {
        try
        {
            var p = _process;
            if (p != null && !p.HasExited)
            {
                p.Kill();
                p.WaitForExit(2000);
            }
            p?.Dispose();
        }
        catch { /* ignore */ }
    }
}
