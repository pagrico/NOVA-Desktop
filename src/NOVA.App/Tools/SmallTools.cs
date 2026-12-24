using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Nova.App.Clips;
using Nova.App.Files;
using Nova.App.Ui;
using Nova.Core.Quick;
using Nova.Core.Tools;

namespace Nova.App.Tools;

sealed class UnitsView : ToolView
{
    readonly TextBox value = new() { Text = "1", FontSize = 22, Padding = new(14, 9, 14, 9), Width = 210 }; readonly ComboBox from = new() { MinWidth = 210 }; readonly WrapPanel groups = new() { Margin = new(0, 0, 0, 16) }; readonly StackPanel results = new(); readonly TextBlock status = Make.Text("Pulsa un resultado para copiarlo.", 12.5, dim: true); UnitGroup group = Units.All[0];

    public UnitsView()
    {
        AutomationProperties.SetName(value, "Cantidad"); AutomationProperties.SetName(from, "Unidad"); value.TextChanged += (_, _) => Show(); from.SelectionChanged += (_, _) => Show(); var row = Make.Row(10, value, from); row.Margin = new(0, 0, 0, 16);
        Content = Make.Rows((Make.Auto, Toolbox.Head("Convertir unidades", "También en el buscador: escribe «10 km en millas».")), (Make.Auto, groups), (Make.Auto, row), (Make.Star, Make.Scroll(results)), (Make.Auto, status)); Pick(group);
        Loaded += (_, _) => { value.Focus(); value.SelectAll(); };
    }
    void Pick(UnitGroup g)
    {
        group = g; groups.Children.Clear();
        foreach (var x in Units.All) { var b = Make.Button(x.Name, () => Pick(x), x == g ? "Soft" : ""); b.Padding = new(11, 6, 11, 7); b.Margin = new(0, 0, 4, 4); groups.Children.Add(b); }
        from.ItemsSource = g.Units.Select(u => $"{u.Name} ({u.Symbol})").ToList(); from.SelectedIndex = 0; Show();
    }
    void Show()
    {
        results.Children.Clear(); if (from.SelectedIndex < 0 || !Calculator.TryEvaluate(value.Text, out var v)) { results.Children.Add(Make.Text(value.Text.Trim().Length == 0 ? "Escribe una cantidad." : "Eso no es un número.", 13, dim: true)); return; }
        var unit = group.Units[from.SelectedIndex];
        foreach (var u in group.Units.Where(u => u != unit))
        {
            var text = Units.Show(Units.Convert(v, unit, u)); var b = Make.Button($"{u.Name}: {text} {u.Symbol}", () => { ClipboardHistory.Copy(text); status.Text = $"Copiado: {text}"; }, ""); b.HorizontalContentAlignment = HorizontalAlignment.Stretch; b.Padding = new(12, 8, 12, 8);
            var name = Make.Text(u.Name, 13.5, dim: true); name.Width = 220; DockPanel.SetDock(name, Dock.Left); b.Content = new DockPanel { Children = { name, Make.Row(6, Make.Text(text, 16, bold: true), Make.Text(u.Symbol, 13, dim: true)) } }; results.Children.Add(b);
        }
    }
}

sealed class CalcView : ToolView
{
    static readonly List<(string Text, string Result)> history = [];
    readonly TextBox box = new() { FontSize = 24, Padding = new(16, 12, 16, 12), Tag = "15% de 240" }; readonly TextBlock result = Make.Text("", 30, bold: true); readonly StackPanel list = new() { Margin = new(0, 18, 0, 0) };

