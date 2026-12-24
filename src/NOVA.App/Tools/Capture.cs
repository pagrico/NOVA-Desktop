using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Nova.App.Clips;
using Nova.App.Files;
using Nova.App.Shell;
using Nova.App.Ui;
using Nova.Core;
using Nova.Core.Files;
using SoftwareBitmap = Windows.Graphics.Imaging.SoftwareBitmap;
using Windows.Media.Ocr;
using Rectangle = System.Drawing.Rectangle;

namespace Nova.App.Tools;

enum CaptureFor { Image, Text, Code }

static class Capture
{
    static readonly List<CaptureOverlay> open = []; static bool waiting;

    public static async void Start(CaptureFor what, int seconds = 0)
    {
        if (waiting || open.Count > 0) return; waiting = true;
        try
        {
            // Lo que ha abierto la captura (el buscador, las herramientas) no debe salir en ella.
            var own = Application.Current.Windows.OfType<ToolsWindow>().Select(w => new WindowInteropHelper(w).Handle).ToList(); foreach (var h in own) Native.Cloak(h, true);
            await Task.Delay(seconds * 1000 + 220); var shots = await Task.Run(() => Displays.All.Select(d => (Screen: d, Image: Take(d.Bounds))).ToList()); var windows = Areas();
            foreach (var (d, image) in shots) open.Add(new(d, image, windows, what)); foreach (var o in open) o.Show(); foreach (var h in own) Native.Cloak(h, false);
            Native.GetCursorPos(out var p); (open.Find(o => o.Screen.Bounds.Contains(p.X, p.Y)) ?? open[0]).Focused();
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or ArgumentException) { Log.Error("Capturar la pantalla", ex); End(); App.Notify("No se pudo capturar", "Windows no deja capturar la pantalla en este momento.", null); }
        finally { waiting = false; }
    }
    public static void End() { foreach (var o in open.ToArray()) o.Close(); open.Clear(); }

