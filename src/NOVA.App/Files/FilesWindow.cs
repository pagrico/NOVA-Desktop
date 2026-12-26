using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Shell;
using Nova.App.Shell;
using Nova.App.Tools;
using Nova.App.Ui;
using Nova.Core;
using Nova.Core.Files;

namespace Nova.App.Files;

/// <summary>Ventana de NOVA Files: pestañas, barra lateral, uno o dos paneles y vista previa.</summary>
public sealed class FilesWindow : NovaWindow
{
    sealed class Tab { public required FilePane Main; public FilePane? Second; public FilePane Active = null!; public Button Header = null!; }

    readonly List<Tab> tabs = [];
    Tab? current;
    readonly StackPanel tabStrip = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
    readonly Grid panes = new();
    readonly StackPanel sidebar = new() { Margin = new(8, 0, 4, 12) };
    readonly PreviewView preview = new(large: false) { Margin = new(14, 8, 14, 12) };
    readonly ColumnDefinition previewColumn = new();
    readonly Border previewBorder;

    public FilesWindow(string? path = null)
    {
        Title = "NOVA Files"; Width = 1280; Height = 780; MinWidth = 640; MinHeight = 400;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Icon = App.IconImage;
        var plus = Make.Icon("\uE710", "Pestaña nueva (Ctrl+T)", () => AddTab(FilePane.HomePath), 12);
        var strip = Make.Row(4, tabStrip, plus); strip.Margin = new(12, 0, 0, 0); strip.HorizontalAlignment = HorizontalAlignment.Left;
        WindowChrome.SetIsHitTestVisibleInChrome(strip, true);
        TitleContent = strip;

        previewBorder = new Border { Child = preview, BorderThickness = new(1), Margin = new(0, 0, 10, 10) }.Res(Border.BackgroundProperty, "Panel").Res(Border.BorderBrushProperty, "Line").Res(Border.CornerRadiusProperty, "Radius");
        var body = new Grid();
        body.ColumnDefinitions.Add(new() { Width = new(212), MinWidth = 60, MaxWidth = 400 });
        body.ColumnDefinitions.Add(new() { Width = Make.Auto });
        body.ColumnDefinitions.Add(new() { MinWidth = 300 });
        body.ColumnDefinitions.Add(new() { Width = Make.Auto });
        body.ColumnDefinitions.Add(previewColumn);
        void Put(UIElement e, int c) { Grid.SetColumn(e, c); body.Children.Add(e); }
        Put(Make.Scroll(sidebar), 0); Put(Splitter(), 1); Put(panes, 2); Put(Splitter(), 3); Put(previewBorder, 4);

        var jobs = new ItemsControl { ItemsSource = Jobs.Active, ItemTemplate = JobRow, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Margin = new(0, 0, 24, 40), Width = 340 };
        Content = new Grid { Children = { Make.Rows((Make.Auto, Commands()), (Make.Star, body)), jobs } };
        ShowPreview(App.Settings.Files.ShowPreview);
        BuildSidebar();
        App.SettingsChanged += BuildSidebar; App.DrivesChanged += BuildSidebar;

        var session = App.Settings.Files;
        if (path is not null) AddTab(path);
        else if (session.RestoreSession && session.Session.Count > 0) { foreach (var p in session.Session.Take(20)) AddTab(p, activate: false); Activate(tabs[0]); }
        else AddTab(FilePane.HomePath);
        PreviewKeyDown += OnKey;
        Closing += (_, _) => { session.Session = [.. tabs.Select(t => t.Main.Location)]; App.SaveSettings(); };
        Closed += (_, _) => { App.SettingsChanged -= BuildSidebar; App.DrivesChanged -= BuildSidebar; preview.Clear(); foreach (var t in tabs) { t.Main.Close(); t.Second?.Close(); } };
    }

