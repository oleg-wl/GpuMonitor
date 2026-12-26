using System;
using System.Management;
using System.Text;
using LibreHardwareMonitor.Hardware;

namespace GpuMonitor;

/// <summary>Snapshot of the values read from the hardware sensors.</summary>
public sealed class Snapshot
{
    public float? CpuLoad;      // %
    public float? CpuTemp;      // °C
    public float? GpuLoad;      // %
    public float? GpuTemp;      // °C
    public float? GpuMemoryUsedMb;  // MB
    public float? GpuMemoryTotalMb; // MB
    public float? RamLoad;      // %
    public float? RamUsedGb;    // GB
    public float? RamTotalGb;   // GB
    public float? GpuFanRpm;    // RPM
    public float? GpuPowerW;    // W
    public float? GpuHotSpot;        // °C
    public float? GpuMemoryJunction; // °C
    public float? GpuCoreClockMhz;   // MHz
    public float? GpuMemoryClockMhz; // MHz
    public float? CpuClockMhz;       // MHz
    public float? CpuPackagePowerW;  // W
    public string GpuName = "";
}

/// <summary>Reads CPU/GPU/RAM sensors via LibreHardwareMonitorLib.</summary>
public sealed class HardwareMonitor : IDisposable
{
    private readonly Computer _computer;
    private readonly UpdateVisitor _visitor = new();

    public HardwareMonitor()
    {
        _computer = new Computer
        {
            IsCpuEnabled = true,
            IsGpuEnabled = true,
            IsMemoryEnabled = true,
            IsMotherboardEnabled = false,
            IsControllerEnabled = false,
            IsNetworkEnabled = false,
            IsStorageEnabled = false,
            IsPsuEnabled = false,
            IsBatteryEnabled = false,
        };
        _computer.Open();
    }

    public Snapshot Read()
    {
        _computer.Accept(_visitor);

        var s = new Snapshot();
        foreach (var hw in _computer.Hardware)
        {
            switch (hw.HardwareType)
            {
                case HardwareType.Cpu:
                    s.CpuLoad ??= Get(hw, SensorType.Load, "CPU Total");
                    s.CpuTemp ??= Get(hw, SensorType.Temperature, "CPU Package")
                        ?? Get(hw, SensorType.Temperature, "Core (Tctl/Tdie)")
                        ?? Get(hw, SensorType.Temperature, "Core Average")
                        ?? First(hw, SensorType.Temperature);
                    s.CpuClockMhz ??= MaxClock(hw);
                    s.CpuPackagePowerW ??= Get(hw, SensorType.Power, "CPU Package");
                    break;

                case HardwareType.Memory:
                {
                    // Prefer physical RAM ("Total Memory") over commit charge ("Virtual Memory").
                    bool isPhysical = hw.Name.IndexOf("Total", StringComparison.OrdinalIgnoreCase) >= 0;
                    if (!isPhysical && s.RamLoad.HasValue) break;
                    var used = Get(hw, SensorType.Data, "Memory Used");
                    var avail = Get(hw, SensorType.Data, "Memory Available");
                    s.RamLoad = Get(hw, SensorType.Load, "Memory");
                    s.RamUsedGb = used;
                    if (used.HasValue && avail.HasValue)
                        s.RamTotalGb = used.Value + avail.Value;
                    break;
                }

                case HardwareType.GpuNvidia:
                case HardwareType.GpuAmd:
                case HardwareType.GpuIntel:
                    s.GpuName = hw.Name;
                    s.GpuLoad ??= Get(hw, SensorType.Load, "GPU Core");
                    s.GpuTemp ??= Get(hw, SensorType.Temperature, "GPU Core");
                    s.GpuMemoryUsedMb ??= Get(hw, SensorType.SmallData, "GPU Memory Used");
                    s.GpuMemoryTotalMb ??= Get(hw, SensorType.SmallData, "GPU Memory Total")
                        ?? Get(hw, SensorType.SmallData, "GPU Memory Dedicated");
                    s.GpuFanRpm ??= Get(hw, SensorType.Fan, "GPU Fan 1")
                        ?? Get(hw, SensorType.Fan, "GPU Fan 2")
                        ?? First(hw, SensorType.Fan);
                    s.GpuPowerW ??= Get(hw, SensorType.Power, "GPU Package")
                        ?? First(hw, SensorType.Power);
                    s.GpuHotSpot ??= Get(hw, SensorType.Temperature, "GPU Hot Spot");
                    s.GpuMemoryJunction ??= Get(hw, SensorType.Temperature, "GPU Memory Junction");
                    s.GpuCoreClockMhz ??= Get(hw, SensorType.Clock, "GPU Core");
                    s.GpuMemoryClockMhz ??= Get(hw, SensorType.Clock, "GPU Memory");
                    break;
            }
        }

        // Without the kernel driver, LHM reports CPU Package power as 0; treat as no data.
        if (s.CpuPackagePowerW.HasValue && s.CpuPackagePowerW.Value <= 0)
            s.CpuPackagePowerW = null;

        // Fallback for CPU temperature when the kernel driver is blocked
        // (e.g. Secure Boot): read the ACPI thermal zone via WMI. Works without
        // admin rights and on most laptops.
        if (!s.CpuTemp.HasValue)
            s.CpuTemp = ReadCpuTempFallback();

        return s;
    }