    /// <summary>Copia los puntos de la pantalla.</summary>
    static BitmapSource Take(Rectangle r)
    {
        using var b = new System.Drawing.Bitmap(r.Width, r.Height, System.Drawing.Imaging.PixelFormat.Format32bppRgb); using (var g = System.Drawing.Graphics.FromImage(b)) g.CopyFromScreen(r.Location, default, r.Size);
        var d = b.LockBits(new(0, 0, r.Width, r.Height), System.Drawing.Imaging.ImageLockMode.ReadOnly, b.PixelFormat); try { var s = BitmapSource.Create(r.Width, r.Height, 96, 96, PixelFormats.Bgr32, null, d.Scan0, d.Stride * r.Height, d.Stride); s.Freeze(); return s; } finally { b.UnlockBits(d); }
    }
    /// <summary>Lo que se ve de cada ventana, de delante a atrás y sin la sombra.</summary>
    static List<Rectangle> Areas() => [.. WindowTracker.InOrder().Where(h => !Native.IsIconic(h) && !(Native.DwmGetWindowAttribute(h, 14, out int cloaked, 4) == 0 && cloaked != 0)).Select(h => Native.DwmGetWindowAttribute(h, 9, out RECT r, 16) == 0 ? Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom) : default).Where(r => r.Width > 20 && r.Height > 20)];

    public static async void Done(BitmapSource image, CaptureFor what)
    {
        End(); image.Freeze();
        if (what == CaptureFor.Code) { Toolbox.Open("qr", new(Image: image)); return; }
        if (what == CaptureFor.Image) { if (App.Settings.Capture.Copy) ClipboardHistory.Put(new() { Image = ClipboardHistory.Pack(image), When = DateTime.Now }); Edit(image); return; }
        await CopyTextAsync(image);
    }

    public static void Edit(BitmapSource image) { var w = new CaptureWindow(image); w.Show(); w.Activate(); }

    public static async Task CopyTextAsync(BitmapSource image)
    {
        try
        {
            if (await ReadTextAsync(image) is not { } text) App.Notify("Falta el reconocimiento de texto", "Windows lo incluye con cada idioma: añádelo en Configuración › Hora e idioma › Idioma.", () => Launch.Open("ms-settings:regionlanguage"));
            else if (text.Length == 0) App.Notify("No se ha encontrado texto", "Prueba con un trozo más grande.", null);
            else { ClipboardHistory.Copy(text); App.Notify("Texto copiado", text.Length > 120 ? text[..120] + "…" : text, () => Toolbox.Open("text", new(Text: text))); }
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or ArgumentException) { Log.Error("Leer el texto de la pantalla", ex); App.Notify("No se pudo leer el texto", ex.Message, null); }
    }
    /// <summary>Con el reconocimiento de Windows, sin salir del equipo. null: no hay ningún idioma instalado.</summary>
    internal static async Task<string?> ReadTextAsync(BitmapSource image)
    {
        if (OcrEngine.TryCreateFromUserProfileLanguages() is not { } engine) return null;
        // La letra pequeña de la pantalla se lee mucho mejor ampliada.
        double max = Math.Max(image.PixelWidth, image.PixelHeight), k = Math.Min(max < 1600 ? 2 : 1, OcrEngine.MaxImageDimension / max); BitmapSource s = k == 1 ? image : new TransformedBitmap(image, new ScaleTransform(k, k));
        s = new FormatConvertedBitmap(s, PixelFormats.Bgra32, null, 0); int w = s.PixelWidth, h = s.PixelHeight; var px = new byte[w * h * 4]; s.CopyPixels(px, w * 4, 0);
        using var soft = SoftwareBitmap.CreateCopyFromBuffer(px.AsBuffer(), Windows.Graphics.Imaging.BitmapPixelFormat.Bgra8, w, h, Windows.Graphics.Imaging.BitmapAlphaMode.Ignore); var read = await engine.RecognizeAsync(soft); return string.Join(Environment.NewLine, read.Lines.Select(l => l.Text));
    }
}

/// <summary>La pantalla congelada de un monitor, para elegir un trozo o una ventana.</summary>
sealed class CaptureOverlay : Window
{
    public readonly Display Screen; readonly BitmapSource shot; readonly CaptureFor what; readonly List<Rectangle> windows;
    readonly System.Windows.Shapes.Path shade = new() { Fill = new SolidColorBrush(Color.FromArgb(0x78, 0, 0, 0)) }; readonly Border frame = new() { BorderThickness = new(2) }, tag; readonly TextBlock size = Make.Text("", 12.5, bold: true); System.Drawing.Point? from; Rectangle chosen;

