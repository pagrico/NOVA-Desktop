using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Nova.App.Files;
using Nova.App.Ui;
using Nova.Core;
using Nova.Core.Files;
using Windows.Media.Control;

namespace Nova.App.Desktop;

/// <summary>Catálogo de widgets. Cada uno es una función que devuelve su contenido.</summary>
public static class Widgets
{
    public static readonly WidgetInfo[] All =
    [
        new("clock", "Reloj", "\uE917", 3, 2, false, false, Clock), new("calendar", "Calendario", "\uE787", 3, 3, false, false, Calendar), new("weather", "El tiempo", "\uE706", 3, 2, false, false, Weather),
        new("notes", "Notas", "\uE70B", 3, 2, true, true, Notes), new("todo", "Tareas", "\uE73A", 3, 3, true, true, Todo), new("pomodoro", "Pomodoro", "\uE916", 2, 2, false, false, Pomodoro),
        new("system", "Sistema", "\uE950", 3, 2, false, false, SystemRings), new("network", "Red", "\uE968", 3, 2, false, false, Network), new("disks", "Discos", "\uEDA2", 3, 2, true, false, Disks), new("media", "Multimedia", "\uE8D6", 3, 2, false, false, MediaPlayer),
        new("apps", "Aplicaciones", "\uE71D", 4, 3, true, false, Groups.Build), new("web", "Tarjeta", "\uE774", 2, 1, true, false, Cards.Build), new("screens", "Pantallas", "\uE7F4", 4, 2, true, false, Screens.Build),
    ];

    /// <summary>Los que se muestran una sola vez; de grupos y webs puede haber varios. El de pantallas solo se ofrece con Lanzadera instalada.</summary>
    public static IEnumerable<WidgetInfo> Single => All.Where(k => k.Type is not ("apps" or "web") && (k.Type != "screens" || Screens.Exe is not null));

    /// <summary>Opciones de los menús «Añadir»: grupos de aplicaciones y los widgets que no se están mostrando.</summary>
    public static IEnumerable<object> AddItems()
    {
        foreach (var g in AppGroups.Presets.Select(p => p.Name).Union(App.Settings.AppGroups.Keys).Where(g => !Groups.Shown(g))) yield return Make.Item("Grupo " + g, () => _ = Groups.ShowAsync(g), AppGroups.GlyphOf(g));
        yield return Make.Item("Grupo nuevo…", () => { if (Groups.AskName() is { } n) _ = Groups.ShowAsync(n); }, "\uE710"); yield return Make.Item("Aplicaciones sueltas…", () => new AppPicker().Show(), "\uECAA"); yield return Make.Sub("Web", "\uE774", [.. Cards.AddItems()]); yield return new Separator();
        foreach (var k in Single.Where(k => !App.Settings.Look.Widgets.Any(w => w.Type == k.Type && w.Enabled))) yield return Make.Item(k.Title, () => { Turn(k.Type, true); App.SaveSettings(); App.ApplyDesktop(); }, k.Glyph);
    }

    public static void Turn(string type, bool on)
    {
        var list = App.Settings.Look.Widgets; var s = list.FirstOrDefault(w => w.Type == type); if (s is null) list.Add(s = new() { Type = type });
        s.Enabled = on; if (on) WidgetLayout.Fit(s);
    }

    static TextBlock Big(string text, double size) { var t = Make.Text(text, size); t.SetResourceReference(TextBlock.FontFamilyProperty, "DisplayFont"); return t; }
    internal static UIElement Head(string glyph, string title, UIElement? right = null)
    {
        var left = Make.Row(8, Make.Glyph(glyph, 13, "Accent"), Make.Text(title, 12.5, bold: true));
        UIElement e = right is null ? left : Make.Sides(left, right);
        ((FrameworkElement)e).Margin = new(0, 0, 0, 10);
        return e;
    }
    static string Capital(string s) => s.Length == 0 ? s : char.ToUpper(s[0]) + s[1..];
    static readonly System.Globalization.CultureInfo Es = new("es-ES");

    public static readonly (string Id, string Title)[] ClockStyles = [("", "Fino"), ("bold", "Grueso"), ("stack", "Horas sobre minutos"), ("analog", "De agujas")];

