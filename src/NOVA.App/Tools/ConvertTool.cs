using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Nova.App.Desktop;
using Nova.App.Ui;
using Nova.Core;
using Nova.Core.Files;
using Windows.Media.MediaProperties;
using Windows.Media.Transcoding;
using Windows.Storage;

namespace Nova.App.Tools;

/// <summary>Convertir imágenes, audio y vídeo con lo que trae Windows. El original no se toca nunca.</summary>
static class Converter
{
    public static readonly (string Name, string Extension)[] Images = [("JPG", ".jpg"), ("PNG", ".png"), ("TIFF", ".tif"), ("BMP", ".bmp"), ("Icono (ICO)", ".ico")], Sounds = [("MP3", ".mp3"), ("M4A (AAC)", ".m4a"), ("WAV", ".wav"), ("FLAC", ".flac")], Videos = [("MP4", ".mp4"), .. Sounds.Select(s => ("Solo el sonido: " + s.Name, s.Extension))];

    /// <param name="side">Lado mayor; 0: el que tenga.</param>
    public static void Image(string from, string to, int side, int quality)
    {
        var s = Pictures.Upright(from, side); BitmapEncoder e;
        switch (Path.GetExtension(to))
        {
            case ".ico": Write(to, f => Icon(s, f)); return;
            case ".jpg": s = OnWhite(s); e = new JpegBitmapEncoder { QualityLevel = quality }; break;
            case ".bmp": s = OnWhite(s); e = new BmpBitmapEncoder(); break; case ".tif": e = new TiffBitmapEncoder(); break; default: e = new PngBitmapEncoder(); break;
        }
        e.Frames.Add(BitmapFrame.Create(s)); Write(to, e.Save);
    }
    /// <summary>JPG y BMP no guardan transparencia: sin esto quedaría negra.</summary>
    static BitmapSource OnWhite(BitmapSource s)
    {
        var v = new DrawingVisual(); using (var c = v.RenderOpen()) { var r = new Rect(0, 0, s.PixelWidth, s.PixelHeight); c.DrawRectangle(Brushes.White, null, r); c.DrawImage(s, r); }
        var b = new RenderTargetBitmap(s.PixelWidth, s.PixelHeight, 96, 96, PixelFormats.Pbgra32); b.Render(v); return new FormatConvertedBitmap(b, PixelFormats.Bgr24, null, 0);
    }
    static void Icon(BitmapSource s, Stream f)
    {
        int[] sizes = [256, 64, 48, 32, 16]; var pictures = sizes.Select(n =>
        {
            var v = new DrawingVisual(); RenderOptions.SetBitmapScalingMode(v, BitmapScalingMode.HighQuality); double k = (double)n / Math.Max(s.PixelWidth, s.PixelHeight), w = s.PixelWidth * k, h = s.PixelHeight * k; using (var c = v.RenderOpen()) c.DrawImage(s, new((n - w) / 2, (n - h) / 2, w, h));
            var b = new RenderTargetBitmap(n, n, 96, 96, PixelFormats.Pbgra32); b.Render(v); using var m = new MemoryStream(); new PngBitmapEncoder { Frames = { BitmapFrame.Create(b) } }.Save(m); return m.ToArray();
        }).ToArray();
        var o = new BinaryWriter(f); o.Write((short)0); o.Write((short)1); o.Write((short)sizes.Length); int at = 6 + 16 * sizes.Length;
        for (int i = 0; i < sizes.Length; i++) { o.Write((byte)sizes[i]); o.Write((byte)sizes[i]); o.Write((short)0); o.Write((short)1); o.Write((short)32); o.Write(pictures[i].Length); o.Write(at); at += pictures[i].Length; } // 256 se escribe 0
        foreach (var p in pictures) o.Write(p); o.Flush();
    }
    /// <summary>Se escribe aparte y se cambia de nombre al final: un corte a medias no deja un archivo roto con buen aspecto.</summary>
    static void Write(string to, Action<Stream> write) { var part = to + ".part"; try { using (var f = File.Create(part)) write(f); File.Move(part, to); } finally { File.Delete(part); } }