    public CaptureOverlay(Display d, BitmapSource image, List<Rectangle> all, CaptureFor use)
    {
        (Screen, shot, windows, what) = (d, image, all, use); Title = "NOVA Captura"; WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize; Background = Brushes.Black; ShowInTaskbar = false; ShowActivated = false; Topmost = true; Cursor = Cursors.Cross; WindowStartupLocation = WindowStartupLocation.Manual; FontFamily = (FontFamily)Application.Current.Resources["UiFont"];
        frame.Res(Border.BorderBrushProperty, "Accent"); tag = new Border { Child = size, Padding = new(8, 3, 8, 4), CornerRadius = new(6) }.Res(Border.BackgroundProperty, "Panel"); var canvas = new Canvas { Children = { frame, tag } };
        var hint = new Border { Padding = new(16, 9, 10, 9), CornerRadius = new(12), BorderThickness = new(1), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top, Margin = new(0, 26, 0, 0), Cursor = Cursors.Arrow }.Res(Border.BackgroundProperty, "Panel").Res(Border.BorderBrushProperty, "Line");
        hint.Child = Make.Row(10, Make.Text(use switch { CaptureFor.Text => "Rodea el texto que quieres copiar", CaptureFor.Code => "Rodea el código", _ => "Arrastra un trozo o pulsa una ventana" }, 13, bold: true), Make.Text("Intro: todo el monitor  ·  Esc: salir", 12.5, dim: true), Make.Button("Esperar 3 s", () => { Capture.End(); Capture.Start(what, 3); }, "Soft", "\uE916"));
        hint.MouseLeftButtonDown += (_, e) => e.Handled = true; hint.MouseLeftButtonUp += (_, e) => e.Handled = true;
        Content = new Grid { Children = { new Image { Source = image, Stretch = Stretch.Fill }, shade, canvas, hint } };
        SourceInitialized += (_, _) => { var h = new WindowInteropHelper(this).Handle; Native.AddExStyle(h, Native.WS_EX_TOOLWINDOW); Native.MoveToMonitor(h, d.Bounds); Native.SetWindowPos(h, 0, d.Bounds.Left, d.Bounds.Top, d.Bounds.Width, d.Bounds.Height, Native.SWP_NOZORDER | Native.SWP_NOACTIVATE); };
        MouseLeftButtonDown += (_, _) => { from = Mouse(); CaptureMouse(); }; MouseMove += (_, _) => Follow(); MouseLeave += (_, _) => { if (from is null) Show(default); };
        MouseLeftButtonUp += (_, _) => { if (from is null) return; Follow(); ReleaseMouseCapture(); from = null; Finish(chosen); }; MouseRightButtonUp += (_, _) => Capture.End();
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) { e.Handled = true; Capture.End(); } else if (e.Key == Key.Enter && Keyboard.FocusedElement is not Button) { e.Handled = true; Finish(new(default, d.Bounds.Size)); } };
        Show(default);
    }
    public void Focused() { WinKey.BringToFront(new WindowInteropHelper(this).Handle); Activate(); Focusable = true; Focus(); Follow(); }

    /// <summary>En puntos de este monitor, contados desde su esquina.</summary>
    System.Drawing.Point Mouse() { Native.GetCursorPos(out var p); return new(Math.Clamp(p.X - Screen.Bounds.Left, 0, Screen.Bounds.Width), Math.Clamp(p.Y - Screen.Bounds.Top, 0, Screen.Bounds.Height)); }

    void Follow()
    {
        var p = Mouse();
        if (from is { } f && (Math.Abs(p.X - f.X) > 4 || Math.Abs(p.Y - f.Y) > 4 || chosen.Width > 0 && dragging)) { dragging = true; Show(Rectangle.FromLTRB(Math.Min(f.X, p.X), Math.Min(f.Y, p.Y), Math.Max(f.X, p.X), Math.Max(f.Y, p.Y))); return; }
        dragging = false; var under = windows.Find(w => w.Contains(p.X + Screen.Bounds.Left, p.Y + Screen.Bounds.Top)); if (under.Width == 0) { Show(new(default, Screen.Bounds.Size)); return; }
        under.Intersect(Screen.Bounds); under.Offset(-Screen.Bounds.Left, -Screen.Bounds.Top); Show(under);
    }
    bool dragging;

    void Show(Rectangle r)
    {
        chosen = r; double k = 1 / Screen.Dpi; var all = new RectangleGeometry(new(0, 0, Screen.Bounds.Width * k, Screen.Bounds.Height * k)); var hole = new Rect(r.Left * k, r.Top * k, r.Width * k, r.Height * k); shade.Data = new CombinedGeometry(GeometryCombineMode.Exclude, all, new RectangleGeometry(hole));
        frame.Visibility = tag.Visibility = r.Width > 0 ? Visibility.Visible : Visibility.Collapsed; if (r.Width == 0) return;
        frame.Width = hole.Width; frame.Height = hole.Height; Canvas.SetLeft(frame, hole.Left); Canvas.SetTop(frame, hole.Top); size.Text = $"{r.Width} × {r.Height}"; Canvas.SetLeft(tag, hole.Left + 6); Canvas.SetTop(tag, hole.Top > 34 ? hole.Top - 30 : hole.Top + 6);
    }

    void Finish(Rectangle r) { if (r.Width < 3 || r.Height < 3) return; Capture.Done(new CroppedBitmap(shot, new(r.Left, r.Top, Math.Min(r.Width, shot.PixelWidth - r.Left), Math.Min(r.Height, shot.PixelHeight - r.Top))), what); }
}