    static UIElement Clock(WidgetWindow w)
    {
        var (style, seconds) = (w.Settings.Style, w.Settings.Seconds);
        if (style == "analog") { var face = new ClockFace { Width = 160, Height = 160, Seconds = seconds }; w.Every(TimeSpan.FromSeconds(1), face.Tick); return face; }
        bool stack = style == "stack"; var time = Big("", stack ? 84 : 72); var minutes = Big("", 84); var date = Make.Text("", 14.5, dim: true); var dot = Big("", 26);
        time.FontWeight = minutes.FontWeight = style == "" ? FontWeights.Light : FontWeights.Bold; minutes.Res(TextBlock.ForegroundProperty, "Accent"); dot.Res(TextBlock.ForegroundProperty, "Accent"); dot.VerticalAlignment = VerticalAlignment.Bottom;
        time.Margin = new(0, -14, 0, stack ? -34 : -4); minutes.Margin = new(0, 0, 0, -4); dot.Margin = new(6, 0, 0, 10);
        foreach (var t in new FrameworkElement[] { time, minutes, date }) t.HorizontalAlignment = HorizontalAlignment.Center;
        w.Every(TimeSpan.FromMilliseconds(500), () =>
        {
            var n = DateTime.Now; var t = n.ToString(stack ? "HH" : "HH:mm"); if (time.Text != t) time.Text = t;
            t = n.ToString("mm"); if (stack && minutes.Text != t) minutes.Text = t;
            t = n.ToString("ss"); if (seconds && dot.Text != t) dot.Text = t;
            t = Capital(n.ToString("dddd, d 'de' MMMM", Es)); if (date.Text != t) date.Text = t;
        });
        var top = Make.Row(0, time, dot); top.HorizontalAlignment = HorizontalAlignment.Center; dot.Visibility = seconds ? Visibility.Visible : Visibility.Collapsed;
        return stack ? Make.Column(0, top, minutes, date) : Make.Column(0, top, date);
    }

