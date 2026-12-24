using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using Nova.Core;

namespace Nova.App.Desktop;

public readonly record struct SystemSample(double Cpu, double Ram, long RamUsed, long RamTotal, double Gpu, double Down, double Up, double DiskRead, double DiskWrite);

/// <summary>Mide en un hilo aparte y solo mientras alguien escucha: sin widgets de sistema el coste es cero.</summary>
static class SystemMonitor
{
    [StructLayout(LayoutKind.Sequential)] struct MEMORYSTATUSEX { public int len; public uint load; public ulong total, avail, tp, ap, tv, av, ev; }
    [DllImport("kernel32.dll")] static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX m);
    [DllImport("kernel32.dll")] static extern bool GetSystemTimes(out long idle, out long kernel, out long user);
    [DllImport("pdh.dll", CharSet = CharSet.Unicode)] static extern uint PdhOpenQuery(string? src, nint user, out nint query);
    [DllImport("pdh.dll", CharSet = CharSet.Unicode)] static extern uint PdhAddEnglishCounter(nint query, string path, nint user, out nint counter);
    [DllImport("pdh.dll")] static extern uint PdhCollectQueryData(nint query);
    [DllImport("pdh.dll")] static extern uint PdhCloseQuery(nint query);
    [DllImport("pdh.dll", CharSet = CharSet.Unicode)] static extern uint PdhGetFormattedCounterArray(nint counter, uint fmt, ref int size, ref int count, nint buffer);
    [DllImport("pdh.dll")] static extern uint PdhGetFormattedCounterValue(nint counter, uint fmt, nint type, out PDH_VALUE v);
    [StructLayout(LayoutKind.Sequential)] struct PDH_VALUE { public uint status; public double value; }
    [StructLayout(LayoutKind.Sequential)] struct PDH_ITEM { public nint name; public PDH_VALUE v; }

    static event Action<SystemSample>? Listeners;
    static CancellationTokenSource? running;
    static readonly Lock Gate = new();

    public static event Action<SystemSample> Updated
    {
        add { lock (Gate) { Listeners += value; if (running is null) { running = new(); var ct = running.Token; new Thread(() => Loop(ct)) { IsBackground = true, Name = "NOVA monitor", Priority = ThreadPriority.BelowNormal }.Start(); } } }
        remove { lock (Gate) { Listeners -= value; if (Listeners is null) { running?.Cancel(); running = null; } } }
    }

    static void Loop(CancellationToken ct)
    {
        PdhOpenQuery(null, 0, out var query);
        nint C(string path) => PdhAddEnglishCounter(query, path, 0, out var c) == 0 ? c : 0;
        nint gpu = C(@"\GPU Engine(*)\Utilization Percentage"), read = C(@"\PhysicalDisk(_Total)\Disk Read Bytes/sec"), write = C(@"\PhysicalDisk(_Total)\Disk Write Bytes/sec");
        GetSystemTimes(out var i0, out var k0, out var u0);
        var net = Net(); long t0 = Environment.TickCount64;
        PdhCollectQueryData(query);
        try
        {
            while (!ct.WaitHandle.WaitOne(TimeSpan.FromSeconds(Math.Clamp(App.Settings.MonitorSeconds, 1, 60))))
            {
                GetSystemTimes(out var i1, out var k1, out var u1);
                double busy = k1 - k0 + (u1 - u0), cpu = busy > 0 ? 100 * (busy - (i1 - i0)) / busy : 0;
                (i0, k0, u0) = (i1, k1, u1);
                var mem = new MEMORYSTATUSEX { len = Marshal.SizeOf<MEMORYSTATUSEX>() }; GlobalMemoryStatusEx(ref mem);
                PdhCollectQueryData(query);
                var before = net; net = Net(); long t1 = Environment.TickCount64, down = 0, up = 0; double s = Math.Max(0.1, (t1 - t0) / 1000.0);
                foreach (var (id, n) in net) if (before.TryGetValue(id, out var b)) { down += Math.Max(0, n.Down - b.Down); up += Math.Max(0, n.Up - b.Up); } // uno recién conectado no cuenta de golpe todo lo suyo
                var sample = new SystemSample(Math.Clamp(cpu, 0, 100), mem.load, (long)(mem.total - mem.avail), (long)mem.total, Gpu(gpu), down / s, up / s, One(read), One(write));
                t0 = t1;
                Listeners?.Invoke(sample);
            }
        }
        catch (Exception ex) { Log.Error("Monitor del sistema", ex); }
        finally { PdhCloseQuery(query); }
    }

    static double One(nint c) => c != 0 && PdhGetFormattedCounterValue(c, 0x200, 0, out var v) == 0 ? v.value : 0;

    /// <summary>Como el Administrador de tareas: suma por tipo de motor y se queda con el más ocupado.</summary>
    static double Gpu(nint counter)
    {
        int size = 0, count = 0;
        if (counter == 0 || PdhGetFormattedCounterArray(counter, 0x200, ref size, ref count, 0) != 0x800007D2) return 0;
        var buffer = Marshal.AllocHGlobal(size);
        try
        {
            if (PdhGetFormattedCounterArray(counter, 0x200, ref size, ref count, buffer) != 0) return 0;
            var engines = new Dictionary<string, double>();
            for (int i = 0; i < count; i++)
            {
                var item = Marshal.PtrToStructure<PDH_ITEM>(buffer + i * Marshal.SizeOf<PDH_ITEM>());
                if (item.v.status > 1 || Marshal.PtrToStringUni(item.name) is not { } name) continue;
                int luid = name.IndexOf("_luid", StringComparison.Ordinal); var key = luid < 0 ? name : name[luid..];
                engines[key] = engines.GetValueOrDefault(key) + item.v.value;
            }
            return engines.Count == 0 ? 0 : Math.Clamp(engines.Values.Max(), 0, 100);
        }
        finally { Marshal.FreeHGlobal(buffer); }
    }

    static NetworkInterface[] adapters = []; static long adaptersRead;
    static Dictionary<string, (long Down, long Up)> Net()
    {
        var all = new Dictionary<string, (long, long)>();
        try
        {
            // Buscar los adaptadores cuesta mucho más que leer sus contadores: se repite cada 30 s.
            if (adaptersRead == 0 || Environment.TickCount64 - adaptersRead > 30_000)
            {
                // Solo adaptadores con puerta de enlace: los virtuales contarían el mismo tráfico dos veces.
                adapters = [.. NetworkInterface.GetAllNetworkInterfaces().Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback && n.GetIPProperties().GatewayAddresses.Count > 0)];
                adaptersRead = Environment.TickCount64;
            }
            foreach (var n in adapters) { var s = n.GetIPStatistics(); all[n.Id] = (s.BytesReceived, s.BytesSent); }
        }
        catch (NetworkInformationException) { adaptersRead = 0; } // se desconectó un adaptador
        return all;
    }
}