enum MarkKind { Arrow, Box, Oval, Pen, Highlight, Text, Number, Hide }
/// <summary>Algo dibujado encima, en puntos de la imagen.</summary>
sealed record Mark(MarkKind Kind, Point[] Points, Color Color, double Size, string Text = "")
{
    public Rect Area => new(Points[0], Points[^1]);
    static readonly ConditionalWeakTable<Mark, BitmapSource> blocks = [];

    public void Draw(DrawingContext c, BitmapSource under)
    {
        var brush = new SolidColorBrush(Kind == MarkKind.Highlight ? Color.FromArgb(0x70, Color.R, Color.G, Color.B) : Color); var pen = new Pen(brush, Kind == MarkKind.Highlight ? Size * 5 : Size) { StartLineCap = Kind == MarkKind.Highlight ? PenLineCap.Flat : PenLineCap.Round, EndLineCap = Kind == MarkKind.Highlight ? PenLineCap.Flat : PenLineCap.Round, LineJoin = PenLineJoin.Round };
        switch (Kind)
        {
            case MarkKind.Box: c.DrawRoundedRectangle(null, pen, Area, 4, 4); break;
            case MarkKind.Oval: c.DrawEllipse(null, pen, Area.TopLeft + new Vector(Area.Width / 2, Area.Height / 2), Area.Width / 2, Area.Height / 2); break;
            case MarkKind.Arrow:
                Point a = Points[0], b = Points[^1]; var way = b - a; if (way.Length < 1) break; way.Normalize(); double head = Math.Min(Size * 4.5, (b - a).Length); var side = new Vector(-way.Y, way.X) * head * 0.45; var neck = b - way * head;
                c.DrawLine(pen, a, neck); c.DrawGeometry(brush, new Pen(brush, 1) { LineJoin = PenLineJoin.Round }, new PathGeometry([new(b, [new PolyLineSegment([neck + side, neck - side], true)], true)])); break;
            case MarkKind.Pen or MarkKind.Highlight: c.DrawGeometry(null, pen, new PathGeometry([new(Points[0], [new PolyLineSegment(Points, true)], false)])); break;
            case MarkKind.Text: c.DrawText(Words(Text, FontSize, brush), Points[0]); break;
            case MarkKind.Number:
                double r = 9 + Size * 1.8; c.DrawEllipse(brush, new Pen(Brushes.White, Math.Max(1.5, r / 9)), Points[0], r, r); var t = Words(Text, r * 1.15, Color.R * 0.3 + Color.G * 0.59 + Color.B * 0.11 > 150 ? Brushes.Black : Brushes.White); c.DrawText(t, Points[0] - new Vector(t.Width / 2, t.Height / 2)); break;
            case MarkKind.Hide:
                var area = Rect.Intersect(Area, new(0, 0, under.PixelWidth, under.PixelHeight)); if (area.Width < 2 || area.Height < 2) break;
                var g = new DrawingGroup(); RenderOptions.SetBitmapScalingMode(g, BitmapScalingMode.NearestNeighbor); g.Children.Add(new ImageDrawing(blocks.GetValue(this, _ => Pixelate(under, area)), area)); c.DrawDrawing(g); break;
        }
    }
    public double FontSize => 12 + Size * 3;
    static FormattedText Words(string text, double size, Brush brush) => new(text, System.Globalization.CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, new((FontFamily)Application.Current.Resources["UiFont"], FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal), size, brush, 1);

