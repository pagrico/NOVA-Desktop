using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Nova.App.Shell;
using Nova.App.Ui;
using Nova.Core.Archives;
using Nova.Core.Files;

namespace Nova.App.Files;

/// <summary>Vista previa universal. Lee solo el principio de los archivos grandes y nunca ejecuta nada.</summary>
public sealed partial class PreviewView : Grid
{
    const int MaxText = 512 * 1024, MaxColored = 80 * 1024;
    readonly ContentControl host = new() { Focusable = false };
    readonly StackPanel info = new() { Margin = new(4, 14, 4, 4) };
    readonly bool large;
    CancellationTokenSource cts = new();
    MediaElement? media; DispatcherTimer? mediaTimer;
    double zoom = 1, angle;

    public PreviewView(bool large)
    {
        this.large = large;
        RowDefinitions.Add(new()); RowDefinitions.Add(new() { Height = GridLength.Auto });
        Children.Add(host);
        if (!large) { SetRow(info, 1); Children.Add(info); }
    }

    public void Clear() { cts.Cancel(); StopMedia(); host.Content = null; info.Children.Clear(); }

    public async Task ShowAsync(FilePane pane, FileItem? item)
    {
        Clear();
        cts = new(); var ct = cts.Token;
        if (item is null) { host.Content = Hint("\uE890", "Selecciona un archivo para verlo aquí"); return; }
        FillInfo(item);
        try
        {
            await Task.Delay(large ? 0 : 110, ct); // al recorrer con las flechas no se carga cada archivo
            if (item.IsFolder) { await ShowFolder(item, pane, ct); return; }
            var path = item.Path;
            if (pane.ArchiveFile is not null)
            {
                if (item.Entry.Size > 60 << 20) { host.Content = Hint("\uE8B7", "Demasiado grande para verlo sin extraerlo"); return; }
                if (FileKinds.Of(item.FullName) is FileKind.App or FileKind.Other) { host.Content = await Fallback(item, null, ct); return; }
                if (await pane.ExtractTempAsync(item, ct) is not { } temp) return;
                path = temp;
            }
            ct.ThrowIfCancellationRequested();
            var ext = item.Entry.Extension;
            var content = FileKinds.Of(item.FullName) switch
            {
                FileKind.Image when ext is not ".svg" => await Image(path, ct),
                FileKind.Video or FileKind.Audio when ext is not ".ts" || item.Entry.Size > 4 << 20 => Media(path, FileKinds.Of(item.FullName) == FileKind.Audio),
                FileKind.Archive => await Archive(path, ct),
                _ when ext == ".pdf" => await Pdf(path, ct),
                FileKind.App => await Program(item, path, ct),
                _ => await TextOrNull(path, ext, ct),
            };
            content ??= await Fallback(item, path, ct);
            if (!ct.IsCancellationRequested) host.Content = content;
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or InvalidDataException or PasswordRequiredException or FileFormatException or ArgumentException or System.Runtime.InteropServices.COMException)
        { if (!ct.IsCancellationRequested) host.Content = Hint("\uE783", "No se puede previsualizar: " + ex.Message); }
    }

    static UIElement Hint(string glyph, string text)
    {
        var g = Make.Glyph(glyph, 34, "Dim"); var t = Make.Text(text, 13, dim: true, wrap: true); t.TextAlignment = TextAlignment.Center;
        var s = Make.Column(12, g, t); s.VerticalAlignment = VerticalAlignment.Center; s.Margin = new(20);
        return s;
    }

