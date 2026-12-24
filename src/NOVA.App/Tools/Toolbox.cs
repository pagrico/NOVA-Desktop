using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using Nova.App.Clips;
using Nova.App.Files;
using Nova.App.Ui;
using Nova.Core.Files;

namespace Nova.App.Tools;

/// <summary>Con qué se abre una herramienta: lo elegido en el explorador o lo copiado.</summary>
sealed record ToolInput(string[]? Files = null, string? Text = null, BitmapSource? Image = null);

/// <summary>Lo que enseña una herramienta. Se conserva mientras la ventana siga abierta.</summary>
abstract class ToolView : UserControl
{
    protected Window? Host => Window.GetWindow(this);
    public virtual void Load(ToolInput input) { }
    /// <summary>false: hay algo sin guardar y el usuario prefiere quedarse.</summary>
    public virtual bool CanClose() => true;
    /// <returns>true si la tecla se ha usado.</returns>
    public virtual bool HandleKey(Key key, ModifierKeys mods) => false;
}

/// <param name="View">Se enseña dentro de la ventana. Si es null, <paramref name="Run"/> abre la suya.</param>
sealed record Tool(string Id, string Group, string Name, string About, string Glyph, string Words, Func<ToolView>? View, Action<Window?>? Run = null);

static class Toolbox
{
    static void InFolder(Window? owner, string title, Action<string> run) { if (Dialogs.PickFolder(title, KnownFolders.Downloads) is { } f) run(f); }
    static void Rename(Window? owner)
    {
        var d = new Microsoft.Win32.OpenFileDialog { Title = "Elige los archivos que quieres renombrar", Multiselect = true }; if (d.ShowDialog() != true) return;
        new RenameWindow(owner ?? App.ShowOne(() => new ToolsWindow()), d.FileNames).ShowDialog();
    }

    public static readonly Tool[] All =
    [
        new("text", "Texto", "Transformar texto", "Limpiar, ordenar, cambiar mayúsculas, codificar…", "\uE8D2", "mayusculas minusculas limpiar base64 lineas contar palabras", () => new TextView()),
        new("diff", "Texto", "Comparar textos", "Las diferencias entre dos textos o archivos, lado a lado", "\uE8AB", "diff diferencias comparador", () => new DiffView()),
        new("markdown", "Texto", "Editor de Markdown", "Escribe y mira el resultado a la vez", "\uE8A5", "md notas editor", () => new MarkdownView()),
        new("json", "Texto", "JSON", "Ordenar, compactar y encontrar el fallo", "\uE943", "formatear validar", () => new JsonView()),
        new("log", "Texto", "Visor de textos grandes", "Registros de cualquier tamaño, con filtro y en directo", "\uE9F9", "log registros visor tail", () => new LogView()),
        new("rename", "Archivos", "Renombrar en lote", "Muchos archivos a la vez, viendo cómo quedan", "\uE8AC", "nombre archivos", null, Rename),
        new("convert", "Archivos", "Convertir formatos", "Imágenes, audio y vídeo", "\uE8AF", "convertir jpg png mp3 mp4 imagen video audio reducir tamano", () => new ConvertView()),
        new("duplicates", "Archivos", "Buscar duplicados", "Archivos idénticos que ocupan de más", "\uE8C8", "repetidos copias", null, o => InFolder(o, "¿Dónde busco duplicados?", f => new DuplicatesWindow(f).Show())),
        new("space", "Archivos", "Analizar espacio", "Qué ocupa cada carpeta", "\uE9D9", "disco lleno tamano", null, o => InFolder(o, "¿Qué carpeta analizo?", f => new SpaceWindow(f).Show())),
        new("folders", "Archivos", "Comparar carpetas", "Qué falta o ha cambiado entre dos carpetas", "\uE8F4", "sincronizar", null, _ => new CompareWindow("", "").Show()),
        new("capture", "Utilidades", "Capturar pantalla", "Un trozo o una ventana, con notas encima", "\uE722", "captura recorte screenshot pantallazo anotar", null, _ => Capture.Start(CaptureFor.Image)),
        new("ocr", "Utilidades", "Copiar texto de la pantalla", "Rodea cualquier texto que no se deje copiar", "\uE8C1", "ocr leer reconocer texto imagen captura", null, _ => Capture.Start(CaptureFor.Text)),
        new("qr", "Utilidades", "Códigos QR", "Crear uno, o leerlo de una imagen o de la pantalla", "\uED14", "qr codigo barras wifi", () => new QrView()),
        new("password", "Utilidades", "Generar contraseñas", "Al azar, en tu equipo y sin guardarlas", "\uE192", "clave aleatoria password", () => new PasswordView()),
        new("units", "Utilidades", "Convertir unidades", "Longitud, peso, temperatura, datos…", "\uE9D2", "conversor medidas kilometros millas", () => new UnitsView()),
        new("calc", "Utilidades", "Calculadora", "Con historial y funciones", "\uE8EF", "calcular porcentaje", () => new CalcView()),
    ];