    /// <summary>La media de cada cuadro. Los cuadros son grandes a propósito: con cuadros pequeños se puede adivinar un texto.</summary>
    internal static BitmapSource Pixelate(BitmapSource s, Rect area)
    {
        int x0 = (int)area.X, y0 = (int)area.Y, w = Math.Min((int)Math.Ceiling(area.Width), s.PixelWidth - x0), h = Math.Min((int)Math.Ceiling(area.Height), s.PixelHeight - y0), cell = Math.Max(18, Math.Min(w, h) / 10), cw = (w + cell - 1) / cell, ch = (h + cell - 1) / cell;
        var px = new byte[w * h * 4]; new FormatConvertedBitmap(new CroppedBitmap(s, new(x0, y0, w, h)), PixelFormats.Bgr32, null, 0).CopyPixels(px, w * 4, 0); var made = new byte[cw * ch * 4];
        for (int cy = 0; cy < ch; cy++)
            for (int cx = 0; cx < cw; cx++)
            {
                long b = 0, g = 0, r = 0, n = 0; for (int y = cy * cell; y < Math.Min(h, (cy + 1) * cell); y++) for (int x = cx * cell; x < Math.Min(w, (cx + 1) * cell); x++) { int i = (y * w + x) * 4; b += px[i]; g += px[i + 1]; r += px[i + 2]; n++; }
                int o = (cy * cw + cx) * 4; (made[o], made[o + 1], made[o + 2]) = ((byte)(b / n), (byte)(g / n), (byte)(r / n));
            }
        var m = BitmapSource.Create(cw, ch, 96, 96, PixelFormats.Bgr32, null, made, cw * 4); m.Freeze(); return m;
    }
}

/// <summary>Una captura y lo que se ha dibujado en ella. No cambia: cada paso es otra, y así deshacer es volver a la anterior.</summary>
sealed record Shot(BitmapSource Image, Mark[] Marks)
{
    public void Draw(DrawingContext c) { c.DrawImage(Image, new(0, 0, Image.PixelWidth, Image.PixelHeight)); c.PushClip(new RectangleGeometry(new(0, 0, Image.PixelWidth, Image.PixelHeight))); foreach (var m in Marks) m.Draw(c, Image); c.Pop(); }
    public Shot Crop(Rect r)
    {
        r.Intersect(new(0, 0, Image.PixelWidth, Image.PixelHeight)); if (r.IsEmpty || r.Width < 4 || r.Height < 4) return this; var cut = new Int32Rect((int)r.X, (int)r.Y, (int)r.Width, (int)r.Height); var by = new Vector(-cut.X, -cut.Y);
        var image = new CroppedBitmap(Image, cut); image.Freeze(); return new(image, [.. Marks.Select(m => m with { Points = [.. m.Points.Select(p => p + by)] })]);
    }
    public BitmapSource Flat()
    {
        if (Marks.Length == 0) return Image; var v = new DrawingVisual(); using (var c = v.RenderOpen()) Draw(c);
        var b = new RenderTargetBitmap(Image.PixelWidth, Image.PixelHeight, 96, 96, PixelFormats.Pbgra32); b.Render(v); var f = new FormatConvertedBitmap(b, PixelFormats.Bgr32, null, 0); f.Freeze(); return f;
    }
}