    /// <param name="side">Alto máximo del vídeo; 0: el que tenga.</param>
    public static async Task MediaAsync(string from, string to, int side, IProgress<double> progress, CancellationToken ct)
    {
        var source = await StorageFile.GetFileFromPathAsync(from); var ext = Path.GetExtension(to);
        var profile = ext switch { ".mp3" => MediaEncodingProfile.CreateMp3(AudioEncodingQuality.High), ".m4a" => MediaEncodingProfile.CreateM4a(AudioEncodingQuality.High), ".wav" => MediaEncodingProfile.CreateWav(AudioEncodingQuality.High), ".flac" => MediaEncodingProfile.CreateFlac(AudioEncodingQuality.High), _ => MediaEncodingProfile.CreateMp4(VideoEncodingQuality.HD1080p) };
        if (ext == ".mp4")
        {
            var now = await MediaEncodingProfile.CreateFromFileAsync(source); if (now.Video is not { Width: > 0 } v) throw new NotSupportedException("No tiene vídeo que Windows sepa leer.");
            double k = side > 0 && Math.Min(v.Width, v.Height) > side ? (double)side / Math.Min(v.Width, v.Height) : 1; profile.Video.Width = Even(v.Width * k); profile.Video.Height = Even(v.Height * k); if (now.Audio is null) profile.Audio = null;
            if (v.FrameRate is { Numerator: > 0, Denominator: > 0 } rate) { profile.Video.FrameRate.Numerator = rate.Numerator; profile.Video.FrameRate.Denominator = rate.Denominator; }
            double fps = (double)profile.Video.FrameRate.Numerator / profile.Video.FrameRate.Denominator; profile.Video.Bitrate = (uint)Math.Clamp(profile.Video.Width * (double)profile.Video.Height * Math.Max(24, fps) * 0.1, 600_000, 60_000_000);
        }
        var part = to + ".part"; File.Create(part).Dispose();
        try
        {
            var job = await new MediaTranscoder { HardwareAccelerationEnabled = true }.PrepareFileTranscodeAsync(source, await StorageFile.GetFileFromPathAsync(part), profile);
            if (!job.CanTranscode) throw new NotSupportedException(job.FailureReason switch { TranscodeFailureReason.CodecNotFound => "Windows no tiene el códec de este archivo.", TranscodeFailureReason.InvalidProfile => "No se puede convertir a ese formato.", _ => "Windows no puede leer este archivo." });
            await job.TranscodeAsync().AsTask(ct, progress); File.Move(part, to);
        }
        finally { File.Delete(part); }
        static uint Even(double x) => (uint)Math.Max(48, (int)Math.Round(x) & ~1);
    }
}

sealed class ConvertView : ToolView
{
    sealed class Line(string path) : INotifyPropertyChanged
    {
        public readonly string Path = path; public readonly FileKind Kind = FileKinds.Of(path); public string Name => System.IO.Path.GetFileName(Path); public string? Made;
        public string State { get; set { field = value; PropertyChanged?.Invoke(this, new(nameof(State))); } } = File.Exists(path) ? Format.Size(new FileInfo(path).Length) : ""; public event PropertyChangedEventHandler? PropertyChanged;
    }
    readonly ObservableCollection<Line> files = []; readonly StackPanel options = new(); readonly TextBlock status = Make.Text("", 12.5, dim: true); readonly Button go, open; readonly LazyList<Line> list; readonly FrameworkElement empty; CancellationTokenSource? cts;
    string image = ".jpg", sound = ".mp3", video = ".mp4", folder = ""; int side, quality = 90, height;

