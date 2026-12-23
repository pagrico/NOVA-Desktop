namespace Nova.Core;

/// <summary>Reconoce qué aplicaciones instaladas van en cada grupo incluido, para no tener que añadirlas una a una.</summary>
public static class AppGroups
{
    public static readonly (string Name, string Glyph)[] Presets = [("Juegos", "\uE7FC"), ("Multimedia", "\uE8B2"), ("Trabajo", "\uE821"), ("Streaming", "\uE714")];
    public static string GlyphOf(string group) => Presets.FirstOrDefault(p => p.Name == group).Glyph ?? "\uE71D";

    static readonly string[] Launchers = ["steam", "epic games launcher", "ubisoft connect", "ea", "battle.net", "gog galaxy", "cliente de riot", "riot client", "rockstar games launcher", "xbox", "minecraft launcher", "roblox player"];
    static readonly string[] Media = ["spotify", "vlc media player", "vlc", "netflix", "youtube", "youtube music", "prime video", "disney+", "hbo max", "max", "plex", "kodi", "stremio", "itunes", "apple music", "apple tv", "tidal", "deezer", "amazon music", "twitch", "obs studio", "audacity", "reproductor multimedia", "media player", "peliculas y tv", "fotos", "photos", "clipchamp", "davinci resolve", "capcut"];
    static readonly string[] Work = ["word", "excel", "powerpoint", "outlook", "outlook (new)", "outlook (classic)", "onenote", "access", "microsoft teams", "slack", "zoom", "zoom workplace", "notion", "obsidian", "trello", "asana", "figma", "visual studio code", "visual studio", "cursor", "github desktop", "docker desktop", "terminal", "postman", "adobe acrobat", "adobe photoshop", "adobe illustrator", "adobe premiere pro", "google drive", "canva"];

    /// <param name="folded">Nombre en minúsculas y sin acentos.</param>
    /// <param name="path">Identificador de la aplicación en la carpeta Aplicaciones de Windows.</param>
    public static bool Fits(string group, string folded, string path) => group switch
    {
        "Juegos" => Named(folded, Launchers) || path.Contains("steam://rungameid/", StringComparison.OrdinalIgnoreCase) || path.Contains("com.epicgames.launcher://apps/", StringComparison.OrdinalIgnoreCase)
            || path.Contains("uplay://launch/", StringComparison.OrdinalIgnoreCase) && path.EndsWith("/0", StringComparison.Ordinal) || path.EndsWith("!Game", StringComparison.OrdinalIgnoreCase), // así llama Xbox al programa principal de sus juegos
        "Multimedia" => Named(folded, Media), "Trabajo" => Named(folded, Work), _ => false,
    };

    /// <summary>«word» vale para «word 2021», pero no para «wordpad» ni para «word algo».</summary>
    static bool Named(string name, string[] known) => known.Any(k => name == k || name.StartsWith(k + " ", StringComparison.Ordinal) && name[(k.Length + 1)..].All(c => char.IsDigit(c) || c == '.'));
}