/// <summary>Anotar, recortar, copiar y guardar una captura.</summary>
sealed class CaptureWindow : NovaWindow
{
    sealed class Board : FrameworkElement
    {
        public Shot Shot = null!; public Mark? Now; public Rect? Cut;
        protected override void OnRender(DrawingContext c)
        {
            Shot.Draw(c); Now?.Draw(c, Shot.Image); if (Cut is not { } r) return; var all = new Rect(0, 0, Shot.Image.PixelWidth, Shot.Image.PixelHeight);
            c.DrawGeometry(new SolidColorBrush(Color.FromArgb(0x80, 0, 0, 0)), null, new CombinedGeometry(GeometryCombineMode.Exclude, new RectangleGeometry(all), new RectangleGeometry(r))); c.DrawRectangle(null, new Pen(Brushes.White, 1.5), r);
        }
    }
    static readonly (MarkKind Kind, string Glyph, string Name)[] Tools = [(MarkKind.Arrow, "\uE8AD", "Flecha"), (MarkKind.Box, "\uE739", "Rectángulo"), (MarkKind.Oval, "\uEA3A", "Círculo"), (MarkKind.Pen, "\uE70F", "Lápiz"), (MarkKind.Highlight, "\uE7E6", "Resaltador"), (MarkKind.Text, "\uE8D2", "Texto"), (MarkKind.Number, "\uF146", "Números"), (MarkKind.Hide, "\uE75A", "Ocultar")];
    static readonly string[] Colors = ["#F04438", "#F79009", "#FDE047", "#22C55E", "#3B82F6", "#FFFFFF", "#111111"]; static MarkKind? kind = MarkKind.Arrow; static string color = Colors[0]; static double thick = 5;

    readonly Board board = new(); readonly Canvas typing = new(); readonly Grid paper = new(); readonly WrapPanel bar = new() { Margin = new(18, 0, 18, 10) }; readonly TextBlock status = Make.Text("", 12.5, dim: true); readonly Stack<Shot> undo = [], redo = []; TextBox? words; List<Point>? path; bool saved = true;
    protected override string DockId => "nova:tools";

    public CaptureWindow(BitmapSource image) : base("Captura", 980, 700)
    {
        Icon = App.IconImage; MinWidth = 640; MinHeight = 420; board.Shot = new(image, []); board.Cursor = Cursors.Cross; paper.Children.Add(board); paper.Children.Add(typing); Fit();
        var view = new Viewbox { Child = paper, StretchDirection = StretchDirection.DownOnly, Margin = new(18, 0, 18, 0) }; var foot = Make.Sides(status, Actions()); foot.Margin = new(20, 12, 18, 16); RenderOptions.SetBitmapScalingMode(paper, BitmapScalingMode.HighQuality); AutomationProperties.SetName(board, "Captura");
        Content = Make.Rows((Make.Auto, bar), (Make.Star, view), (Make.Auto, foot)); Draw(); Say("");
        board.MouseLeftButtonDown += (_, e) => Down(e.GetPosition(board)); board.MouseMove += (_, e) => { if (path is not null) Move(e.GetPosition(board)); }; board.MouseLeftButtonUp += (_, _) => Up();
        PreviewKeyDown += Keys; Closing += (_, e) => { EndText(); if (!saved) switch (Dialogs.Ask(this, "Captura sin guardar", "Has dibujado en la captura y no la has copiado ni guardado.", "Cancelar", "Descartar", "Guardar")) { case 1: break; case 2 when Save(): break; default: e.Cancel = true; break; } };
        double dpi = Displays.At(System.Windows.Forms.Cursor.Position).Dpi; var area = SystemParameters.WorkArea; Width = Math.Clamp(image.PixelWidth / dpi + 60, 760, area.Width * 0.9); Height = Math.Clamp(image.PixelHeight / dpi + 190, 460, area.Height * 0.9);
    }

    /// <summary>Un punto de la imagen es un punto del monitor, a cualquier escala.</summary>
    void Fit() { double k = 1 / Displays.At(System.Windows.Forms.Cursor.Position).Dpi; board.Width = board.Shot.Image.PixelWidth; board.Height = board.Shot.Image.PixelHeight; paper.LayoutTransform = new ScaleTransform(k, k); }
    void Say(string text) => status.Text = (text.Length > 0 ? text + "   ·   " : "") + $"{board.Shot.Image.PixelWidth} × {board.Shot.Image.PixelHeight}";