    public static void Open(string id, ToolInput? input = null)
    {
        var tool = All.First(t => t.Id == id); if (tool.View is null) { tool.Run!(Application.Current.Windows.OfType<ToolsWindow>().FirstOrDefault()); return; }
        App.ShowOne(() => new ToolsWindow()).Select(tool, input);
    }

    // ---------- Archivos de texto ----------

    const int MaxRead = 20 << 20;
    /// <summary>null si no es texto o es demasiado grande para editarlo; ya se lo ha dicho al usuario.</summary>
    public static string? Read(Window? owner, string path)
    {
        try
        {
            using var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (f.Length > MaxRead) { if (Dialogs.Confirm(owner, "Es muy grande", $"«{Path.GetFileName(path)}» ocupa {Format.Size(f.Length)}. El visor de textos grandes lo abre al instante.", "Abrir en el visor")) Open("log", new([path])); return null; }
            var bytes = new byte[f.Length]; f.ReadExactly(bytes); bool wide = bytes is [0xFF, 0xFE, ..] or [0xFE, 0xFF, ..];
            if (!wide && bytes.AsSpan(0, Math.Min(bytes.Length, 8000)).Contains((byte)0)) { Dialogs.Error(owner, "No es un archivo de texto", $"«{Path.GetFileName(path)}» tiene otro tipo de contenido."); return null; }
            using var r = new StreamReader(new MemoryStream(bytes), new UTF8Encoding(false, true), true); try { return r.ReadToEnd(); } catch (DecoderFallbackException) { return Encoding.Latin1.GetString(bytes); }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Dialogs.Error(owner, "No se pudo abrir", ex.Message); return null; }
    }
    public static string? PickFile(string title, string filter = "Todos los archivos|*.*") { var d = new Microsoft.Win32.OpenFileDialog { Title = title, Filter = filter }; return d.ShowDialog() == true ? d.FileName : null; }
    public static string? PickSave(string name, string filter, string? folder = null) { var d = new Microsoft.Win32.SaveFileDialog { FileName = name, Filter = filter, InitialDirectory = folder ?? "" }; return d.ShowDialog() == true ? d.FileName : null; }
    public static bool Save(Window? owner, string path, Action<string> write) { try { write(path); return true; } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException) { Dialogs.Error(owner, "No se pudo guardar", ex.Message); return false; } }

    // ---------- Piezas ----------

    public static TextBox Editor(string name, string hint, bool mono = true)
    {
        var t = new TextBox { Tag = hint, AcceptsReturn = true, AcceptsTab = true, VerticalContentAlignment = VerticalAlignment.Stretch, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, Padding = new(12, 10, 12, 10), FontSize = 13, UndoLimit = 200 };
        if (mono) t.FontFamily = Reading.Mono; AutomationProperties.SetName(t, name); return t;
    }
    public static UIElement Head(string title, string about, params UIElement[] actions)
    { foreach (var a in actions.OfType<FrameworkElement>()) a.VerticalAlignment = VerticalAlignment.Center; var h = Make.Sides(Make.Column(2, Make.Text(title, 20, bold: true), Make.Text(about, 12.5, dim: true)), Make.Row(6, actions)); h.Margin = new(0, 0, 0, 14); return h; }
    public static void Rename(this Button b, string text) { b.Content = text; AutomationProperties.SetName(b, text); }
    /// <summary>También cuando lo cambia un lector de pantalla, que no hace clic.</summary>
    public static void OnToggle(this CheckBox c, Action run) { c.Checked += (_, _) => run(); c.Unchecked += (_, _) => run(); }
    /// <summary>Acepta archivos soltados encima.</summary>
    public static void OnDropFiles(this UIElement e, Action<string[]> run)
    {
        e.AllowDrop = true; e.PreviewDragOver += (_, x) => { if (x.Data.GetDataPresent(DataFormats.FileDrop)) { x.Effects = DragDropEffects.Copy; x.Handled = true; } };
        e.PreviewDrop += (_, x) => { if (x.Data.GetData(DataFormats.FileDrop) is string[] f) { x.Handled = true; run(f); } };
    }
    public static string? Pasted() { try { return Clipboard.ContainsText() ? Clipboard.GetText() : null; } catch (System.Runtime.InteropServices.COMException) { return null; } }
}

