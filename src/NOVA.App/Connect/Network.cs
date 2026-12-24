using System.Collections.Concurrent;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using Nova.Core;
using Windows.Devices.Enumeration;

namespace Nova.App.Connect;

/// <param name="Shares">Responde donde se comparten carpetas. No dice si dejará entrar.</param>
sealed record Neighbour(string Name, string Address, bool Shares, bool Web, bool Router, bool Me);
sealed record Share(string Name, string About);

/// <summary>Carpetas compartidas y equipos de la red. Las cuentas y las contraseñas las pide y las guarda Windows: NOVA no llega a verlas.</summary>
static class Network
{
    // ---------- Conectar ----------

    /// <summary>Entra en una carpeta o un equipo; si hace falta cuenta, Windows la pide.</summary>
    /// <param name="letter">«Z:» para verla como una unidad, también al volver a encender.</param>
    /// <returns>0, o el error de Windows.</returns>
    public static Task<int> ConnectAsync(nint window, string path, string? letter = null, bool otherAccount = false) => Task.Run(() =>
    { var r = new NETRESOURCE { type = letter is null && NetPath.IsHost(path) ? 0 : 1, local = letter, remote = NetPath.IsHost(path) ? path + @"\IPC$" : path }; return WNetAddConnection3(window, ref r, null, null, 0x8 | (otherAccount ? 0x10 : 0) | (letter is null ? 0x4 : 0x1)); });
    /// <param name="name">La ruta o la letra.</param>
    public static Task<int> DisconnectAsync(string name) => Task.Run(() => WNetCancelConnection2(name.TrimEnd('\\'), name.Contains(':') ? 1 : 0, false));
    public static string Explain(int error) => error switch
    {
        5 => "Ese equipo no te deja entrar con tu cuenta.", 53 or 51 or 1231 => "No se encuentra ese equipo. Comprueba que está encendido y en la misma red.", 67 => "Ese equipo no comparte ninguna carpeta con ese nombre.", 86 or 1326 => "El usuario o la contraseña no son correctos.",
        1219 => "Ya estás conectado a ese equipo con otra cuenta. Desconéctalo antes de entrar con una distinta.", 2401 or 2404 => "Hay archivos abiertos en esa ubicación. Ciérralos y vuelve a probar.", 2250 => "Esa ubicación ya no estaba conectada.", _ => new System.ComponentModel.Win32Exception(error).Message,
    };
    public static string? RemoteOf(string root) { int n = 512; var s = new StringBuilder(n); return WNetGetConnection(root[..2], s, ref n) == 0 ? s.ToString() : null; }
    /// <summary>Las rutas de red abiertas ahora mismo en esta sesión de Windows, tengan letra o no.</summary>
    public static HashSet<string> Connected()
    {
        var all = new HashSet<string>(StringComparer.OrdinalIgnoreCase); if (WNetOpenEnum(1, 1, 0, 0, out var e) != 0) return all; int size = 16384; var p = Marshal.AllocHGlobal(size);
        try { while (true) { int count = -1, bytes = size; if (WNetEnumResource(e, ref count, p, ref bytes) != 0) return all; for (int i = 0; i < count; i++) if (Marshal.PtrToStructure<NETRESOURCE>(p + i * Marshal.SizeOf<NETRESOURCE>()).remote is { } r) all.Add(r); } }
        finally { Marshal.FreeHGlobal(p); WNetCloseEnum(e); }
    }
    /// <summary>Qué carpetas comparte un equipo, sin las ocultas ni las de administración.</summary>
    public static Task<(List<Share> Shares, int Error)> SharesAsync(string host) => Task.Run(() =>
    {
        var l = new List<Share>(); int resume = 0, error = NetShareEnum(@"\\" + host, 1, out var p, -1, out int n, out _, ref resume); if (error != 0) return (l, error);
        try { for (int i = 0; i < n; i++) { var s = Marshal.PtrToStructure<SHARE_INFO_1>(p + i * Marshal.SizeOf<SHARE_INFO_1>()); if ((s.type & 0xFF) == 0 && s.type >= 0 && !s.name.EndsWith('$')) l.Add(new(s.name, s.remark ?? "")); } } finally { NetApiBufferFree(p); }
        return (l, 0);
    });

