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

namespace Nova.App.Desktop;

/// <summary>Las notificaciones con el aspecto de NOVA: decide qué se enseña y cómo se abre.</summary>
static class Notices
{
    static NoticeSettings S => App.Settings.Notices;
    static readonly Dictionary<string, ImageSource?> Images = [];
    /// <summary>Llegadas desde la última vez que se abrió el historial.</summary>
    public static int Unread { get; private set; }
    public static event Action? UnreadChanged;
    public static void MarkRead() { Unread = 0; UnreadChanged?.Invoke(); }

    public static void Apply()
    {
        WinKeyState.TakesN = S.Enabled;
        if (S.Enabled) _ = Start(); else { Toasts.Stop(); NoticeWindow.CloseAll(); }
        static async Task Start() { try { await Toasts.StartAsync(Arrived); } catch (Exception ex) { Log.Error("Notificaciones", ex); } }
    }

    static async void Arrived(Notice n, string[] buttons)
    {
        try
        {
            Remember(n); Unread++; UnreadChanged?.Invoke();
            var mode = S.ModeOf(n.App, DateTime.Now.Hour); if (mode == NoticeMode.HistoryOnly || S.QuietFullscreen && Busy()) return;
            NoticeWindow.Show(mode == NoticeMode.Private ? n with { Title = "Notificación nueva", Text = "" } : n, await ImageAsync(n), buttons, b => _ = Open(n, b));
        }
        catch (Exception ex) { Log.Error("Mostrar notificación", ex); }
    }

    static bool Busy() { var screen = Displays.Primary.Bounds; return WindowTracker.IsFullscreen(WindowTracker.TopOn(screen, Native.GetForegroundWindow()), screen); }

    /// <summary>Aviso de la propia NOVA.</summary>
    public static void Own(string title, string text, Action? click) => NoticeWindow.Show(new(0, "", "NOVA", title, text, DateTime.Now), App.IconImage, [], _ => click?.Invoke());

    public static void Remember(Notice n) { if (n.App.Length > 0 && S.Apps.TryAdd(n.App, new() { Name = n.AppName })) App.SaveSettings(); }

    public static bool CanLaunch(Notice n) => n.App.Length > 0 && Quick.Index.Apps.Any(a => a.Path.Equals(n.Launch, StringComparison.OrdinalIgnoreCase));
    /// <summary>Si Windows aún la tiene en pantalla abre justo lo que anuncia; si no, solo queda abrir la aplicación.</summary>
    public static async Task Open(Notice n, string? button = null)
    {
        if (!await Toasts.PressAsync(n, button) && CanLaunch(n)) Launch.Open(n.Launch);
        await Toasts.RemoveAsync([n.Id]);
    }

    public static async Task<ImageSource?> ImageAsync(Notice n)
    {
        if (n.App.Length == 0) return null;
        if (!Images.TryGetValue(n.App, out var image)) Images[n.App] = image = await Icons.LoadAsync(n.Launch, 64);
        return image;
    }

    /// <summary>Icono, título y texto. Lo comparten el aviso y el historial.</summary>
    public static Button Body(string app, ImageSource? image, string title, string text, int lines, Action? open)
    {
        UIElement icon = image is null ? Make.Glyph("\uEA8F", 18, "Accent") : new Image { Source = image, Width = 32, Height = 32 }; ((FrameworkElement)icon).Margin = new(0, 2, 12, 0); ((FrameworkElement)icon).VerticalAlignment = VerticalAlignment.Top;
        var words = new StackPanel(); foreach (var (t, bold) in new[] { (title, true), (text, false) }.Where(x => x.Item1.Length > 0)) { var b = Make.Text(t, bold ? 13.5 : 12.5, dim: !bold, bold: bold, wrap: true); b.TextTrimming = TextTrimming.CharacterEllipsis; b.LineHeight = bold ? 18 : 17; b.MaxHeight = b.LineHeight * (bold ? 2 : lines); words.Children.Add(b); }
        var row = new DockPanel(); DockPanel.SetDock(icon, Dock.Left); row.Children.Add(icon); row.Children.Add(words);
        var body = Make.Button($"{app}: {title}", () => open?.Invoke(), ""); body.Content = row; body.HorizontalContentAlignment = HorizontalAlignment.Stretch; body.Padding = new(8, 6, 8, 6); body.IsHitTestVisible = open is not null; AutomationProperties.SetHelpText(body, text);
        return body;
    }

    /// <summary>Qué hacer a partir de ahora con los avisos de una aplicación.</summary>
    public static ContextMenu Options(string app, Action? after = null)
    {
        var a = S.Apps.GetValueOrDefault(app);
        MenuItem Pick(string name, NoticeMode mode) => Make.Item(name, () => { a!.Mode = mode; App.SaveSettings(); after?.Invoke(); }, check: a!.Mode == mode);
        return Make.Menu(a is null ? null : Pick("Mostrar sus avisos", NoticeMode.Show), a is null ? null : Pick("Avisar sin enseñar el contenido", NoticeMode.Private), a is null ? null : Pick("Solo en el historial", NoticeMode.HistoryOnly),
            new Separator(), Make.Item("Ajustes de notificaciones", () => App.ShowSettings("Notificaciones"), "\uE713"));
    }
}

/// <summary>Los avisos en pantalla, apilados en la esquina elegida. No coge el foco y lo transparente deja pasar los clics.</summary>
sealed class NoticeWindow : Window
{
    const int Most = 4;
    static NoticeWindow? open;
    static NoticeSettings S => App.Settings.Notices;
    readonly StackPanel stack = new();

