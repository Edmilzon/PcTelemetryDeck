using System.Runtime.InteropServices;
using LibreHardwareMonitor.Hardware;

namespace PcTelemetryDeck;

/// <summary>
/// Lee CPU, GPU, RAM y red con LibreHardwareMonitor de forma tolerante:
/// si un sensor no existe o falla, se devuelven ceros (la web muestra "--").
/// </summary>
public sealed class HardwareReader : IDisposable
{
    private readonly Computer _computer;
    private HardwareSnapshot _last = HardwareSnapshot.Empty;

    public HardwareReader()
    {
        _computer = new Computer
        {
            IsCpuEnabled = true,
            IsGpuEnabled = true,
            IsMemoryEnabled = true,
            IsNetworkEnabled = true
        };
        _computer.Open();
    }

    /// <summary>Nunca lanza: ante un fallo devuelve la última lectura válida.</summary>
    public HardwareSnapshot Read()
    {
        try
        {
            _last = ReadCore();
        }
        catch
        {
            // Un sensor bloqueado no debe tumbar el panel.
        }
        return _last;
    }

    private HardwareSnapshot ReadCore()
    {
        float cpuLoad = 0, cpuTemp = 0, cpuClock = 0;
        float gpuLoad = 0, gpuTemp = 0, vramUsed = 0, vramTotal = 0;
        float netDown = 0, netUp = 0;

        foreach (var hardware in _computer.Hardware)
        {
            try
            {
                hardware.Update();
                foreach (var sub in hardware.SubHardware) sub.Update();
            }
            catch
            {
                continue;
            }

            var sensors = hardware.Sensors.Concat(hardware.SubHardware.SelectMany(s => s.Sensors))
                                         .Where(s => s.Value.HasValue)
                                         .ToList();

            if (sensors.Count == 0) continue;

            switch (hardware.HardwareType)
            {
                case HardwareType.Cpu:
                    cpuLoad = Math.Max(cpuLoad, LoadValue(sensors, "CPU Total"));
                    cpuTemp = Math.Max(cpuTemp, TemperatureValue(sensors, "Tctl", "Tdie", "Package", "Core"));
                    cpuClock = Math.Max(cpuClock, ClockValue(sensors));
                    break;

                case HardwareType.GpuNvidia:
                case HardwareType.GpuAmd:
                case HardwareType.GpuIntel:
                    float load = LoadValue(sensors, "GPU Core");
                    float temp = TemperatureValue(sensors, "GPU Core", "GPU");
                    float used = SmallDataValue(sensors, "GPU Memory Used", "D3D Dedicated Memory Used", "GPU Memory Allocated");
                    float total = SmallDataValue(sensors, "GPU Memory Total", "D3D Dedicated Memory Total");

                    // Si hay iGPU + dedicada, quedarse con la que tenga más VRAM.
                    if (total > vramTotal || (total == vramTotal && load > gpuLoad))
                    {
                        gpuLoad = load;
                        gpuTemp = temp;
                        vramUsed = used;
                        vramTotal = total;
                    }
                    break;

                case HardwareType.Memory:
                    // LHM a veces no expone "Memory Used" correctamente.
                    // Usamos siempre GlobalMemoryStatusEx para coincidir con el Administrador de tareas.
                    break;

                case HardwareType.Network:
                    if (IsVirtualAdapter(hardware.Name)) break;
                    netDown += ThroughputValue(sensors, "Download Speed");
                    netUp += ThroughputValue(sensors, "Upload Speed");
                    break;
            }
        }

        // Total de RAM física real del sistema (coincide con Administrador de tareas)
        float ramTotal = 0, ramUsed = 0, ramAvailable = 0;
        float virtualTotal = 0, virtualUsed = 0;
        float ramMhz = RamSpeedMhz();
        try
        {
            var status = new MemoryStatusEx { Length = (uint)Marshal.SizeOf<MemoryStatusEx>() };
            if (GlobalMemoryStatusEx(ref status))
            {
                ramTotal = status.TotalPhysical / 1024f / 1024f / 1024f;
                ramAvailable = status.AvailablePhysical / 1024f / 1024f / 1024f;
                ramUsed = (status.TotalPhysical - status.AvailablePhysical) / 1024f / 1024f / 1024f;

                virtualTotal = status.TotalPageFile / 1024f / 1024f / 1024f;
                virtualUsed = (status.TotalPageFile - status.AvailablePageFile) / 1024f / 1024f / 1024f;
            }
        }
        catch { }

        return new HardwareSnapshot(
            Round(cpuLoad, 1),
            Round(cpuTemp, 1),
            Round(cpuClock, 0),
            Round(gpuLoad, 1),
            Round(gpuTemp, 1),
            Round(vramUsed, 0),
            Round(vramTotal, 0),
            Round(ramUsed, 2),
            Round(ramTotal, 1),
            Round(ramMhz, 0),
            Round(virtualUsed, 2),
            Round(virtualTotal, 1),
            Round(netDown / 1024f, 1),
            Round(netUp / 1024f, 1));
    }

