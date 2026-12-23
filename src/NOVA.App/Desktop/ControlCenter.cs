using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using Nova.App.Files;
using Nova.App.Shell;
using Nova.App.Ui;
using Nova.Core;
using Windows.Devices.Bluetooth;
using Windows.Devices.Enumeration;
using Windows.Devices.Radios;
using Panel = System.Windows.Controls.Panel;

namespace Nova.App.Desktop;

/// <summary>Lo que se necesita de vez en cuando: audio, Bluetooth, Wi-Fi, brillo y aplicaciones en segundo plano. Al abrirlo enseña lo último que se leyó y lo pone al día de una vez, sin vaciarse; cerrado no hace nada.</summary>
sealed class ControlCenter : Window
{
    static readonly Guid None = Guid.Empty;
    static readonly Dictionary<string, ImageSource?> Images = new(StringComparer.OrdinalIgnoreCase);
    readonly StackPanel content = new() { Margin = new(16, 14, 16, 16) };
    readonly System.Windows.Controls.Primitives.UniformGrid tiles = new() { Columns = 4, Margin = new(-3, 12, -3, 4) };
    readonly StackPanel sound = new(), light = new(), blue = new(), apps = new();
    readonly TextBlock clock = Make.Text("", 26, bold: true), date = Make.Text("", 12.5, dim: true);
    readonly ScrollViewer scroll; readonly Border plate;