    NoticeWindow()
    {
        Title = "NOVA Avisos"; Width = 400; WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize; AllowsTransparency = true; Background = Brushes.Transparent; ShowInTaskbar = false; Topmost = true; ShowActivated = false;
        WindowStartupLocation = WindowStartupLocation.Manual; FontFamily = (FontFamily)Application.Current.Resources["UiFont"]; Content = stack;
        SourceInitialized += (_, _) => Native.AddExStyle(new WindowInteropHelper(this).Handle, Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE);
        Closed += (_, _) => open = null;
    }

    static bool AtTop => S.Corner is NoticeCorner.TopLeft or NoticeCorner.TopRight;
    static bool AtLeft => S.Corner is NoticeCorner.TopLeft or NoticeCorner.BottomLeft;

    void Place()
    {
        var area = Displays.Primary.WorkingArea; var h = new WindowInteropHelper(this).EnsureHandle(); Native.MoveToMonitor(h, area); double dpi = VisualTreeHelper.GetDpi(this).DpiScaleX;
        int width = (int)(Width * dpi), bottom = AtTop ? 0 : (int)((SidePanel.DockSpace - 12) * dpi); stack.VerticalAlignment = AtTop ? VerticalAlignment.Top : VerticalAlignment.Bottom;
        Native.SetWindowPos(h, -1, AtLeft ? area.Left : area.Right - width, area.Top, width, area.Height - bottom, Native.SWP_NOACTIVATE);
    }

    public static void Move() => open?.Place();
    public static void CloseAll() => open?.Close();

    /// <param name="press">Recibe el botón pulsado, o null si se pulsa el aviso.</param>
    public static void Show(Notice n, ImageSource? image, string[] buttons, Action<string?> press)
    {
        var w = open ??= new(); if (!w.IsVisible) { w.Place(); w.Show(); }
        while (w.stack.Children.Count >= Most) w.stack.Children.RemoveAt(AtTop ? w.stack.Children.Count - 1 : 0);
        var card = w.Card(n, image, buttons, press); if (AtTop) w.stack.Children.Insert(0, card); else w.stack.Children.Add(card);
    }

    FrameworkElement Card(Notice n, ImageSource? image, string[] buttons, Action<string?> press)
    {
        FrameworkElement card = null!; AnimationClock? clock = null;
        void Use(string? button) { Leave(card); press(button); }
        var close = Make.Icon("\uE711", "Cerrar aviso", () => Leave(card), 10); close.Padding = new(6);
        var head = Make.Sides(Make.Text(n.AppName, 11.5, dim: true), close); head.Margin = new(8, 0, 0, 0);
        var inside = Make.Column(0, head, Notices.Body(n.AppName, image, n.Title, n.Text, 4, () => Use(null)));
        if (buttons.Length > 0)
        {
            var row = new System.Windows.Controls.Primitives.UniformGrid { Rows = 1, Margin = new(5, 6, 5, 2) };
            foreach (var b in buttons.Take(3)) { var x = Make.Button(b, () => Use(b)); x.Margin = new(3, 0, 3, 0); x.Padding = new(8, 6, 8, 6); x.Content = Make.Text(b, 12.5); row.Children.Add(x); }
            inside.Children.Add(row);
        }
        var time = new ScaleTransform(1, 1); var bar = new Border { Height = 2, CornerRadius = new(1), Margin = new(14, 0, 14, 0), VerticalAlignment = VerticalAlignment.Bottom, RenderTransform = time, Visibility = S.Seconds > 0 ? Visibility.Visible : Visibility.Collapsed }.Res(Border.BackgroundProperty, "Accent");
        inside.Margin = new(8, 6, 8, 10);
        card = new Border { Margin = new(14, 10, 14, 6), BorderThickness = new(1), CornerRadius = new(16), Child = new Grid { Children = { inside, bar } }, Effect = new DropShadowEffect { BlurRadius = 18, ShadowDepth = 4, Opacity = 0.4 } }.Res(Border.BackgroundProperty, "Panel").Res(Border.BorderBrushProperty, "Line");
        AutomationProperties.SetLiveSetting(inside, AutomationLiveSetting.Polite); card.ContextMenuOpening += (_, _) => card.ContextMenu = Notices.Options(n.App); card.ContextMenu = new();
        if (S.Seconds > 0)
        {
            // La línea que se acorta es también el reloj: con el ratón encima se para.
            var run = new DoubleAnimation(1, 0, TimeSpan.FromSeconds(S.Seconds)); Timeline.SetDesiredFrameRate(run, 20); clock = run.CreateClock(); clock.Completed += (_, _) => Leave(card); time.ApplyAnimationClock(ScaleTransform.ScaleXProperty, clock);
            card.MouseEnter += (_, _) => clock.Controller?.Pause(); card.MouseLeave += (_, _) => { if (!card.ContextMenu.IsOpen) clock.Controller?.Resume(); }; card.ContextMenuClosing += (_, _) => clock.Controller?.Resume();
        }
        if (App.Settings.Animations)
        {
            var move = new TranslateTransform(); card.RenderTransform = move; var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            move.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(AtLeft ? -60 : 60, 0, TimeSpan.FromMilliseconds(280)) { EasingFunction = ease }); card.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(200)));
        }
        return card;
    }

    void Leave(FrameworkElement card)
    {
        if (!card.IsHitTestVisible) return; card.IsHitTestVisible = false; // ya se está yendo
        void Gone() { stack.Children.Remove(card); if (stack.Children.Count == 0) Close(); }
        if (!App.Settings.Animations) { Gone(); return; }
        var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(150)); card.BeginAnimation(OpacityProperty, fade);
        var fold = new DoubleAnimation(card.ActualHeight, 0, TimeSpan.FromMilliseconds(200)) { BeginTime = TimeSpan.FromMilliseconds(90), EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } }; fold.Completed += (_, _) => Gone(); card.BeginAnimation(HeightProperty, fold);
    }
}