/// <summary>Todas las herramientas en una ventana.</summary>
sealed class ToolsWindow : NovaWindow
{
    static string last = "text";
    readonly StackPanel nav = new() { Width = 232, Margin = new(12, 0, 8, 12) }; readonly ContentControl body = new() { Focusable = false, Margin = new(14, 4, 24, 20) }; readonly Dictionary<string, ToolView> views = []; Tool? current;

    protected override string DockId => "nova:tools";
    public ToolsWindow() : base("NOVA Herramientas", 1120, 740)
    {
        Icon = App.IconImage; MinWidth = 820; MinHeight = 480; var scroll = Make.Scroll(nav); DockPanel.SetDock(scroll, Dock.Left); Content = new DockPanel { Children = { scroll, body } };
        Closing += (_, e) => { foreach (var (id, v) in views) if (!v.CanClose()) { Select(Toolbox.All.First(t => t.Id == id)); e.Cancel = true; return; } };
        PreviewKeyDown += (_, e) => { if (body.Content is ToolView v && v.HandleKey(e.Key, Keyboard.Modifiers)) e.Handled = true; };
        Select(Toolbox.All.First(t => t.Id == last));
    }

    public void Select(Tool tool, ToolInput? input = null)
    {
        if (tool.View is null) { tool.Run!(this); return; }
        current = tool; last = tool.Id; if (!views.TryGetValue(tool.Id, out var v)) views[tool.Id] = v = tool.View(); if (body.Content != v) body.Content = v;
        Draw(); if (input is not null) Dispatcher.BeginInvoke(() => v.Load(input), System.Windows.Threading.DispatcherPriority.Loaded);
    }

    void Draw()
    {
        nav.Children.Clear();
        foreach (var g in Toolbox.All.GroupBy(t => t.Group))
        {
            var h = Make.Text(g.Key, 12, dim: true, bold: true); h.Margin = new(10, nav.Children.Count == 0 ? 4 : 14, 0, 4); nav.Children.Add(h);
            foreach (var t in g)
            {
                var icon = Make.Glyph(t.Glyph, 15, t == current ? "Accent" : "Dim"); icon.Width = 28; var b = Make.Button(t.Name, () => Select(t), ""); b.ToolTip = t.About; b.HorizontalContentAlignment = HorizontalAlignment.Left; b.Padding = new(8, 7, 8, 7);
                b.Content = Make.Row(0, icon, Make.Text(t.Name, 13, bold: t == current)); if (t == current) b.Res(BackgroundProperty, "Raised"); nav.Children.Add(b);
            }
        }
    }
}