    public ControlCenter()
    {
        Title = "NOVA Centro"; Width = 428; WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize; AllowsTransparency = true; Background = Brushes.Transparent; ShowInTaskbar = false; Topmost = true; Focusable = true; FocusVisualStyle = null;
        WindowStartupLocation = WindowStartupLocation.Manual; FontFamily = (FontFamily)Application.Current.Resources["UiFont"];
        clock.SetResourceReference(TextBlock.FontFamilyProperty, "DisplayFont");
        content.Children.Add(Make.Sides(Make.Column(0, clock, date), Make.Icon("\uE713", "Ajustes de NOVA", () => Go(() => App.ShowSettings())))); content.Children.Add(tiles);
        foreach (var s in new[] { sound, light, blue, apps }) content.Children.Add(new Border { Child = s, Padding = new(14, 10, 14, 12), Margin = new(0, 10, 0, 0), Visibility = Visibility.Collapsed }.Res(Border.BackgroundProperty, "Raised").Res(Border.CornerRadiusProperty, "Radius"));
        scroll = Make.Scroll(content);
        plate = new Border { Margin = new(24), VerticalAlignment = VerticalAlignment.Bottom, BorderThickness = new(1), CornerRadius = new(18), Child = scroll, Effect = new DropShadowEffect { BlurRadius = 26, ShadowDepth = 6, Opacity = 0.45 } }.Res(Border.BackgroundProperty, "Panel").Res(Border.BorderBrushProperty, "Line");
        Content = plate;
        SourceInitialized += (_, _) => Native.AddExStyle(new WindowInteropHelper(this).Handle, Native.WS_EX_TOOLWINDOW);
        Deactivated += (_, _) => Dismiss();
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) { Dismiss(); e.Handled = true; } };
        // Si una sección cambia con el panel abierto, la altura se ajusta poco a poco en vez de saltar.
        content.SizeChanged += (_, e) =>
        {
            if (!IsVisible || closing || !App.Settings.Animations || e.PreviousSize.Height == 0 || Math.Abs(e.NewSize.Height - e.PreviousSize.Height) < 1) return;
            double extra = content.Margin.Top + content.Margin.Bottom; var a = new DoubleAnimation(Math.Min(scroll.MaxHeight, scroll.ActualHeight), Math.Min(scroll.MaxHeight, e.NewSize.Height + extra), TimeSpan.FromMilliseconds(220)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }, FillBehavior = FillBehavior.Stop };
            scroll.VerticalScrollBarVisibility = ScrollBarVisibility.Hidden; a.Completed += (_, _) => scroll.VerticalScrollBarVisibility = ScrollBarVisibility.Auto; scroll.BeginAnimation(HeightProperty, a);
        };
    }

    System.Drawing.Rectangle screen; bool closing;
    void Dismiss() { if (!IsVisible || closing) return; closing = true; Reveal.Close(this, plate, () => closing); }

    public void Toggle()
    {
        if (IsVisible && !closing) { Dismiss(); return; }
        closing = false;
        screen = System.Windows.Forms.Screen.FromPoint(System.Windows.Forms.Cursor.Position).WorkingArea;
        var h = new WindowInteropHelper(this).EnsureHandle(); Native.Cloak(h, true);
        scroll.ScrollToTop(); Refresh(); Show(); Place(h); WinKey.BringToFront(h);
        Reveal.Open(this, plate, 26); Focus();
    }

    /// <summary>La ventana ocupa siempre todo el alto y el panel crece dentro desde abajo: así no se mueve al llegar cada sección. Lo transparente deja pasar los clics.</summary>
    void Place(nint h)
    {
        Native.MoveToMonitor(h, screen);
        double dpi = VisualTreeHelper.GetDpi(this).DpiScaleX, space = App.Settings.Look.Dock is { Enabled: true, Edge: DockEdge.Bottom } d ? d.IconSize + 34 + d.Margin : 12;
        double height = Math.Max(260, screen.Height / dpi + 24 - space); scroll.MaxHeight = height - 60;
        Native.SetWindowPos(h, 0, screen.Right - (int)((ActualWidth - 10) * dpi), screen.Bottom - (int)((height - 24 + space) * dpi), (int)(Width * dpi), (int)(height * dpi), Native.SWP_NOZORDER | Native.SWP_NOACTIVATE);
    }

    void Go(Action run) { Dismiss(); run(); }

    /// <summary>Se llama también al arrancar, para que la primera vez ya esté todo.</summary>
    public void Refresh()
    {
        var text = DateTime.Now.ToString("dddd, d 'de' MMMM"); var power = System.Windows.Forms.SystemInformation.PowerStatus;
        if ((power.BatteryChargeStatus & System.Windows.Forms.BatteryChargeStatus.NoSystemBattery) == 0 && power.BatteryLifePercent <= 1) text += $"   ·   Batería {power.BatteryLifePercent * 100:0} %{(power.PowerLineStatus == System.Windows.Forms.PowerLineStatus.Online ? ", cargando" : "")}";
        clock.Text = DateTime.Now.ToString("HH:mm"); date.Text = char.ToUpper(text[0]) + text[1..];
        _ = Section(Tiles); _ = Section(Sound); _ = Section(Light); _ = Section(Bluetooth); _ = Section(BackgroundApps);
    }

    /// <summary>Si un controlador falla, su sección se queda como estaba y el resto del panel sigue funcionando.</summary>
    static async Task Section(Func<Task> build) { try { await build(); } catch (Exception ex) { Log.Error("Centro de control", ex); } }

    /// <summary>Cambia el contenido de golpe, y solo si los datos son otros: es lo que evita los parpadeos.</summary>
    /// <param name="key">Resumen de los datos mostrados.</param>
    static void Fill(Panel host, string key, Func<IEnumerable<UIElement>> build)
    {
        if (host.Tag as string == key || host.IsMouseCaptureWithin) return; // no se quita un deslizador mientras se arrastra
        var items = build().ToList(); host.Children.Clear(); foreach (var i in items) host.Children.Add(i); host.Tag = key;
        if (host.Parent is Border card) card.Visibility = items.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>Los iconos se cargan antes de dibujar la sección, y se recuerdan.</summary>
    static async Task LoadImages(IEnumerable<string> paths) { foreach (var (path, load) in paths.Where(p => !Images.ContainsKey(p)).Distinct().Select(p => (p, Icons.LoadAsync(p, 48))).ToList()) Images[path] = await load; }
    static Image Picture(string path) => new() { Width = 20, Height = 20, Source = Images.GetValueOrDefault(path) };

    // ---------- Botones ----------

    /// <param name="on">null: acceso directo; true o false: interruptor.</param>
    static Button Tile(string glyph, string name, bool? on, Action click)
    {
        bool lit = on == true; var g = Make.Glyph(glyph, 17, lit ? "OnAccent" : "Text"); var t = Make.Text(name, 11); t.HorizontalAlignment = HorizontalAlignment.Center; if (lit) t.Res(TextBlock.ForegroundProperty, "OnAccent");
        var b = Make.Button(name, click, lit ? "Primary" : "Soft"); b.Margin = new(3); b.Height = 62; b.Padding = new(4); b.Content = Make.Column(6, g, t); b.ToolTip = on is null ? name : $"{name}: {(lit ? "activado" : "desactivado")}";
        if (on is not null) AutomationProperties.SetHelpText(b, lit ? "Activado" : "Desactivado");
        return b;
    }

    async Task Tiles()
    {
        var radios = await Radio.RequestAccessAsync() == RadioAccessStatus.Allowed ? await Radio.GetRadiosAsync() : [];
        Radio? wifi = radios.FirstOrDefault(r => r.Kind == RadioKind.WiFi), bluetooth = radios.FirstOrDefault(r => r.Kind == RadioKind.Bluetooth);
        var mic = await Task.Run(() => Audio.Master(true)?.GetMute());
        Fill(tiles, $"{wifi?.State}|{bluetooth?.State}|{mic}", Build);

        IEnumerable<UIElement> Build()
        {
            yield return wifi is null ? Tile("\uE839", "Red", null, () => Go(() => Launch.Open("ms-settings:network"))) : Switch(wifi, "\uE701", "Wi-Fi", "Ver redes…", "ms-availablenetworks:");
            if (bluetooth is not null) yield return Switch(bluetooth, "\uE702", "Bluetooth", "Añadir o conectar dispositivos…", "ms-settings:bluetooth");
            if (mic is { } muted) yield return Tile(muted ? "\uF781" : "\uE720", "Micrófono", !muted, () => _ = Section(async () => { await Task.Run(() => Audio.Master(true)?.SetMute(!muted, None)); await Tiles(); }));
            yield return Tile("\uEA8F", "Avisos", null, () => Go(() => Native.Press(0x5B, 0x4E)));
            yield return Tile("\uE7A8", "Capturar", null, () => Go(() => Launch.Open("ms-screenclip:")));
            yield return Tile("\uEBC6", "Proyectar", null, () => Go(() => Launch.Open("DisplaySwitch.exe")));
            yield return Tile("\uF08C", "Luz nocturna", null, () => Go(() => Launch.Open("ms-settings:nightlight")));
            yield return Tile("\uE9D9", "Tareas", null, () => Go(() => Launch.Open("taskmgr.exe")));
        }
        Button Switch(Radio radio, string glyph, string name, string more, string page)
        {
            var b = Tile(glyph, name, radio.State == RadioState.On, () => _ = Section(async () => { await radio.SetStateAsync(radio.State == RadioState.On ? RadioState.Off : RadioState.On); await Task.Delay(400); await Tiles(); await Bluetooth(); }));
            b.ContextMenu = Make.Menu(Make.Item(more, () => Go(() => Launch.Open(page)), "\uE713")); return b;
        }
    }

    async Task Bluetooth()
    {
        var classic = await DeviceInformation.FindAllAsync(BluetoothDevice.GetDeviceSelectorFromPairingState(true));
        var low = await DeviceInformation.FindAllAsync(BluetoothLEDevice.GetDeviceSelectorFromPairingState(true));
        var connected = new HashSet<string>();
        foreach (var d in await DeviceInformation.FindAllAsync(BluetoothDevice.GetDeviceSelectorFromConnectionStatus(BluetoothConnectionStatus.Connected))) connected.Add(d.Name);
        foreach (var d in await DeviceInformation.FindAllAsync(BluetoothLEDevice.GetDeviceSelectorFromConnectionStatus(BluetoothConnectionStatus.Connected))) connected.Add(d.Name);
        var names = classic.Concat(low).Select(d => d.Name).Where(n => n.Length > 0).Distinct().OrderBy(n => n).ToList(); var on = names.Where(connected.Contains).ToList(); int rest = names.Count - on.Count;
        Fill(blue, string.Join("|", names) + "#" + string.Join("|", on), Build);

        IEnumerable<UIElement> Build()
        {
            if (names.Count == 0) yield break;
            var add = Make.Button("Dispositivos…", () => Go(() => Launch.Open("ms-settings:bluetooth")), ""); add.Padding = new(8, 3, 8, 3);
            yield return Make.Sides(Make.Text("Bluetooth", 13, bold: true), add);
            foreach (var n in on) { var row = Make.Row(8, Make.Glyph("\uE73E", 11, "Accent"), Make.Text(n, 12.5)); row.Margin = new(0, 6, 0, 0); yield return row; }
            if (rest == 0) yield break;
            var note = Make.Text(on.Count == 0 ? $"Ninguno conectado, {rest} vinculados" : $"{rest} más sin conectar", 12, dim: true); note.Margin = new(0, 4, 0, 0); note.ToolTip = string.Join("\n", names); yield return note;
        }
    }

    // ---------- Sonido ----------

    async Task Sound()
    {
        // Los objetos de audio se crean y se usan siempre fuera del hilo de la interfaz.
        var (master, level, muted, outputs, mixer) = await Task.Run(() =>
        {
            var m = Audio.Master(); if (m is null) return ((IAudioEndpointVolume?)null, 0f, false, [], []);
            return ((IAudioEndpointVolume?)m, m.GetScalar(), m.GetMute(), Audio.Outputs(), Audio.Apps().Select(a => (a.Launch, Name: WindowTracker.NameOf(a.Launch), Level: a.Volumes[0].GetVolume(), Muted: a.Volumes[0].GetMute(), a.Volumes)).OrderBy(a => a.Name).ToList());
        });
        await LoadImages(mixer.Select(a => a.Launch));
        Fill(sound, $"{master is null}|{level:0.00}|{muted}|{string.Join("|", outputs)}|{string.Join("|", mixer.Select(a => $"{a.Launch}{a.Level:0.00}{a.Muted}"))}", Build);

        IEnumerable<UIElement> Build()
        {
            yield return Make.Text("Sonido", 13, bold: true);
            if (master is null) { yield return Make.Text("No hay ninguna salida de audio activa.", 12.5, dim: true); yield break; }
            yield return Volume("Volumen general", Make.Glyph(muted ? "\uE74F" : "\uE767", 16), muted, level, v => master.SetScalar(v, None), m => master.SetMute(m, None));
            if (outputs.Count > 1)
            {
                var pick = new ComboBox { ItemsSource = outputs.Select(o => o.Name).ToList(), SelectedIndex = outputs.FindIndex(o => o.IsDefault), Margin = new(0, 8, 0, 0), HorizontalAlignment = HorizontalAlignment.Stretch };
                AutomationProperties.SetName(pick, "Salida de audio"); pick.SelectionChanged += (_, _) => { if (pick.SelectedIndex is >= 0 and var i) _ = Section(async () => { await Task.Run(() => Audio.Use(outputs[i].Id)); await Sound(); }); }; yield return pick;
            }
            foreach (var a in mixer) yield return Volume(a.Name, Picture(a.Launch), a.Muted, a.Level, v => { foreach (var x in a.Volumes) x.SetVolume(v, None); }, m => { foreach (var x in a.Volumes) x.SetMute(m, None); });
        }
    }

    static UIElement Volume(string name, FrameworkElement icon, bool muted, float value, Action<float> set, Action<bool> mute)
    {
        var level = new Latest(v => set(v / 100f)); var silence = new Latest(v => mute(v == 1));
        var shown = Make.Text($"{value * 100:0}", 12, dim: true); shown.Width = 28; shown.TextAlignment = TextAlignment.Right;
        var s = new Slider { Minimum = 0, Maximum = 100, Value = value * 100, SmallChange = 2, LargeChange = 10, IsMoveToPointEnabled = true, VerticalAlignment = VerticalAlignment.Center, Opacity = muted ? 0.4 : 1 }; AutomationProperties.SetName(s, name);
        var b = Make.Button($"Silenciar {name}", () => { }, ""); b.Padding = new(5); b.Margin = new(-5, 0, 8, 0); b.Width = 32; b.ToolTip = name; b.Content = icon; icon.Opacity = muted ? 0.4 : 1;
        void Mute(bool m) { muted = m; silence.Set(m ? 1 : 0); s.Opacity = icon.Opacity = m ? 0.4 : 1; if (icon is TextBlock t) t.Text = m ? "\uE74F" : "\uE767"; }
        b.Click += (_, _) => Mute(!muted);
        s.ValueChanged += (_, e) => { level.Set((int)Math.Round(e.NewValue)); shown.Text = $"{e.NewValue:0}"; if (muted) Mute(false); };
        s.MouseWheel += (_, e) => { s.Value += e.Delta > 0 ? 2 : -2; e.Handled = true; };
        DockPanel.SetDock(b, Dock.Left); DockPanel.SetDock(shown, Dock.Right);
        return new DockPanel { Margin = new(0, 6, 0, 0), ToolTip = name, Children = { b, shown, s } };
    }

    async Task Light()
    {
        var now = await Brightness.GetAsync(); Fill(light, $"{now}", Build);

        IEnumerable<UIElement> Build()
        {
            if (now is null) yield break;
            yield return Make.Text("Brillo", 13, bold: true);
            var g = Make.Glyph("\uE706", 16); g.Margin = new(0, 0, 13, 0); DockPanel.SetDock(g, Dock.Left);
            var s = new Slider { Minimum = 0, Maximum = 100, Value = now.Value, SmallChange = 5, LargeChange = 10, IsMoveToPointEnabled = true, VerticalAlignment = VerticalAlignment.Center }; AutomationProperties.SetName(s, "Brillo"); s.ValueChanged += (_, e) => Brightness.Set((int)e.NewValue);
            yield return new DockPanel { Margin = new(0, 8, 0, 0), Children = { g, s } };
        }
    }

    // ---------- Segundo plano ----------

    async Task BackgroundApps()
    {
        var list = await Task.Run(Tasks.Background); await LoadImages(list.Select(a => a.Launch));
        Fill(apps, $"{Taskbar.Replaced}|{string.Join("|", list.Select(a => $"{a.Exe}{a.Memory >> 20}"))}", Build);

        IEnumerable<UIElement> Build()
        {
            FrameworkElement right = Taskbar.Replaced ? Make.Button("Iconos de Windows", () => Go(Taskbar.Peek), "") : new Grid(); if (right is Button r) { r.Padding = new(8, 3, 8, 3); r.ToolTip = "Muestra la barra de Windows 20 segundos, para usar el menú propio de cada icono"; }
            yield return Make.Sides(Make.Text($"En segundo plano   {list.Count}", 13, bold: true), right);
            foreach (var a in list)
            {
                // El panel sigue abierto para poder finalizar varias seguidas.
                void End() => _ = Section(async () => { Tasks.End(a.Name, a.Exe); await Task.Delay(300); await BackgroundApps(); });
                var icon = Picture(a.Launch); icon.Margin = new(0, 0, 10, 0); DockPanel.SetDock(icon, Dock.Left);
                var open = Make.Button(a.Name, () => Go(() => Launch.Open(a.Launch)), ""); open.HorizontalContentAlignment = HorizontalAlignment.Stretch; open.Padding = new(6, 5, 6, 5); open.Margin = new(-6, 0, 0, 0); open.ToolTip = "Abrir " + a.Name;
                open.Content = new DockPanel { Children = { icon, Make.Sides(Make.Text(a.Name, 12.5), Make.Row(0, new Border { Width = 10 }, Make.Text($"{a.Memory / 1048576.0:0} MB", 11.5, dim: true))) } };
                open.ContextMenu = Make.Menu(Make.Item("Abrir", () => Go(() => Launch.Open(a.Launch)), "\uE8A7"), Make.Item("Mostrar en NOVA Files", () => Go(() => App.OpenFiles(a.Exe)), "\uE8DA"), new Separator(), Make.Item("Finalizar tarea", End, "\uE711"));
                yield return Make.Sides(open, Make.Icon("\uE711", $"Finalizar {a.Name}", End, 10));
            }
        }
    }
}