    public ConvertView()
    {
        list = new(Row, l => l.Name) { ItemsSource = files, SelectionMode = SelectionMode.Extended }; this.OnDropFiles(f => Load(new(f))); list.KeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Delete && cts is null) foreach (var l in list.SelectedItems.Cast<Line>().ToList()) files.Remove(l); };
        var hint = Make.Column(12, Make.Glyph("\uE8AF", 36, "Dim"), Make.Text("Suelta aquí imágenes, música o vídeos", 13.5, dim: true)); hint.HorizontalAlignment = HorizontalAlignment.Center; hint.VerticalAlignment = VerticalAlignment.Center; empty = hint;
        go = Make.Button("Convertir", () => { if (cts is { } c) c.Cancel(); else _ = RunAsync(); }, "Primary"); open = Make.Button("Ver el resultado", () => { if (files.LastOrDefault(f => f.Made is not null)?.Made is { } p) App.OpenFiles(p); }, "", "\uE8DA");
        var add = Make.Button("Añadir…", () => { var d = new Microsoft.Win32.OpenFileDialog { Title = "Elige los archivos", Multiselect = true }; if (d.ShowDialog() == true) Load(new(d.FileNames)); }, "", "\uE710"); var clear = Make.Button("Vaciar", () => { if (cts is null) files.Clear(); }, "", "\uE74D");
        var side = Make.Scroll(options); side.Width = 290; side.Margin = new(16, 0, 0, 0); DockPanel.SetDock(side, Dock.Right); status.Margin = new(2, 10, 0, 0); files.CollectionChanged += (_, _) => Draw();
        Content = Make.Rows((Make.Auto, Toolbox.Head("Convertir formatos", "El original no se toca. Las fotos salen sin datos ocultos.", clear, add, open, go)), (Make.Star, new DockPanel { Children = { side, Make.Card(new Grid { Children = { list, empty } }, new(6)) } }), (Make.Auto, status)); Draw();
    }

    public override void Load(ToolInput i)
    {
        if (i.Files is not { } f || cts is not null) return; int bad = 0;
        foreach (var p in f) if (FileKinds.Of(p) is FileKind.Image or FileKind.Audio or FileKind.Video && File.Exists(p)) { if (!files.Any(l => l.Path == p)) files.Add(new(p)); } else bad++;
        status.Text = bad == 0 ? "" : bad == 1 ? "1 archivo no es una imagen, audio ni vídeo." : $"{bad} archivos no son imágenes, audio ni vídeo.";
    }
    public override bool CanClose() { if (cts is not { } c) return true; if (!Dialogs.Confirm(Host, "Se está convirtiendo", "Si cierras ahora, lo que falta se quedará sin convertir.", "Parar y cerrar")) return false; c.Cancel(); return true; }

    void Draw()
    {
        options.Children.Clear(); empty.Visibility = files.Count == 0 ? Visibility.Visible : Visibility.Collapsed; go.Rename(cts is not null ? "Parar" : files.Count > 1 ? $"Convertir {files.Count}" : "Convertir"); go.IsEnabled = files.Count > 0; open.Visibility = files.Any(f => f.Made is not null) ? Visibility.Visible : Visibility.Collapsed; options.IsEnabled = cts is null;
        void Pick<T>(string name, (string Name, T Value)[] all, T now, Action<T> set)
        { var c = new ComboBox { ItemsSource = all.Select(a => a.Name).ToList(), SelectedIndex = Math.Max(0, Array.FindIndex(all, a => Equals(a.Value, now))) }; AutomationProperties.SetName(c, name); c.SelectionChanged += (_, _) => { set(all[c.SelectedIndex].Value); Dispatcher.BeginInvoke(Draw); }; var b = Make.Column(6, Make.Text(name, 12.5, dim: true), c); b.Margin = new(0, 0, 0, 14); options.Children.Add(b); }
        bool Has(FileKind k) => files.Any(f => f.Kind == k);
        if (Has(FileKind.Image))
        {
            Pick("Las imágenes, a", [.. Converter.Images, .. files.Any(f => f.Path.EndsWith(".gif", StringComparison.OrdinalIgnoreCase)) ? new[] { ("MP4 (GIF animados)", ".mp4") } : []], image, v => image = v);
            if (image is not ".ico" and not ".mp4") Pick("Tamaño, por el lado mayor", [("El que tengan", 0), ("3840 puntos", 3840), ("1920 puntos", 1920), ("1280 puntos", 1280), ("800 puntos", 800)], side, v => side = v);
            if (image == ".jpg") Pick("Calidad", [("Máxima", 98), ("Alta", 90), ("Media, ocupa menos", 78), ("Baja, ocupa muy poco", 60)], quality, v => quality = v);
        }
        if (Has(FileKind.Audio)) Pick("La música, a", Converter.Sounds, sound, v => sound = v);
        if (Has(FileKind.Video)) { Pick("Los vídeos, a", Converter.Videos, video, v => video = v); if (video == ".mp4") Pick("Tamaño del vídeo", [("El que tengan", 0), ("1080p", 1080), ("720p", 720), ("480p", 480)], height, v => height = v); }
        if (files.Count > 0) Pick("Se guarda en", [("La carpeta de cada archivo", ""), .. folder.Length > 0 ? new[] { (Path.GetFileName(folder) is { Length: > 0 } n ? n : folder, folder) } : [], ("Elegir carpeta…", "?")], folder, v => { if (v != "?") folder = v; else if (Dialogs.PickFolder("Dónde guardar lo convertido") is { } p) folder = p; });
    }

    async Task RunAsync()
    {
        cts = new(); var ct = cts.Token; Draw(); int done = 0, bad = 0; var todo = files.ToList(); foreach (var l in todo) { l.State = "En espera"; l.Made = null; }
        // De uno en uno: el vídeo ya ocupa toda la tarjeta gráfica y las imágenes tardan un instante.
        foreach (var l in todo)
        {
            if (ct.IsCancellationRequested) { l.State = "Sin convertir"; continue; }
            var ext = l.Kind switch { FileKind.Image => image, FileKind.Audio => sound, _ => video }; var to = Unique.Path(Path.Combine(folder.Length > 0 ? folder : Path.GetDirectoryName(l.Path)!, Path.GetFileNameWithoutExtension(l.Path) + ext)); l.State = "Convirtiendo…"; status.Text = $"{done + bad + 1} de {todo.Count}";
            try
            {
                if (l.Kind != FileKind.Image) await Converter.MediaAsync(l.Path, to, height, new Progress<double>(p => { if (l.Made is null && p < 100) l.State = $"{p:0} %"; }), ct);
                else if (ext == ".mp4") { if (!l.Path.EndsWith(".gif", StringComparison.OrdinalIgnoreCase)) throw new NotSupportedException("Solo los GIF se convierten en vídeo."); await Task.Run(() => GifVideo.ConvertAsync(l.Path, to), ct); }
                else await Task.Run(() => Converter.Image(l.Path, to, side, quality), ct);
                l.Made = to; l.State = "✓  " + Format.Size(new FileInfo(to).Length); done++;
            }
            catch (OperationCanceledException) { l.State = "Sin convertir"; }
            catch (Exception ex) { Log.Error("Convertir un archivo", ex); l.State = ex is NotSupportedException or IOException or UnauthorizedAccessException ? ex.Message : "Windows no puede leer este archivo."; bad++; }
        }
        cts = null; Draw(); status.Text = ct.IsCancellationRequested ? "Parado." : $"{done} {(done == 1 ? "convertido" : "convertidos")}{(bad > 0 ? $"   ·   {bad} con error" : "")}";
    }

    static UIElement Row(Line l)
    {
        var state = Make.Text("", 12.5, dim: true); state.MaxWidth = 300; state.SetBinding(TextBlock.TextProperty, new Binding(nameof(Line.State)) { Source = l }); state.SetBinding(ToolTipProperty, new Binding(nameof(Line.State)) { Source = l }); var icon = Make.Glyph(l.Kind switch { FileKind.Image => "\uEB9F", FileKind.Audio => "\uE8D6", _ => "\uE714" }, 15, "Dim"); icon.Width = 28; DockPanel.SetDock(icon, Dock.Left);
        return Make.Sides(new DockPanel { Children = { icon, Make.Text(l.Name, 13) } }, state);
    }
}