    void Draw()
    {
        bar.Children.Clear(); void Add(FrameworkElement e, double left = 0) { e.Margin = new(left, 0, 2, 6); bar.Children.Add(e); }
        Button Tool(string glyph, string name, bool on, Action run) { var b = Make.Icon(glyph, name, () => { EndText(); run(); Draw(); }, 16); if (on) { b.Res(BackgroundProperty, "Raised"); ((TextBlock)b.Content).Res(TextBlock.ForegroundProperty, "Accent"); } return b; }
        foreach (var t in Tools) Add(Tool(t.Glyph, t.Name, kind == t.Kind, () => kind = t.Kind)); Add(Tool("\uE7A8", "Recortar", kind is null, () => kind = null));
        foreach (var (c, i) in Colors.Select((c, i) => (c, i)))
        { var b = Make.Button("Color " + c, () => { color = c; Draw(); }, ""); b.Padding = new(4); b.VerticalAlignment = VerticalAlignment.Center; b.Content = new Border { Width = 18, Height = 18, CornerRadius = new(9), Background = new SolidColorBrush(Theme.Parse(c)), BorderThickness = new(c == color ? 3 : 1) }.Res(Border.BorderBrushProperty, c == color ? "Text" : "Line"); Add(b, i == 0 ? 10 : 0); }
        foreach (var (name, v, i) in new[] { ("Fino", 3.0, 0), ("Medio", 5.0, 1), ("Grueso", 9.0, 2) }) { var b = Make.Button(name, () => { thick = v; Draw(); }, ""); b.Padding = new(8); b.VerticalAlignment = VerticalAlignment.Center; b.Content = new Border { Width = 18, Height = 18, Child = new Border { Width = v + 3, Height = v + 3, CornerRadius = new(8) }.Res(Border.BackgroundProperty, v == thick ? "Accent" : "Dim") }; b.ToolTip = name; Add(b, i == 0 ? 10 : 0); }
        var back = Make.Icon("\uE7A7", "Deshacer (Ctrl+Z)", () => Step(undo, redo)); back.IsEnabled = undo.Count > 0; Add(back, 10); var again = Make.Icon("\uE7A6", "Rehacer (Ctrl+Y)", () => Step(redo, undo)); again.IsEnabled = redo.Count > 0; Add(again);
        Add(Make.Icon("\uE8C1", "Copiar el texto que se ve", () => _ = Capture.CopyTextAsync(board.Shot.Image)), 10); Add(Make.Icon("\uE722", "Otra captura", () => { Close(); Capture.Start(CaptureFor.Image); }));
    }
    UIElement Actions() => Make.Row(6, Make.Button("Guardar como…", () => { EndText(); if (Toolbox.PickSave(FileName(), "PNG|*.png|JPG|*.jpg", Folder) is { } p) Write(p); }, ""), Make.Button("Guardar", () => Save(), "Soft", "\uE74E"), Make.Button("Copiar", Copy, "Primary", "\uE8C8"));

    void Change(Shot next) { if (next == board.Shot) return; undo.Push(board.Shot); redo.Clear(); board.Shot = next; saved = false; After(); }
    void Step(Stack<Shot> from, Stack<Shot> to) { EndText(); if (!from.TryPop(out var s)) return; to.Push(board.Shot); board.Shot = s; saved = s.Marks.Length == 0 && undo.Count == 0; After(); }
    void After() { Fit(); board.Now = null; board.Cut = null; board.InvalidateVisual(); Draw(); Say(""); }

