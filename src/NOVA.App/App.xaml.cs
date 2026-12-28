using System.IO;
using System.Windows;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Nova.App.Desktop;
using Nova.App.Files;
using Nova.App.Quick;
using Nova.App.Shell;
using Nova.App.Ui;
using Nova.Core;
using Nova.Core.Tools;

namespace Nova.App;

/// <summary>Une los módulos: ajustes, bandeja, atajos, escritorio y ventanas.</summary>
public partial class App : Application
{
    public static Settings Settings { get; private set; } = new();
    internal static MessageHub Hub { get; private set; } = null!;
    public static event Action? SettingsChanged, DrivesChanged;
    public static BitmapFrame IconImage { get; } = BitmapFrame.Create(new Uri("pack://application:,,,/nova.ico"));

    internal static readonly List<WidgetWindow> Widgets = [];
    static System.Windows.Forms.NotifyIcon? tray; static Action? onBalloon;
    static QuickWindow? quick; static ControlCenter? center; static NoticePanel? notices; static SettingsWindow? settingsWindow;
    static DispatcherTimer? saveTimer, triggerTimer; static FileSystemWatcher? downloads; static DispatcherTimer? downloadsTimer;
    internal string[] Arguments = [];

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += (_, x) => { Log.Error("Interfaz", x.Exception); x.Handled = true; Dialogs.Error(null, "Algo no ha ido bien", x.Exception.Message + "\n\nNOVA sigue funcionando. Los detalles están en Ajustes → Actualizar → Registros."); };
        Log.Prune(); Log.Info($"NOVA {Updates.CurrentVersion} en {Environment.OSVersion}");
        Settings = SettingsStore.Load();
        saveTimer = new(TimeSpan.FromMilliseconds(400), DispatcherPriority.Background, (_, _) => FlushSettings(), Dispatcher); saveTimer.Stop();
        Theme.Apply(Settings.Look);
        if (Settings.Workspaces.Count == 0) Settings.Workspaces = Workspaces.Defaults();
        Hub = new(); Make.CloseMenusOutside();
        Clips.ClipboardHistory.Start();
        Hub.DrivesChanged += OnDrives;
        Hub.DisplayChanged += () => ScreensChanged(true);
        Hub.ExplorerRestarted += () => { if (!Settings.FirstRun) Later(3, () => { ApplyDesktop(); _ = Wallpapers.ApplyAsync(Settings.Look.Wallpaper); }); };
        SystemParameters.StaticPropertyChanged += (_, e) => { if (e.PropertyName == nameof(SystemParameters.WorkArea) ) ScreensChanged(false); };
        CreateTray(); RegisterHotkeys(null); WatchDownloads(); Arrange.WindowManager.Start(); Connect.PhoneInbox.Start();
        triggerTimer = new(TimeSpan.FromSeconds(3), DispatcherPriority.Background, (_, _) => { CheckTriggers(); if (!Settings.FirstRun) DockWindow.Check(); Arrange.WindowManager.Remember(Native.GetForegroundWindow()); Clips.ClipboardHistory.Tick(); }, Dispatcher);
        _ = Task.Run(CleanTemp); WatchInterface();
        SessionEnding += (_, _) => { FlushSettings(); Clips.ClipboardHistory.Flush(); };