    public CalcView()
    {
        AutomationProperties.SetName(box, "Cálculo"); AutomationProperties.SetLiveSetting(result, AutomationLiveSetting.Polite); result.Margin = new(6, 14, 0, 0); result.MinHeight = 42; result.Res(TextBlock.ForegroundProperty, "Accent");
        box.TextChanged += (_, _) => result.Text = Result(box.Text) is { } r ? "= " + r : ""; box.PreviewKeyDown += (_, e) => { if (e.Key == Key.Enter && Result(box.Text) is { } r) { e.Handled = true; history.RemoveAll(h => h.Text == box.Text); history.Insert(0, (box.Text, r)); if (history.Count > 100) history.RemoveAt(100); ClipboardHistory.Copy(r); Draw(); box.SelectAll(); } };
        Content = Make.Rows((Make.Auto, Toolbox.Head("Calculadora", "+ − × ÷ ^ ( )  ·  15% de 240  ·  sqrt(2)  ·  pi  ·  10 km en millas.   Intro copia el resultado.")), (Make.Auto, box), (Make.Auto, result), (Make.Star, Make.Scroll(list))); Draw(); Loaded += (_, _) => box.Focus();
    }
    static string? Result(string t) => Units.Parse(t) is { } u ? $"{Units.Show(u.Result)} {u.To.Symbol}" : Calculator.TryEvaluate(t, out var v) ? Units.Show(v) : null;
    void Draw()
    {
        list.Children.Clear();
        foreach (var (text, r) in history) { var b = Make.Button($"{text} = {r}", () => { box.Text = text; box.Focus(); box.CaretIndex = text.Length; }, ""); b.HorizontalContentAlignment = HorizontalAlignment.Stretch; b.Padding = new(12, 8, 12, 8); b.Content = Make.Sides(Make.Text(text, 14, dim: true), Make.Text(r, 15, bold: true)); list.Children.Add(b); }
        if (history.Count > 0) { var c = Make.Button("Borrar el historial", () => { history.Clear(); Draw(); }, "", "\uE74D"); c.HorizontalAlignment = HorizontalAlignment.Left; c.Margin = new(0, 8, 0, 0); list.Children.Add(c); }
    }
}

sealed class PasswordView : ToolView
{
    readonly TextBox shown = new() { IsReadOnly = true, FontSize = 22, TextWrapping = TextWrapping.Wrap, FontFamily = Reading.Mono, Padding = new(18, 16, 18, 16), TextAlignment = TextAlignment.Center }; readonly Slider length = new() { Minimum = 8, Maximum = 64, Value = 20, TickFrequency = 1, IsSnapToTickEnabled = true, Width = 260 }; readonly TextBlock count = Make.Text("", 13), strength = Make.Text("", 13); readonly Border bar = new() { Height = 5, CornerRadius = new(2.5), HorizontalAlignment = HorizontalAlignment.Left };
    readonly CheckBox upper = Box("Mayúsculas"), digits = Box("Números"), symbols = Box("Símbolos"), clear = Box("Sin caracteres que se confunden (l, 1, O, 0…)");
    static CheckBox Box(string text) => new() { Content = text, IsChecked = true, Margin = new(0, 0, 0, 12) };

    public PasswordView()
    {
        AutomationProperties.SetName(shown, "Contraseña"); AutomationProperties.SetName(length, "Longitud"); foreach (var c in new[] { upper, digits, symbols, clear }) c.OnToggle(New); length.ValueChanged += (_, _) => New();
        var copy = Make.Button("Copiar", () => { ClipboardHistory.CopySecret(shown.Text); strength.Text = "Copiada. Se borrará del portapapeles en 30 segundos."; }, "Primary", "\uE8C8"); var again = Make.Button("Otra", New, "Soft", "\uE72C"); var row = Make.Row(8, copy, again); row.HorizontalAlignment = HorizontalAlignment.Center; row.Margin = new(0, 16, 0, 24);
        var track = new Grid { Children = { new Border { Height = 5, CornerRadius = new(2.5) }.Res(Border.BackgroundProperty, "Raised"), bar } }; track.Margin = new(0, 12, 0, 8);
        var size = Make.Row(14, Make.Text("Longitud", 13.5), length, count); size.Margin = new(0, 0, 0, 18); var s = new StackPanel { MaxWidth = 620, Children = { shown, track, strength, row, Make.Card(Make.Column(0, size, upper, digits, symbols, clear), new(20, 18, 20, 8)) } };
        Content = Make.Rows((Make.Auto, Toolbox.Head("Generar contraseñas", "Se crean aquí mismo y NOVA no las guarda en ningún sitio, tampoco en el historial.")), (Make.Star, Make.Scroll(s))); New();
    }
    void New()
    {
        int n = (int)length.Value; bool u = upper.IsChecked == true, d = digits.IsChecked == true, s = symbols.IsChecked == true, c = clear.IsChecked == true; shown.Text = Passwords.Make(n, u, d, s, c); count.Text = $"{n}"; int bits = Passwords.Bits(n, u, d, s, c);
        (strength.Text, bar.Background) = bits switch { < 60 => ($"Débil ({bits} bits)", Brushes.IndianRed), < 80 => ($"Aceptable ({bits} bits)", Brushes.Goldenrod), < 110 => ($"Fuerte ({bits} bits)", Brushes.MediumSeaGreen), _ => ($"Muy fuerte ({bits} bits)", (Brush)Brushes.MediumSeaGreen) }; bar.Width = Math.Min(1, bits / 128.0) * 620;
    }
}