    static GridSplitter Splitter() => new() { Width = 8, HorizontalAlignment = HorizontalAlignment.Stretch, Background = System.Windows.Media.Brushes.Transparent, Focusable = false };

    FilePane Pane => current!.Active;

    // ---------- Pestañas ----------

    public void AddTab(string path, bool activate = true)
    {
        var tab = new Tab { Main = NewPane() };
        tab.Active = tab.Main;
        tab.Header = new Button { Height = 32, MaxWidth = 200, MinWidth = 90, Padding = new(12, 0, 6, 0), HorizontalContentAlignment = HorizontalAlignment.Stretch };
        tab.Header.Click += (_, _) => Activate(tab);
        tab.Header.MouseDown += (_, e) => { if (e.ChangedButton == MouseButton.Middle) CloseTab(tab); };
        tab.Header.ContextMenu = Make.Menu(Make.Item("Duplicar", () => AddTab(tab.Main.Location), "\uE8C8"), Make.Item("Mover a la izquierda", () => MoveTab(tab, -1), "\uE76B"), Make.Item("Mover a la derecha", () => MoveTab(tab, 1), "\uE76C"), new Separator(),
            Make.Item("Cerrar", () => CloseTab(tab), "\uE711", "Ctrl+W"), Make.Item("Cerrar las demás", () => { foreach (var t in tabs.Where(t => t != tab).ToList()) CloseTab(t); }), Make.Item("Volver a abrir la última cerrada", Reopen, "\uE7A7", "Ctrl+Mayús+T"));
        Point? grab = null;
        tab.Header.PreviewMouseLeftButtonDown += (_, e) => grab = e.GetPosition(tabStrip);
        tab.Header.PreviewMouseMove += (_, e) =>
        {
            if (grab is null || e.LeftButton != MouseButtonState.Pressed) return;
            double x = e.GetPosition(tabStrip).X; int at = tabs.IndexOf(tab);
            if (at > 0 && x < tabs[at - 1].Header.TranslatePoint(new(tabs[at - 1].Header.ActualWidth / 2, 0), tabStrip).X) MoveTab(tab, -1);
            else if (at < tabs.Count - 1 && x > tabs[at + 1].Header.TranslatePoint(new(tabs[at + 1].Header.ActualWidth / 2, 0), tabStrip).X) MoveTab(tab, 1);
        };
        tab.Header.PreviewMouseLeftButtonUp += (_, _) => grab = null;
        tab.Main.AcceptDrop(tab.Header, () => tab.Main.Location.StartsWith("nova:") ? null : tab.Main.Location);
        tabs.Add(tab); tabStrip.Children.Add(tab.Header);
        tab.Main.NavigateLater(path);
        UpdateHeader(tab);
        if (activate) Activate(tab);
    }

    void MoveTab(Tab tab, int step)
    {
        int to = tabs.IndexOf(tab) + step;
        if (to < 0 || to >= tabs.Count) return;
        tabs.Remove(tab); tabs.Insert(to, tab); tabStrip.Children.Remove(tab.Header); tabStrip.Children.Insert(to, tab.Header);
    }

    FilePane NewPane()
    {
        var pane = new FilePane { Margin = new(0, 0, 0, 10) };
        pane.LocationChanged += () => { foreach (var t in tabs) UpdateHeader(t); if (current is not null && pane == Pane) ShowSelected(); };
        pane.SelectionChanged += () => { if (current is not null && pane == Pane) ShowSelected(); };
        pane.OpenInNewTab += p => AddTab(p);
        pane.PreviewMouseDown += (_, _) => Focus(pane);
        pane.GotKeyboardFocus += (_, _) => Focus(pane);
        return pane;
    }

    void Focus(FilePane pane)
    {
        if (current is null || current.Active == pane || pane != current.Main && pane != current.Second) return;
        current.Active = pane; Highlight(); ShowSelected();
    }