    static UIElement Calendar(WidgetWindow w)
    {
        var host = new StackPanel { Width = 234 }; var shown = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1); var today = DateTime.MinValue;
        void Draw()
        {
            host.Children.Clear();
            var title = Make.Button(Capital(shown.ToString("MMMM yyyy", Es)), () => { shown = new(DateTime.Today.Year, DateTime.Today.Month, 1); Draw(); }, ""); title.FontWeight = FontWeights.SemiBold; title.Padding = new(4);
            host.Children.Add(Make.Sides(title, Make.Row(0, Make.Icon("\uE76B", "Mes anterior", () => { shown = shown.AddMonths(-1); Draw(); }, 10), Make.Icon("\uE76C", "Mes siguiente", () => { shown = shown.AddMonths(1); Draw(); }, 10))));
            var grid = new System.Windows.Controls.Primitives.UniformGrid { Columns = 7, Margin = new(0, 6, 0, 0) };
            foreach (var d in "LMXJVSD") { var t = Make.Text(d.ToString(), 11, dim: true); t.HorizontalAlignment = HorizontalAlignment.Center; grid.Children.Add(t); }
            var first = shown.AddDays(-(((int)shown.DayOfWeek + 6) % 7));
            for (int i = 0; i < 42; i++)
            {
                var day = first.AddDays(i); bool now = day == DateTime.Today;
                var t = Make.Text(day.Day.ToString(), 12.5, dim: day.DayOfWeek is DayOfWeek.Sunday or DayOfWeek.Saturday, bold: now); t.HorizontalAlignment = HorizontalAlignment.Center;
                if (day.Month != shown.Month) t.Opacity = 0.3;
                var cell = new Border { Child = t, Width = 28, Height = 28, CornerRadius = new(14), Margin = new(0, 1, 0, 1) };
                if (now) { cell.Res(Border.BackgroundProperty, "Accent"); t.Res(TextBlock.ForegroundProperty, "OnAccent"); }
                grid.Children.Add(cell);
            }
            host.Children.Add(grid);
        }
        w.Every(TimeSpan.FromMinutes(1), () => { if (today != DateTime.Today) { today = DateTime.Today; shown = new(today.Year, today.Month, 1); Draw(); } });
        return host;
    }

    // ---------- Tiempo (Open-Meteo, sin clave; solo se envía la ciudad escrita en Ajustes) ----------

    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(15) };

    static (string Glyph, string Text) Sky(int code) => code switch
    {
        0 => ("☀️", "Despejado"), 1 or 2 => ("🌤️", "Poco nuboso"), 3 => ("☁️", "Nublado"), 45 or 48 => ("🌫️", "Niebla"), >= 51 and <= 57 => ("🌦️", "Llovizna"), >= 61 and <= 67 => ("🌧️", "Lluvia"),
        >= 71 and <= 77 => ("🌨️", "Nieve"), >= 80 and <= 82 => ("🌧️", "Chubascos"), 85 or 86 => ("🌨️", "Nieve"), >= 95 => ("⛈️", "Tormenta"), _ => ("·", ""),
    };

    static UIElement Weather(WidgetWindow w)
    {
        var host = new StackPanel { Width = 248 }; string? place = null; string coords = "", asked = "";
        async void Load()
        {
            var city = App.Settings.WeatherCity.Trim();
            if (city.Length == 0) { host.Children.Clear(); host.Children.Add(Head("\uE706", "El tiempo")); host.Children.Add(Make.Button("Elegir ciudad", () => App.ShowSettings("Widgets"))); return; }
            try
            {
                if (asked != city)
                {
                    using var g = JsonDocument.Parse(await Http.GetStringAsync($"https://geocoding-api.open-meteo.com/v1/search?count=1&language=es&name={Uri.EscapeDataString(city)}"));
                    if (!g.RootElement.TryGetProperty("results", out var r)) { host.Children.Clear(); host.Children.Add(Make.Text($"No se encuentra «{city}»", 13, dim: true, wrap: true)); return; }
                    place = r[0].GetProperty("name").GetString(); coords = FormattableString.Invariant($"latitude={r[0].GetProperty("latitude").GetDouble()}&longitude={r[0].GetProperty("longitude").GetDouble()}"); asked = city;
                }
                using var d = JsonDocument.Parse(await Http.GetStringAsync($"https://api.open-meteo.com/v1/forecast?{coords}&current=temperature_2m,apparent_temperature,weather_code,wind_speed_10m&daily=weather_code,temperature_2m_max,temperature_2m_min&timezone=auto&forecast_days=5"));
                var c = d.RootElement.GetProperty("current"); var day = d.RootElement.GetProperty("daily"); var (glyph, sky) = Sky(c.GetProperty("weather_code").GetInt32());
                host.Children.Clear();
                var icon = new TextBlock { Text = glyph, FontSize = 38, FontFamily = new("Segoe UI Emoji"), VerticalAlignment = VerticalAlignment.Center }.Res(TextBlock.ForegroundProperty, "Text");
                host.Children.Add(Make.Sides(Make.Column(0, Make.Text(place ?? city, 13, bold: true), Big($"{c.GetProperty("temperature_2m").GetDouble():0}°", 42)), icon));
                host.Children.Add(Make.Text($"{sky} · sensación {c.GetProperty("apparent_temperature").GetDouble():0}° · viento {c.GetProperty("wind_speed_10m").GetDouble():0} km/h", 11.5, dim: true));
                var days = new System.Windows.Controls.Primitives.UniformGrid { Rows = 1, Margin = new(0, 12, 0, 0) };
                for (int i = 1; i < 5; i++)
                {
                    var n = Make.Text(Capital(DateTime.Parse(day.GetProperty("time")[i].GetString()!).ToString("ddd", Es)), 11.5, dim: true); var g = new TextBlock { Text = Sky(day.GetProperty("weather_code")[i].GetInt32()).Glyph, FontSize = 17, FontFamily = new("Segoe UI Emoji") }.Res(TextBlock.ForegroundProperty, "Text"); var t = Make.Text($"{day.GetProperty("temperature_2m_max")[i].GetDouble():0}° {day.GetProperty("temperature_2m_min")[i].GetDouble():0}°", 11.5);
                    foreach (var x in new[] { n, g, t }) x.HorizontalAlignment = HorizontalAlignment.Center;
                    days.Children.Add(Make.Column(3, n, g, t));
                }
                host.Children.Add(days);
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or KeyNotFoundException or InvalidOperationException) { if (host.Children.Count == 0) host.Children.Add(Make.Text("Sin conexión. Se reintentará.", 13, dim: true)); Log.Info("Tiempo: " + ex.Message); }
        }
        w.Every(TimeSpan.FromMinutes(30), Load);
        Action again = () => { if (App.Settings.WeatherCity.Trim() != asked) Load(); };
        App.SettingsChanged += again; w.OnClose(() => App.SettingsChanged -= again);
        return host;
    }

    // ---------- Productividad ----------

    static UIElement Notes(WidgetWindow w)
    {
        var box = new TextBox { Text = App.Settings.Notes, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Background = Brushes.Transparent, Padding = new(0), VerticalContentAlignment = VerticalAlignment.Top, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Tag = "Escribe algo…" };
        AutomationProperties.SetName(box, "Notas");
        box.TextChanged += (_, _) => { App.Settings.Notes = box.Text; App.SaveSettings(); };
        return Make.Rows((Make.Auto, Head("\uE70B", "Notas")), (Make.Star, box));
    }

    static UIElement Todo(WidgetWindow w)
    {
        var list = new StackPanel(); var left = Make.Text("", 12, dim: true); var items = App.Settings.Todos;
        void Draw()
        {
            list.Children.Clear();
            left.Text = items.Count(i => !i.Done) is var n and > 0 ? n.ToString() : "✓";
            foreach (var item in items.OrderBy(i => i.Done).Take(50))
            {
                var mark = Make.Icon(item.Done ? "\uE73D" : "\uE739", item.Done ? $"Reabrir {item.Text}" : $"Completar {item.Text}", () => { item.Done ^= true; App.SaveSettings(); Draw(); }, 14); mark.Padding = new(4);
                var text = Make.Text(item.Text, 13, dim: item.Done, wrap: true); if (item.Done) text.TextDecorations = TextDecorations.Strikethrough;
                var del = Make.Icon("\uE711", $"Borrar {item.Text}", () => { items.Remove(item); App.SaveSettings(); Draw(); }, 9); del.Padding = new(5); del.Opacity = 0.5;
                DockPanel.SetDock(mark, Dock.Left); DockPanel.SetDock(del, Dock.Right); text.Margin = new(6, 0, 4, 0);
                list.Children.Add(new DockPanel { Children = { mark, del, text }, Margin = new(-4, 1, 0, 1) });
            }
        }
        var add = new TextBox { Tag = "Nueva tarea… (Intro)", Margin = new(0, 8, 0, 0) }; AutomationProperties.SetName(add, "Nueva tarea");
        add.KeyDown += (_, e) => { if (e.Key != Key.Enter || string.IsNullOrWhiteSpace(add.Text)) return; items.Insert(0, new() { Text = add.Text.Trim() }); add.Clear(); App.SaveSettings(); Draw(); };
        Draw();
        return Make.Rows((Make.Auto, Head("\uE73A", "Tareas", left)), (Make.Star, Make.Scroll(list)), (Make.Auto, add));
    }

    static UIElement Pomodoro(WidgetWindow w)
    {
        var ring = new Ring { Width = 130, Height = 130, Thickness = 7 }; bool rest = false; DateTime? ends = null; TimeSpan left = Work();
        static TimeSpan Work() => TimeSpan.FromMinutes(Math.Clamp(App.Settings.PomodoroMinutes, 1, 180));
        TimeSpan Total() => rest ? TimeSpan.FromMinutes(5) : Work();
        Button play = null!; var state = Make.Text("", 12, dim: true); state.HorizontalAlignment = HorizontalAlignment.Center;
        play = Make.Icon("\uE768", "Empezar o pausar", () => { if (ends is null) ends = DateTime.Now + left; else { left = ends.Value - DateTime.Now; ends = null; } Draw(); });
        void Draw()
        {
            var l = ends is { } e ? e - DateTime.Now : left;
            if (l <= TimeSpan.Zero) { rest = !rest; l = left = Total(); ends = null; App.Notify("Pomodoro", rest ? "¡Bien hecho! Toca descansar 5 minutos." : "Descanso terminado. ¿Otra ronda?"); }
            ring.Value = 100 * (1 - l / Total()); ring.Label = l.ToString(l.TotalHours >= 1 ? @"h\:mm\:ss" : @"mm\:ss"); state.Text = rest ? "Descanso" : "Concentración"; play.Content = Make.Glyph(ends is null ? "\uE768" : "\uE769");
        }
        w.Every(TimeSpan.FromSeconds(1), () => { if (ends is not null || ring.Label.Length == 0) Draw(); });
        var bar = Make.Row(4, play, Make.Icon("\uE72C", "Reiniciar", () => { rest = false; ends = null; left = Work(); Draw(); })); bar.HorizontalAlignment = HorizontalAlignment.Center;
        return Make.Column(8, ring, state, bar);
    }

    // ---------- Sistema ----------

    static void Listen(WidgetWindow w, Action<SystemSample> show)
    {
        Action<SystemSample> on = s => w.Dispatcher.BeginInvoke(() => { if (w.IsVisible) show(s); });
        SystemMonitor.Updated += on; w.OnClose(() => SystemMonitor.Updated -= on);
    }

    static UIElement SystemRings(WidgetWindow w)
    {
        Ring R(string caption) => new() { Width = 74, Height = 74, Thickness = 6, Caption = caption, Label = "–" };
        Ring cpu = R("CPU"), ram = R("RAM"), gpu = R("GPU"); var spark = new Spark { Height = 34, Margin = new(0, 12, 0, 0), Max = 100 }; var detail = Make.Text("", 11.5, dim: true);
        Listen(w, s =>
        {
            void Set(Ring r, double v) { r.Value = v; r.Label = $"{v:0}%"; }
            Set(cpu, s.Cpu); Set(ram, s.Ram); Set(gpu, s.Gpu); spark.Push(s.Cpu); detail.Text = $"{Format.Size(s.RamUsed)} de {Format.Size(s.RamTotal)}   ·   disco {Format.Size((long)(s.DiskRead + s.DiskWrite))}/s";
        });
        var all = Make.Column(0, new System.Windows.Controls.Primitives.UniformGrid { Rows = 1, Children = { cpu, ram, gpu } }, spark, detail); all.Width = 256; return all;
    }

    static UIElement Network(WidgetWindow w)
    {
        var down = Big("–", 22); var up = Make.Text("", 12.5, dim: true); var spark = new Spark { Height = 44, Margin = new(0, 10, 0, 0) };
        Listen(w, s => { down.Text = "↓ " + Format.Size((long)s.Down) + "/s"; up.Text = "↑ " + Format.Size((long)s.Up) + "/s"; spark.Push(s.Down); });
        var all = Make.Column(0, Head("\uE968", "Red", up), down, spark); all.Width = 240; return all;
    }

    static UIElement Disks(WidgetWindow w)
    {
        var list = new StackPanel();
        async void Draw()
        {
            var drives = await Task.Run(() => DriveInfo.GetDrives().Where(d => d.DriveType is DriveType.Fixed or DriveType.Removable && d.IsReady).Select(d => (d.Name, d.TotalSize, Free: d.AvailableFreeSpace)).ToList());
            list.Children.Clear();
            foreach (var (name, total, free) in drives)
            {
                var b = Make.Button(name, () => App.OpenFiles(name), ""); b.Padding = new(4, 5, 4, 5); b.HorizontalContentAlignment = HorizontalAlignment.Stretch;
                b.Content = Make.Column(6, Make.Sides(Make.Text(name.TrimEnd('\\'), 13, bold: true), Make.Text($"{Format.Size(free)} libres", 12, dim: true)), new ProgressBar { Value = 100.0 * (total - free) / total });
                list.Children.Add(b);
            }
        }
        w.Every(TimeSpan.FromMinutes(1), Draw);
        return Make.Rows((Make.Auto, Head("\uEDA2", "Discos")), (Make.Star, Make.Scroll(list)));
    }

    static UIElement MediaPlayer(WidgetWindow w)
    {
        var art = new Border { Width = 56, Height = 56, CornerRadius = new(10), Margin = new(0, 0, 14, 0) }.Res(Border.BackgroundProperty, "Raised"); var note = Make.Glyph("\uE8D6", 22, "Accent"); art.Child = note;
        var title = Make.Text("Nada en reproducción", 13.5, bold: true); var artist = Make.Text("", 12, dim: true); GlobalSystemMediaTransportControlsSessionManager? manager = null; string shown = ""; bool busy = false;
        async void Do(Func<GlobalSystemMediaTransportControlsSession, Windows.Foundation.IAsyncOperation<bool>> f) { try { if (manager?.GetCurrentSession() is { } s) await f(s); } catch (System.Runtime.InteropServices.COMException) { } }
        var play = Make.Icon("\uE768", "Reproducir o pausar", () => Do(s => s.TryTogglePlayPauseAsync()));
        var bar = Make.Row(2, Make.Icon("\uE892", "Anterior", () => Do(s => s.TrySkipPreviousAsync())), play, Make.Icon("\uE893", "Siguiente", () => Do(s => s.TrySkipNextAsync()))); bar.HorizontalAlignment = HorizontalAlignment.Center; bar.Margin = new(0, 10, 0, -6);
        w.Every(TimeSpan.FromSeconds(2), async () =>
        {
            if (busy) return; busy = true;
            try
            {
                manager ??= await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
                if (manager.GetCurrentSession() is not { } s) { if (shown != "") { shown = ""; title.Text = "Nada en reproducción"; artist.Text = ""; art.Child = note; art.Res(Border.BackgroundProperty, "Raised"); } return; }
                play.Content = Make.Glyph(s.GetPlaybackInfo().PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing ? "\uE769" : "\uE768");
                var p = await s.TryGetMediaPropertiesAsync(); var key = p.Title + "\n" + p.Artist;
                if (key == shown) return;
                shown = key; title.Text = p.Title; artist.Text = p.Artist; art.Child = note; art.Res(Border.BackgroundProperty, "Raised");
                if (p.Thumbnail is null) return;
                using var stream = await p.Thumbnail.OpenReadAsync(); var copy = new MemoryStream(); await stream.AsStreamForRead().CopyToAsync(copy); copy.Position = 0;
                var b = new BitmapImage(); b.BeginInit(); b.CacheOption = BitmapCacheOption.OnLoad; b.DecodePixelWidth = 160; b.StreamSource = copy; b.EndInit(); b.Freeze();
                art.Child = null; art.Background = new ImageBrush(b) { Stretch = Stretch.UniformToFill };
            }
            catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or NotSupportedException or IOException or FileFormatException) { }
            finally { busy = false; }
        });
        var text = Make.Column(3, title, artist); text.VerticalAlignment = VerticalAlignment.Center; DockPanel.SetDock(art, Dock.Left);
        var all = Make.Column(0, new DockPanel { Children = { art, text } }, bar); all.Width = 264; return all;
    }
}

