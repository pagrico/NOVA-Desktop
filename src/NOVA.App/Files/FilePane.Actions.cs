using System.Collections.Specialized;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Nova.App.Shell;
using Nova.App.Tools;
using Nova.App.Ui;
using Nova.Core;
using Nova.Core.Archives;
using Nova.Core.Files;

namespace Nova.App.Files;

public partial class FilePane
{
    Window Host => Window.GetWindow(this)!;
    static HashSet<string> cutPaths = [];
    List<string> SelectedPaths => [.. Selected.Select(i => i.Path)];

    void HookActions()
    {
        List.PreviewMouseLeftButtonDown += MouseDownOnList;
        List.PreviewMouseMove += MouseMoveOnList;
        List.PreviewMouseLeftButtonUp += MouseUpOnList;
        List.LostMouseCapture += (_, _) => Marquee.Visibility = Visibility.Collapsed;
        List.PreviewMouseDown += (_, e) => { if (e.ChangedButton == MouseButton.Middle && ItemAt(e.OriginalSource)?.DataContext is FileItem { IsFolder: true } f) { OpenInNewTab?.Invoke(f.Path); e.Handled = true; } };
        List.PreviewMouseRightButtonDown += (_, e) => { if (ItemAt(e.OriginalSource) is null && e.OriginalSource is not (GridViewColumnHeader or Thumb)) List.UnselectAll(); };
        List.PreviewMouseWheel += (_, e) => { if (Keyboard.Modifiers == ModifierKeys.Control) { var v = (int)View + (e.Delta > 0 ? 1 : -1); if (v is >= 0 and <= 3) SetView((FileView)v); e.Handled = true; } };
        List.ContextMenuOpening += (_, e) => { e.Handled = true; ShowMenu(); };
        List.ContextMenu = new(); // sin él, WPF no lanza ContextMenuOpening con el teclado
        List.DragOver += (_, e) => { e.Effects = EffectFor(e, DropTarget(e)); e.Handled = true; };
        List.Drop += (_, e) => { e.Handled = true; _ = DropAsync(e, DropTarget(e)); };
        RenameBox.PreviewKeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; _ = CommitRename(); } else if (e.Key == Key.Escape) { e.Handled = true; renaming = null; RenamePopup.IsOpen = false; List.Focus(); } };
        RenamePopup.Closed += (_, _) => _ = CommitRename();
        PreviewMouseDown += (_, e) => { if (e.ChangedButton == MouseButton.XButton1) GoBack(); else if (e.ChangedButton == MouseButton.XButton2) GoForward(); };
    }

    // ---------- Abrir ----------

    public async Task OpenAsync(FileItem item)
    {
        if (IsBin) { await RestoreAsync(); return; }
        if (item.IsFolder) { Navigate(item.Path); return; }
        if (ArchiveFile is not null) { await OpenFromArchive(item); return; }
        if (App.Settings.Files.OpenArchivesAsFolders && ArchivePath.HasArchiveExtension(item.Path)) { Navigate(item.Path); return; }
        if (item.Entry.Extension == ".lnk" && await Sta.Ask(() => ShortcutTarget(item.Path)) is { } target && Directory.Exists(target)) { Navigate(target); return; }
        App.RememberRecent(item.Path);
        Launch.Open(item.Path);
    }

    static string? ShortcutTarget(string lnk) { dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell")!)!; return shell.CreateShortcut(lnk).TargetPath as string; }

    async Task OpenFromArchive(FileItem item)
    {
        if (FileKinds.Of(item.FullName) is FileKind.App or FileKind.Code && !item.Entry.Extension.Equals(".txt") && Launch.IsExecutable(item.FullName)
            && !Dialogs.Confirm(Host, "Abrir un programa", $"«{item.FullName}» es un programa que está dentro de un comprimido. Ábrelo solo si confías en su origen.", "Abrir")) return;
        if (await ExtractTempAsync(item) is not { } temp) return;
        if (ArchivePath.HasArchiveExtension(temp)) Navigate(temp); else Launch.Open(temp);
    }

    string InnerOf(FileItem item) => item.Path[(ArchiveFile!.Length + 1)..].Replace('\\', '/');

    public async Task<string?> ExtractTempAsync(FileItem item, CancellationToken ct = default)
    {
        if (ArchiveFile is not { } archive) return item.Path;
        var inner = InnerOf(item);
        while (true)
        {
            try { var pw = ArchiveSession.Password(archive); return await Task.Run(() => ArchiveService.ExtractToTemp(archive, inner, pw, ct), ct); }
            catch (PasswordRequiredException) { if (!ArchiveSession.AskPassword(Host, archive)) return null; }
            catch (ArchiveBombException ex) { Dialogs.Error(Host, "Extracción detenida", ex.Message); return null; }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException) { Dialogs.Error(Host, "No se pudo abrir", ex.Message); return null; }
        }
    }

    // ---------- Portapapeles ----------

    public async Task CopyAsync(bool cut)
    {
        if (Selected.Count == 0 || IsBin) return;
        var paths = SelectedPaths;
        if (ArchiveFile is not null)
        {
            // Copiar desde un comprimido: se extrae a una carpeta temporal y desde ahí se puede pegar en cualquier programa.
            cut = false;
            var temp = Path.Combine(AppPaths.Temp, "preview", Guid.NewGuid().ToString("N"));
            if (!await ExtractToAsync(temp, [.. Selected.Select(InnerOf)], "Copiando del comprimido")) return;
            paths = [.. Directory.GetFileSystemEntries(temp)];
        }
        SetClipboard(paths, cut);
        cutPaths = cut ? paths.ToHashSet(StringComparer.OrdinalIgnoreCase) : [];
        foreach (var i in Visible) i.IsCut = cutPaths.Contains(i.Path);
    }

    static void SetClipboard(IEnumerable<string> paths, bool cut)
    {
        var data = new DataObject();
        var list = new StringCollection(); list.AddRange([.. paths]);
        data.SetFileDropList(list);
        data.SetData("Preferred DropEffect", new MemoryStream(BitConverter.GetBytes(cut ? 2 : 5)));
        try { Clipboard.SetDataObject(data, true); } catch (System.Runtime.InteropServices.COMException ex) { Log.Error("Portapapeles ocupado", ex); }
    }

    public async Task PasteAsync()
    {
        if (IsHome || IsBin || !Clipboard.ContainsFileDropList()) return;
        var paths = Clipboard.GetFileDropList().Cast<string>().ToList();
        bool cut = Clipboard.GetData("Preferred DropEffect") is MemoryStream m && m.ReadByte() == 2;
        await TransferAsync(paths, Location, cut);
        if (cut) { cutPaths = []; Clipboard.Clear(); }
    }

    async Task TransferAsync(List<string> paths, string target, bool move)
    {
        if (ArchivePath.TrySplit(target, out var archive, out var inner) && !Directory.Exists(target))
        {
            if (paths.Contains(archive, StringComparer.OrdinalIgnoreCase)) return;
            await Jobs.RunAsync(Host, $"Añadiendo a {Path.GetFileName(archive)}", j => ArchiveService.UpdateZip(archive, paths, null, inner, j.Token));
            await ReloadAsync();
            return;
        }
        if (paths.Any(p => (target + "\\").StartsWith(Path.TrimEndingDirectorySeparator(p) + "\\", StringComparison.OrdinalIgnoreCase))) { Dialogs.Error(Host, "No se puede", "Una carpeta no puede copiarse ni moverse dentro de sí misma."); return; }
        try { var made = move ? await ShellOps.MoveAsync(paths, target) : await ShellOps.CopyAsync(paths, target); if (target == Location && made.Count > 0) await SelectPaths(made); }
        catch (Exception ex) when (ex is IOException or System.Runtime.InteropServices.COMException or UnauthorizedAccessException or ArgumentException) { Log.Error("Transferencia", ex); Dialogs.Error(Host, "No se pudo completar", ex.Message); }
    }

    async Task SelectPaths(IReadOnlyCollection<string> paths)
    {
        await ReloadAsync(quiet: true);
        var set = paths.ToHashSet(StringComparer.OrdinalIgnoreCase);
        List.SelectedItems.Clear();
        foreach (var i in Visible.Where(i => set.Contains(i.Path))) List.SelectedItems.Add(i);
        if (List.SelectedItem is { } first) List.ScrollIntoView(first);
    }

    // ---------- Crear, renombrar, borrar ----------

    public async Task NewAsync(bool folder, string name = "", string content = "")
    {
        if (!IsRealFolder) return;
        try
        {
            var path = Unique.Path(Path.Combine(Location, name.Length > 0 ? name : folder ? "Nueva carpeta" : "Nuevo documento.txt"));
            if (folder) Directory.CreateDirectory(path); else File.WriteAllText(path, content);
            await SelectPaths([path]);
            BeginRename();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Dialogs.Error(Host, "No se pudo crear", ex.Message); }
    }

    FileItem? renaming;
    public void BeginRename()
    {
        if (!IsRealFolder || Selected.Count == 0) return;
        if (Selected.Count > 1) { new RenameWindow(Host, SelectedPaths).ShowDialog(); _ = ReloadAsync(quiet: true); return; }
        var item = Selected[0];
        List.ScrollIntoView(item); List.UpdateLayout();
        if (List.ItemContainerGenerator.ContainerFromItem(item) is not ListViewItem row || FindChild<TextBlock>(row, "NameText") is not { } label) return;
        renaming = item;
        RenamePopup.PlacementTarget = label;
        RenamePopup.HorizontalOffset = -8; RenamePopup.VerticalOffset = -5;
        RenameBox.Width = Math.Max(220, label.ActualWidth + 40);
        RenameBox.Text = item.FullName;
        RenamePopup.IsOpen = true;
        RenameBox.Focus();
        int dot = item.IsFolder ? -1 : item.FullName.LastIndexOf('.');
        if (dot > 0) RenameBox.Select(0, dot); else RenameBox.SelectAll();
    }

    async Task CommitRename()
    {
        if (renaming is not { } item) return;
        renaming = null;
        RenamePopup.IsOpen = false;
        var name = RenameBox.Text.Trim();
        if (name.Length == 0 || name == item.FullName) { FocusList(); return; }
        if (name.AsSpan().IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) { Dialogs.Error(Host, "Nombre no válido", "Un nombre no puede contener  \\ / : * ? \" < > |"); return; }
        if (await ShellOps.RenameAsync(item.Path, name) is { } path) await SelectPaths([path]);
        FocusList();
    }

    public async Task DeleteAsync(bool permanent)
    {
        var items = Selected;
        if (items.Count == 0) return;
        if (IsBin) { if (Dialogs.Confirm(Host, "Eliminar para siempre", $"Se borrarán {items.Count} elementos de la papelera. No se pueden recuperar.", "Eliminar")) { await ShellOps.DeleteAsync(SelectedPaths, permanent: true); await ReloadAsync(); } return; }
        if (ArchiveFile is { } archive)
        {
            if (!Dialogs.Confirm(Host, "Quitar del comprimido", $"Se quitarán {items.Count} elementos de «{Path.GetFileName(archive)}». Esto no pasa por la papelera.", "Quitar")) return;
            var inner = items.Select(InnerOf).ToList();
            await Jobs.RunAsync(Host, "Quitando del comprimido", j => ArchiveService.UpdateZip(archive, null, inner, ct: j.Token));
            await ReloadAsync();
            return;
        }
        int at = List.SelectedIndex;
        await ShellOps.DeleteAsync(SelectedPaths, permanent);
        await ReloadAsync(quiet: true);
        if (List.Items.Count > 0) FocusItem(Math.Min(at, List.Items.Count - 1));
    }

    async Task RestoreAsync() { var set = SelectedPaths.ToHashSet(StringComparer.OrdinalIgnoreCase); await RecycleBin.RestoreAsync(set.Contains); await ReloadAsync(); }

    public async Task UndoAsync() { var done = await ShellOps.UndoAsync(); await ReloadAsync(quiet: true); Status.Text = done ?? "Nada que deshacer"; }

    // ---------- Comprimidos ----------

    public async Task ExtractAsync(bool all = false, bool here = false)
    {
        string? target;
        if (ArchiveFile is { } archive)
        {
            var folder = Path.GetDirectoryName(archive)!;
            target = here ? folder : Dialogs.PickFolder("Extraer en…", folder);
            if (target is null) return;
            await ExtractToAsync(target, all || Selected.Count == 0 ? null : [.. Selected.Select(InnerOf)], $"Extrayendo {Path.GetFileName(archive)}");
            return;
        }
        var archives = Selected.Where(i => !i.IsFolder && ArchivePath.HasArchiveExtension(i.Path)).Select(i => i.Path).ToList();
        if (archives.Count == 0) return;
        target = here ? Location : Dialogs.PickFolder("Extraer en…", Location);
        if (target is null) return;
        foreach (var a in archives)
        {
            if (await ArchiveSession.ItemsAsync(Host, a, default) is not { } items) continue;
            // «Aquí» crea una carpeta propia salvo que el comprimido ya traiga una sola: nada de 300 archivos sueltos.
            bool single = items.Select(i => i.Key.Split('/')[0]).Distinct(StringComparer.OrdinalIgnoreCase).Count() == 1;
            var stem = Path.GetFileNameWithoutExtension(a); if (stem.EndsWith(".tar", StringComparison.OrdinalIgnoreCase)) stem = stem[..^4];
            await ExtractFileAsync(a, single ? target : Unique.Path(Path.Combine(target, stem)), null, "", $"Extrayendo {Path.GetFileName(a)}");
        }
        await ReloadAsync(quiet: true);
    }

    Task<bool> ExtractToAsync(string target, List<string>? only, string title) => ExtractFileAsync(ArchiveFile!, target, only, only is null ? "" : ArchiveInner, title);

    async Task<bool> ExtractFileAsync(string archive, string target, List<string>? only, string strip, string title)
    {
        bool allowBomb = false;
        while (true)
        {
            try
            {
                ExtractResult? r = null;
                var pw = ArchiveSession.Password(archive);
                if (!await Jobs.RunAsync(Host, title, j => r = ArchiveService.Extract(archive, target, only, strip, pw, allowBomb, j, j.Token))) return false;
                var notes = new List<string>();
                if (r!.Skipped.Count > 0) notes.Add($"{r.Skipped.Count} elementos se omitieron porque intentaban salir de la carpeta de destino o usaban nombres peligrosos:\n{string.Join("\n", r.Skipped.Take(5))}");
                if (r.Damaged.Count > 0) notes.Add($"{r.Damaged.Count} archivos están dañados (no coincide su suma de control):\n{string.Join("\n", r.Damaged.Take(5))}");
                if (notes.Count > 0) Dialogs.Error(Host, "Extracción terminada con avisos", string.Join("\n\n", notes));
                return true;
            }
            catch (PasswordRequiredException) { if (!ArchiveSession.AskPassword(Host, archive)) return false; }
            catch (ArchiveBombException ex) { if (!Dialogs.Confirm(Host, "Extracción detenida", ex.Message + "\n\nContinúa solo si conoces el contenido.", "Extraer igualmente")) return false; allowBomb = true; }
        }
    }

    public async Task CompressAsync(string extension)
    {
        if (!IsRealFolder || Selected.Count == 0) return;
        var paths = SelectedPaths;
        var stem = paths.Count == 1 ? Path.GetFileNameWithoutExtension(paths[0]) : Path.GetFileName(Location) is { Length: > 0 } n ? n : "Archivo";
        var output = Unique.Path(Path.Combine(Location, stem + extension));
        if (await Jobs.RunAsync(Host, $"Creando {Path.GetFileName(output)}", j => ArchiveService.Create(output, paths, progress: j, ct: j.Token))) { await SelectPaths([output]); BeginRename(); }
    }

    // ---------- Menú contextual ----------

    void ShowMenu()
    {
        var sel = Selected; var one = sel.Count == 1 ? sel[0] : null;
        ContextMenu menu;
        if (IsBin) menu = Make.Menu(Make.Item("Restaurar", () => _ = RestoreAsync(), "\uE7A7", enabled: sel.Count > 0), Make.Item("Eliminar para siempre", () => _ = DeleteAsync(true), "\uE74D", enabled: sel.Count > 0), new Separator(), Make.Item("Vaciar papelera", async () => { await RecycleBin.EmptyAsync(); await ReloadAsync(); }, "\uE75C"));
        else if (sel.Count == 0) menu = Make.Menu(
            IsRealFolder ? Make.Sub("Nuevo", "\uE710", Make.Item("Carpeta", () => _ = NewAsync(true), "\uE8F4", "Ctrl+Mayús+N"), Make.Item("Documento de texto", () => _ = NewAsync(false), "\uE8A5"), Make.Item("Markdown", () => _ = NewAsync(false, "Notas.md", "# "), "\uE8A5"), Make.Item("JSON", () => _ = NewAsync(false, "datos.json", "{\n}\n"), "\uE943")) : null,
            Make.Item("Pegar", () => _ = PasteAsync(), "\uE77F", "Ctrl+V", Clipboard.ContainsFileDropList()), Make.Item("Deshacer", () => _ = UndoAsync(), "\uE7A7", "Ctrl+Z"), new Separator(),
            ArchiveFile is not null ? Make.Item("Extraer todo…", () => _ = ExtractAsync(all: true), "\uE8B7") : null,
            IsRealFolder ? Make.Item("Abrir terminal aquí", () => Launch.Terminal(Location), "\uE756") : null,
            IsRealFolder ? Make.Item("Abrir en Visual Studio Code", () => Launch.Code(Location), "\uE943") : null,
            IsRealFolder ? Make.Item("Analizar espacio", () => new SpaceWindow(Location).Show(), "\uE9D9") : null,
            IsRealFolder ? Make.Item("Buscar duplicados", () => new DuplicatesWindow(Location).Show(), "\uE8C8") : null,
            IsRealFolder ? Make.Item("Ordenar esta carpeta…", () => { new OrganizeWindow(Host, Location).ShowDialog(); _ = ReloadAsync(quiet: true); }, "\uE8CB") : null, new Separator(),
            Make.Item("Mostrar archivos ocultos", () => { App.Settings.Files.ShowHidden ^= true; App.SaveSettings(); _ = RebuildAsync(); }, check: App.Settings.Files.ShowHidden),
            Make.Item("Actualizar", () => _ = ReloadAsync(), "\uE72C", "F5"),
            IsRealFolder ? Make.Item("Más opciones de Windows…", () => ShellMenu.Show(Host, [Location]), "\uE712") : null);
        else
        {
            bool archives = IsRealFolder && sel.Any(i => !i.IsFolder && ArchivePath.HasArchiveExtension(i.Path));
            menu = Make.Menu(
                one is not null ? Make.Item("Abrir", () => _ = OpenAsync(one), one.IsFolder ? "\uE838" : "\uE8E5", "Intro") : null,
                one is { IsFolder: true } ? Make.Item("Abrir en pestaña nueva", () => OpenInNewTab?.Invoke(one.Path), "\uE8A7") : null,
                one is { IsFolder: false } && IsRealFolder ? Make.Item("Abrir con…", () => Launch.OpenWith(one.Path), "\uE7AC") : null,
                one is not null ? Make.Item("Vista rápida", QuickLook, "\uE890", "Espacio") : null,
                searching && one is not null ? Make.Item("Ir a su ubicación", () => Navigate(one.Path), "\uE8DA") : null, new Separator(),
                archives ? Make.Item("Extraer aquí", () => _ = ExtractAsync(here: true), "\uE8B7") : null,
                archives || ArchiveFile is not null ? Make.Item("Extraer en…", () => _ = ExtractAsync(), "\uE8DE") : null,
                IsRealFolder && !searching ? Make.Sub("Comprimir", "\uE7B8", Make.Item("Crear ZIP", () => _ = CompressAsync(".zip")), Make.Item("Crear 7Z (ocupa menos)", () => _ = CompressAsync(".7z")), Make.Item("Crear TAR.GZ", () => _ = CompressAsync(".tar.gz"))) : null, new Separator(),
                IsRealFolder ? Make.Item("Cortar", () => _ = CopyAsync(true), "\uE8C6", "Ctrl+X") : null,
                Make.Item("Copiar", () => _ = CopyAsync(false), "\uE8C8", "Ctrl+C"),
                IsRealFolder && !searching ? Make.Item("Duplicar", () => _ = TransferAsync(SelectedPaths, Location, false), "\uF413") : null,
                Make.Sub("Copiar como texto", "\uE8EF", Make.Item("Ruta completa", () => CopyText(SelectedPaths), gesture: "Ctrl+Mayús+C"), Make.Item("Nombre", () => CopyText(sel.Select(i => i.FullName))), Make.Item("Ruta relativa a esta carpeta", () => CopyText(sel.Select(i => Path.GetRelativePath(Location, i.Path))))),
                Make.Item(sel.Count > 1 ? $"Renombrar {sel.Count} elementos…" : "Renombrar", BeginRename, "\uE8AC", "F2", IsRealFolder),
                Make.Item(ArchiveFile is null ? "Eliminar" : "Quitar del comprimido", () => _ = DeleteAsync(false), "\uE74D", "Supr"), new Separator(),
                one is { IsFolder: true } && IsRealFolder ? Make.Item(App.Settings.Files.Favorites.Contains(one.Path) ? "Quitar de favoritos" : "Añadir a favoritos", () => App.ToggleFavorite(one.Path), "\uE734") : null,
                one is not null && IsRealFolder ? Make.Item("Añadir al dock", () => App.PinToDock(one.Path), "\uE718") : null,
                one is { IsFolder: true } && IsRealFolder ? Make.Item("Abrir terminal aquí", () => Launch.Terminal(one.Path), "\uE756") : null,
                one is not null && IsRealFolder ? Make.Item("Abrir en Visual Studio Code", () => Launch.Code(one.Path), "\uE943") : null,
                IsRealFolder && !sel.Any(i => i.IsFolder) && sel.All(i => FileKinds.Of(i.Path) is FileKind.Audio or FileKind.Video or FileKind.Image) ? Make.Item(sel.All(i => FileKinds.Of(i.Path) == FileKind.Image) ? "Ver en NOVA Multimedia" : "Reproducir en NOVA", () => Media.MediaWindow.Play([.. sel.Select(i => i.Path)]), "\uE768") : null,
                IsRealFolder ? OpenInTools(sel) : null,
                IsRealFolder ? Connect.Sending.Menu(Host, [.. SelectedPaths]) : null,
                sel.Count == 2 && sel.All(i => i.IsFolder) && IsRealFolder ? Make.Item("Comparar estas carpetas", () => new CompareWindow(sel[0].Path, sel[1].Path).Show(), "\uE8AB") : null,
                one is { IsFolder: true } && IsRealFolder ? Make.Item("Analizar espacio", () => new SpaceWindow(one.Path).Show(), "\uE9D9") : null,
                IsRealFolder ? Make.Item("Propiedades", () => Launch.Properties(sel[0].Path), "\uE946", "Alt+Intro") : null,
                IsRealFolder ? Make.Item("Más opciones de Windows…", () => ShellMenu.Show(Host, SelectedPaths), "\uE712") : null);
        }
        menu.PlacementTarget = List;
        menu.Placement = PlacementMode.MousePoint;
        menu.IsOpen = true;
    }

    /// <summary>Las herramientas que sirven para lo elegido; null si no hay ninguna.</summary>
    static MenuItem? OpenInTools(List<FileItem> sel)
    {
        if (sel.Any(i => i.IsFolder)) return null; string[] paths = [.. sel.Select(i => i.Path)]; var items = new List<object>(); bool All(params FileKind[] kinds) => sel.All(i => kinds.Contains(FileKinds.Of(i.Path)));
        void Add(string text, string id, string glyph) => items.Add(Make.Item(text, () => Toolbox.Open(id, new(paths)), glyph)); var ext = Path.GetExtension(paths[0]).ToLowerInvariant(); bool text = sel.Count == 1 && !All(FileKind.Image, FileKind.Video, FileKind.Audio, FileKind.Archive, FileKind.App) && ext is not (".pdf" or ".doc" or ".docx" or ".xls" or ".xlsx" or ".ppt" or ".pptx" or ".odt" or ".ods" or ".odp" or ".epub" or ".dwg" or ".dll" or ".bin");
        if (All(FileKind.Image, FileKind.Audio, FileKind.Video)) Add("Convertir a otro formato…", "convert", "\uE8AF"); if (sel.Count == 1 && All(FileKind.Image)) Add("Leer código QR", "qr", "\uED14");
        if (sel.Count == 2 && All(FileKind.Document, FileKind.Code, FileKind.Other)) Add("Comparar estos dos textos", "diff", "\uE8AB");
        if (text) { if (ext is ".md" or ".markdown") Add("Editar Markdown", "markdown", "\uE8A5"); if (ext == ".json") Add("Ordenar y validar JSON", "json", "\uE943"); Add("Transformar el texto", "text", "\uE8D2"); Add("Ver como registro", "log", "\uE9F9"); }
        return items.Count == 0 ? null : Make.Sub("Herramientas", "\uE90F", [.. items]);
    }

    static void CopyText(IEnumerable<string> lines) => Clips.ClipboardHistory.Copy(string.Join(Environment.NewLine, lines));
    public void CopyPaths() => CopyText(SelectedPaths);
    public void QuickLook() { if (Selected.Count > 0 && !IsBin) new QuickLookWindow(this).Show(); }

    /// <returns>true si la tecla se ha usado.</returns>
    public bool HandleKey(Key key, ModifierKeys mods)
    {
        if (Keyboard.FocusedElement is TextBox or PasswordBox) return false;
        switch (key, mods)
        {
            case (Key.Enter, ModifierKeys.None) when Selected.Count > 0: foreach (var i in Selected.Take(15)) { _ = OpenAsync(i); if (i.IsFolder) break; } return true;
            case (Key.Enter, ModifierKeys.Alt) when Selected.Count > 0 && IsRealFolder: Launch.Properties(Selected[0].Path); return true;
            case (Key.Space, ModifierKeys.None) when Selected.Count > 0: QuickLook(); return true;
            case (Key.Back, ModifierKeys.None) or (Key.Up, ModifierKeys.Alt): GoUp(); return true;
            case (Key.Left, ModifierKeys.Alt): GoBack(); return true;
            case (Key.Right, ModifierKeys.Alt): GoForward(); return true;
            case (Key.F2, _): BeginRename(); return true;
            case (Key.F5, _): _ = ReloadAsync(); return true;
            case (Key.Delete, ModifierKeys.None): _ = DeleteAsync(false); return true;
            case (Key.Delete, ModifierKeys.Shift): _ = DeleteAsync(true); return true;
            case (Key.C, ModifierKeys.Control): _ = CopyAsync(false); return true;
            case (Key.X, ModifierKeys.Control): _ = CopyAsync(true); return true;
            case (Key.V, ModifierKeys.Control): _ = PasteAsync(); return true;
            case (Key.Z, ModifierKeys.Control): _ = UndoAsync(); return true;
            case (Key.N, ModifierKeys.Control | ModifierKeys.Shift): _ = NewAsync(true); return true;
            case (Key.C, ModifierKeys.Control | ModifierKeys.Shift): CopyPaths(); return true;
            default: return false;
        }
    }

    // ---------- Ratón: selección, marco y arrastre ----------

    Point? pressed; ListViewItem? pressedItem; bool collapseOnUp;

    static ListViewItem? ItemAt(object source)
    {
        for (var d = source as DependencyObject; d is not null; d = d is Visual ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d)) if (d is ListViewItem i) return i;
        return null;
    }

    void MouseDownOnList(object sender, MouseButtonEventArgs e)
    {
        for (var d = e.OriginalSource as DependencyObject; d is not null and not ListView; d = d is Visual ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d)) if (d is ScrollBar or GridViewColumnHeader) return;
        pressedItem = ItemAt(e.OriginalSource);
        pressed = e.GetPosition(List);
        collapseOnUp = false;
        if (pressedItem is null)
        {
            if (Keyboard.Modifiers == ModifierKeys.None) List.UnselectAll();
            List.Focus(); List.CaptureMouse();
            e.Handled = true;
        }
        else if (e.ClickCount == 2) { pressed = null; e.Handled = true; _ = OpenAsync((FileItem)pressedItem.DataContext); }
        else if (pressedItem.IsSelected && List.SelectedItems.Count > 1 && Keyboard.Modifiers == ModifierKeys.None) { collapseOnUp = true; e.Handled = true; pressedItem.Focus(); } // para poder arrastrar varios
    }

    void MouseMoveOnList(object sender, MouseEventArgs e)
    {
        if (pressed is not { } start || e.LeftButton != MouseButtonState.Pressed) return;
        var now = e.GetPosition(List);
        if (Math.Abs(now.X - start.X) < 5 && Math.Abs(now.Y - start.Y) < 5) return;
        if (pressedItem is null)
        {
            var rect = new Rect(start, now);
            Canvas.SetLeft(Marquee, rect.X); Canvas.SetTop(Marquee, rect.Y); Marquee.Width = rect.Width; Marquee.Height = rect.Height;
            Marquee.Visibility = Visibility.Visible;
            foreach (FileItem i in List.Items)
                if (List.ItemContainerGenerator.ContainerFromItem(i) is ListViewItem c && c.IsVisible)
                    c.IsSelected = c.TransformToAncestor(List).TransformBounds(new(0, 0, c.ActualWidth, c.ActualHeight)).IntersectsWith(rect);
            return;
        }
        pressed = null; collapseOnUp = false;
        if (ArchiveFile is not null || IsBin || Selected.Count == 0) return;
        var data = new DataObject();
        var list = new StringCollection(); list.AddRange([.. SelectedPaths]);
        data.SetFileDropList(list);
        DragDrop.DoDragDrop(List, data, DragDropEffects.Copy | DragDropEffects.Move | DragDropEffects.Link);
    }

    void MouseUpOnList(object sender, MouseButtonEventArgs e)
    {
        if (List.IsMouseCaptured) List.ReleaseMouseCapture();
        if (collapseOnUp && pressedItem is not null) { List.SelectedItem = pressedItem.DataContext; }
        pressed = null; collapseOnUp = false;
    }

    string? DropTarget(DragEventArgs e) => IsHome || IsBin ? null : ItemAt(e.OriginalSource)?.DataContext is FileItem { IsFolder: true } f && ArchiveFile is null ? f.Path : Location;

    static DragDropEffects EffectFor(DragEventArgs e, string? target)
    {
        if (target is null || !e.Data.GetDataPresent(DataFormats.FileDrop)) return DragDropEffects.None;
        if (ArchivePath.TrySplit(target, out var a, out _)) return Path.GetExtension(a).Equals(".zip", StringComparison.OrdinalIgnoreCase) ? DragDropEffects.Copy : DragDropEffects.None;
        if (e.KeyStates.HasFlag(DragDropKeyStates.ControlKey)) return DragDropEffects.Copy;
        if (e.KeyStates.HasFlag(DragDropKeyStates.ShiftKey)) return DragDropEffects.Move;
        var first = ((string[])e.Data.GetData(DataFormats.FileDrop))[0];
        // Igual que Windows: mover dentro del mismo disco, copiar entre discos.
        return string.Equals(Path.GetPathRoot(first), Path.GetPathRoot(target), StringComparison.OrdinalIgnoreCase) && e.AllowedEffects.HasFlag(DragDropEffects.Move) ? DragDropEffects.Move : DragDropEffects.Copy;
    }

    async Task DropAsync(DragEventArgs e, string? target)
    {
        var effect = EffectFor(e, target);
        if (effect == DragDropEffects.None || e.Data.GetData(DataFormats.FileDrop) is not string[] paths) return;
        e.Effects = effect;
        if (paths.Contains(target, StringComparer.OrdinalIgnoreCase)) return;
        if (effect == DragDropEffects.Copy && paths.All(p => string.Equals(Path.GetDirectoryName(p), target, StringComparison.OrdinalIgnoreCase)) && !e.KeyStates.HasFlag(DragDropKeyStates.ControlKey)) return;
        await TransferAsync([.. paths], target!, effect == DragDropEffects.Move);
    }

    /// <summary>Permite soltar archivos sobre migas de pan, barra lateral y pestañas.</summary>
    public void AcceptDrop(FrameworkElement element, Func<string?> target)
    {
        element.AllowDrop = true;
        element.DragOver += (_, e) => { e.Effects = EffectFor(e, target()); e.Handled = true; };
        element.Drop += (_, e) => { e.Handled = true; _ = DropAsync(e, target()); };
    }
}