    void Highlight()
    {
        if (current is null) return;
        foreach (var p in new[] { current.Main, current.Second }) p?.Frame.Res(Border.BorderBrushProperty, current.Second is not null && p == current.Active ? "Accent" : "Line");
    }

    void UpdateHeader(Tab tab)
    {
        var loc = tab.Main.Location;
        var name = loc switch { FilePane.HomePath or "" => "Inicio", FilePane.BinPath => "Papelera", _ => Path.GetFileName(Path.TrimEndingDirectorySeparator(loc)) is { Length: > 0 } n ? n : loc };
        var close = Make.Icon("\uE711", $"Cerrar {name}", () => CloseTab(tab), 9); close.Padding = new(6, 5, 6, 5); close.Margin = new(6, 0, 0, 0);
        tab.Header.Content = Make.Sides(Make.Text(name, 12.5, dim: tab != current), close);
        tab.Header.ToolTip = loc.StartsWith("nova:") ? null : loc;
        System.Windows.Automation.AutomationProperties.SetName(tab.Header, "Pestaña " + name);
        if (tab == current) { tab.Header.Res(Control.BackgroundProperty, "Raised"); Title = name + " · NOVA Files"; } else tab.Header.Background = System.Windows.Media.Brushes.Transparent;
    }

    void Activate(Tab tab)
    {
        current = tab;
        panes.Children.Clear(); panes.ColumnDefinitions.Clear();
        panes.Children.Add(tab.Main);
        if (tab.Second is not null)
        {
            panes.ColumnDefinitions.Add(new()); panes.ColumnDefinitions.Add(new() { Width = Make.Auto }); panes.ColumnDefinitions.Add(new());
            var s = Splitter(); Grid.SetColumn(s, 1); Grid.SetColumn(tab.Second, 2);
            panes.Children.Add(s); panes.Children.Add(tab.Second);
        }
        foreach (var t in tabs) UpdateHeader(t);
        Highlight(); ShowSelected();
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Input, () => tab.Active.FocusList());
    }

    readonly Stack<string> closed = new();
    void Reopen() { if (closed.TryPop(out var path)) AddTab(path); }
    void CloseTab(Tab tab)
    {
        int at = tabs.IndexOf(tab);
        if (at < 0) return;
        if (tabs.Count == 1) { Close(); return; }
        closed.Push(tab.Main.Location); tabs.RemoveAt(at); tabStrip.Children.Remove(tab.Header);
        tab.Main.Close(); tab.Second?.Close();
        if (tab == current) Activate(tabs[Math.Min(at, tabs.Count - 1)]);
    }

    void ToggleSplit()
    {
        if (current is null) return;
        if (current.Second is { } second) { current.Active = current.Main; current.Second = null; second.Close(); }
        else { current.Second = NewPane(); current.Second.NavigateLater(current.Main.Location); }
        Activate(current);
    }

    // ---------- Vista previa ----------

    void ShowPreview(bool on)
    {
        previewBorder.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        previewColumn.Width = on ? new(300) : new(0); previewColumn.MinWidth = on ? 220 : 0;
        if (!on) preview.Clear(); else if (current is not null) ShowSelected();
    }
    void TogglePreview() { var f = App.Settings.Files; f.ShowPreview ^= true; ShowPreview(f.ShowPreview); App.SaveSettings(); }
    void ShowSelected() { if (App.Settings.Files.ShowPreview) _ = preview.ShowAsync(Pane, Pane.IsHome || Pane.IsBin || Pane.Selected.Count != 1 ? null : Pane.Selected[0]); }

    // ---------- Barra de acciones ----------

    UIElement Commands()
    {
        Button create = null!, view = null!, sort = null!, tools = null!;
        create = Make.Button("Nuevo", () => Make.Menu(Make.Item("Carpeta", () => _ = Pane.NewAsync(true), "\uE8F4", "Ctrl+Mayús+N"), Make.Item("Documento de texto", () => _ = Pane.NewAsync(false), "\uE8A5"), Make.Item("Pestaña", () => AddTab(FilePane.HomePath), "\uE8A7", "Ctrl+T")).OpenBelow(create), "Primary", "\uE710");
        create.Padding = new(14, 6, 16, 6);
        view = Make.Button("Vista", () =>
        {
            MenuItem V(string t, FileView v, string g, string k) => Make.Item(t, () => Pane.SetView(v), g, k, check: Pane.View == v);
            Make.Menu(V("Detalles", FileView.Details, "\uE8FD", "Ctrl+1"), V("Compacta", FileView.Compact, "\uE8EF", "Ctrl+2"), V("Iconos", FileView.Icons, "\uE80A", "Ctrl+3"), V("Galería", FileView.Gallery, "\uE91B", "Ctrl+4"), new Separator(),
                Make.Item("Panel de vista previa", TogglePreview, gesture: "Ctrl+P", check: App.Settings.Files.ShowPreview), Make.Item("Dos paneles", ToggleSplit, gesture: "Ctrl+D", check: current?.Second is not null),
                Make.Item("Archivos ocultos", () => { App.Settings.Files.ShowHidden ^= true; App.SaveSettings(); _ = Pane.ReloadAsync(); }, gesture: "Ctrl+H", check: App.Settings.Files.ShowHidden),
                Make.Item("Tamaño de las carpetas", () => { App.Settings.Files.FolderSizes ^= true; App.SaveSettings(); _ = Pane.ReloadAsync(); }, check: App.Settings.Files.FolderSizes)).OpenBelow(view);
        }, "", "\uE80A");
        sort = Make.Button("Ordenar", () => Pane.SortMenu().OpenBelow(sort), "", "\uE8CB");
        tools = Make.Button("Herramientas", () =>
        {
            string folder = Pane.IsRealFolder ? Pane.Location : KnownFolders.Downloads;
            Make.Menu(Make.Item("Renombrar en lote…", () => { new RenameWindow(this, [.. (Pane.Selected.Count > 0 ? Pane.Selected : Pane.Visible).Select(i => i.Path)]).ShowDialog(); _ = Pane.ReloadAsync(true); }, "\uE8AC", enabled: Pane.IsRealFolder),
                Make.Item("Buscar duplicados", () => new DuplicatesWindow(folder).Show(), "\uE8C8"), Make.Item("Analizar espacio", () => new SpaceWindow(folder).Show(), "\uE9D9"),
                Make.Item("Comparar carpetas", () => new CompareWindow(current?.Main.IsRealFolder == true ? current.Main.Location : "", current?.Second?.IsRealFolder == true ? current.Second.Location : "").Show(), "\uE8AB"),
                Make.Item("Ordenar una carpeta…", () => { new OrganizeWindow(this, folder).ShowDialog(); _ = Pane.ReloadAsync(true); }, "\uE7B8"),
                Make.Item("Todas las herramientas…", () => Modules.Find("nova:tools")!.Open(), "\uE90F"), new Separator(),
                Make.Item("Ajustes de NOVA", () => App.ShowSettings("Explorador"), "\uE713")).OpenBelow(tools);
        }, "", "\uE90F");
        UIElement Sep() => new Border { Width = 1, Height = 18, Margin = new(6, 0, 6, 0) }.Res(Border.BackgroundProperty, "Line");
        var left = Make.Row(2, create, Sep(), Make.Icon("\uE8C6", "Cortar (Ctrl+X)", () => _ = Pane.CopyAsync(true)), Make.Icon("\uE8C8", "Copiar (Ctrl+C)", () => _ = Pane.CopyAsync(false)), Make.Icon("\uE77F", "Pegar (Ctrl+V)", () => _ = Pane.PasteAsync()),
            Make.Icon("\uE8AC", "Renombrar (F2)", () => Pane.BeginRename()), Make.Icon("\uE74D", "Eliminar (Supr)", () => _ = Pane.DeleteAsync(false)), Make.Icon("\uE7A7", "Deshacer (Ctrl+Z)", () => _ = Pane.UndoAsync()), Sep(), sort, view, tools);
        var right = Make.Row(2, Make.Icon("\uE89F", "Dos paneles (Ctrl+D)", ToggleSplit), Make.Icon("\uE8A0", "Vista previa (Ctrl+P)", TogglePreview));
        var bar = Make.Sides(left, right); bar.Margin = new(12, 0, 12, 8); bar.LastChildFill = false;
        DockPanel.SetDock(left, Dock.Left);
        return bar;
    }

    // ---------- Barra lateral ----------

    void BuildSidebar()
    {
        sidebar.Children.Clear();
        void Head(string t) { var x = Make.Text(t, 11.5, dim: true, bold: true); x.Margin = new(10, sidebar.Children.Count == 0 ? 2 : 14, 0, 4); sidebar.Children.Add(x); }
        void Link(string name, string path, string glyph, ContextMenu? menu = null)
        {
            var g = Make.Glyph(glyph, 15, "Accent"); g.Width = 26; g.TextAlignment = TextAlignment.Left;
            var b = Make.Button(name, () => Pane.Navigate(path), "");
            b.Content = Make.Row(0, g, Make.Text(name)); b.HorizontalContentAlignment = HorizontalAlignment.Left; b.Padding = new(10, 7, 6, 7); b.ToolTip = path.StartsWith("nova:") ? null : path;
            b.MouseDown += (_, e) => { if (e.ChangedButton == MouseButton.Middle) AddTab(path); };
            b.ContextMenu = menu ?? Make.Menu(Make.Item("Abrir en pestaña nueva", () => AddTab(path), "\uE8A7"));
            b.AllowDrop = !path.StartsWith("nova:");
            b.DragOver += (_, e) => { e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Move | DragDropEffects.Copy : DragDropEffects.None; e.Handled = true; };
            b.Drop += (_, e) => { e.Handled = true; if (e.Data.GetData(DataFormats.FileDrop) is string[] files) _ = e.KeyStates.HasFlag(DragDropKeyStates.ControlKey) ? ShellOps.CopyAsync(files, path) : ShellOps.MoveAsync(files, path); };
            sidebar.Children.Add(b);
        }
        Link("Inicio", FilePane.HomePath, "\uE80F");
        Head("ACCESO RÁPIDO");
        foreach (var (name, path, glyph) in KnownFolders.All) if (Directory.Exists(path)) Link(name, path, glyph);
        if (App.Settings.Files.Favorites.Count > 0)
        {
            Head("FAVORITOS");
            foreach (var f in App.Settings.Files.Favorites) Link(Path.GetFileName(f) is { Length: > 0 } n ? n : f, f, "\uE734", Make.Menu(Make.Item("Abrir en pestaña nueva", () => AddTab(f), "\uE8A7"), Make.Item("Quitar de favoritos", () => App.ToggleFavorite(f), "\uE711")));
        }
        var places = App.Settings.Connect.Places.Where(p => !NetPath.IsHost(p.Path)).ToList();
        if (places.Count > 0) { Head("NOVA CONNECT"); foreach (var p in places) Link(p.Name, p.Path, NetPath.IsNetwork(p.Path) ? "\uE8CE" : "\uE8B7"); }
        Head("ESTE EQUIPO");
        foreach (var d in DriveInfo.GetDrives()) Link(d.Name.TrimEnd('\\') + (d.DriveType == DriveType.Network ? " (red)" : d.DriveType == DriveType.Removable ? " (extraíble)" : ""), d.Name, d.DriveType switch { DriveType.Removable => "\uE88E", DriveType.Network => "\uE968", _ => "\uEDA2" });
        Link("Papelera", FilePane.BinPath, "\uE74D");
    }

    // ---------- Tareas en curso ----------

    static readonly DataTemplate JobRow = JobTemplate();
    static DataTemplate JobTemplate()
    {
        const string xaml = """
            <DataTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
              <Border Background="{DynamicResource Raised}" BorderBrush="{DynamicResource Line}" BorderThickness="1" CornerRadius="12" Padding="14,12" Margin="0,8,0,0">
                <DockPanel><StackPanel DockPanel.Dock="Right" Orientation="Horizontal"><Button Tag="pause" Content="{Binding PauseGlyph}" FontFamily="{DynamicResource Glyphs}" ToolTip="Pausar o continuar" AutomationProperties.Name="Pausar"/><Button Tag="cancel" Content="&#xE711;" FontFamily="{DynamicResource Glyphs}" ToolTip="Cancelar" AutomationProperties.Name="Cancelar"/></StackPanel>
                  <StackPanel><TextBlock Text="{Binding Title}" FontWeight="SemiBold" TextTrimming="CharacterEllipsis"/><ProgressBar Value="{Binding Percent, Mode=OneWay}" IsIndeterminate="{Binding Unknown, Mode=OneWay}" Margin="0,8,8,6"/><TextBlock Text="{Binding Detail}" FontSize="12" Foreground="{DynamicResource Dim}"/></StackPanel></DockPanel>
              </Border>
            </DataTemplate>
            """;
        EventManager.RegisterClassHandler(typeof(FilesWindow), System.Windows.Controls.Primitives.ButtonBase.ClickEvent, new RoutedEventHandler((_, e) =>
        {
            if (e.OriginalSource is Button { DataContext: Job job, Tag: string tag }) { if (tag == "pause") job.TogglePause(); else job.Cancel(); e.Handled = true; }
        }));
        return (DataTemplate)System.Windows.Markup.XamlReader.Parse(xaml);
    }

    // ---------- Teclado ----------

    void OnKey(object sender, KeyEventArgs e)
    {
        if (current is null) return;
        var key = e.Key == Key.System ? e.SystemKey : e.Key; var mods = Keyboard.Modifiers;
        bool done = true;
        switch (key, mods)
        {
            case (Key.T, ModifierKeys.Control): AddTab(FilePane.HomePath); break;
            case (Key.T, ModifierKeys.Control | ModifierKeys.Shift): Reopen(); break;
            case (Key.W, ModifierKeys.Control): CloseTab(current); break;
            case (Key.N, ModifierKeys.Control): new FilesWindow(Pane.Location).Show(); break;
            case (Key.Tab, ModifierKeys.Control): Activate(tabs[(tabs.IndexOf(current) + 1) % tabs.Count]); break;
            case (Key.Tab, ModifierKeys.Control | ModifierKeys.Shift): Activate(tabs[(tabs.IndexOf(current) + tabs.Count - 1) % tabs.Count]); break;
            case (Key.L, ModifierKeys.Control) or (Key.F4, ModifierKeys.None) or (Key.D, ModifierKeys.Alt): Pane.EditAddress(); break;
            case (Key.F, ModifierKeys.Control) or (Key.F3, ModifierKeys.None): Pane.FocusSearch(); break;
            case (Key.D, ModifierKeys.Control): ToggleSplit(); break;
            case (Key.P, ModifierKeys.Control): TogglePreview(); break;
            case (Key.H, ModifierKeys.Control): App.Settings.Files.ShowHidden ^= true; App.SaveSettings(); _ = Pane.ReloadAsync(); break;
            case (Key.I, ModifierKeys.Control): Pane.InvertSelection(); break;
            case (Key.F6, _) when current.Second is not null: Focus(current.Active == current.Main ? current.Second : current.Main); Pane.FocusList(); break;
            case ( >= Key.D1 and <= Key.D4, ModifierKeys.Control): Pane.SetView((FileView)(key - Key.D1)); break;
            default: done = Pane.HandleKey(key, mods); break;
        }
        e.Handled = done;
    }
}
