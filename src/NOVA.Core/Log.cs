namespace Nova.Core;

/// <summary>Registro en %APPDATA%\NOVA\logs, un archivo por día; se conservan 14.</summary>
public static class Log
{
    static readonly Lock Gate = new();
    public static string Folder => Path.Combine(AppPaths.Data, "logs");

    public static void Info(string message) => Write("INFO", message);
    public static void Error(string context, Exception ex) => Write("ERROR", $"{context}: {ex}");

    static void Write(string level, string message)
    {
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(Folder);
                File.AppendAllText(Path.Combine(Folder, $"{DateTime.Now:yyyy-MM-dd}.log"), $"{DateTime.Now:HH:mm:ss.fff} {level} {message}{Environment.NewLine}");
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } // un log que falla no debe tumbar la app
    }

    public static void Prune()
    {
        try
        {
            if (!Directory.Exists(Folder)) return;
            foreach (var old in Directory.GetFiles(Folder, "*.log").OrderDescending().Skip(14)) File.Delete(old);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}

public static class AppPaths
{
    /// <summary>NOVA_DATA permite probar la aplicación sin tocar la configuración real.</summary>
    public static string Data { get; } = Environment.GetEnvironmentVariable("NOVA_DATA") is { Length: > 0 } custom
        ? custom
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "NOVA");
    public static string Temp { get; } = Path.Combine(Path.GetTempPath(), "NOVA");
}