    void FillInfo(FileItem item)
    {
        var name = Make.Text(item.FullName, 14, bold: true, wrap: true); name.Margin = new(0, 0, 0, 8);
        info.Children.Add(name);
        Row("Tipo", item.IsFolder ? "Carpeta" : Icons.TypeName(item.Entry.Extension));
        if (!item.IsFolder) Row("Tamaño", item.Size);
        if (item.Packed.Length > 0) Row("Comprimido", $"{item.Packed} ({item.Ratio} menos)");
        if (item.Date.Length > 0) Row("Modificado", item.Date);
        Row("Ubicación", item.Folder);
    }
    TextBlock Row(string label, string value)
    {
        var v = Make.Text(value, 12); v.ToolTip = value; v.TextAlignment = TextAlignment.Right; v.Margin = new(12, 0, 0, 0);
        var l = Make.Text(label, 12, dim: true); DockPanel.SetDock(l, Dock.Left);
        info.Children.Add(new DockPanel { Margin = new(0, 3, 0, 3), Children = { l, v } });
        return v;
    }

    async Task ShowFolder(FileItem item, FilePane pane, CancellationToken ct)
    {
        host.Content = new System.Windows.Controls.Image { Source = FolderArt.Image, Width = 110, Height = 110 };
        if (!pane.IsRealFolder) { if (item.Size.Length > 0) Row("Contenido", item.Size); return; }
        var size = Row("Contenido", "Calculando…");
        await Task.Delay(250, ct);
        var node = await Core.Tools.SpaceAnalyzer.AnalyzeAsync(item.Path, null, ct);
        size.Text = $"{Format.Size(node.Size)} en {node.Files:N0} archivos";
    }

    async Task<UIElement?> Fallback(FileItem item, string? path, CancellationToken ct)
    {
        var image = path is null ? null : await Icons.LoadAsync(path, 256, iconOnly: false);
        ct.ThrowIfCancellationRequested();
        return new System.Windows.Controls.Image { Source = image ?? item.Icon, MaxWidth = 200, MaxHeight = 200, StretchDirection = StretchDirection.DownOnly };
    }

    // ---------- Imágenes ----------

    async Task<UIElement?> Image(string path, CancellationToken ct)
    {
        int limit = large ? 3000 : 900;
        var (image, w, h, turn) = await Task.Run(() =>
        {
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var frame = BitmapFrame.Create(file, BitmapCreateOptions.DelayCreation | BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.None);
            int width = frame.PixelWidth, height = frame.PixelHeight, rotate = 0;
            try { if (frame.Metadata is BitmapMetadata m && m.GetQuery("System.Photo.Orientation") is ushort o) rotate = o switch { 3 => 180, 6 => 90, 8 => 270, _ => 0 }; } catch (NotSupportedException) { }
            file.Position = 0;
            var b = new BitmapImage();
            b.BeginInit(); b.CacheOption = BitmapCacheOption.OnLoad; b.CreateOptions = BitmapCreateOptions.IgnoreColorProfile; b.StreamSource = file;
            if (Math.Max(width, height) > limit) { if (width >= height) b.DecodePixelWidth = limit; else b.DecodePixelHeight = limit; } // una foto de 100 MP no ocupa 400 MB
            b.EndInit(); b.Freeze();
            return (b, width, height, rotate);
        }, ct);
        ct.ThrowIfCancellationRequested();
        if (!large) Row("Dimensiones", turn is 90 or 270 ? $"{h} × {w}" : $"{w} × {h}");
        angle = turn; zoom = 1;
        var picture = new System.Windows.Controls.Image { Source = image, StretchDirection = StretchDirection.DownOnly };
        RenderOptions.SetBitmapScalingMode(picture, BitmapScalingMode.HighQuality);
        var scale = new ScaleTransform(); var rotateT = new RotateTransform(angle); var move = new TranslateTransform();
        picture.LayoutTransform = rotateT; picture.RenderTransformOrigin = new(0.5, 0.5);
        picture.RenderTransform = new TransformGroup { Children = { scale, move } };
        var area = new Border { Background = Brushes.Transparent, ClipToBounds = true, Child = picture };
        void Zoom(double z) { zoom = Math.Clamp(z, 1, 12); scale.ScaleX = scale.ScaleY = zoom; if (zoom == 1) move.X = move.Y = 0; }
        area.MouseWheel += (_, e) => { Zoom(zoom * (e.Delta > 0 ? 1.2 : 1 / 1.2)); e.Handled = true; };
        Point? from = null;
        area.MouseLeftButtonDown += (_, e) => { if (e.ClickCount == 2) { Zoom(zoom > 1 ? 1 : 2.5); return; } if (zoom > 1) { from = e.GetPosition(area) - new Vector(move.X, move.Y); area.CaptureMouse(); } };
        area.MouseMove += (_, e) => { if (from is { } f) { var p = e.GetPosition(area); move.X = p.X - f.X; move.Y = p.Y - f.Y; } };
        area.MouseLeftButtonUp += (_, _) => { from = null; area.ReleaseMouseCapture(); };
        if (!large) return area;
        var bar = Toolbar(Make.Icon("\uE71F", "Alejar", () => Zoom(zoom / 1.3)), Make.Icon("\uE8A3", "Acercar", () => Zoom(zoom * 1.3)), Make.Icon("\uE7AD", "Girar", () => rotateT.Angle = angle = (angle + 90) % 360), Make.Icon("\uE8C8", "Copiar imagen", () => Clipboard.SetImage(image)));
        return Make.Rows((Make.Star, area), (Make.Auto, bar));
    }