    // ---------- Quién hay ----------

    public static async Task<bool> AnswersAsync(string host, int port = 445, int wait = 1200) { using var c = new TcpClient(); using var t = new CancellationTokenSource(wait); try { await c.ConnectAsync(host, port, t.Token); return true; } catch (Exception ex) when (ex is SocketException or OperationCanceledException) { return false; } }

    /// <summary>La red por la que se sale: es la única en la que se mira.</summary>
    static (IPAddress Address, int Prefix, IPAddress? Gateway)? Local()
    {
#if DEBUG
        // Para probar sin preguntar a la red de verdad.
        if (Environment.GetEnvironmentVariable("NOVA_NET") is { Length: > 0 } test) return (IPAddress.Parse(test), 29, null);
#endif
        foreach (var n in NetworkInterface.GetAllNetworkInterfaces().Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType is not (NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel or NetworkInterfaceType.Ppp)))
        { var p = n.GetIPProperties(); if (p.GatewayAddresses.Select(g => g.Address).FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork && !a.Equals(IPAddress.Any)) is { } gate && p.UnicastAddresses.FirstOrDefault(a => a.Address.AddressFamily == AddressFamily.InterNetwork) is { } mine) return (mine.Address, mine.PrefixLength, gate); }
        return null;
    }
    public static bool HasNetwork => Local() is not null;
    /// <summary>Si Windows tiene la red como pública: un bar, un hotel…</summary>
    public static bool IsPublic()
    {
        try { dynamic m = Activator.CreateInstance(Type.GetTypeFromCLSID(new("DCB00C01-570F-4A9B-8D69-199FDBA5723B"))!)!; foreach (dynamic n in m.GetNetworks(1)) if ((int)n.GetCategory() == 0) return true; return false; }
        catch (Exception ex) when (ex is COMException or InvalidCastException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException) { return false; }
    }

    /// <summary>Pregunta «¿hay alguien?» a cada dirección de la red propia y anota quién contesta y cómo se llama. No entra en ningún equipo.</summary>
    public static async Task<List<Neighbour>> ScanAsync(IProgress<string> progress, CancellationToken ct)
    {
        if (Local() is not { } net) return []; var alive = new ConcurrentDictionary<string, byte>(); var names = NamesAsync(ct); int asked = 0; var all = NetPath.Neighbours(net.Address, net.Prefix).ToList(); alive[net.Address.ToString()] = 1;
        await Parallel.ForEachAsync(all, new ParallelOptions { MaxDegreeOfParallelism = 64, CancellationToken = ct }, async (a, c) =>
        { using var p = new Ping(); try { if ((await p.SendPingAsync(a, TimeSpan.FromMilliseconds(700), cancellationToken: c)).Status == IPStatus.Success) alive[a.ToString()] = 1; } catch (PingException) { } int n = Interlocked.Increment(ref asked); if (n % 20 == 0) progress.Report($"Preguntando: {n} de {all.Count}"); });
        foreach (var a in Known()) if (all.Contains(a)) alive[a.ToString()] = 1; progress.Report("Averiguando los nombres…"); var said = await names;
        var found = await Task.WhenAll(alive.Keys.Select(async a =>
        {
            var shares = AnswersAsync(a, 445, 700); var web = AnswersAsync(a, 80, 700); bool me = a == net.Address.ToString(), router = a == net.Gateway?.ToString(); var name = me ? Environment.MachineName : said.GetValueOrDefault(a) ?? await NameAsync(a) ?? (router ? "Router" : "Sin nombre"); return new Neighbour(name, a, await shares, await web, router, me);
        })).WaitAsync(ct);
        return [.. found.OrderByDescending(n => n.Me).ThenByDescending(n => n.Shares).ThenBy(n => n.Name == "Sin nombre").ThenBy(n => n.Name, StringComparer.CurrentCultureIgnoreCase)];
    }
    static async Task<string?> NameAsync(string address)
    { var ask = Dns.GetHostEntryAsync(address); _ = ask.ContinueWith(t => t.Exception, TaskScheduler.Default); // si contesta tarde con un error, ya da igual
        try { var e = await ask.WaitAsync(TimeSpan.FromSeconds(2)); return e.HostName == address ? null : e.HostName.Split('.')[0]; } catch (Exception ex) when (ex is SocketException or TimeoutException or ArgumentException) { return null; } }
    /// <summary>Teles, altavoces, impresoras y equipos que anuncian su nombre.</summary>
    static async Task<Dictionary<string, string>> NamesAsync(CancellationToken ct)
    {
        var names = new Dictionary<string, string>();
#if DEBUG
        if (Environment.GetEnvironmentVariable("NOVA_NET") is { Length: > 0 }) return names;
#endif
        const string ip = "System.Devices.IpAddress"; foreach (var protocol in new[] { "{0e261de4-12f0-46e6-91ba-428607ccef64}", "{782232aa-a2f9-4993-971b-aedc551346b0}" }) // UPnP y WSD
            try { foreach (var d in await DeviceInformation.FindAllAsync($"System.Devices.Aep.ProtocolId:=\"{protocol}\"", [ip], DeviceInformationKind.AssociationEndpoint).AsTask(ct).WaitAsync(TimeSpan.FromSeconds(8), ct)) if (d.Name.Length > 0 && d.Properties.GetValueOrDefault(ip) is string[] at) foreach (var a in at) names.TryAdd(a, d.Name); }
            catch (Exception ex) when (ex is COMException or TimeoutException) { }
        return names;
    }
    /// <summary>Los que Windows ya conoce por la tabla ARP: hay móviles y teles que no contestan al ping.</summary>
    static List<IPAddress> Known()
    {
        int size = 0; GetIpNetTable(0, ref size, false); if (size <= 0) return []; var p = Marshal.AllocHGlobal(size);
        try { if (GetIpNetTable(p, ref size, false) != 0) return []; int n = Marshal.ReadInt32(p); var l = new List<IPAddress>(); for (int i = 0; i < n; i++) { var row = p + 4 + i * 24; int mac = Marshal.ReadInt32(row + 4), type = Marshal.ReadInt32(row + 20); if (mac > 0 && type is 3 && Enumerable.Range(0, mac).Any(k => Marshal.ReadByte(row + 8 + k) != 0)) l.Add(new(BitConverter.GetBytes(Marshal.ReadInt32(row + 16)))); } return l; }
        finally { Marshal.FreeHGlobal(p); }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] struct NETRESOURCE { public int scope, type, display, usage; public string? local, remote, comment, provider; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] struct SHARE_INFO_1 { public string name; public int type; public string? remark; }
    [DllImport("mpr.dll", CharSet = CharSet.Unicode)] static extern int WNetAddConnection3(nint owner, ref NETRESOURCE r, string? password, string? user, int flags);
    [DllImport("mpr.dll", CharSet = CharSet.Unicode)] static extern int WNetCancelConnection2(string name, int flags, bool force);
    [DllImport("mpr.dll", CharSet = CharSet.Unicode)] static extern int WNetGetConnection(string local, StringBuilder remote, ref int length);
    [DllImport("mpr.dll", CharSet = CharSet.Unicode)] static extern int WNetOpenEnum(int scope, int type, int usage, nint r, out nint e);
    [DllImport("mpr.dll", CharSet = CharSet.Unicode)] static extern int WNetEnumResource(nint e, ref int count, nint buffer, ref int size);
    [DllImport("mpr.dll")] static extern int WNetCloseEnum(nint e);
    [DllImport("netapi32.dll", CharSet = CharSet.Unicode)] static extern int NetShareEnum(string server, int level, out nint buffer, int max, out int read, out int total, ref int resume);
    [DllImport("netapi32.dll")] static extern int NetApiBufferFree(nint p);
    [DllImport("iphlpapi.dll")] static extern int GetIpNetTable(nint table, ref int size, bool order);
}