/// <summary>Reloj de agujas.</summary>
public sealed class ClockFace : FrameworkElement
{
    public bool Seconds; int shown = -1;
    public void Tick() { var n = DateTime.Now; int t = Seconds ? n.Second : n.Minute; if (t == shown) return; shown = t; InvalidateVisual(); }

    protected override void OnRender(DrawingContext dc)
    {
        var n = DateTime.Now; double r = Math.Min(ActualWidth, ActualHeight) / 2 - 2; var c = new Point(ActualWidth / 2, ActualHeight / 2); Brush B(string k) => (Brush)FindResource(k);
        Point At(double turn, double far) => new(c.X + Math.Sin(turn * 2 * Math.PI) * r * far, c.Y - Math.Cos(turn * 2 * Math.PI) * r * far);
        void Line(double turn, double from, double to, double width, string brush) => dc.DrawLine(new Pen(B(brush), width) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, At(turn, from), At(turn, to));
        for (int i = 0; i < 60; i++) if (i % 5 == 0) Line(i / 60.0, 0.86, 0.95, i % 15 == 0 ? 3.5 : 2, i % 15 == 0 ? "Text" : "Dim"); else dc.DrawEllipse(B("Dim"), null, At(i / 60.0, 0.95), 0.7, 0.7);
        Line((n.Hour % 12 + n.Minute / 60.0) / 12, 0, 0.5, 6, "Text"); Line((n.Minute + (Seconds ? n.Second / 60.0 : 0)) / 60, 0, 0.76, 4, "Text");
        if (Seconds) Line(n.Second / 60.0, -0.14, 0.84, 1.6, "Accent");
        dc.DrawEllipse(B("Accent"), null, c, 5, 5);
    }
}

