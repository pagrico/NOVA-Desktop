using System.Collections.Specialized;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Windows;
using System.Windows.Media.Imaging;
using Nova.App.Shell;
using Nova.Core;

namespace Nova.App.Clips;

/// <summary>Historial del portapapeles. Solo en memoria, salvo que el usuario pida conservarlo; entonces se guarda cifrado con su cuenta de Windows. Nunca sale del equipo.</summary>
static class ClipboardHistory
{
    static ClipSettings S => App.Settings.Clips;
    static string File => Path.Combine(AppPaths.Data, "portapapeles.dat");
    /// <summary>De más nuevo a más viejo. Solo se toca desde el hilo de la interfaz.</summary>
    public static List<Clip> Items { get; private set; } = [];
    public static event Action? Changed;
    /// <summary>Hasta que se reanude o se cierre NOVA no se guarda nada.</summary>
    public static bool Paused { get; set { field = value; Changed?.Invoke(); } }
    static uint own; static bool dirty;

    public static async void Start()
    {
        App.Hub.ClipboardChanged += () => _ = CaptureAsync();
        if (S.Save == ClipSave.Nothing) return;
        try
        {
            var saved = await Task.Run(() => System.IO.File.Exists(File) ? JsonSerializer.Deserialize<List<Clip>>(ProtectedData.Unprotect(System.IO.File.ReadAllBytes(File), null, DataProtectionScope.CurrentUser)) : null);
            if (saved is not null) { Items = [.. Items.Concat(saved)]; S.Prune(Items, DateTime.Now); Changed?.Invoke(); }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException or JsonException) { Log.Error("Leer el historial del portapapeles", ex); }
    }

    static async Task CaptureAsync()
    {
        if (!App.Settings.ClipboardHistory || Paused || GetClipboardSequenceNumber() == own) return;
        try
        {
            var source = Source(); if (S.Ignored.Contains(source.Exe, StringComparer.OrdinalIgnoreCase)) return;
            var data = Clipboard.GetDataObject();
            // Los gestores de contraseñas marcan así lo que no debe guardarse.
            if (data is null || data.GetDataPresent("ExcludeClipboardContentFromMonitorProcessing") || data.GetDataPresent("Clipboard Viewer Ignore") || data.GetData("CanIncludeInClipboardHistory") is MemoryStream { Length: >= 4 } m && m.ReadByte() == 0) return;
            var clip = new Clip { When = DateTime.Now, Source = source.Name };
            if (Clipboard.ContainsFileDropList()) { if (!S.Files) return; clip.Files = [.. Clipboard.GetFileDropList().Cast<string>()]; clip.Text = string.Join(", ", clip.Files.Select(Path.GetFileName)); }
            else if (Clipboard.ContainsText())
            {
                var t = Clipboard.GetText(); if (!S.Texts || string.IsNullOrWhiteSpace(t) || t.Length > 1_000_000 || S.SkipSensitive && ClipText.IsSensitive(t)) return;
                clip.Text = t; if (t.Length < 50_000) { clip.Html = Format(data, DataFormats.Html); clip.Rtf = Format(data, DataFormats.Rtf); }
            }
            else if (Clipboard.ContainsImage() && S.Images && Clipboard.GetImage() is { } i && (long)i.PixelWidth * i.PixelHeight < 40_000_000) { i.Freeze(); clip.Text = $"Imagen {i.PixelWidth} × {i.PixelHeight}"; clip.Image = await Task.Run(() => Pack(i)); }
            else return;
            Add(clip);
        }
        catch (Exception ex) when (ex is COMException or OutOfMemoryException or ArgumentException) { } // otro programa lo tiene abierto

        static string? Format(IDataObject d, string format) => d.GetDataPresent(format) && d.GetData(format) is string { Length: < 500_000 } s ? s : null;
    }

    static void Add(Clip clip)
    {
        if (Items.FirstOrDefault(clip.Same) is { } same) { (clip.Pinned, clip.Group) = (same.Pinned, same.Group); Items.Remove(same); }
        int at = Items.FindIndex(c => c.When <= clip.When); Items.Insert(at < 0 ? Items.Count : at, clip); // las imágenes tardan más en prepararse que un texto copiado después
        S.Prune(Items, clip.When); Touch();
    }

    /// <summary>De qué programa sale lo que hay en el portapapeles.</summary>
    static (string Exe, string Name) Source()
    {
        var h = GetClipboardOwner(); if (h == 0) h = Native.GetForegroundWindow(); Native.GetWindowThreadProcessId(h, out var pid);
        return Native.ProcessPath(pid) is { } exe ? (Path.GetFileNameWithoutExtension(exe), WindowTracker.NameOf(exe)) : ("", "");
    }