    private DateTime _lastAcpi = DateTime.MinValue;
    private float? _cachedAcpi;

    private float? ReadCpuTempFallback()
    {
        if ((DateTime.UtcNow - _lastAcpi).TotalSeconds < 3)
            return _cachedAcpi;

        _lastAcpi = DateTime.UtcNow;
        try
        {
            using var searcher = new ManagementObjectSearcher(
                "root\\WMI", "SELECT * FROM MSAcpi_ThermalZoneTemperature");
            foreach (ManagementObject obj in searcher.Get())
            {
                object val = obj["CurrentTemperature"];
                if (val != null)
                {
                    double kelvin = Convert.ToDouble(val) / 10.0;
                    double celsius = kelvin - 273.15;
                    // Only accept physically plausible CPU temperatures so that
                    // bogus/motherboard ACPI zones are not shown as CPU temp.
                    if (celsius >= 20 && celsius <= 110)
                    {
                        _cachedAcpi = (float)celsius;
                        return _cachedAcpi;
                    }
                }
            }
        }
        catch { /* ignore */ }
        _cachedAcpi = null;
        return null;
    }

    public void Dispose() => _computer.Close();

    /// <summary>Debug helper: returns a text dump of every hardware and sensor.</summary>
    public string DumpAllSensors()
    {
        _computer.Accept(_visitor);
        var sb = new StringBuilder();
        foreach (var hw in _computer.Hardware)
        {
            AppendHardware(sb, hw, 0);
        }
        return sb.ToString();
    }

    private static void AppendHardware(StringBuilder sb, IHardware hw, int indent)
    {
        string pad = new string(' ', indent * 2);
        sb.AppendLine($"{pad}[{hw.HardwareType}] {hw.Name}");
        foreach (var s in hw.Sensors)
            sb.AppendLine($"{pad}  {s.SensorType,-12} {s.Name,-32} = {s.Value}");
        foreach (var sub in hw.SubHardware)
            AppendHardware(sb, sub, indent + 1);
    }

    private static float? Get(IHardware hw, SensorType type, string name)
    {
        foreach (var sensor in hw.Sensors)
            if (sensor.SensorType == type && sensor.Name == name && sensor.Value.HasValue)
                return sensor.Value;
        return null;
    }

    private static float? First(IHardware hw, SensorType type)
    {
        foreach (var sensor in hw.Sensors)
            if (sensor.SensorType == type && sensor.Value.HasValue)
                return sensor.Value;
        return null;
    }

    private static float? MaxClock(IHardware hw)
    {
        float? max = null;
        foreach (var sensor in hw.Sensors)
            if (sensor.SensorType == SensorType.Clock && sensor.Value.HasValue)
                if (!max.HasValue || sensor.Value > max.Value)
                    max = sensor.Value;
        return max;
    }

    private sealed class UpdateVisitor : IVisitor
    {
        public void VisitComputer(IComputer computer) => computer.Traverse(this);
        public void VisitHardware(IHardware hardware)
        {
            hardware.Update();
            foreach (var sub in hardware.SubHardware) sub.Accept(this);
        }
        public void VisitSensor(ISensor sensor) { }
        public void VisitParameter(IParameter parameter) { }
    }
}