sealed class QrView : ToolView
{
    readonly TextBox text = Toolbox.Editor("Texto del código", "Escribe una dirección web o cualquier texto", mono: false), wifi = new() { Tag = "Nombre de la red" }, key = new() { Tag = "Contraseña (vacía si es abierta)" }; readonly CheckBox hidden = new() { Content = "Red oculta" }; readonly Image image = new() { Stretch = Stretch.Uniform }; readonly TextBlock status = Make.Text("", 12.5, dim: true); readonly StackPanel tabs = new() { Orientation = Orientation.Horizontal, Margin = new(0, 0, 0, 12) }; readonly ContentControl form = new() { Focusable = false }; readonly Border plate; readonly StackPanel actions, read = new();
    string mode = "text"; bool[,]? cells;

    public QrView()
    {
        text.TextWrapping = TextWrapping.Wrap; AutomationProperties.SetName(wifi, "Nombre de la red"); AutomationProperties.SetName(key, "Contraseña de la red"); AutomationProperties.SetName(image, "Código QR"); RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.NearestNeighbor); foreach (var t in new[] { text, wifi, key }) t.TextChanged += (_, _) => Draw(); hidden.OnToggle(Draw); this.OnDropFiles(f => Load(new(f)));
        plate = new() { Background = Brushes.White, CornerRadius = new(14), Padding = new(10), Child = image, Width = 340, Height = 340, VerticalAlignment = VerticalAlignment.Top };
        actions = Make.Row(6, Make.Button("Copiar", () => { if (cells is not null) ClipboardHistory.Put(new() { Image = Png(cells), When = DateTime.Now }); status.Text = "Copiado como imagen."; }, "Primary", "\uE8C8"), Make.Button("Guardar…", Save, "Soft", "\uE74E")); actions.Margin = new(0, 14, 0, 0); actions.HorizontalAlignment = HorizontalAlignment.Center;
        var right = Make.Column(0, plate, actions); right.Margin = new(20, 0, 0, 0); DockPanel.SetDock(right, Dock.Right); status.Margin = new(2, 10, 0, 0);
        Content = Make.Rows((Make.Auto, Toolbox.Head("Códigos QR", "Se crean y se leen en tu equipo, sin pasar por ninguna web.")), (Make.Auto, tabs), (Make.Star, new DockPanel { Children = { right, form } }), (Make.Auto, status)); Mode("text");
    }

    void Mode(string m)
    {
        mode = m; tabs.Children.Clear(); foreach (var (id, name, glyph) in new[] { ("text", "Texto o web", "\uE71B"), ("wifi", "Red Wi-Fi", "\uE701"), ("read", "Leer un código", "\uE773") }) { var b = Make.Button(name, () => Mode(id), id == m ? "Soft" : "", glyph); b.Margin = new(0, 0, 4, 0); tabs.Children.Add(b); }
        ((FrameworkElement)plate.Parent).Visibility = m == "read" ? Visibility.Collapsed : Visibility.Visible; form.Content = null;
        if (m == "text") form.Content = text; else if (m == "wifi") { wifi.Margin = key.Margin = new(0, 0, 0, 10); form.Content = new StackPanel { Children = { wifi, key, hidden, Note("Quien lo escanee podrá conectarse sin escribir la contraseña.") } }; }
        else { read.Children.Clear(); read.Children.Add(Make.Row(8, Make.Button("De la pantalla", () => Capture.Start(CaptureFor.Code), "Primary", "\uE7C4"), Make.Button("De una imagen…", () => { if (Toolbox.PickFile("Elige una imagen", "Imágenes|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.webp;*.tif;*.tiff|Todos los archivos|*.*") is { } p) Load(new([p])); }, "Soft", "\uEB9F"), Make.Button("De lo copiado", () => { try { if (Clipboard.GetImage() is { } i) Read(i); else status.Text = "No hay ninguna imagen copiada."; } catch (System.Runtime.InteropServices.COMException) { } }, "Soft", "\uE77F"))); read.Children.Add(Note("También lee códigos de barras. Puedes soltar una imagen aquí.")); form.Content = read; }
        Draw();
        static TextBlock Note(string t) { var x = Make.Text(t, 12.5, dim: true, wrap: true); x.Margin = new(2, 14, 0, 0); return x; }
    }

    public override void Load(ToolInput i)
    {
        if (i.Text is { } t) { text.Text = t; Mode("text"); return; } if (i.Image is { } im) { Read(im); return; }
        if (i.Files is not { Length: > 0 } f) return;
        try { Read(Pictures.Upright(f[0], 3000)); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or FileFormatException) { Dialogs.Error(Host, "No se pudo abrir la imagen", ex.Message); }
    }

    async void Read(BitmapSource image)
    {
        Mode("read"); status.Text = "Leyendo…"; var b = new FormatConvertedBitmap(image, PixelFormats.Bgra32, null, 0); int w = b.PixelWidth, h = b.PixelHeight; var px = new byte[w * h * 4]; b.CopyPixels(px, w * 4, 0);
        var found = await Task.Run(() => { try { return QrCodes.Read(px, w, h); } catch (IndexOutOfRangeException) { return []; } }); status.Text = found.Count == 0 ? "No se ha encontrado ningún código. Prueba con una imagen más grande o con más margen alrededor." : found.Count == 1 ? "1 código leído." : $"{found.Count} códigos leídos.";
        foreach (var t in found)
        {
            var box = new TextBox { Text = t, IsReadOnly = true, TextWrapping = TextWrapping.Wrap, BorderThickness = new(0), Background = Brushes.Transparent, Padding = new(0), FontSize = 14 }; var row = Make.Row(6, Make.Button("Copiar", () => ClipboardHistory.Copy(t), "Soft", "\uE8C8")); row.Margin = new(0, 12, 0, 0);
            // La dirección se ve entera antes de abrirla: un QR puede llevar a cualquier sitio.
            if (Uri.TryCreate(t, UriKind.Absolute, out var u) && u.Scheme is "http" or "https") row.Children.Add(Make.Button($"Abrir {u!.Host}", () => Launch.Open(u.AbsoluteUri), "", "\uE774")); var c = Make.Card(Make.Column(0, box, row)); c.Margin = new(0, 14, 0, 0); read.Children.Add(c);
        }
    }

    void Draw()
    {
        if (mode == "read") return; var t = mode == "wifi" ? wifi.Text.Length == 0 ? "" : QrCodes.Wifi(wifi.Text, key.Text, hidden.IsChecked == true) : text.Text; cells = t.Length == 0 ? null : QrCodes.Make(t);
        image.Source = cells is null ? null : Bitmap(cells, 1); actions.IsEnabled = cells is not null; status.Text = t.Length > 0 && cells is null ? $"Es demasiado largo para un código QR ({t.Length:N0} caracteres)." : "";
    }

    static BitmapSource Bitmap(bool[,] c, int k)
    {
        int n = c.GetLength(0) * k; var px = new byte[n * n]; for (int y = 0; y < n; y++) for (int x = 0; x < n; x++) px[y * n + x] = (byte)(c[x / k, y / k] ? 0 : 255);
        var b = BitmapSource.Create(n, n, 96, 96, PixelFormats.Gray8, null, px, n); b.Freeze(); return b;
    }
    static byte[] Png(bool[,] c) => ClipboardHistory.Pack(Bitmap(c, Math.Max(4, 1000 / c.GetLength(0))));
    void Save()
    {
        if (cells is not { } c || Toolbox.PickSave("Código QR.png", "Imagen PNG|*.png|Vectorial SVG|*.svg") is not { } p) return;
        if (Toolbox.Save(Host, p, x => { if (x.EndsWith(".svg", StringComparison.OrdinalIgnoreCase)) File.WriteAllText(x, Svg(c)); else File.WriteAllBytes(x, Png(c)); })) status.Text = "Guardado en " + p;
    }
    static string Svg(bool[,] c)
    {
        int n = c.GetLength(0); var d = new StringBuilder(); for (int y = 0; y < n; y++) for (int x = 0; x < n; x++) if (c[x, y]) d.Append($"M{x} {y}h1v1h-1z");
        return $"<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 {n} {n}\" shape-rendering=\"crispEdges\"><path fill=\"#fff\" d=\"M0 0h{n}v{n}H0z\"/><path d=\"{d}\"/></svg>";
    }
}