    // ---------- Cambios ----------

    /// <summary>Avisa a quien lo enseña y, si hay que conservarlo, lo guarda.</summary>
    public static void Touch() { Changed?.Invoke(); dirty = true; }
    public static void Remove(Clip c) { if (Items.Remove(c)) Touch(); }
    /// <summary>Lo fijado y lo que tiene categoría se queda, salvo que se pida todo.</summary>
    public static void Clear(bool all) { Items.RemoveAll(c => all || !c.Kept); Touch(); }
    public static void Forget() { try { System.IO.File.Delete(File); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Error("Borrar el historial guardado", ex); } }

    /// <summary>Cada pocos segundos: lo que caduca se va aunque no se copie nada nuevo.</summary>
    public static void Tick() { if (Items.Count > 0 && S.Prune(Items, DateTime.Now)) Touch(); if (dirty) { dirty = false; _ = SaveAsync(); } }
    public static void Flush() { if (dirty) { dirty = false; SaveAsync().Wait(3000); } }

    static Task SaveAsync()
    {
        if (S.Save == ClipSave.Nothing) return Task.CompletedTask;
        var keep = Items.Where(c => S.Save == ClipSave.All || c.Kept).ToList();
        return Task.Run(() =>
        {
            try { lock (Items) { var bytes = ProtectedData.Protect(JsonSerializer.SerializeToUtf8Bytes(keep), null, DataProtectionScope.CurrentUser); System.IO.File.WriteAllBytes(File + ".tmp", bytes); System.IO.File.Move(File + ".tmp", File, true); } }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException or InvalidOperationException) { Log.Error("Guardar el historial del portapapeles", ex); }
        });
    }

    // ---------- Volver a copiar ----------

    public static void Copy(string text) => Put(new() { Text = text, When = DateTime.Now });
    /// <summary>Para contraseñas: ni NOVA ni el historial de Windows lo guardan, y a los 30 segundos se borra si sigue ahí.</summary>
    public static void CopySecret(string text)
    {
        try
        {
            var d = new DataObject(); d.SetText(text); foreach (var mark in new[] { "ExcludeClipboardContentFromMonitorProcessing", "CanIncludeInClipboardHistory", "CanUploadToCloudClipboard" }) d.SetData(mark, new MemoryStream(new byte[4]));
            Clipboard.SetDataObject(d, copy: true); uint mine = GetClipboardSequenceNumber();
            var t = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(30) }; t.Tick += (_, _) => { t.Stop(); try { if (GetClipboardSequenceNumber() == mine) Clipboard.Clear(); } catch (COMException) { } }; t.Start();
        }
        catch (COMException ex) { Log.Error("Portapapeles ocupado", ex); }
    }
    public static void CopyFiles(params string[] files) => Put(new() { Files = files, When = DateTime.Now });

    public static void Put(Clip c, bool plain = false)
    {
        try
        {
            var d = new DataObject();
            if (c.Image is not null) d.SetImage(Unpack(c.Image));
            else if (c.Files is not null) { var l = new StringCollection(); l.AddRange(c.Files); d.SetFileDropList(l); }
            else { d.SetText(c.Text); if (!plain && c.Html is not null) d.SetData(DataFormats.Html, c.Html); if (!plain && c.Rtf is not null) d.SetData(DataFormats.Rtf, c.Rtf); }
            Clipboard.SetDataObject(d, copy: true);
            if (Items.Contains(c)) { own = GetClipboardSequenceNumber(); c.When = DateTime.Now; Items.Remove(c); Items.Insert(0, c); Touch(); } // ya está en el historial: solo sube
        }
        catch (COMException ex) { Log.Error("Portapapeles ocupado", ex); }
    }

    /// <summary>Lo pega en la ventana que recupera el foco al cerrarse la de NOVA.</summary>
    public static void Paste(Clip c, bool plain = false) { Put(c, plain); _ = Task.Delay(120).ContinueWith(_ => Native.Press(0x11, 0x56)); }

    internal static byte[] Pack(BitmapSource image) { using var s = new MemoryStream(); new PngBitmapEncoder { Frames = { BitmapFrame.Create(image) } }.Save(s); return s.ToArray(); }
    /// <param name="width">Para miniaturas; 0: a su tamaño.</param>
    public static BitmapSource Unpack(byte[] png, int width = 0) { var b = new BitmapImage(); b.BeginInit(); b.CacheOption = BitmapCacheOption.OnLoad; b.DecodePixelWidth = width; b.StreamSource = new MemoryStream(png); b.EndInit(); b.Freeze(); return b; }

    [DllImport("user32.dll")] static extern uint GetClipboardSequenceNumber();
    [DllImport("user32.dll")] static extern nint GetClipboardOwner();
}