    // -----------------------------------------------------------------------
    //  Búsqueda de sensores
    // -----------------------------------------------------------------------

    // Valor del primer sensor que coincida con alguno de los nombres; si no hay,
    // el máximo de ese tipo (más robusto ante cambios de nombre en LHM).
    private static float LoadValue(List<ISensor> sensors, params string[] names)
    {
        foreach (var name in names)
        {
            var matches = sensors.Where(s => s.SensorType == SensorType.Load &&
                                             s.Name.Contains(name, StringComparison.OrdinalIgnoreCase))
                                 .Select(s => s.Value!.Value)
                                 .ToList();
            if (matches.Count > 0) return matches.Max();
        }
        return MaxOfType(sensors, SensorType.Load);
    }

    private static float TemperatureValue(List<ISensor> sensors, params string[] names)
    {
        var temps = sensors.Where(s => s.SensorType == SensorType.Temperature).ToList();
        if (temps.Count == 0) return 0;

        float best = 0;
        foreach (var sensor in temps)
        {
            if (names.Any(n => sensor.Name.Contains(n, StringComparison.OrdinalIgnoreCase)))
                best = Math.Max(best, sensor.Value!.Value);
        }
        return best > 0 ? best : temps.Max(s => s.Value!.Value);
    }

    private static float ClockValue(List<ISensor> sensors)
    {
        var clocks = sensors.Where(s => s.SensorType == SensorType.Clock).ToList();
        if (clocks.Count == 0) return 0;

        var cores = clocks.Where(s => s.Name.Contains("Core", StringComparison.OrdinalIgnoreCase)).ToList();
        var source = cores.Count > 0 ? cores : clocks;
        return source.Max(s => s.Value!.Value);
    }

    private static float SmallDataValue(List<ISensor> sensors, params string[] names)
    {
        foreach (var name in names)
        {
            var match = sensors.FirstOrDefault(s => s.SensorType == SensorType.SmallData &&
                                                    s.Name.Contains(name, StringComparison.OrdinalIgnoreCase));
            if (match is not null) return match.Value!.Value;
        }
        return 0;
    }

    private static float DataValue(List<ISensor> sensors, string name)
    {
        var match = sensors.FirstOrDefault(s => s.SensorType == SensorType.Data &&
                                                s.Name.Contains(name, StringComparison.OrdinalIgnoreCase));
        return match?.Value ?? 0;
    }

    private static float DataValue(List<ISensor> sensors, params string[] names)
    {
        foreach (var name in names)
        {
            var match = sensors.FirstOrDefault(s => s.SensorType == SensorType.Data &&
                                                    s.Name.Contains(name, StringComparison.OrdinalIgnoreCase));
            if (match is not null) return match.Value!.Value;
        }
        return 0;
    }

    private static float ThroughputValue(List<ISensor> sensors, string name)
    {
        var match = sensors.FirstOrDefault(s => s.SensorType == SensorType.Throughput &&
                                                s.Name.Contains(name, StringComparison.OrdinalIgnoreCase));
        return match?.Value ?? 0;
    }

    private static float MaxOfType(List<ISensor> sensors, SensorType type)
    {
        var values = sensors.Where(s => s.SensorType == type).Select(s => s.Value!.Value).ToList();
        return values.Count > 0 ? values.Max() : 0;
    }

