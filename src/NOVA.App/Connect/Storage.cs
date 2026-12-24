using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Nova.App.Shell;
using Nova.Core;

namespace Nova.App.Connect;

/// <param name="Model">Lo que dice ser el propio disco; vacío si no lo dice.</param>
sealed record Drive(string Root, string Label, string Format, long Total, long Free, bool Ready, DriveType Type, bool External, string Bus, string Model, string? Remote)
{
    /// <summary>De una unidad de red importa la carpeta; su etiqueta es la del disco del otro equipo.</summary>
    public string Name => Remote is { Length: > 0 } r ? r.Split('\\')[^1] : Label.Length > 0 ? Label : Type switch { DriveType.CDRom => "Disco óptico", DriveType.Network => "Unidad de red", _ => External ? "Unidad externa" : "Disco local" };
}
/// <summary>Un móvil, una cámara… Windows los enseña, pero no son una carpeta de verdad.</summary>
sealed record Portable(string Name, string Kind, string Path);

/// <summary>Las unidades del equipo y lo que se enchufa a él.</summary>
static class Storage
{
    /// <summary>Puede tardar segundos si hay una unidad de red caída: siempre fuera del hilo de la interfaz.</summary>
    public static List<Drive> Drives() => [.. DriveInfo.GetDrives().AsParallel().AsOrdered().Select(d =>
    {
        var (bus, model) = d.DriveType == DriveType.Network ? (0, "") : Hardware(d.Name); bool external = d.DriveType == DriveType.Removable || bus is 4 or 7 or 12 or 13; var name = bus switch { 7 => "USB", 17 => "NVMe", 11 => "SATA", 12 or 13 => "Tarjeta", 14 or 15 => "Virtual", 4 => "FireWire", _ => "" };
        try { if (d.IsReady) return new Drive(d.Name, d.VolumeLabel, d.DriveFormat, d.TotalSize, d.AvailableFreeSpace, true, d.DriveType, external, name, model, Network.RemoteOf(d.Name)); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return new Drive(d.Name, "", "", 0, 0, false, d.DriveType, external, name, model, Network.RemoteOf(d.Name));
    })];

    static (int Bus, string Model) Hardware(string root)
    {
        using var h = CreateFile($@"\\.\{root[..2]}", 0, 3, 0, 3, 0, 0); if (h.IsInvalid) return (0, ""); var query = new byte[12]; var data = new byte[1024]; if (!DeviceIoControl(h, 0x2D1400, query, query.Length, data, data.Length, out int n, 0) || n < 32) return (0, "");
        string At(int offset) { int from = BitConverter.ToInt32(data, offset); if (from <= 0 || from >= n) return ""; int end = Array.IndexOf(data, (byte)0, from); return Encoding.ASCII.GetString(data, from, (end < 0 ? n : end) - from).Trim(); }
        return (BitConverter.ToInt32(data, 28), $"{At(12)} {At(16)}".Trim());
    }

    /// <summary>Lo mismo que «Expulsar» en el Explorador.</summary>
    /// <returns>false: algo la está usando y sigue ahí.</returns>
    public static async Task<bool> EjectAsync(string root)
    {
        bool optical = new DriveInfo(root).DriveType == DriveType.CDRom;
        await Sta.Ask(() => { dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application")!)!; shell.NameSpace(17).ParseName(root).InvokeVerb("Eject"); return true; });
        for (int i = 0; i < 24; i++) { await Task.Delay(250); if (!Directory.GetLogicalDrives().Contains(root) || optical && !await Task.Run(() => new DriveInfo(root).IsReady)) return true; } return false;
    }

    public static Task<List<Portable>> PortablesAsync() => Sta.Ask(() =>
    {
        var found = new List<Portable>(); dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application")!)!;
        foreach (dynamic i in shell.NameSpace(17).Items()) { string path = i.Path; if (!(bool)i.IsFileSystem && path.Contains(@"\\?\", StringComparison.Ordinal)) found.Add(new((string)i.Name, (string)i.Type, path)); }
        return found;
    });

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern Microsoft.Win32.SafeHandles.SafeFileHandle CreateFile(string name, uint access, uint share, nint security, uint mode, uint flags, nint template);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool DeviceIoControl(Microsoft.Win32.SafeHandles.SafeFileHandle h, uint code, byte[] input, int inputSize, byte[] output, int outputSize, out int got, nint overlapped);
}
