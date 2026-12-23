using System.Runtime.InteropServices;

namespace Nova.App.Shell;

[ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IMMDeviceEnumerator { IMMDeviceCollection EnumAudioEndpoints(int flow, int state); [PreserveSig] int GetDefaultAudioEndpoint(int flow, int role, out IMMDevice? device); }
[ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IMMDeviceCollection { uint GetCount(); IMMDevice Item(uint i); }
[ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IMMDevice { [return: MarshalAs(UnmanagedType.IUnknown)] object Activate(in Guid iid, int context, nint p); IPropertyStore OpenPropertyStore(int access); [return: MarshalAs(UnmanagedType.LPWStr)] string GetId(); }
[ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IAudioEndpointVolume
{
    void Register(nint n); void Unregister(nint n); uint GetChannelCount(); void SetLevel(float db, in Guid c); void SetScalar(float v, in Guid c); float GetLevel(); float GetScalar();
    void SetChannelLevel(uint n, float db, in Guid c); void SetChannelScalar(uint n, float v, in Guid c); float GetChannelLevel(uint n); float GetChannelScalar(uint n);
    [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool m, in Guid c); [return: MarshalAs(UnmanagedType.Bool)] bool GetMute();
}
[ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IAudioSessionManager2 { void A(nint a, uint b, nint c); void B(nint a, uint b, nint c); IAudioSessionEnumerator GetSessionEnumerator(); }
[ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IAudioSessionEnumerator { int GetCount(); [return: MarshalAs(UnmanagedType.IUnknown)] object GetSession(int i); }
[ComImport, Guid("BFB7FF88-7239-4FC9-8FA2-07C950BE9C6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IAudioSessionControl2
{
    int GetState(); [return: MarshalAs(UnmanagedType.LPWStr)] string GetDisplayName(); void SetDisplayName(nint a, nint b); void GetIconPath(out nint a); void SetIconPath(nint a, nint b); Guid GetGroup(); void SetGroup(nint a, nint b); void Register(nint a); void Unregister(nint a);
    void GetIdentifier(out nint a); void GetInstanceIdentifier(out nint a); [PreserveSig] int GetProcessId(out uint pid); [PreserveSig] int IsSystemSounds();
}
[ComImport, Guid("87CE5498-68D6-44E5-9215-6DA47EF883D8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface ISimpleAudioVolume { void SetVolume(float v, in Guid c); float GetVolume(); void SetMute([MarshalAs(UnmanagedType.Bool)] bool m, in Guid c); [return: MarshalAs(UnmanagedType.Bool)] bool GetMute(); }
/// <summary>Interfaz no documentada, estable desde Windows 7, que usa el propio panel de sonido para cambiar la salida.</summary>
[ComImport, Guid("F8679F50-850A-41CF-9C72-430F290290C8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IPolicyConfig { void A(); void B(); void C(); void D(); void E(); void F(); void G(); void H(); void I(); void J(); [PreserveSig] int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string id, int role); }

public sealed record AudioDevice(string Id, string Name, bool IsDefault);

/// <summary>Aplica un porcentaje fuera del hilo de la interfaz. Al arrastrar un deslizador solo cuenta el último valor.</summary>
sealed class Latest(Action<int> apply)
{
    readonly Lock gate = new(); int wanted = -1;
    public void Set(int percent) { Interlocked.Exchange(ref wanted, percent); _ = Task.Run(() => { lock (gate) { int v = Interlocked.Exchange(ref wanted, -1); if (v >= 0) try { apply(v); } catch (COMException ex) { Core.Log.Error("Deslizador", ex); } } }); }
}

/// <summary>Volumen general, salida predeterminada y volumen por aplicación.</summary>
static class Audio
{
    static IMMDeviceEnumerator Devices() => (IMMDeviceEnumerator)Activator.CreateInstance(Type.GetTypeFromCLSID(new("BCDE0395-E52F-467C-8E3D-C4579291692E"))!)!;
    static IMMDevice? Default(bool microphone) => Devices().GetDefaultAudioEndpoint(microphone ? 1 : 0, 1, out var d) == 0 ? d : null;
    static T Activate<T>(IMMDevice d) => (T)d.Activate(typeof(T).GUID, 23, 0);

    /// <returns>null si no hay altavoces o micrófono.</returns>
    public static IAudioEndpointVolume? Master(bool microphone = false) { try { return Default(microphone) is { } d ? Activate<IAudioEndpointVolume>(d) : null; } catch (COMException) { return null; } }

    public static List<AudioDevice> Outputs()
    {
        var current = Default(false)?.GetId(); var all = Devices().EnumAudioEndpoints(0, 1); var list = new List<AudioDevice>();
        for (uint i = 0; i < all.GetCount(); i++)
        {
            var d = all.Item(i); var id = d.GetId();
            list.Add(new(id, WindowTracker.Text(d.OpenPropertyStore(0), new("A45C254E-DF1C-4EFD-8020-67D146A850E0"), 14) ?? "Salida de audio", id == current));
        }
        return list;
    }

    public static void Use(string id)
    {
        var policy = (IPolicyConfig)Activator.CreateInstance(Type.GetTypeFromCLSID(new("870AF99C-171D-4F9E-AF0D-E63DF40C2BC9"))!)!;
        for (int role = 0; role < 3; role++) policy.SetDefaultEndpoint(id, role);
    }

    /// <summary>Una entrada por aplicación: algunas abren varias sesiones y se mueven juntas.</summary>
    public static List<(string Launch, List<ISimpleAudioVolume> Volumes)> Apps()
    {
        var map = new Dictionary<string, List<ISimpleAudioVolume>>(StringComparer.OrdinalIgnoreCase);
        if (Default(false) is not { } device) return [];
        var sessions = Activate<IAudioSessionManager2>(device).GetSessionEnumerator();
        for (int i = 0; i < sessions.GetCount(); i++)
        {
            var s = sessions.GetSession(i); var c = (IAudioSessionControl2)s;
            if (c.GetState() == 2 || c.IsSystemSounds() == 0 || c.GetProcessId(out var pid) < 0 || Native.ProcessPath(pid) is not { } exe) continue;
            var launch = WindowTracker.LaunchOf(pid, exe);
            if (!map.TryGetValue(launch, out var v)) map[launch] = v = [];
            v.Add((ISimpleAudioVolume)s);
        }
        return [.. map.Select(m => (m.Key, m.Value))];
    }
}

/// <summary>Brillo de los monitores externos por DDC/CI. shortcut: no cubre la pantalla interna de un portátil, añadir WMI si hace falta.</summary>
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

    static readonly Lock Bus = new(); // los monitores contestan despacio y de uno en uno
    static readonly Latest Wanted = new(v => Each(v));

    static int? Each(int? set)
    {
        lock (Bus)
        {
            int? result = null;
            EnumDisplayMonitors(0, 0, (m, _, _, _) =>
            {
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