    // -----------------------------------------------------------------------
    //  Velocidad de la RAM (SMBIOS, tabla tipo 17). Se lee una sola vez.
    // -----------------------------------------------------------------------

    private const uint FirmwareTableProviderSignature = 0x52534D42; // 'RSMB'
    private static float? _ramSpeed;

    private static float RamSpeedMhz()
    {
        if (_ramSpeed.HasValue) return _ramSpeed.Value;

        float best = 0;
        try
        {
            foreach (int speed in SmbiosMemorySpeeds())
                if (speed > best) best = speed;
        }
        catch { /* sin SMBIOS: se queda a 0 y la web muestra -- */ }

        _ramSpeed = best;
        return best;
    }

    private static IEnumerable<int> SmbiosMemorySpeeds()
    {
        uint size = GetSystemFirmwareTable(FirmwareTableProviderSignature, 0, null, 0);
        if (size == 0 || size > 4 * 1024 * 1024) yield break;

        var buffer = new byte[size];
        if (GetSystemFirmwareTable(FirmwareTableProviderSignature, 0, buffer, size) != size) yield break;

        // RawSMBIOSData: 4 bytes de cabecera + 4 bytes con el tamaño de la tabla.
        int length = BitConverter.ToInt32(buffer, 4);
        int end = Math.Min(buffer.Length, 8 + Math.Max(0, length));
        int i = 8;

        while (i + 4 <= end)
        {
            byte type = buffer[i];
            byte len = buffer[i + 1];
            if (len < 4) break;

            // Tipo 17 = Memory Device.
            if (type == 17 && len >= 0x17)
            {
                ushort speed = BitConverter.ToUInt16(buffer, i + 0x15);
                // SMBIOS 3.3+: velocidad configurada (manda sobre la nominal).
                ushort configured = len >= 0x22 ? BitConverter.ToUInt16(buffer, i + 0x20) : (ushort)0;

                int value = configured is > 0 and not 0xFFFF ? configured : speed;
                if (value is > 0 and not 0xFFFF) yield return value;
            }

            // Saltar las cadenas hasta el doble cero.
            int p = i + len;
            while (p + 1 < end && !(buffer[p] == 0 && buffer[p + 1] == 0)) p++;
            i = p + 2;
        }
    }

    private static bool IsVirtualAdapter(string name) =>
        name.Contains("Virtual", StringComparison.OrdinalIgnoreCase) ||
        name.Contains("Loopback", StringComparison.OrdinalIgnoreCase) ||
        name.Contains("Hyper-V", StringComparison.OrdinalIgnoreCase) ||
        name.Contains("VMware", StringComparison.OrdinalIgnoreCase) ||
        name.Contains("VirtualBox", StringComparison.OrdinalIgnoreCase) ||
        name.Contains("TAP-", StringComparison.OrdinalIgnoreCase) ||
        name.Contains("Bluetooth", StringComparison.OrdinalIgnoreCase) ||
        name.Contains("WAN Miniport", StringComparison.OrdinalIgnoreCase);

    private static float Round(float value, int digits) =>
        float.IsFinite(value) ? MathF.Round(value, digits) : 0;

    // -----------------------------------------------------------------------
    //  P/Invoke para memoria del sistema
    // -----------------------------------------------------------------------

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatusEx
    {
        public uint Length;
        public uint MemoryLoad;
        public ulong TotalPhysical;
        public ulong AvailablePhysical;
        public ulong TotalPageFile;
        public ulong AvailablePageFile;
        public ulong TotalVirtual;
        public ulong AvailableVirtual;
        public ulong AvailableExtendedVirtual;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatusEx buffer);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern uint GetSystemFirmwareTable(uint provider, uint tableId, byte[]? buffer, uint size);

    public void Dispose() => _computer.Close();
}

public record HardwareSnapshot(
    float CpuLoad, float CpuTemp, float CpuClock,
    float GpuLoad, float GpuTemp, float VramUsed, float VramTotal,
    float RamUsed, float RamTotal, float RamMhz,
    float VirtualUsed, float VirtualTotal,
    float NetDownKBs, float NetUpKBs)
{
    public static readonly HardwareSnapshot Empty = new(0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0);
}
