using System.Windows.Media;
using Nova.App.Ui;

namespace Nova.App;

/// <summary>Una parte de NOVA con ventana propia.</summary>
/// <param name="Words">Otras palabras con las que se encuentra, en minúsculas y sin acentos.</param>
sealed record Module(string Id, string Name, string About, string Glyph, string Color, string Words, Action Open)
{
    ImageSource? tile;
    public ImageSource Tile => tile ??= Desktop.DockWindow.Tile(Glyph, Theme.Parse(Color));
}

/// <summary>La lista única de la que salen el menú, el dock, el buscador y los argumentos de NOVA.exe: añadir aquí un módulo lo pone en todas partes.</summary>
static class Modules
{
    public static readonly Module[] All =
    [
        new("nova:files", "NOVA Files", "Explorador de archivos", "\uE8B7", "#586EF5", "explorador archivos carpetas files", () => App.OpenFiles(null)),
        new("nova:windows", "NOVA Ventanas", "Diseños, zonas y perfiles", "\uE737", "#3C8CE0", "ventanas window manager distribucion mitades organizar", () => App.ShowOne(() => new Arrange.WindowsWindow())),
        new("nova:clipboard", "NOVA Portapapeles", "Todo lo que has copiado", "\uE77F", "#E0803C", "historial del portapapeles clipboard copiar pegar", Clips.ClipboardWindow.Toggle),
        new("nova:media", "NOVA Multimedia", "Música, películas, vídeos y fotos", "\uE8B2", "#C2508C", "multimedia media center musica peliculas series videos fotos reproductor player", () => App.ShowOne(() => new Media.MediaWindow())),
        new("nova:tools", "NOVA Herramientas", "Capturar, convertir, comparar, QR, texto…", "\uE90F", "#2FA58A", "herramientas utilidades caja tools", () => App.ShowOne(() => new Tools.ToolsWindow())),
        new("nova:connect", "NOVA Connect", "Unidades, carpetas de red y aparatos", "\uE839", "#3FA0B8", "conectar dispositivos red unidades discos compartidas nas equipos transferir enviar expulsar usb", () => App.ShowOne(() => new Connect.ConnectWindow())),
        new("nova:settings", "Ajustes de NOVA", "Apariencia, dock, widgets…", "\uE713", "#697082", "configuracion settings opciones", () => App.ShowSettings()),
    ];
    public static Module? Find(string id) => All.FirstOrDefault(m => m.Id == id);
}
