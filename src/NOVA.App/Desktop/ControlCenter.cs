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

/// <summary>Lo que se necesita de vez en cuando: audio, Bluetooth, Wi-Fi, brillo y aplicaciones en segundo plano. Todo se lee al abrirlo; cerrado no hace nada.</summary>
sealed class ControlCenter : Window
{
    static readonly Guid None = Guid.Empty;
    readonly StackPanel content = new() { Margin = new(16, 14, 16, 16) };
    readonly ScrollViewer scroll; readonly Border plate;
    int version;

    public ControlCenter()
    {
        Title = "NOVA Centro"; Width = 428; SizeToContent = SizeToContent.Height; WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize; AllowsTransparency = true; Background = Brushes.Transparent; ShowInTaskbar = false; Topmost = true; Focusable = true; FocusVisualStyle = null;
        WindowStartupLocation = WindowStartupLocation.Manual; FontFamily = (FontFamily)Application.Current.Resources["UiFont"];
        scroll = Make.Scroll(content);
        plate = new Border { Margin = new(24), BorderThickness = new(1), CornerRadius = new(18), Child = scroll, Effect = new DropShadowEffect { BlurRadius = 26, ShadowDepth = 6, Opacity = 0.45 }, RenderTransform = new TranslateTransform() }.Res(Border.BackgroundProperty, "Panel").Res(Border.BorderBrushProperty, "Line");
        Content = plate;
        SourceInitialized += (_, _) => Native.AddExStyle(new WindowInteropHelper(this).Handle, Native.WS_EX_TOOLWINDOW);
        SizeChanged += (_, _) => Place();
        Deactivated += (_, _) => Hide();
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) { Hide(); e.Handled = true; } };
    }

    System.Drawing.Rectangle screen;

    public void Toggle()
    {
        if (IsVisible) { Hide(); return; }
        screen = System.Windows.Forms.Screen.FromPoint(System.Windows.Forms.Cursor.Position).WorkingArea;
        Build(); Show(); Place(); WinKey.BringToFront(new WindowInteropHelper(this).Handle);
        Focus();
        if (App.Settings.Animations) ((TranslateTransform)plate.RenderTransform).BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(14, 0, TimeSpan.FromMilliseconds(150)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
    }

    void Place()
    {
        var h = new WindowInteropHelper(this).Handle; if (h == 0 || !IsVisible) return;
        Native.SetWindowPos(h, 0, screen.Left + 10, screen.Top + 10, 0, 0, Native.SWP_NOSIZE | Native.SWP_NOZORDER | Native.SWP_NOACTIVATE);
        double dpi = VisualTreeHelper.GetDpi(this).DpiScaleX, space = App.Settings.Look.Dock is { Enabled: true, Edge: DockEdge.Bottom } d ? d.IconSize + 34 + d.Margin : 12;
        scroll.MaxHeight = Math.Max(200, screen.Height / dpi - space - 40);
        Native.SetWindowPos(h, 0, screen.Right - (int)((ActualWidth - 10) * dpi), Math.Max(screen.Top, screen.Bottom - (int)((ActualHeight - 24 + space) * dpi)), 0, 0, Native.SWP_NOSIZE | Native.SWP_NOZORDER | Native.SWP_NOACTIVATE);
    }

    void Go(Action run) { Hide(); run(); }

    void Build()
    {
        int mine = ++version; content.Children.Clear(); scroll.ScrollToTop();
        var clock = Make.Text(DateTime.Now.ToString("HH:mm"), 26, bold: true); clock.SetResourceReference(TextBlock.FontFamilyProperty, "DisplayFont");
        var date = DateTime.Now.ToString("dddd, d 'de' MMMM"); var power = System.Windows.Forms.SystemInformation.PowerStatus;
        if ((power.BatteryChargeStatus & System.Windows.Forms.BatteryChargeStatus.NoSystemBattery) == 0 && power.BatteryLifePercent <= 1) date += $"   ·   Batería {power.BatteryLifePercent * 100:0} %{(power.PowerLineStatus == System.Windows.Forms.PowerLineStatus.Online ? ", cargando" : "")}";
        content.Children.Add(Make.Sides(Make.Column(0, clock, Make.Text(char.ToUpper(date[0]) + date[1..], 12.5, dim: true)), Make.Icon("\uE713", "Ajustes de NOVA", () => Go(() => App.ShowSettings()))));

        var tiles = new System.Windows.Controls.Primitives.UniformGrid { Columns = 4, Margin = new(-3, 12, -3, 4) }; content.Children.Add(tiles);
        _ = Section(() => Radios(tiles, mine));
        Tile(tiles, "\uEA8F", "Avisos", null, () => Go(() => Native.Press(0x5B, 0x4E)));
        Tile(tiles, "\uE7A8", "Capturar", null, () => Go(() => Launch.Open("ms-screenclip:")));
        Tile(tiles, "\uEBC6", "Proyectar", null, () => Go(() => Launch.Open("DisplaySwitch.exe")));
        Tile(tiles, "\uF08C", "Luz nocturna", null, () => Go(() => Launch.Open("ms-settings:nightlight")));
        Tile(tiles, "\uE9D9", "Tareas", null, () => Go(() => Launch.Open("taskmgr.exe")));

        var sound = new StackPanel(); content.Children.Add(Card(sound)); _ = Section(() => { Sound(sound, tiles); return Task.CompletedTask; });
        var light = new StackPanel(); var lightCard = Card(light); lightCard.Visibility = Visibility.Collapsed; content.Children.Add(lightCard); _ = Section(() => Light(light, lightCard, mine));
        var blue = new StackPanel(); var blueCard = Card(blue); blueCard.Visibility = Visibility.Collapsed; content.Children.Add(blueCard); _ = Section(() => Bluetooth(blue, blueCard, mine));
        var apps = new StackPanel(); content.Children.Add(Card(apps)); _ = Section(() => BackgroundApps(apps, mine));
    }

    /// <summary>Si un controlador falla, su sección queda vacía y el resto del panel sigue funcionando.</summary>
    static async Task Section(Func<Task> build) { try { await build(); } catch (Exception ex) { Log.Error("Centro de control", ex); } }

    static Border Card(UIElement child) => new Border { Child = child, Padding = new(14, 10, 14, 12), Margin = new(0, 10, 0, 0) }.Res(Border.BackgroundProperty, "Raised").Res(Border.CornerRadiusProperty, "Radius");

    /// <param name="on">null: acceso directo; true o false: interruptor.</param>
    static Button Tile(Panel host, string glyph, string name, bool? on, Action click, int at = -1)
    {
        bool lit = on == true; var g = Make.Glyph(glyph, 17, lit ? "OnAccent" : "Text"); var t = Make.Text(name, 11); t.HorizontalAlignment = HorizontalAlignment.Center; if (lit) t.Res(TextBlock.ForegroundProperty, "OnAccent");
        var b = Make.Button(name, click, lit ? "Primary" : "Soft"); b.Margin = new(3); b.Height = 62; b.Padding = new(4); b.Content = Make.Column(6, g, t); b.ToolTip = on is null ? name : $"{name}: {(lit ? "activado" : "desactivado")}";
        if (on is not null) AutomationProperties.SetHelpText(b, lit ? "Activado" : "Desactivado");
        if (at < 0) host.Children.Add(b); else host.Children.Insert(at, b);
        return b;
    }

    // ---------- Wi-Fi y Bluetooth ----------

    async Task Radios(Panel tiles, int mine)
    {
        if (await Radio.RequestAccessAsync() != RadioAccessStatus.Allowed) return;
        var radios = await Radio.GetRadiosAsync(); if (mine != version) return;
        int at = 0;
        foreach (var (kind, name, glyph) in new[] { (RadioKind.WiFi, "Wi-Fi", "\uE701"), (RadioKind.Bluetooth, "Bluetooth", "\uE702") })
            if (radios.FirstOrDefault(r => r.Kind == kind) is { } radio)
                Tile(tiles, glyph, name, radio.State == RadioState.On, async () => { await Section(async () => { await radio.SetStateAsync(radio.State == RadioState.On ? RadioState.Off : RadioState.On); }); await Task.Delay(400); if (IsVisible) Build(); }, at++)
                    .ContextMenu = Make.Menu(Make.Item(kind == RadioKind.WiFi ? "Ver redes…" : "Añadir o conectar dispositivos…", () => Go(() => Launch.Open(kind == RadioKind.WiFi ? "ms-availablenetworks:" : "ms-settings:bluetooth")), "\uE713"));
        if (radios.All(r => r.Kind != RadioKind.WiFi)) Tile(tiles, "\uE839", "Red", null, () => Go(() => Launch.Open("ms-settings:network")), 0);
    }

    async Task Bluetooth(Panel host, UIElement card, int mine)
    {
        var classic = await DeviceInformation.FindAllAsync(BluetoothDevice.GetDeviceSelectorFromPairingState(true));
        var low = await DeviceInformation.FindAllAsync(BluetoothLEDevice.GetDeviceSelectorFromPairingState(true));
        var connected = new HashSet<string>();
        foreach (var d in await DeviceInformation.FindAllAsync(BluetoothDevice.GetDeviceSelectorFromConnectionStatus(BluetoothConnectionStatus.Connected))) connected.Add(d.Name);
        foreach (var d in await DeviceInformation.FindAllAsync(BluetoothLEDevice.GetDeviceSelectorFromConnectionStatus(BluetoothConnectionStatus.Connected))) connected.Add(d.Name);
        var names = classic.Concat(low).Select(d => d.Name).Where(n => n.Length > 0).Distinct().OrderByDescending(connected.Contains).ThenBy(n => n).ToList();
        if (mine != version || names.Count == 0) return;
        card.Visibility = Visibility.Visible;
        var add = Make.Button("Dispositivos…", () => Go(() => Launch.Open("ms-settings:bluetooth")), ""); add.Padding = new(8, 3, 8, 3);
        host.Children.Add(Make.Sides(Make.Text("Bluetooth", 13, bold: true), add));
        foreach (var n in names.Where(connected.Contains)) { var row = Make.Row(8, Make.Glyph("\uE73E", 11, "Accent"), Make.Text(n, 12.5)); row.Margin = new(0, 6, 0, 0); host.Children.Add(row); }
        var rest = names.Count(n => !connected.Contains(n)); var note = Make.Text(connected.Count == 0 ? $"Ninguno conectado, {rest} vinculados" : rest > 0 ? $"{rest} más sin conectar" : "", 12, dim: true); note.Margin = new(0, 4, 0, 0); note.ToolTip = string.Join("\n", names); host.Children.Add(note);
    }

    // ---------- Sonido ----------

    void Sound(Panel host, Panel tiles)
    {
        if (Audio.Master(true) is { } mic) { bool muted = mic.GetMute(); Tile(tiles, muted ? "\uF781" : "\uE720", "Micrófono", !muted, () => { mic.SetMute(!muted, None); Build(); }); }
        host.Children.Add(Make.Text("Sonido", 13, bold: true));
        if (Audio.Master() is not { } master) { host.Children.Add(Make.Text("No hay ninguna salida de audio activa.", 12.5, dim: true)); return; }
        host.Children.Add(Volume("Volumen general", Make.Glyph(master.GetMute() ? "\uE74F" : "\uE767", 16), master.GetMute(), master.GetScalar(), v => master.SetScalar(v, None), m => master.SetMute(m, None)));
        var outputs = Audio.Outputs();
        if (outputs.Count > 1)
        {
            var pick = new ComboBox { ItemsSource = outputs.Select(o => o.Name).ToList(), SelectedIndex = outputs.FindIndex(o => o.IsDefault), Margin = new(0, 8, 0, 0), HorizontalAlignment = HorizontalAlignment.Stretch };
            AutomationProperties.SetName(pick, "Salida de audio"); pick.SelectionChanged += (_, _) => { if (pick.SelectedIndex >= 0) { Audio.Use(outputs[pick.SelectedIndex].Id); Dispatcher.BeginInvoke(Build); } }; host.Children.Add(pick);
        }
        foreach (var (exe, volumes) in Audio.Apps())
        {
            var icon = new Image { Width = 20, Height = 20 }; _ = Load(icon, exe);
            host.Children.Add(Volume(WindowTracker.NameOf(exe), icon, volumes[0].GetMute(), volumes[0].GetVolume(), v => { foreach (var x in volumes) x.SetVolume(v, None); }, m => { foreach (var x in volumes) x.SetMute(m, None); }));
        }
    }

    static UIElement Volume(string name, FrameworkElement icon, bool muted, float value, Action<float> set, Action<bool> mute)
    {
        var shown = Make.Text($"{value * 100:0}", 12, dim: true); shown.Width = 28; shown.TextAlignment = TextAlignment.Right;
        var s = new Slider { Minimum = 0, Maximum = 100, Value = value * 100, SmallChange = 2, LargeChange = 10, IsMoveToPointEnabled = true, VerticalAlignment = VerticalAlignment.Center, Opacity = muted ? 0.4 : 1 }; AutomationProperties.SetName(s, name);
        var b = Make.Button($"Silenciar {name}", () => { }, ""); b.Padding = new(5); b.Margin = new(-5, 0, 8, 0); b.Width = 32; b.ToolTip = name; b.Content = icon; icon.Opacity = muted ? 0.4 : 1;
        void Mute(bool m) { muted = m; mute(m); s.Opacity = icon.Opacity = m ? 0.4 : 1; if (icon is TextBlock t) t.Text = m ? "\uE74F" : "\uE767"; }
        b.Click += (_, _) => Mute(!muted);
        s.ValueChanged += (_, e) => { set((float)e.NewValue / 100); shown.Text = $"{e.NewValue:0}"; if (muted) Mute(false); };
        s.MouseWheel += (_, e) => { s.Value += e.Delta > 0 ? 2 : -2; e.Handled = true; };
        DockPanel.SetDock(b, Dock.Left); DockPanel.SetDock(shown, Dock.Right);
        return new DockPanel { Margin = new(0, 6, 0, 0), ToolTip = name, Children = { b, shown, s } };
    }

    async Task Light(Panel host, UIElement card, int mine)
    {
        if (await Brightness.GetAsync() is not { } now || mine != version) return;
        card.Visibility = Visibility.Visible; host.Children.Add(Make.Text("Brillo", 13, bold: true));
        var g = Make.Glyph("\uE706", 16); g.Margin = new(0, 0, 13, 0); DockPanel.SetDock(g, Dock.Left);
        var s = new Slider { Minimum = 0, Maximum = 100, Value = now, SmallChange = 5, LargeChange = 10, IsMoveToPointEnabled = true, VerticalAlignment = VerticalAlignment.Center }; AutomationProperties.SetName(s, "Brillo"); s.ValueChanged += (_, e) => Brightness.Set((int)e.NewValue);
        host.Children.Add(new DockPanel { Margin = new(0, 8, 0, 0), Children = { g, s } });
    }

    // ---------- Segundo plano ----------

    async Task BackgroundApps(Panel host, int mine)
    {
        var apps = await Task.Run(Tasks.Background); if (mine != version) return;
        FrameworkElement right = Taskbar.Replaced ? Make.Button("Iconos de Windows", () => Go(Taskbar.Peek), "") : new Grid(); if (right is Button r) { r.Padding = new(8, 3, 8, 3); r.ToolTip = "Muestra la barra de Windows 20 segundos, para usar el menú propio de cada icono"; }
        host.Children.Add(Make.Sides(Make.Text($"En segundo plano   {apps.Count}", 13, bold: true), right));
        foreach (var a in apps)
        {
            var icon = new Image { Width = 20, Height = 20, Margin = new(0, 0, 10, 0) }; _ = Load(icon, a.Launch); DockPanel.SetDock(icon, Dock.Left);
            var open = Make.Button(a.Name, () => Go(() => Launch.Open(a.Launch)), ""); open.HorizontalContentAlignment = HorizontalAlignment.Stretch; open.Padding = new(6, 5, 6, 5); open.Margin = new(-6, 0, 0, 0); open.ToolTip = "Abrir " + a.Name;
            open.Content = new DockPanel { Children = { icon, Make.Sides(Make.Text(a.Name, 12.5), Make.Row(0, new Border { Width = 10 }, Make.Text($"{a.Memory / 1048576.0:0} MB", 11.5, dim: true))) } };
            open.ContextMenu = Make.Menu(Make.Item("Abrir", () => Go(() => Launch.Open(a.Launch)), "\uE8A7"), Make.Item("Mostrar en NOVA Files", () => Go(() => App.OpenFiles(a.Exe)), "\uE8DA"), new Separator(), Make.Item("Finalizar tarea…", () => Go(() => Tasks.End(a.Name, a.Exe)), "\uE711"));
            host.Children.Add(Make.Sides(open, Make.Icon("\uE711", $"Finalizar {a.Name}", () => Go(() => Tasks.End(a.Name, a.Exe)), 10)));
        }
    }

    static async Task Load(Image i, string path) => i.Source = await Icons.LoadAsync(path, 48);
}