    void Down(Point p)
    {
        if (words is not null) { EndText(); return; }
        if (kind == MarkKind.Text) { Write(p); return; }
        if (kind == MarkKind.Number) { Change(board.Shot with { Marks = [.. board.Shot.Marks, new(MarkKind.Number, [p], Theme.Parse(color), thick, $"{board.Shot.Marks.Count(m => m.Kind == MarkKind.Number) + 1}")] }); return; }
        path = [p]; board.CaptureMouse();
    }
    void Move(Point p)
    {
        path!.Add(p); Point a = path[0];
        if (Keyboard.Modifiers == ModifierKeys.Shift && kind is MarkKind.Box or MarkKind.Oval) { double s = Math.Max(Math.Abs(p.X - a.X), Math.Abs(p.Y - a.Y)); p = new(a.X + s * Math.Sign(p.X - a.X), a.Y + s * Math.Sign(p.Y - a.Y)); }
        if (kind is null) board.Cut = new(a, p); else board.Now = new(kind.Value, kind is MarkKind.Pen or MarkKind.Highlight ? [.. path] : [a, p], Theme.Parse(color), thick); board.InvalidateVisual();
    }
    void Up()
    {
        if (path is null) return; board.ReleaseMouseCapture(); path = null; if (board.Cut is { } r) { Change(board.Shot.Crop(r)); After(); return; }
        if (board.Now is { } m && (m.Area.Width > 3 || m.Area.Height > 3 || m.Points.Length > 3)) Change(board.Shot with { Marks = [.. board.Shot.Marks, m] }); else { board.Now = null; board.InvalidateVisual(); }
    }

    void Write(Point p)
    {
        var m = new Mark(MarkKind.Text, [p], Theme.Parse(color), thick); words = new() { FontSize = m.FontSize, FontWeight = FontWeights.SemiBold, Foreground = new SolidColorBrush(m.Color), Background = new SolidColorBrush(Color.FromArgb(0x30, 0x80, 0x80, 0x80)), Padding = new(0), AcceptsReturn = true, MinWidth = 60, }; AutomationProperties.SetName(words, "Texto de la captura"); draft = m;
        Canvas.SetLeft(words, p.X - 3); Canvas.SetTop(words, p.Y - 1); typing.Children.Add(words); words.LostKeyboardFocus += (_, _) => EndText(); Dispatcher.BeginInvoke(() => words?.Focus()); Say("Intro para terminar, Mayús+Intro para otra línea");
    }
    Mark? draft;
    void EndText()
    {
        if (words is not { } w || draft is not { } m) return; words = null; draft = null; typing.Children.Remove(w); var t = w.Text.TrimEnd(); if (t.Length > 0) Change(board.Shot with { Marks = [.. board.Shot.Marks, m with { Text = t }] }); else Say("");
    }

    void Keys(object s, KeyEventArgs e)
    {
        if (words is not null) { if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.None) { e.Handled = true; EndText(); } else if (e.Key == Key.Escape) { e.Handled = true; words.Text = ""; EndText(); } return; }
        if (Keyboard.Modifiers != ModifierKeys.Control) return; e.Handled = true; switch (e.Key) { case Key.Z: Step(undo, redo); break; case Key.Y: Step(redo, undo); break; case Key.C: Copy(); break; case Key.S: Save(); break; default: e.Handled = false; break; }
    }

    static string Folder => App.Settings.Capture.Folder is { Length: > 0 } f ? f : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "Capturas de NOVA");
    static string FileName() => $"Captura {DateTime.Now:yyyy-MM-dd HH.mm.ss}.png";
    void Copy() { EndText(); ClipboardHistory.Put(new() { Image = ClipboardHistory.Pack(board.Shot.Flat()), When = DateTime.Now }); saved = true; Say("Copiada"); }
    bool Save() { EndText(); try { Directory.CreateDirectory(Folder); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { Dialogs.Error(this, "No se pudo guardar", ex.Message); return false; } return Write(Unique.Path(Path.Combine(Folder, FileName()))); }
    bool Write(string to)
    {
        if (!Toolbox.Save(this, to, p => { using var f = File.Create(p); BitmapEncoder e = Path.GetExtension(p).ToLowerInvariant() is ".jpg" or ".jpeg" ? new JpegBitmapEncoder { QualityLevel = 92 } : new PngBitmapEncoder(); e.Frames.Add(BitmapFrame.Create(board.Shot.Flat())); e.Save(f); })) return false;
        saved = true; Say("Guardada en " + to); return true;
    }
}
