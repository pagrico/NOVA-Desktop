using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using Nova.App.Files;
using Nova.App.Tools;
using Nova.App.Ui;
using Nova.Core;
using Nova.Core.Files;

namespace Nova.App.Connect;

/// <summary>Las unidades, las carpetas de la red y los aparatos, y cómo llevar archivos de unos a otros.</summary>
public sealed class ConnectWindow : NovaWindow
{
    static ConnectSettings S => App.Settings.Connect; nint Handle => new WindowInteropHelper(this).Handle;
    readonly StackPanel drives = new(), phone = new(), places = new(), devices = new(), near = new(); readonly TextBox address = new() { Tag = "\\\\equipo\\carpeta o 192.168.1.20", MinWidth = 260 }; readonly TextBlock nearAbout = Make.Text("", 12.5, dim: true, wrap: true); readonly Button look; readonly ContentControl body = new() { Focusable = false }; readonly UIElement main;
    CancellationTokenSource? scan; List<Neighbour>? found; int turn;

    protected override string DockId => "nova:connect";
    public ConnectWindow() : base("NOVA Connect", 980, 760)
    {
        Icon = App.IconImage; MinWidth = 720; MinHeight = 460; look = Make.Button("Buscar equipos", Look, "Soft", "\uE721"); AutomationProperties.SetName(address, "Dirección de la carpeta o del equipo"); address.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; Add(); } };
        nearAbout.Text = NearText; nearAbout.Margin = new(4, 0, 4, 0); var all = new StackPanel { Margin = new(24, 4, 24, 28), MaxWidth = 1100 }; void Section(string title, UIElement? action, UIElement content) { var t = Make.Text(title, 17, bold: true); t.VerticalAlignment = VerticalAlignment.Center; var h = action is null ? (FrameworkElement)t : Make.Sides(t, action); h.Margin = new(4, all.Children.Count == 0 ? 4 : 26, 4, 10); all.Children.Add(h); all.Children.Add(content); }
        Section("Unidades", Make.Icon("\uE72C", "Volver a mirar (F5)", Refresh, 13), drives); Section("Desde el móvil, estés donde estés", null, phone); Section("Carpetas de la red y guardadas", Make.Row(6, address, Make.Button("Añadir", Add), Make.Icon("\uE8B7", "Guardar una carpeta de este equipo", () => { if (Dialogs.PickFolder("Guardar una carpeta") is { } f) Save(f); })), places);
        Section("Aparatos conectados", Make.Button("Bluetooth…", App.ToggleCenter, "", "\uE702"), devices); Section("Equipos en tu red", look, Make.Column(10, nearAbout, near)); main = Make.Scroll(all); body.Content = main; Content = body;
        App.DrivesChanged += Refresh; App.SettingsChanged += Places; App.SettingsChanged += Phone; PhoneInbox.Changed += Phone; Closed += (_, _) => { App.DrivesChanged -= Refresh; App.SettingsChanged -= Places; App.SettingsChanged -= Phone; PhoneInbox.Changed -= Phone; scan?.Cancel(); }; Refresh();
    }
    const string NearText = "Al pulsar «Buscar equipos», NOVA pregunta a tu red local quién está encendido y cómo se llama. No entra en ningún equipo ni envía nada fuera de tu red.";
    void Refresh() { Drives(); Phone(); Places(); _ = DevicesAsync(); }
    async void Drives() { try { await DrivesAsync(); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or AggregateException) { Log.Error("Unidades", ex); } }

    // ---------- Piezas ----------

    static TextBlock State(bool? on, string text) { var t = Make.Text("", 12); t.Inlines.Add(new System.Windows.Documents.Run("●  ") { Foreground = on switch { true => Brushes.MediumSeaGreen, false => Brushes.IndianRed, _ => Brushes.Gray } }); t.Inlines.Add(text); return t; }
    static TextBlock Nothing(string text) { var t = Make.Text(text, 12.5, dim: true, wrap: true); t.Margin = new(4, 0, 4, 0); return t; }
    /// <summary>Una fila: icono, nombre, lo que se sabe y lo que se puede hacer. Si tiene ruta, acepta archivos.</summary>
    Border Line(string glyph, string name, UIElement about, string? path, Action? open, params UIElement?[] actions)
    {
        var icon = new Border { Width = 42, Height = 42, CornerRadius = new(11), Child = Make.Glyph(glyph, 19, "Accent"), Margin = new(0, 0, 14, 0) }.Res(Border.BackgroundProperty, "AccentSoft"); ((TextBlock)icon.Child).HorizontalAlignment = HorizontalAlignment.Center; var title = Make.Text(name, 13.5, bold: true); title.TextTrimming = TextTrimming.CharacterEllipsis; var words = Make.Column(3, title, about); words.VerticalAlignment = VerticalAlignment.Center;
        var side = Make.Row(4, [.. actions.OfType<UIElement>()]); side.VerticalAlignment = VerticalAlignment.Center; side.Margin = new(14, 0, 0, 0); var d = new DockPanel { Children = { icon, side, words } }; DockPanel.SetDock(icon, Dock.Left); DockPanel.SetDock(side, Dock.Right); var c = Make.Card(d, new(14, 11, 10, 11)); c.Margin = new(0, 0, 0, 8); AutomationProperties.SetName(c, name); foreach (var b in actions.OfType<Button>()) AutomationProperties.SetName(b, $"{AutomationProperties.GetName(b)}: {name}"); // sin esto un lector de pantalla oiría «Explorar» cinco veces
        if (open is not null) { c.Cursor = Cursors.Hand; c.MouseLeftButtonUp += (_, e) => { if (e.OriginalSource is DependencyObject o && !Inside<Button>(o)) open(); }; }
        if (path is not null) c.OnDropFiles(f => { if (Dialogs.Ask(this, f.Length == 1 ? $"Enviar «{Path.GetFileName(f[0])}»" : $"Enviar {f.Length} elementos", $"A {name}", "Cancelar", "Mover", "Copiar") is > 0 and var how) _ = Sending.ToAsync(this, f, path, how == 1); }); return c;
    }
    static bool Inside<T>(DependencyObject? o) { for (; o is Visual; o = VisualTreeHelper.GetParent(o)) if (o is T) return true; return false; }
    static Button More(Func<ContextMenu> menu) { Button b = null!; b = Make.Icon("\uE712", "Más", () => menu().OpenBelow(b)); return b; }
    void Fail(string title, int error) { if (error is not (0 or 1223)) Dialogs.Error(this, title, Network.Explain(error)); }

    // ---------- Unidades ----------

    async Task DrivesAsync()
    {
        int mine = ++turn; var all = await Task.Run(Storage.Drives); if (mine != turn) return; drives.Children.Clear();
        foreach (var d in all.OrderByDescending(d => d.External).ThenBy(d => d.Type == DriveType.CDRom))
        {
            var facts = string.Join("  ·  ", new[] { d.Remote ?? (d.External ? "Externa" : d.Type == DriveType.CDRom ? "Óptica" : "Interna"), d.Bus, d.Model, d.Format }.Where(x => x.Length > 0)); FrameworkElement about;
            if (!d.Ready) about = Make.Text(d.Type == DriveType.Network ? "No responde  ·  " + facts : "Vacía  ·  " + facts, 12, dim: true);
            else if (d.Type == DriveType.CDRom) about = Make.Text($"{facts}  ·  {Format.Size(d.Total)}", 12, dim: true);
            else { double used = 100.0 * (d.Total - d.Free) / Math.Max(1, d.Total); var bar = new ProgressBar { Value = used, Height = 5, Margin = new(0, 4, 0, 3), Width = 320, HorizontalAlignment = HorizontalAlignment.Left }; if (used > 90) bar.Foreground = Brushes.IndianRed; about = Make.Column(1, Make.Text(facts, 12, dim: true), bar, Make.Text($"{Format.Size(d.Free)} libres de {Format.Size(d.Total)}", 12, dim: true)); }
            void Open() => App.OpenFiles(d.Root); bool eject = d.External && d.Type != DriveType.Network || d.Type == DriveType.CDRom && d.Ready;
            drives.Children.Add(Line(d.Type switch { DriveType.CDRom => "\uE958", DriveType.Network => "\uE968", _ => d.External ? "\uE88E" : "\uEDA2" }, $"{d.Name} ({d.Root.TrimEnd('\\')})", about, d.Ready && d.Type != DriveType.CDRom ? d.Root : null, d.Ready ? Open : null, d.Ready ? Make.Button("Explorar", Open) : null, eject ? Make.Button("Expulsar", () => _ = EjectAsync(d)) : d.Type == DriveType.Network ? Make.Button("Desconectar", () => _ = DisconnectAsync(d.Root)) : null,
                More(() => Make.Menu(d.Ready ? Make.Item("Enviar archivos aquí…", () => PickAndSend(d.Root), "\uE724") : null, d.Ready ? Make.Item("Analizar espacio", () => new SpaceWindow(d.Root).Show(), "\uE9D9") : null, d.Remote is { } r && !S.Places.Any(p => Same(p.Path, r)) ? Make.Item("Guardar su carpeta de red", () => Save(r), "\uE734") : null, Make.Item("Propiedades", () => Launch.Properties(d.Root), "\uE946")))));
        }
    }
    void PickAndSend(string to) { var d = new Microsoft.Win32.OpenFileDialog { Title = "Elige qué enviar", Multiselect = true }; if (d.ShowDialog(this) == true) _ = Sending.ToAsync(this, d.FileNames, to, false); }
    async Task EjectAsync(Drive d)
    {
        IsEnabled = false; bool ok = false; try { ok = await Storage.EjectAsync(d.Root); } catch (Exception ex) when (ex is COMException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException) { Log.Error("Expulsar", ex); } finally { IsEnabled = true; }
        if (ok) App.Notify("Ya puedes desconectarla", $"{d.Name} ({d.Root.TrimEnd('\\')}) se ha expulsado."); else Dialogs.Error(this, "No se ha podido expulsar", "Algo la está usando. Cierra los archivos y programas abiertos en ella y vuelve a probar."); Refresh();
    }
    async Task DisconnectAsync(string name) { Fail("No se ha podido desconectar", await Network.DisconnectAsync(name)); Refresh(); }

    // ---------- El móvil ----------

    int phoneTurn;
    async void Phone()
    {
        int mine = ++phoneTurn; var clouds = await Task.Run(PhoneInbox.Clouds); bool ok = S.Inbox.Length > 0 && await Task.Run(() => Directory.Exists(S.Inbox)); if (mine != phoneTurn) return; phone.Children.Clear();
        var closed = clouds.Where(c => c.Path is null && c.Exe is not null).Select(c => Make.Button("Abrir " + c.Name, () => _ = WakeAsync(c), "Soft"));
        if (S.Inbox.Length == 0)
        {
            var about = Make.Text("Lo que subas desde el móvil a una carpeta de tu nube llegará solo a este equipo, sin compartir Wi-Fi ni Bluetooth. Si está apagado, lo recogerá al encenderse.", 12, dim: true, wrap: true);
            phone.Children.Add(Line("\uE8EA", "Recibir archivos del móvil", about, null, null, [.. clouds.Where(c => c.Path is not null).Select(c => Make.Button("Usar " + c.Name, () => Activate(Path.Combine(c.Path!, Inbox.Folder)), "Primary")), .. closed, Make.Button("Otra carpeta…", () => { if (Dialogs.PickFolder("Elige una carpeta que se sincronice con tu móvil") is { } f) Activate(f); })])); return;
        }
        var last = PhoneInbox.Last is var (name, when) ? $"Último: {name}, {NoticeSettings.Ago(when, DateTime.Now)}" : $"Se guarda en {PhoneInbox.To}"; var words = Make.Text(last, 12, dim: true); words.TextTrimming = TextTrimming.CharacterEllipsis;
        phone.Children.Add(Line("\uE8EA", $"Buzón «{Path.GetFileName(S.Inbox)}»", Make.Column(2, words, State(ok && PhoneInbox.Problem is null, !ok ? "La carpeta de la nube no está disponible: abre su aplicación" : PhoneInbox.Problem ?? (PhoneInbox.Busy ? "Recogiendo…" : "Esperando archivos"))), null, null, [.. ok ? [] : closed, Make.Button("Ver lo recibido", ShowReceived), Make.Button("Cómo enviar…", How, "Soft"),
            More(() => Make.Menu(Make.Item("Recoger ahora", () => _ = PhoneInbox.LookNowAsync(), "\uE72C", enabled: ok), Make.Item("Guardar en otra carpeta…", SaveElsewhere, "\uE8DA"), new Separator(), Make.Item("Dejar de recibir", () => { S.Inbox = ""; App.SaveSettings(); App.RaiseSettings(); }, "\uE711")))]));
    }
    void ShowReceived() { try { Directory.CreateDirectory(PhoneInbox.To); App.OpenFiles(PhoneInbox.To); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Dialogs.Error(this, "No se puede abrir", ex.Message); } }
    void How() => Dialogs.Ask(this, "Enviar desde el móvil", $"1. En la foto o el documento, pulsa Compartir y elige la aplicación de tu nube con la misma cuenta que usas aquí.\n2. Elige la carpeta «{Path.GetFileName(S.Inbox)}» y súbelo.\n\nNOVA lo guardará en {PhoneInbox.To} y te avisará.", "Entendido");
    void SaveElsewhere() { if (Dialogs.PickFolder("Dónde guardar lo que llega del móvil") is not { } f) return; if (Inbox.Overlaps(S.Inbox, f)) { Dialogs.Error(this, "Elige otra carpeta", "Esa es la carpeta de la que se recogen los archivos."); return; } S.InboxTo = f; App.SaveSettings(); App.RaiseSettings(); }
    void Activate(string folder)
    {
        if (Inbox.Overlaps(folder, PhoneInbox.To)) { Dialogs.Error(this, "Elige otra carpeta", "Ahí es donde se guarda lo que llega."); return; }
        if (!Dialogs.Confirm(this, "Recibir archivos del móvil", $"NOVA usará la carpeta «{folder}». Todo lo que haya o llegue ahí pasará a {PhoneInbox.To} y se quitará de la nube, donde quedará en su papelera.", "Activar")) return;
        try { Directory.CreateDirectory(folder); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Dialogs.Error(this, "No se ha podido crear la carpeta", ex.Message); return; }
        S.Inbox = folder; App.SaveSettings(); App.RaiseSettings(); _ = PhoneInbox.LookNowAsync(); How();
    }
    /// <summary>La nube tarda unos segundos en estar lista después de abrir su aplicación.</summary>
    async Task WakeAsync(Cloud c)
    { Launch.Open(c.Exe!); for (int i = 0; i < 20 && IsLoaded; i++) { await Task.Delay(1500); if ((await Task.Run(PhoneInbox.Clouds)).Any(x => x.Name == c.Name && x.Path is not null)) break; } if (IsLoaded) Refresh(); }

    // ---------- Carpetas guardadas ----------

    static bool Same(string a, string b) => string.Equals(a.TrimEnd('\\'), b.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
    void Add()
    {
        if (address.Text.Trim().Length == 0) { address.Focus(); return; } if (NetPath.Normalize(address.Text) is not { } path) { Dialogs.Error(this, "No es una dirección válida", "Escribe un equipo o una carpeta compartida, por ejemplo \\\\nas\\fotos o 192.168.1.20."); return; }
        address.Clear(); if (NetPath.IsHost(path)) ShowHost(NetPath.Host(path)); else { Save(path); _ = OpenAsync(path); }
    }
    static void Save(string path, string? name = null)
    { if (S.Places.Any(p => Same(p.Path, path))) return; S.Places.Add(new() { Path = path, Name = name ?? path.TrimEnd('\\').Split('\\')[^1] }); App.SaveSettings(); App.RaiseSettings(); }
    int placesTurn;
    async void Places()
    {
        int mine = ++placesTurn; var saved = S.Places.ToList(); var connected = saved.Any(p => NetPath.IsNetwork(p.Path)) ? await Task.Run(Network.Connected) : []; if (mine != placesTurn) return; places.Children.Clear(); if (saved.Count == 0) { places.Children.Add(Nothing("Escribe arriba la dirección de un equipo o de una carpeta compartida y quedará aquí, en la barra de NOVA Files y en el buscador.")); return; }
        foreach (var p in saved)
        {
            bool net = NetPath.IsNetwork(p.Path), host = NetPath.IsHost(p.Path), on = net && connected.Any(c => host ? Same(NetPath.Host(c), NetPath.Host(p.Path)) : Same(c, p.Path) || p.Path.StartsWith(c + "\\", StringComparison.OrdinalIgnoreCase)); var state = new ContentControl { Focusable = false, Content = State(null, "Comprobando…") }; var where = Make.Text(p.Path, 12, dim: true); where.TextTrimming = TextTrimming.CharacterEllipsis; void Open() { if (host) ShowHost(NetPath.Host(p.Path)); else _ = OpenAsync(p.Path); }
            places.Children.Add(Line(host ? "\uE977" : net ? "\uE8CE" : "\uE8B7", p.Name, Make.Column(2, where, state), host ? null : p.Path, Open, Make.Button(host ? "Ver carpetas" : "Explorar", Open), on ? Make.Button("Desconectar", () => _ = LeaveAsync(p.Path)) : null, More(() => PlaceMenu(p, net, host)))); _ = Check();
            async Task Check() { bool ok = net ? await Network.AnswersAsync(NetPath.Host(p.Path)) : await Task.Run(() => Directory.Exists(p.Path)); state.Content = !ok ? State(false, net ? "No responde" : "No está disponible") : State(true, on ? "Conectada" : net ? "El equipo responde" : "Disponible"); }
        }
    }
    ContextMenu PlaceMenu(ConnectPlace p, bool net, bool host) => Make.Menu(host ? null : Make.Item("Enviar archivos aquí…", () => PickAndSend(p.Path), "\uE724"), net ? Make.Item("Entrar con otra cuenta…", () => _ = SignInAsync(p.Path), "\uE77B") : null,
        net && !host ? Make.Sub("Verla como una unidad", "\uE8CE", [.. Letters().Select(l => Make.Item(l, () => _ = MapAsync(p.Path, l)))]) : null, new Separator(), Make.Item("Subir", () => Shift(p, -1), "\uE74A", enabled: S.Places.IndexOf(p) > 0), Make.Item("Cambiar nombre…", () => { if (Dialogs.Prompt(this, "Cambiar nombre", "Cómo quieres verla:", p.Name)?.Trim() is { Length: > 0 } n) { p.Name = n; App.SaveSettings(); App.RaiseSettings(); } }, "\uE8AC"), Make.Item("Quitar de aquí", () => { S.Places.Remove(p); App.SaveSettings(); App.RaiseSettings(); }, "\uE711"));
    static void Shift(ConnectPlace p, int by) { int i = S.Places.IndexOf(p); if (i < 0 || i + by < 0 || i + by >= S.Places.Count) return; S.Places.RemoveAt(i); S.Places.Insert(i + by, p); App.SaveSettings(); App.RaiseSettings(); }
    static IEnumerable<string> Letters() { var used = Directory.GetLogicalDrives().Select(d => d[0]).ToHashSet(); return "ZYXWVUTSRQPONMLKJIHGFED".Where(c => !used.Contains(c)).Take(10).Select(c => $"{c}:"); }
    async Task MapAsync(string path, string letter) { Fail("No se ha podido conectar", await Network.ConnectAsync(Handle, path, letter)); Refresh(); }
    async Task SignInAsync(string path) { Fail("No se ha podido entrar", await Network.ConnectAsync(Handle, path, otherAccount: true)); Places(); }
    /// <summary>Cierra la sesión abierta con ese equipo: la carpeta y, si la hay, su puerta de entrada.</summary>
    async Task LeaveAsync(string path)
    { var open = await Task.Run(Network.Connected); int error = 0; foreach (var c in open.Where(c => NetPath.IsHost(path) ? Same(NetPath.Host(c), NetPath.Host(path)) : Same(c, path) || path.StartsWith(c + "\\", StringComparison.OrdinalIgnoreCase))) if (await Network.DisconnectAsync(c) is var e and not 0) error = e; Fail("No se ha podido desconectar", error); Places(); }

    async Task OpenAsync(string path)
    {
        if (NetPath.IsNetwork(path)) { if (!await Network.AnswersAsync(NetPath.Host(path))) { Fail("No se puede abrir", 53); return; } if (!await Task.Run(() => Directory.Exists(path)) && await Network.ConnectAsync(Handle, path) is var error and not 0) { Fail("No se puede abrir", error); return; } }
        if (await Task.Run(() => Directory.Exists(path))) { App.OpenFiles(path); Places(); } else Dialogs.Error(this, "No se puede abrir", $"«{path}» no está disponible.");
    }

    // ---------- Aparatos ----------

    async Task DevicesAsync()
    {
        List<Portable> all; try { all = await Storage.PortablesAsync(); } catch (Exception ex) when (ex is COMException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException) { Log.Error("Aparatos", ex); all = []; } devices.Children.Clear();
        if (all.Count == 0) devices.Children.Add(Nothing("Aquí salen los móviles, tabletas y cámaras conectados por cable. En el móvil, desbloquéalo y permite «Transferir archivos»."));
        foreach (var d in all) { void Open() => Launch.Open("explorer.exe", d.Path); devices.Children.Add(Line("\uE8EA", d.Name, Make.Text(d.Kind + "  ·  Windows lo abre en su Explorador", 12, dim: true), null, Open, Make.Button("Explorar", Open))); }
    }

    // ---------- Equipos ----------

    async void Look()
    {
        if (scan is not null) { scan.Cancel(); return; } if (!Network.HasNetwork) { Dialogs.Error(this, "No hay red", "Este equipo no está conectado a ninguna red local."); return; }
        if (await Task.Run(Network.IsPublic) && !Dialogs.Confirm(this, "Estás en una red pública", "Windows la tiene marcada como pública, así que puede ser de otras personas. ¿Quieres preguntar igualmente quién hay?", "Buscar")) return;
        scan = new(); var ct = scan.Token; look.Content = Make.Text("Cancelar"); AutomationProperties.SetName(look, "Cancelar la búsqueda"); near.Children.Clear(); nearAbout.Text = "Preguntando…"; var progress = new Progress<string>(t => { if (!ct.IsCancellationRequested && scan is not null) nearAbout.Text = t; });
        try { found = await Network.ScanAsync(progress, ct); } catch (OperationCanceledException) { found = null; } catch (Exception ex) when (ex is System.Net.NetworkInformation.NetworkInformationException or System.Net.Sockets.SocketException or COMException) { Log.Error("Buscar equipos", ex); found = null; }
        finally { scan.Dispose(); scan = null; look.Content = Make.Row(8, Make.Glyph("\uE721", 14), Make.Text(found is null ? "Buscar equipos" : "Buscar otra vez")); AutomationProperties.SetName(look, "Buscar equipos"); }
        Near();
    }
    void Near()
    {
        near.Children.Clear(); if (found is null) { nearAbout.Text = NearText; return; } nearAbout.Text = found.Count <= 1 ? "Nadie más ha contestado. Algunos equipos no responden aunque estén encendidos; puedes escribir su dirección arriba." : $"{found.Count} equipos y aparatos han contestado. Puede haber otros que prefieran no responder.";
        foreach (var n in found)
        {
            // Se entra por la dirección: el nombre no siempre se resuelve.
            void Open() => ShowHost(n.Address, n.Name); var facts = string.Join("  ·  ", new[] { n.Address, n.Me ? "Este equipo" : n.Router ? "Router" : "", n.Shares ? "Puede compartir carpetas" : "" }.Where(x => x.Length > 0)); near.Children.Add(Line(n.Router ? "\uE968" : n.Shares ? "\uE977" : "\uE772", n.Name, Make.Text(facts, 12, dim: true), null, n.Shares ? Open : null, n.Shares ? Make.Button("Ver carpetas", Open) : null, n.Web && !n.Me ? Make.Button("Abrir su página", () => Launch.Open($"http://{n.Address}/")) : null,
                More(() => Make.Menu(Make.Item("Copiar la dirección", () => Clips.ClipboardHistory.Copy(n.Address), "\uE8C8"), n.Shares && !S.Places.Any(p => Same(p.Path, @"\\" + n.Address)) ? Make.Item("Guardar este equipo", () => Save(@"\\" + n.Address, n.Name), "\uE734") : null))));
        }
    }

    // ---------- Lo que comparte un equipo ----------

    async void ShowHost(string host, string? name = null)
    {
        ScrollViewer? view = null; name ??= host; var list = new StackPanel(); var status = Make.Text("Preguntando qué comparte…", 13, dim: true, wrap: true); var back = Make.Icon("\uE72B", "Volver (Esc)", Return); var title = Make.Text(name, 22, bold: true); title.VerticalAlignment = VerticalAlignment.Center; var save = Make.Button(S.Places.Any(p => Same(p.Path, @"\\" + host)) ? "Guardado" : "Guardar equipo", () => { }, "", "\uE734"); save.IsEnabled = !S.Places.Any(p => Same(p.Path, @"\\" + host)); save.Click += (_, _) => { Save(@"\\" + host, name); save.IsEnabled = false; };
        var head = Make.Sides(Make.Row(10, back, title), Make.Row(6, Make.Button("Entrar con una cuenta…", () => _ = Enter(true), "", "\uE77B"), save)); var page = new StackPanel { Margin = new(24, 4, 24, 28), MaxWidth = 1100, Children = { head, status, list } }; status.Margin = new(4, 10, 4, 14); view = Make.Scroll(page); body.Content = view; back.Focus(); await Fill();
        async Task Enter(bool other) { int e = await Network.ConnectAsync(Handle, @"\\" + host, otherAccount: other); Fail("No se ha podido entrar", e); if (e == 0) await Fill(); }
        async Task Fill()
        {
            list.Children.Clear(); if (!await Network.AnswersAsync(host, wait: 2000)) { status.Text = Network.Explain(53); return; } var (shares, error) = await Network.SharesAsync(host); if (body.Content != view) return;
            if (error is 5 or 86 or 1326 or 1330) { status.Text = "Este equipo pide una cuenta para enseñar lo que comparte. Windows te pedirá el usuario y la contraseña; NOVA no los ve."; list.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Children = { Make.Button("Entrar…", () => _ = Enter(true), "Primary") } }); return; }
            status.Text = error != 0 ? Network.Explain(error) : shares.Count == 0 ? "No comparte ninguna carpeta, o no lo dice. Si sabes su nombre, escríbelo como \\\\" + host + "\\carpeta." : shares.Count == 1 ? "Comparte 1 carpeta." : $"Comparte {shares.Count} carpetas.";
            foreach (var s in shares) { var path = $@"\\{host}\{s.Name}"; void Open() => _ = OpenAsync(path); list.Children.Add(Line("\uE8CE", s.Name, Make.Text(s.About.Length > 0 ? s.About : path, 12, dim: true), path, Open, Make.Button("Explorar", Open), Make.Button(S.Places.Any(p => Same(p.Path, path)) ? "Guardada" : "Guardar", () => { Save(path); _ = Fill(); }, S.Places.Any(p => Same(p.Path, path)) ? "" : "Soft"))); }
        }
    }
    void Return() { body.Content = main; Places(); }
    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e); if (e.Key == Key.Escape && body.Content != main) { Return(); e.Handled = true; } else if (e.Key == Key.F5) { Refresh(); e.Handled = true; }
    }
}