static class Launch
{
    public static bool IsExecutable(string name) => Path.GetExtension(name).ToLowerInvariant() is ".exe" or ".msi" or ".bat" or ".cmd" or ".ps1" or ".vbs" or ".js" or ".scr" or ".com" or ".lnk" or ".url" or ".jar" or ".hta" or ".reg" or ".wsf";

    public static void Open(string path, string? args = null, string? verb = null) => _ = Sta.Run(() =>
    {
        try { Process.Start(new ProcessStartInfo(path, args ?? "") { UseShellExecute = true, Verb = verb ?? "", WorkingDirectory = File.Exists(path) ? Path.GetDirectoryName(path)! : "" }); }
        catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode == 1223) { } // el usuario canceló el permiso
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or FileNotFoundException or InvalidOperationException)
        {
            Log.Error($"Abrir {path}", ex);
            Application.Current.Dispatcher.BeginInvoke(() => Dialogs.Error(null, "No se pudo abrir", ex.Message));
        }
        return 0;
    });

    public static void OpenWith(string path) => Open(path, verb: "openas");
    public static void Terminal(string folder) { if (!TryStart("wt.exe", "-d", folder)) TryStart("powershell.exe", "-NoExit", "-Command", "Set-Location -LiteralPath '" + folder.Replace("'", "''") + "'"); }
    public static void Code(string path)
    {
        var exe = new[] { Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolder.ProgramFiles }.Select((f, i) => Path.Combine(Environment.GetFolderPath(f), i == 0 ? @"Programs\Microsoft VS Code\Code.exe" : @"Microsoft VS Code\Code.exe")).FirstOrDefault(File.Exists);
        if (exe is null) Dialogs.Error(null, "Visual Studio Code", "No se ha encontrado Visual Studio Code en este equipo."); else TryStart(exe, path);
    }
    [System.Runtime.InteropServices.DllImport("shell32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    static extern bool SHObjectProperties(nint hwnd, uint type, string name, string? page);
    public static void Properties(string path) => SHObjectProperties(0, 2, path, null);

    static bool TryStart(string exe, params string[] args)
    {
        try { var psi = new ProcessStartInfo(exe) { UseShellExecute = false }; foreach (var a in args) psi.ArgumentList.Add(a); Process.Start(psi); return true; }
        catch (System.ComponentModel.Win32Exception) { return false; }
    }
}