/// <summary>Anillo de porcentaje.</summary>
public sealed class Ring : FrameworkElement
{
    static readonly Typeface Face = new(new FontFamily("Segoe UI Variable Display, Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
    public double Thickness = 6;
    public string Caption = "";
    public string Label { get; set { if (field == value) return; field = value; InvalidateVisual(); } } = "";
    public double Value { get; set { value = Math.Clamp(value, 0, 100); if (Math.Abs(field - value) < 0.5) return; field = value; InvalidateVisual(); } }

    protected override void OnRender(DrawingContext dc)
    {
        var c = new Point(ActualWidth / 2, ActualHeight / 2); double r = Math.Min(ActualWidth, ActualHeight) / 2 - Thickness; if (r <= 0) return;
        Brush B(string k) => (Brush)FindResource(k);
        dc.DrawEllipse(null, new Pen(B("GlassLine"), Thickness), c, r, r);
        if (Value > 0.5)
        {
            double a = Math.Min(359.9, Value * 3.6) * Math.PI / 180; var g = new StreamGeometry();
            using (var s = g.Open()) { s.BeginFigure(new(c.X, c.Y - r), false, false); s.ArcTo(new(c.X + r * Math.Sin(a), c.Y - r * Math.Cos(a)), new(r, r), 0, a > Math.PI, SweepDirection.Clockwise, true, false); }
            dc.DrawGeometry(null, new Pen(B("Accent"), Thickness) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, g);
        }
        FormattedText T(string t, double size, string brush) => new(t, System.Globalization.CultureInfo.CurrentCulture, FlowDirection.LeftToRight, Face, size, B(brush), VisualTreeHelper.GetDpi(this).PixelsPerDip);
        var label = T(Label, ActualWidth / 5, "Text"); var cap = T(Caption, 10, "Dim");
        dc.DrawText(label, new(c.X - label.Width / 2, c.Y - label.Height / 2 - (Caption.Length > 0 ? 5 : 0)));
        if (Caption.Length > 0) dc.DrawText(cap, new(c.X - cap.Width / 2, c.Y + 7));
    }
}

/// <summary>Gráfica mínima con las últimas 60 muestras.</summary>
public sealed class Spark : FrameworkElement
{
    readonly Queue<double> values = new();
    public double Max;
    public void Push(double v) { values.Enqueue(v); if (values.Count > 60) values.Dequeue(); InvalidateVisual(); }

    protected override void OnRender(DrawingContext dc)
    {
        if (values.Count < 2 || ActualWidth < 2) return;
        double max = Max > 0 ? Max : Math.Max(1024, values.Max()) * 1.1, step = ActualWidth / 59, x = ActualWidth - step * (values.Count - 1);
        var points = values.Select((v, i) => new Point(x + i * step, ActualHeight - 1 - Math.Min(1, v / max) * (ActualHeight - 3))).ToList();
        StreamGeometry G(bool fill)
        {
            var g = new StreamGeometry();
            using var s = g.Open();
            s.BeginFigure(fill ? new(points[0].X, ActualHeight) : points[0], fill, fill); s.PolyLineTo(points, true, true); if (fill) s.LineTo(new(points[^1].X, ActualHeight), false, false);
            return g;
        }
        dc.DrawGeometry((Brush)FindResource("AccentSoft"), null, G(true)); dc.DrawGeometry(null, new Pen((Brush)FindResource("Accent"), 1.6) { LineJoin = PenLineJoin.Round }, G(false));
    }
}
