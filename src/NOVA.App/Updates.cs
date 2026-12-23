using System.Windows;
using Nova.Core;
using Velopack;
using Velopack.Sources;

namespace Nova.App;

/// <summary>
/// Actualizaciones desde GitHub Releases con Velopack: descarga solo las diferencias, comprueba la suma de cada paquete,
/// lo aplica fuera de la app en uso y reinicia. La configuración vive en %APPDATA%\NOVA y no se toca.
/// </summary>
static class Updates
{
    public const string Repository = "https://github.com/pagrico/NOVA-Desktop";
    static readonly UpdateManager Manager = new(Environment.GetEnvironmentVariable("NOVA_UPDATE_SOURCE") is { Length: > 0 } local ? new SimpleFileSource(new(local)) : new GithubSource(Repository, null, false));
    static UpdateInfo? found; static bool downloaded;

    public static string CurrentVersion => Manager.CurrentVersion?.ToString() ?? typeof(Updates).Assembly.GetName().Version!.ToString(3);
    public static bool CanUpdate => Manager.IsInstalled;
    public static string? Available => found?.TargetFullRelease.Version.ToString();
    public static string Notes => (found?.TargetFullRelease.NotesMarkdown ?? "").Replace("## ", "").Replace("- ", "•  ").Trim();

    /// <returns>null si ya está al día. Lanza si no hay conexión.</returns>
    public static async Task<string?> CheckAsync() { if (!CanUpdate) return null; var next = await Manager.CheckForUpdatesAsync(); if (next?.TargetFullRelease.Version != found?.TargetFullRelease.Version) downloaded = false; found = next; return Available; }

    public static async Task InstallAsync(Action<int> progress)
    {
        if (found is null) return;
        if (!downloaded) { await Manager.DownloadUpdatesAsync(found, progress); downloaded = true; }
        App.FlushSettings();
        Log.Info($"Actualizando a {Available}");
        Manager.ApplyUpdatesAndRestart(found);
    }

    public static async Task CheckQuietlyAsync()
    {
        if (!App.Settings.CheckUpdates) return;
        try { if (await CheckAsync() is { } v) App.Notify("Actualización disponible", $"NOVA Desktop {v} está lista. Pulsa aquí para instalarla.", () => App.ShowSettings("Actualizar")); }
        catch (Exception ex) { Log.Info("No se pudo comprobar la actualización: " + ex.Message); }
    }
}
