using System.Runtime.InteropServices;

namespace Nova.App.Shell;

/// <summary>Brillo de todas las pantallas: por DDC/CI o, si está en HDR, con el nivel de blanco de Windows, porque en HDR el monitor acepta el brillo pero no lo aplica. shortcut: no cubre la pantalla interna de un portátil, añadir WMI si hace falta.</summary>
static class Brightness
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] struct PHYSICAL { public nint h; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string name; }
    delegate bool MonitorProc(nint m, nint dc, nint r, nint l);
    [DllImport("user32.dll")] static extern bool EnumDisplayMonitors(nint dc, nint clip, MonitorProc cb, nint l);
    [DllImport("dxva2.dll")] static extern bool GetNumberOfPhysicalMonitorsFromHMONITOR(nint m, out uint n);
    [DllImport("dxva2.dll", CharSet = CharSet.Unicode)] static extern bool GetPhysicalMonitorsFromHMONITOR(nint m, uint n, [Out] PHYSICAL[] p);
    [DllImport("dxva2.dll")] static extern bool GetMonitorBrightness(nint h, out uint min, out uint now, out uint max);
    [DllImport("dxva2.dll")] static extern bool SetMonitorBrightness(nint h, uint v);
    [DllImport("dxva2.dll")] static extern bool DestroyPhysicalMonitor(nint h);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool GetMonitorInfoW(nint m, ref INFO i);
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] struct INFO { public int size; public RECT all, work; public uint flags; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string device; }
    [DllImport("user32.dll")] static extern int GetDisplayConfigBufferSizes(uint flags, out uint paths, out uint modes);
    [DllImport("user32.dll")] static extern int QueryDisplayConfig(uint flags, ref uint paths, byte[] path, ref uint modes, byte[] mode, nint topology);
    [DllImport("user32.dll")] static extern int DisplayConfigGetDeviceInfo(byte[] packet);
    [DllImport("user32.dll")] static extern int DisplayConfigSetDeviceInfo(byte[] packet);

    const int PathSize = 72, ModeSize = 64, SourceName = 1, ColorInfo = 9, WhiteLevel = 11, SetWhiteLevel = unchecked((int)0xFFFFFFEE); // el último no está documentado; es el que mueve la configuración de Windows
    const int WhiteMin = 1000, WhiteMax = 6000; // de 80 a 480 nits, como el control de Windows

    /// <summary>Paquetes para leer y cambiar el blanco de cada pantalla que está en HDR, por nombre de dispositivo.</summary>
    static Dictionary<string, Func<int, byte[]>> HdrScreens()
    {
        var found = new Dictionary<string, Func<int, byte[]>>();
        if (GetDisplayConfigBufferSizes(2, out var paths, out var modes) != 0) return found;
        var all = new byte[paths * PathSize]; if (QueryDisplayConfig(2, ref paths, all, ref modes, new byte[modes * ModeSize], 0) != 0) return found;
        for (int i = 0; i < paths; i++)
        {
            int at = i * PathSize;
            byte[] Packet(int type, int size, int from) { var b = new byte[size]; BitConverter.TryWriteBytes(b, type); BitConverter.TryWriteBytes(b.AsSpan(4), size); all.AsSpan(from, 12).CopyTo(b.AsSpan(8)); return b; }
            var name = Packet(SourceName, 84, at); var color = Packet(ColorInfo, 32, at + 20);
            if (DisplayConfigGetDeviceInfo(name) == 0 && DisplayConfigGetDeviceInfo(color) == 0 && (color[20] & 2) != 0) found[System.Text.Encoding.Unicode.GetString(name, 20, 64).Split('\0')[0]] = type => Packet(type, type == WhiteLevel ? 24 : 28, at + 20);
        }
        return found;
    }

    static int? White(Func<int, byte[]> packet, int? set)
    {
        var read = packet(WhiteLevel); if (DisplayConfigGetDeviceInfo(read) != 0) return null;
        if (set is { } v) { var write = packet(SetWhiteLevel); BitConverter.TryWriteBytes(write.AsSpan(20), WhiteMin + (WhiteMax - WhiteMin) * v / 100); write[24] = 1; DisplayConfigSetDeviceInfo(write); }
        return Math.Clamp((BitConverter.ToInt32(read, 20) - WhiteMin) * 100 / (WhiteMax - WhiteMin), 0, 100);
    }

    static readonly Lock Bus = new(); // los monitores contestan despacio y de uno en uno
    static readonly Latest Wanted = new(v => Each(v));

    static int? Each(int? set)
    {
        lock (Bus)
        {
            int? result = null; var hdr = HdrScreens();
            EnumDisplayMonitors(0, 0, (m, _, _, _) =>
            {
                var info = new INFO { size = Marshal.SizeOf<INFO>() };
                if (GetMonitorInfoW(m, ref info) && hdr.TryGetValue(info.device, out var packet) && White(packet, set) is { } white) { result ??= white; return true; }
                if (!GetNumberOfPhysicalMonitorsFromHMONITOR(m, out var n)) return true;
                var p = new PHYSICAL[n]; if (!GetPhysicalMonitorsFromHMONITOR(m, n, p)) return true;
                foreach (var x in p) { if (GetMonitorBrightness(x.h, out var min, out var now, out var max) && max > min) { if (set is { } v) SetMonitorBrightness(x.h, min + (uint)((max - min) * v / 100)); result ??= (int)((now - min) * 100 / (max - min)); } DestroyPhysicalMonitor(x.h); }
                return true;
            }, 0);
            return result;
        }
    }

    /// <returns>null si ningún monitor admite el ajuste.</returns>
    public static Task<int?> GetAsync() => Task.Run(() => Each(null));
    public static void Set(int percent) => Wanted.Set(percent);
}