        if (Settings.FirstRun) new WelcomeWindow().Show();
        else
        {
            StartDesktop();
            OpenArgument(Arguments.FirstOrDefault() ?? "");
        }
        Later(10, () => _ = Task.Run(() =>
        {
            using (var me = System.Diagnostics.Process.GetCurrentProcess()) if (me.PriorityClass == System.Diagnostics.ProcessPriorityClass.AboveNormal) me.PriorityClass = System.Diagnostics.ProcessPriorityClass.Normal;
            if (Settings.StartWithWindows && !Settings.FirstRun) DesktopShell.UpgradeStartup();
        }));
        Later(4, () => { (center ??= new()).Refresh(); _ = Quick.Index.RefreshAsync(); _ = Updates.CheckQuietlyAsync(); });
        var daily = new DispatcherTimer(TimeSpan.FromHours(24), DispatcherPriority.Background, (_, _) => _ = Updates.CheckQuietlyAsync(), Dispatcher); daily.Start();
    }

    /// <summary>Con el Explorador ya en marcha es inmediato; recién iniciada la sesión, en cuanto aparecen su barra y su fondo.</summary>
    async void StartDesktop()
    {
        bool waited = !DesktopShell.Ready; for (int i = 0; i < 400 && !DesktopShell.Ready; i++) await Task.Delay(50);
        ApplyDesktop(); _ = Wallpapers.ApplyAsync(Settings.Look.Wallpaper);
        _ = Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, () =>
        {
            using var me = System.Diagnostics.Process.GetCurrentProcess(); var all = System.Diagnostics.Process.GetProcessesByName("explorer"); var now = DateTime.Now;
            try { Log.Info($"Escritorio listo {(now - me.StartTime).TotalSeconds:0.0} s después de abrirse{(waited ? ", esperando a Windows" : "")}; el Explorador lleva {all.Where(p => p.SessionId == me.SessionId).Select(p => (now - p.StartTime).TotalSeconds).DefaultIfEmpty().Max():0.0} s"); }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException) { }
            finally { foreach (var p in all) p.Dispose(); }
        });
    }

    static void Later(double seconds, Action action) { var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(seconds) }; t.Tick += (_, _) => { t.Stop(); action(); }; t.Start(); }

    static Timer? pulse; static long asked, told;
    /// <summary>Deja en el registro si la interfaz se queda parada, que es cuando dock y menús no responden.</summary>
    void WatchInterface() => pulse = new(_ =>
    {
        long now = Environment.TickCount64;
        if (asked != 0) { if (told == 0 && now - asked > 5000) { told = asked; Log.Info("La interfaz no responde"); } return; }
        asked = now; Dispatcher.BeginInvoke(() => { if (told != 0) Log.Info($"La interfaz vuelve a responder tras {(Environment.TickCount64 - told) / 1000} s"); told = 0; asked = 0; });
    }, null, 5000, 3000);

    static void CleanTemp() { try { if (Directory.Exists(AppPaths.Temp)) Directory.Delete(AppPaths.Temp, true); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { } }

    protected override void OnExit(ExitEventArgs e) { WinKey.Stop(); Toasts.Stop(); FlushSettings(); Clips.ClipboardHistory.Flush(); tray?.Dispose(); base.OnExit(e); }

    // ---------- Ajustes ----------

    /// <summary>Agrupa cambios seguidos (un deslizador genera decenas) en una sola escritura.</summary>
    public static void SaveSettings() { if (saveTimer is null) return; if (!Current.Dispatcher.CheckAccess()) { Current.Dispatcher.BeginInvoke(SaveSettings); return; } saveTimer.Stop(); saveTimer.Start(); }
    public static void FlushSettings()
    {
        saveTimer?.Stop();
        try { StoreActiveLook(); SettingsStore.Save(Settings); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Error("Guardar ajustes", ex); }
    }
    public static void RaiseSettings() => SettingsChanged?.Invoke();
    public static void StoreActiveLook() { if (!Settings.FirstRun && Settings.Workspaces.FirstOrDefault(w => w.Name == Settings.ActiveWorkspace) is { } w) w.Look = SettingsStore.Clone(Settings.Look); }

    public static void RememberRecent(string path) { var r = Settings.Files.Recent; r.RemoveAll(x => x.Equals(path, StringComparison.OrdinalIgnoreCase)); r.Insert(0, path); if (r.Count > 30) r.RemoveRange(30, r.Count - 30); SaveSettings(); }
    public static void ToggleFavorite(string path) { if (!Settings.Files.Favorites.Remove(path)) Settings.Files.Favorites.Add(path); SaveSettings(); RaiseSettings(); }
    public static void PinToDock(string path, string? name = null)
    {
        var d = Settings.Look.Dock; if (d.Items.Any(i => i.Path.Equals(path, StringComparison.OrdinalIgnoreCase))) return;
        d.Items.Add(new() { Path = path, Name = name ?? (Path.GetFileNameWithoutExtension(path) is { Length: > 0 } n ? n : path) }); d.Enabled = true; SaveSettings(); ApplyDesktop();
    }

    // ---------- Escritorio ----------

    public static void ApplyDesktop()
    {
        var look = Settings.Look; WidgetLayout.Upgrade();
        Theme.Apply(look);
        Settings.OriginalIconsHidden ??= DesktopShell.IconsHidden; Settings.OriginalTaskbarAutoHide ??= DesktopShell.TaskbarAutoHide;
        DockWindow.Apply(); // lo primero: la barra de Windows no se retira sin tener ya el dock
        DesktopShell.IconsHidden = look.HideDesktopIcons;
        // Solo se cambia la barra si se pide, o para devolverla a como estaba.
        bool replace = Settings.ReplaceTaskbar && look.Dock.Enabled; // sin dock, la barra de Windows es la única forma de cambiar de ventana
        DesktopShell.TaskbarAutoHide = replace || look.AutoHideTaskbar || Settings.OriginalTaskbarAutoHide == true;
        if (replace) Taskbar.Hide(Settings.OriginalTaskbarAutoHide == true); else if (Taskbar.Replaced) Taskbar.Show();
        if (replace && !Settings.TaskbarNotice) { Settings.TaskbarNotice = true; SaveSettings(); Notify("NOVA sustituye la barra de Windows", "Tecla Windows: menú de NOVA. Windows+A: audio, Bluetooth y segundo plano. Pulsa aquí para cambiarlo.", () => ShowSettings()); }
        WinKeyState.TakesDigits = replace;
        if (Settings.WinKeyMenu) WinKey.Start(a => Current.Dispatcher.BeginInvoke(() => { if (a >= WinAction.Slot) DockWindow.Press(a - WinAction.Slot); else if (a == WinAction.Center) ToggleCenter(); else if (a == WinAction.Notices) ToggleNotices(); else ToggleMenu(); })); else WinKey.Stop();

        Notices.Apply(); Desktop.ModeBar.Apply();
        WidgetLayout.Prepare(); PlaceWidgets();
        var wanted = look.Widgets.Where(w => w.Enabled).ToList();
        foreach (var w in Widgets.Where(w => !wanted.Contains(w.Settings)).ToList()) { w.Close(); Widgets.Remove(w); }
        foreach (var s in wanted.Where(s => Widgets.All(w => w.Settings != s)))
            if (Desktop.Widgets.All.FirstOrDefault(k => k.Type == s.Type) is { } kind) { var w = new WidgetWindow(s, kind); Widgets.Add(w); w.Closed += (_, _) => Widgets.Remove(w); w.Show(); }
    }

    /// <summary>Vuelve a montar todo lo que NOVA pone en el escritorio, con los mismos ajustes.</summary>
    public static void Repair()
    {
        Log.Info("Reparar el escritorio"); DockWindow.CloseAll(); foreach (var w in Widgets.ToList()) w.Close(); WinKey.Stop(); if (Taskbar.Replaced) Taskbar.Show();
        ApplyDesktop(); _ = Wallpapers.ApplyAsync(Settings.Look.Wallpaper); RegisterHotkeys(null);
    }

    /// <summary>Lleva cada widget a su casilla.</summary>
    public static void PlaceWidgets(bool animate = true) { WidgetLayout.Pin(); var places = WidgetLayout.Places(); foreach (var w in Widgets) w.Place(places, animate); }

    static DispatcherTimer? screensTimer; static bool newScreens;
    /// <summary>Al cambiar de pantallas Windows avisa varias veces seguidas (resolución, escala, HDR…) y va moviendo ventanas. Se espera a que pare y se repasa una vez más.</summary>
    /// <param name="display">false si solo ha cambiado el área de trabajo.</param>
    static void ScreensChanged(bool display)
    {
        if (Settings.FirstRun) return; newScreens |= display;
        if (screensTimer is null) { screensTimer = new(DispatcherPriority.Normal, Current.Dispatcher); screensTimer.Tick += (_, _) => Settled(); }
        screensTimer.Stop(); screensTimer.Interval = TimeSpan.FromMilliseconds(250); screensTimer.Start();

        static void Settled()
        {
            bool first = screensTimer!.Interval < TimeSpan.FromSeconds(1); screensTimer.Stop(); if (first) { screensTimer.Interval = TimeSpan.FromSeconds(2); screensTimer.Start(); }
            WidgetLayout.Upgrade(); DockWindow.Arrange(); Desktop.ModeBar.Apply(); PlaceWidgets(false); NoticeWindow.Move();
            if (first && newScreens) { newScreens = false; _ = Wallpapers.ApplyAsync(Settings.Look.Wallpaper); }
        }
    }

    public static void SwitchWorkspace(string name)
    {
        if (name == Settings.ActiveWorkspace || Settings.Workspaces.FirstOrDefault(w => w.Name == name) is not { } next) return;
        StoreActiveLook();
        Settings.ActiveWorkspace = name; Settings.Look = SettingsStore.Clone(next.Look);
        SaveSettings(); ApplyDesktop(); _ = Wallpapers.ApplyAsync(Settings.Look.Wallpaper); CreateTrayMenu();
        if (Settings.Windows.Profiles.FirstOrDefault(p => p.Name == next.Windows) is { } profile) _ = Arrange.WindowManager.Apply(profile);
    }

    static string? beforeTrigger;
    /// <summary>Activa un espacio al abrir una aplicación y vuelve al anterior cuando se cierra.</summary>
    static void CheckTriggers()
    {
        if (Settings.FirstRun || Settings.Workspaces.All(w => w.TriggerApps.Count == 0)) return;
        var open = WindowTracker.Snapshot().Select(a => Path.GetFileNameWithoutExtension(a.Exe)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var hit = Settings.Workspaces.FirstOrDefault(w => w.TriggerApps.Any(open.Contains));
        if (hit is not null && beforeTrigger is null && hit.Name != Settings.ActiveWorkspace) { beforeTrigger = Settings.ActiveWorkspace; SwitchWorkspace(hit.Name); }
        else if (hit is null && beforeTrigger is { } back) { beforeTrigger = null; SwitchWorkspace(back); }
    }

    public static void RestoreOriginal()
    {
        Wallpapers.Stop();
        var l = Settings.Look; l.Dock.Enabled = false; foreach (var w in l.Widgets) w.Enabled = false;
        l.HideDesktopIcons = Settings.OriginalIconsHidden ?? false; l.AutoHideTaskbar = Settings.OriginalTaskbarAutoHide ?? false; l.Wallpaper.Clear();
        Settings.ReplaceTaskbar = Settings.WinKeyMenu = Settings.ModeBar = Settings.Notices.Enabled = false;
        ApplyDesktop(); DesktopShell.RestoreWallpapers(Settings); Settings.OriginalIconsHidden = Settings.OriginalTaskbarAutoHide = null; SaveSettings();
    }

    /// <summary>Al desinstalar: deja Windows como estaba. Los ajustes de NOVA se conservan.</summary>
    internal static void UndoSystemChanges()
    {
        try
        {
            var s = SettingsStore.Load(); DesktopShell.SetStartup(false); Taskbar.Show(); Toasts.Restore();
            if (s.OriginalIconsHidden is { } i) DesktopShell.IconsHidden = i;
            if (s.OriginalTaskbarAutoHide is { } t) DesktopShell.TaskbarAutoHide = t;
            DesktopShell.RestoreWallpapers(s); s.FirstRun = true; s.OriginalIconsHidden = s.OriginalTaskbarAutoHide = null; SettingsStore.Save(s);
        }
        catch (Exception ex) { Log.Error("Desinstalación", ex); }
    }

    // ---------- Ventanas ----------

    /// <summary>Lo que se pide al ejecutar NOVA.exe: una ruta, --settings, --menu, --center, --notices, --background, un módulo (--windows…) o nada.</summary>
    internal static void OpenArgument(string argument) { if (argument.StartsWith("--") && Modules.Find("nova:" + argument[2..]) is { } m) m.Open(); else if (argument == "--menu") ToggleMenu(); else if (argument == "--center") ToggleCenter(); else if (argument == "--notices") ToggleNotices(); else if (argument != "--background") OpenFiles(argument.Length > 0 ? argument : null); }

    public static void OpenFiles(string? path)
    {
        var w = Current.Windows.OfType<FilesWindow>().FirstOrDefault(w => w.IsVisible);
        if (w is null) { w = new FilesWindow(path); w.Show(); } else if (path is not null) w.AddTab(path);
        Front(w);
    }
    /// <summary>Trae al frente la ventana de ese tipo, o la crea si no está abierta.</summary>
    public static T ShowOne<T>(Func<T> make) where T : Window { var w = Current.Windows.OfType<T>().FirstOrDefault(); if (w is null) { w = make(); w.Show(); } Front(w); return w; }
    static void Front(Window w) { w.Activate(); WindowTracker.Focus(new System.Windows.Interop.WindowInteropHelper(w).Handle); }
    public static void ShowSettings(string page = "Escritorio")
    {
        if (settingsWindow is null) { settingsWindow = new(); settingsWindow.Closed += (_, _) => settingsWindow = null; settingsWindow.Show(); }
        settingsWindow.Open(page); Front(settingsWindow);
    }
    public static void ToggleQuick(string text = "") => (quick ??= new()).Toggle(text);

    public static void ToggleMenu() { center?.Hide(); notices?.Hide(); (quick ??= new()).Toggle(menu: true); }
    public static void ToggleCenter() { quick?.Hide(); notices?.Hide(); (center ??= new()).Toggle(); }
    /// <summary>Si NOVA no se ocupa de las notificaciones, abre las de Windows.</summary>
    public static void ToggleNotices() { if (!Settings.Notices.Enabled) { Native.Press(0x5B, 0x4E); return; } quick?.Hide(); center?.Hide(); (notices ??= new()).Toggle(); }
    /// <summary>Con el menú o el centro abiertos, el dock de ese monitor no se esconde.</summary>
    public static bool PanelOn(System.Drawing.Rectangle monitor)
    {
        return On(quick is { IsMenu: true } ? quick : null) || On(center) || On(notices);
        bool On(Window? w) => w is { IsVisible: true } && Native.GetWindowRect(new System.Windows.Interop.WindowInteropHelper(w).Handle, out var r) && monitor.Contains(r.Left + r.Width / 2, r.Top + r.Height / 2);
    }

    /// <param name="owner">Si no es null, avisa de los atajos que ya usa otro programa.</param>
    public static void RegisterHotkeys(Window? owner)
    {
        // Primer arranque: si otro programa ya usa el atajo, se elige el primero que esté libre.
        if (Settings.FirstRun) Settings.Hotkey = new[] { Settings.Hotkey, "Ctrl+Alt+Space", "Alt+Q", "Ctrl+Alt+N" }.FirstOrDefault(h => Hub.SetHotkey(1, h, () => ToggleQuick())) ?? Settings.Hotkey;
        var bad = new List<string>();
        if (!Hub.SetHotkey(1, Settings.Hotkey, () => ToggleQuick())) bad.Add(Settings.Hotkey);
        if (!Hub.SetHotkey(2, Settings.FilesHotkey, () => OpenFiles(null))) bad.Add(Settings.FilesHotkey);
        if (!Hub.SetHotkey(3, Settings.Windows.Hotkey, Arrange.LayoutPicker.Toggle)) bad.Add(Settings.Windows.Hotkey);
        if (!Hub.SetHotkey(4, Settings.Clips.Hotkey, Clips.ClipboardWindow.Toggle)) bad.Add(Settings.Clips.Hotkey);
        if (!Hub.SetHotkey(5, Settings.Capture.Hotkey, () => Nova.App.Tools.Capture.Start(Nova.App.Tools.CaptureFor.Image))) bad.Add(Settings.Capture.Hotkey);
        if (bad.Count == 0) return;
        var text = $"{string.Join(" y ", bad)} no está disponible: no es válido o ya lo usa otro programa. Elige otro en Ajustes.";
        if (owner is not null) Dialogs.Error(owner, "Atajo no disponible", text); else Notify("Atajo no disponible", text, () => ShowSettings("Buscador"));
    }

    static void CreateTray()
    {
        using var stream = GetResourceStream(new("pack://application:,,,/nova.ico")).Stream;
        tray = new() { Icon = new(stream, 32, 32), Text = "NOVA Desktop", Visible = true };
        tray.MouseClick += (_, e) => { if (e.Button == System.Windows.Forms.MouseButtons.Left) OpenFiles(null); };
        tray.BalloonTipClicked += (_, _) => onBalloon?.Invoke();
        CreateTrayMenu();
    }
    static void CreateTrayMenu()
    {
        if (tray is null) return;
        var m = new System.Windows.Forms.ContextMenuStrip(); void I(string t, Action a) => m.Items.Add(t, null, (_, _) => a());
        I("Abrir NOVA Files", () => OpenFiles(null)); I("Buscar…", () => ToggleQuick()); if (Settings.ReplaceTaskbar) I("Mostrar la barra de Windows un momento", Taskbar.Peek); m.Items.Add("-");
        var spaces = new System.Windows.Forms.ToolStripMenuItem("Espacio de trabajo"); foreach (var w in Settings.Workspaces) { var i = new System.Windows.Forms.ToolStripMenuItem(w.Name, null, (_, _) => SwitchWorkspace(w.Name)) { Checked = w.Name == Settings.ActiveWorkspace }; spaces.DropDownItems.Add(i); } m.Items.Add(spaces);
        I("Ajustes", () => ShowSettings()); I("Reparar el escritorio", Repair); I("Buscar actualización", () => ShowSettings("Actualizar")); m.Items.Add("-"); I("Salir", Quit);
        var old = tray.ContextMenuStrip; tray.ContextMenuStrip = m; old?.Dispose();
    }

    /// <summary>Sin NOVA abierto no hay dock ni otra forma de llegar a los iconos: al salir se vuelven a mostrar.</summary>
    static void Quit() { Taskbar.Show(); if (Settings.OriginalIconsHidden is { } i) DesktopShell.IconsHidden = i; if (Settings.OriginalTaskbarAutoHide is { } t) DesktopShell.TaskbarAutoHide = t; Current.Shutdown(); }

    public static void Notify(string title, string text, Action? click = null) { if (Settings.Notices.Enabled) { Notices.Own(title, text, click); return; } onBalloon = click; tray?.ShowBalloonTip(5000, title, text, System.Windows.Forms.ToolTipIcon.None); }

    // ---------- Unidades y descargas ----------

    static HashSet<string> drives = [.. Directory.GetLogicalDrives()];
    static void OnDrives()
    {
        var now = Directory.GetLogicalDrives().ToHashSet(); var added = now.Except(drives).FirstOrDefault(); bool changed = !now.SetEquals(drives); drives = now;
        if (!changed) return;
        DrivesChanged?.Invoke();
        if (added is not null) Notify("Unidad conectada", $"{added} está lista. Pulsa aquí para abrirla.", () => OpenFiles(added));
    }

    public static void WatchDownloads()
    {
        downloads?.Dispose(); downloads = null;
        if (!Settings.AutoOrganizeDownloads || !Directory.Exists(KnownFolders.Downloads)) return;
        if (downloadsTimer is null)
        {
            // Espera a que pasen 8 s sin cambios: así nunca mueve una descarga a medias.
            downloadsTimer = new() { Interval = TimeSpan.FromSeconds(8) };
            downloadsTimer.Tick += async (_, _) => { downloadsTimer.Stop(); var rules = Settings.Rules.ToList(); var (moved, _) = await Task.Run(() => Organizer.Apply(Organizer.Plan(KnownFolders.Downloads, rules, onlyRules: true))); if (moved.Count > 0) Notify("Descargas ordenadas", moved.Count == 1 ? $"{Path.GetFileName(moved[0].To)} → {Path.GetFileName(Path.GetDirectoryName(moved[0].To))}" : $"{moved.Count} archivos movidos según tus reglas.", () => OpenFiles(moved[0].To)); };
        }
        downloads = new(KnownFolders.Downloads) { NotifyFilter = NotifyFilters.FileName | NotifyFilters.Size };
        var timer = downloadsTimer;
        void Changed(object s, FileSystemEventArgs e) => Current.Dispatcher.BeginInvoke(() => { timer.Stop(); timer.Start(); });
        downloads.Created += Changed; downloads.Changed += Changed; downloads.Renamed += (s, e) => Changed(s, e); downloads.EnableRaisingEvents = true;
    }
}