    static UIElement Toolbar(params UIElement[] items) { var r = Make.Row(4, items); r.HorizontalAlignment = HorizontalAlignment.Center; r.Margin = new(0, 8, 0, 0); return r; }

    // ---------- PDF ----------

    async Task<UIElement?> Pdf(string path, CancellationToken ct)
    {
        var file = await Windows.Storage.StorageFile.GetFileFromPathAsync(path);
        var doc = await Windows.Data.Pdf.PdfDocument.LoadFromFileAsync(file);
        ct.ThrowIfCancellationRequested();
        Row("Páginas", doc.PageCount.ToString());
        var picture = new System.Windows.Controls.Image { StretchDirection = StretchDirection.Both, Stretch = Stretch.Uniform };
        var label = Make.Text("", 12, dim: true); uint page = 0; bool busy = false;
        async void Render(uint n)
        {
            if (busy || n >= doc.PageCount) return;
            busy = true;
            try
            {
                using var p = doc.GetPage(n);
                using var stream = new Windows.Storage.Streams.InMemoryRandomAccessStream();
                await p.RenderToStreamAsync(stream, new() { DestinationWidth = large ? 1500u : 700u });
                var b = new BitmapImage();
                b.BeginInit(); b.CacheOption = BitmapCacheOption.OnLoad; b.StreamSource = stream.AsStream(); b.EndInit();
                picture.Source = b; page = n; label.Text = $"{n + 1} de {doc.PageCount}";
            }
            catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or NotSupportedException) { Core.Log.Error("Página PDF", ex); }
            finally { busy = false; }
        }
        Render(0);
        var area = new Border { Child = picture, Background = Brushes.Transparent };
        area.MouseWheel += (_, e) => { if (e.Delta < 0) Render(page + 1); else if (page > 0) Render(page - 1); e.Handled = true; };
        return Make.Rows((Make.Star, area), (Make.Auto, Toolbar(Make.Icon("\uE76B", "Página anterior", () => { if (page > 0) Render(page - 1); }), label, Make.Icon("\uE76C", "Página siguiente", () => Render(page + 1)))));
    }

    // ---------- Audio y vídeo ----------

    UIElement Media(string path, bool audio)
    {
        media = new MediaElement { Source = new Uri(path), LoadedBehavior = MediaState.Manual, UnloadedBehavior = MediaState.Close, ScrubbingEnabled = true, Volume = 0.6 };
        var seek = new Slider { Maximum = 1, Margin = new(10, 0, 10, 0), MinWidth = 90 }; var time = Make.Text("0:00", 12, dim: true);
        bool playing = false, updating = false;
        Button play = null!;
        void Toggle() { playing = !playing; if (playing) media?.Play(); else media?.Pause(); play.Content = Make.Glyph(playing ? "\uE769" : "\uE768"); }
        play = Make.Icon("\uE768", "Reproducir o pausar", Toggle);
        static string T(TimeSpan t) => t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss") : t.ToString(@"m\:ss");
        media.MediaOpened += (_, _) => { if (media?.NaturalDuration is { HasTimeSpan: true } d) { seek.Maximum = d.TimeSpan.TotalSeconds; Row("Duración", T(d.TimeSpan)); if (media.NaturalVideoWidth > 0) Row("Resolución", $"{media.NaturalVideoWidth} × {media.NaturalVideoHeight}"); } };
        media.MediaFailed += (_, e) => host.Content = Hint("\uE783", "Windows no tiene el códec para este archivo. Ábrelo con doble clic en tu reproductor.");
        media.MediaEnded += (_, _) => { media?.Stop(); playing = false; play.Content = Make.Glyph("\uE768"); };
        seek.ValueChanged += (_, e) => { if (!updating && media is not null) media.Position = TimeSpan.FromSeconds(e.NewValue); };
        mediaTimer = new(TimeSpan.FromMilliseconds(400), DispatcherPriority.Background, (_, _) => { if (media is null) return; updating = true; seek.Value = media.Position.TotalSeconds; updating = false; time.Text = T(media.Position); }, Dispatcher);
        media.Play(); if (large) { playing = true; play.Content = Make.Glyph("\uE769"); } else media.Pause(); // Pause muestra el primer fotograma
        var controls = new DockPanel { Margin = new(0, 8, 0, 0) };
        DockPanel.SetDock(play, Dock.Left); DockPanel.SetDock(time, Dock.Right);
        controls.Children.Add(play); controls.Children.Add(time); controls.Children.Add(seek);
        var stage = new Grid { Children = { media } };
        if (audio) stage.Children.Add(Make.Glyph("\uE8D6", 72, "Accent"));
        return Make.Rows((Make.Star, stage), (Make.Auto, controls));
    }
    void StopMedia() { mediaTimer?.Stop(); mediaTimer = null; media?.Close(); media = null; }

    // ---------- Comprimidos y programas ----------

    static async Task<UIElement?> Archive(string path, CancellationToken ct)
    {
        if (!ArchivePath.HasArchiveExtension(path)) return null;
        var pw = ArchiveSession.Password(path);
        var items = await Task.Run(() => ArchiveService.List(path, pw, ct), ct);
        var files = items.Where(i => !i.IsDirectory).ToList();
        long size = files.Sum(f => Math.Max(0, f.Size));
        var list = new ListBox { ItemsSource = files.Take(500).Select(f => f.Key).ToList(), FontSize = 12 };
        var head = Make.Text($"{files.Count:N0} archivos · {Format.Size(size)} al extraer", 12.5, bold: true); head.Margin = new(8, 4, 0, 8);
        return Make.Rows((Make.Auto, head), (Make.Star, list));
    }

    async Task<UIElement?> Program(FileItem item, string path, CancellationToken ct)
    {
        var v = await Task.Run(() => FileVersionInfo.GetVersionInfo(path), ct);
        if (!string.IsNullOrWhiteSpace(v.ProductName)) Row("Producto", v.ProductName);
        if (!string.IsNullOrWhiteSpace(v.FileVersion)) Row("Versión", v.FileVersion);
        if (!string.IsNullOrWhiteSpace(v.CompanyName)) Row("Empresa", v.CompanyName);
        return await Fallback(item, path, ct);
    }

    // ---------- Texto y código ----------

    async Task<UIElement?> TextOrNull(string path, string ext, CancellationToken ct)
    {
        var (text, cut) = await Task.Run(() =>
        {
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var bytes = new byte[Math.Min(MaxText, file.Length)];
            int n = file.ReadAtLeast(bytes, bytes.Length, false);
            bool utf16 = n > 1 && (bytes[0], bytes[1]) is (0xFF, 0xFE) or (0xFE, 0xFF);
            if (!utf16 && bytes.AsSpan(0, Math.Min(n, 8000)).Contains((byte)0)) return (null, false); // binario
            string s;
            bool truncated = file.Length > n;
            using (var reader = new StreamReader(new MemoryStream(bytes, 0, n), new UTF8Encoding(false, throwOnInvalidBytes: !truncated), true))
                try { s = reader.ReadToEnd(); } catch (DecoderFallbackException) { s = Encoding.Latin1.GetString(bytes, 0, n); }
            if (ext == ".json" && !truncated) try { using var d = JsonDocument.Parse(s); s = JsonSerializer.Serialize(d.RootElement, Indented); } catch (JsonException) { }
            return ((string?)s, truncated);
        }, ct);
        ct.ThrowIfCancellationRequested();
        if (text is null) return null;
        FrameworkElement view;
        if (ext == ".md" && !cut) view = Reader(Markdown(text));
        else if (text.Length <= MaxColored && FileKinds.Of(path) == FileKind.Code) view = Reader(Colored(text));
        else view = new TextBox { Text = text, IsReadOnly = true, AcceptsReturn = true, FontFamily = Mono, FontSize = 12.5, Background = Brushes.Transparent, BorderThickness = new(0), VerticalContentAlignment = VerticalAlignment.Top, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        if (!cut) return view;
        var note = Make.Text($"Se muestran los primeros {Format.Size(MaxText)}", 11.5, dim: true); note.Margin = new(6, 6, 0, 0);
        return Make.Rows((Make.Star, view), (Make.Auto, note));
    }

    static readonly JsonSerializerOptions Indented = new() { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    static readonly FontFamily Mono = new("Cascadia Mono, Consolas");

    static RichTextBox Reader(FlowDocument doc)
    {
        var r = new RichTextBox(doc) { IsReadOnly = true, Background = Brushes.Transparent, BorderThickness = new(0), VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, Padding = new(6) };
        return r.Res(Control.ForegroundProperty, "Text");
    }

    [GeneratedRegex("""(?<c>//[^\n]*|/\*[\s\S]*?\*/|<!--[\s\S]*?-->|(?<=^|\s)#(?![0-9a-fA-F]{3,8}\b)[^\n]*|(?<=^|\s)--[^\n]*)|(?<s>"(?:\\.|[^"\\\n])*"|'(?:\\.|[^'\\\n])*'|`(?:\\.|[^`\\])*`)|(?<n>\b\d[\d_.xXa-fA-F]*\b)|(?<k>\b(?:abstract|and|as|async|await|base|bool|break|case|catch|class|const|continue|def|default|delete|do|elif|else|enum|export|extends|false|False|finally|float|for|foreach|from|function|if|implements|import|in|int|interface|internal|is|lambda|let|long|namespace|new|None|not|null|or|out|override|package|pass|private|protected|public|raise|readonly|record|ref|return|sealed|self|static|string|struct|super|switch|this|throw|true|True|try|type|typeof|using|var|virtual|void|while|with|yield|SELECT|FROM|WHERE|INSERT|UPDATE|DELETE|CREATE|TABLE|JOIN|ON|AND|OR|ORDER|GROUP|BY|INTO|VALUES|select|where|insert|update|create|table|join|order|group|by|into|values)\b)|(?<t></?[A-Za-z][\w:.-]*|/?>)""", RegexOptions.Multiline)]
    private static partial Regex Tokens();

    static FlowDocument Colored(string text)
    {
        bool dark = Theme.Current.Dark;
        Brush B(string d, string l) { var b = new SolidColorBrush(Theme.Parse(dark ? d : l)); b.Freeze(); return b; }
        Brush comment = B("#6F8B74", "#5F7A64"), str = B("#E0A87E", "#A3541B"), num = B("#B5CEA8", "#1C7A4B"), key = B("#8FA8FF", "#3A4FD0"), tag = B("#6CC7D9", "#147A90");
        var p = new Paragraph { Margin = new(0) };
        int at = 0;
        foreach (Match m in Tokens().Matches(text))
        {
            if (m.Index > at) p.Inlines.Add(new Run(text[at..m.Index]));
            p.Inlines.Add(new Run(m.Value) { Foreground = m.Groups["c"].Success ? comment : m.Groups["s"].Success ? str : m.Groups["n"].Success ? num : m.Groups["k"].Success ? key : tag });
            at = m.Index + m.Length;
        }
        p.Inlines.Add(new Run(text[at..]));
        return new FlowDocument(p) { FontFamily = Mono, FontSize = 12.5, PageWidth = 2400 }; // ancho fijo: el código no se parte
    }

    [GeneratedRegex(@"\*\*(?<b>.+?)\*\*|`(?<c>[^`]+)`|\[(?<l>[^\]]+)\]\([^)]+\)|\*(?<i>[^*]+)\*")]
    private static partial Regex MdInline();

    static FlowDocument Markdown(string text)
    {
        var doc = new FlowDocument { FontFamily = (FontFamily)Application.Current.Resources["UiFont"], FontSize = 13.5 };
        void Inline(Paragraph p, string s)
        {
            int at = 0;
            foreach (Match m in MdInline().Matches(s))
            {
                p.Inlines.Add(new Run(s[at..m.Index]));
                p.Inlines.Add(m.Groups["b"].Success ? new Bold(new Run(m.Groups["b"].Value)) : m.Groups["c"].Success ? new Run(m.Groups["c"].Value) { FontFamily = Mono } : m.Groups["l"].Success ? new Underline(new Run(m.Groups["l"].Value)) : new Italic(new Run(m.Groups["i"].Value)));
                at = m.Index + m.Length;
            }
            p.Inlines.Add(new Run(s[at..]));
        }
        bool code = false;
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            if (line.StartsWith("```")) { code = !code; continue; }
            var p = new Paragraph { Margin = new(0, 3, 0, 3) };
            if (code) { p.FontFamily = Mono; p.FontSize = 12.5; p.Margin = new(12, 0, 0, 0); p.Inlines.Add(new Run(line)); }
            else if (line.TrimStart('#') is var h && h.Length < line.Length && h.StartsWith(' ')) { int level = line.Length - h.Length; p.FontSize = Math.Max(14, 26 - level * 3); p.FontWeight = FontWeights.SemiBold; p.Margin = new(0, 12, 0, 4); Inline(p, h.Trim()); }
            else if (line.TrimStart() is var t && (t.StartsWith("- ") || t.StartsWith("* "))) { p.Margin = new(12 + 6 * (line.Length - t.Length), 1, 0, 1); Inline(p, "•  " + t[2..]); }
            else Inline(p, line);
            doc.Blocks.Add(p);
        }
        return doc;
    }
}

/// <summary>Vista rápida a pantalla grande. Flechas para pasar de archivo, Espacio o Esc para cerrar.</summary>
public sealed class QuickLookWindow : NovaWindow
{
    public QuickLookWindow(FilePane pane) : base("Vista rápida", 1080, 760, Window.GetWindow(pane))
    {
        var view = new PreviewView(large: true) { Margin = new(18, 4, 18, 18) };
        var title = (TextBlock)TitleContent!;
        Content = view;
        var item = pane.Selected[0];
        void Show(FileItem i) { item = i; title.Text = i.Size.Length > 0 ? $"{i.FullName}   ·   {i.Size}" : i.FullName; pane.Select(i); _ = view.ShowAsync(pane, i); }
        Show(item);
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Space) { Close(); e.Handled = true; return; }
            if (e.Key == Key.F11) { WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized; return; }
            int step = e.Key is Key.Right or Key.Down ? 1 : e.Key is Key.Left or Key.Up ? -1 : 0;
            if (step == 0) return;
            var all = pane.Visible; int at = all.IndexOf(item) + step;
            if (at >= 0 && at < all.Count) Show(all[at]);
            e.Handled = true;
        };
        Closed += (_, _) => view.Clear();
    }
}
