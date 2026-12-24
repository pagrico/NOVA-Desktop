using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using Nova.App.Files;
using Nova.App.Shell;
using Nova.App.Ui;
using Nova.Core;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;

namespace Nova.App.Connect;

/// <summary>Llevar archivos a otro sitio: una unidad, una carpeta de la red u otro aparato.</summary>
static class Sending
{
    /// <summary>A dónde se puede enviar: las unidades externas y lo guardado en NOVA Connect.</summary>
    static IEnumerable<(string Name, string Path, string Glyph)> Targets()
    {
        // Solo el tipo: preguntar si está lista podría tardar segundos con el menú abriéndose.
        foreach (var d in DriveInfo.GetDrives().Where(d => d.DriveType is DriveType.Removable or DriveType.Network)) yield return (d.Name.TrimEnd('\\') + (d.DriveType == DriveType.Network ? " (red)" : " (extraíble)"), d.Name, d.DriveType == DriveType.Network ? "\uE968" : "\uE88E");
        foreach (var p in App.Settings.Connect.Places.Where(p => !NetPath.IsHost(p.Path))) yield return (p.Name, p.Path, "\uE8B7");
    }
    public static MenuItem Menu(Window owner, string[] paths)
    {
        object[] To(bool move) => [.. Targets().Select(t => Make.Item(t.Name, () => _ = ToAsync(owner, paths, t.Path, move), t.Glyph)), Make.Item("Elegir carpeta…", () => { if (Dialogs.PickFolder(move ? "Mover a" : "Copiar en") is { } f) _ = ToAsync(owner, paths, f, move); }, "\uE8DA")];
        return Make.Sub("Enviar", "\uE724", Make.Sub("Copiar en", "\uE8C8", To(false)), Make.Sub("Mover a", "\uE8DE", To(true)), new Separator(), Make.Item("A otro aparato o aplicación…", () => Share(owner, paths), "\uE72D"), Make.Item("Por Bluetooth…", () => Launch.Open("fsquirt.exe", "-send"), "\uE702"));
    }
    public static async Task ToAsync(Window owner, IReadOnlyList<string> paths, string target, bool move)
    {
        if (NetPath.IsNetwork(target) && !await Network.AnswersAsync(NetPath.Host(target))) { Dialogs.Error(owner, "No se puede enviar", Network.Explain(53)); return; }
        if (!await Task.Run(() => Directory.Exists(target))) { if (NetPath.IsNetwork(target) && await Network.ConnectAsync(new WindowInteropHelper(owner).Handle, target) is var error and not 0) { if (error != 1223) Dialogs.Error(owner, "No se puede enviar", Network.Explain(error)); return; } if (!await Task.Run(() => Directory.Exists(target))) { Dialogs.Error(owner, "No se puede enviar", $"«{target}» no está disponible."); return; } }
        try { var made = move ? await ShellOps.MoveAsync(paths, target) : await ShellOps.CopyAsync(paths, target); if (made.Count > 0) App.Notify(move ? "Movido" : "Copiado", $"{(made.Count == 1 ? Path.GetFileName(made[0]) : $"{made.Count} elementos")} en {target}", () => App.OpenFiles(target)); }
        catch (Exception ex) when (ex is IOException or COMException or UnauthorizedAccessException or ArgumentException) { Log.Error("Enviar", ex); Dialogs.Error(owner, "No se pudo enviar", ex.Message); }
    }

    /// <summary>El panel Compartir de Windows: equipos cercanos, el móvil, el correo…</summary>
    public static async void Share(Window owner, string[] paths)
    {
        try
        {
            var items = await Task.Run(async () => { var l = new List<IStorageItem>(); foreach (var p in paths) l.Add(Directory.Exists(p) ? await StorageFolder.GetFolderFromPathAsync(p) : await StorageFile.GetFileFromPathAsync(p)); return l; }); var h = new WindowInteropHelper(owner).Handle; var manager = DataTransferManagerInterop.GetForWindow(h);
            void Fill(DataTransferManager m, DataRequestedEventArgs e) { m.DataRequested -= Fill; e.Request.Data.Properties.Title = paths.Length == 1 ? Path.GetFileName(paths[0]) : $"{paths.Length} elementos"; e.Request.Data.SetStorageItems(items); e.Request.Data.RequestedOperation = DataPackageOperation.Copy; }
            manager.DataRequested += Fill; DataTransferManagerInterop.ShowShareUIForWindow(h);
        }
        catch (Exception ex) when (ex is COMException or IOException or UnauthorizedAccessException or ArgumentException) { Log.Error("Compartir", ex); Dialogs.Error(owner, "No se puede compartir", ex.Message); }
    }
}
