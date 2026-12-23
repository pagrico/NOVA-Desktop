using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using Nova.App.Ui;
using Nova.Core;
using Nova.Core.Archives;
using Nova.Core.Files;

namespace Nova.App.Files;

/// <summary>Tarea larga de NOVA (comprimir, extraer…) con progreso, velocidad, pausa y cancelación.</summary>
public sealed class Job(string title) : INotifyPropertyChanged, IProgress<OpProgress>
{
    readonly CancellationTokenSource cts = new();
    readonly ManualResetEventSlim gate = new(true);
    readonly Stopwatch clock = Stopwatch.StartNew();
    public string Title { get; } = title;
    public string Detail { get; private set; } = "Preparando…";
    public double Percent { get; private set; }
    public bool Unknown { get; private set; } = true;
    public string PauseGlyph => gate.IsSet ? "\uE769" : "\uE768";
    public CancellationToken Token => cts.Token;

    public void Cancel() { cts.Cancel(); gate.Set(); }
    public void TogglePause() { if (gate.IsSet) { gate.Reset(); clock.Stop(); } else { gate.Set(); clock.Start(); } Raise(nameof(PauseGlyph)); }

    /// <summary>Lo llama el hilo de trabajo, que se queda aquí mientras la tarea está en pausa.</summary>
    public void Report(OpProgress p)
    {
        double speed = p.Done / Math.Max(0.1, clock.Elapsed.TotalSeconds);
        Unknown = p.Total <= 0;
        Percent = Unknown ? 0 : 100.0 * p.Done / p.Total;
        var left = Unknown || speed < 1 ? "" : $" · quedan {TimeSpan.FromSeconds(Math.Max(0, p.Total - p.Done) / speed):mm\\:ss}";
        Detail = $"{Format.Size(p.Done)}{(Unknown ? "" : " de " + Format.Size(p.Total))} · {Format.Size((long)speed)}/s{left}";
        Raise(nameof(Percent)); Raise(nameof(Detail)); Raise(nameof(Unknown));
        gate.Wait(cts.Token);
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    void Raise(string n) => PropertyChanged?.Invoke(this, new(n));
}

public static class Jobs
{
    public static ObservableCollection<Job> Active { get; } = [];

    /// <returns>false si se canceló o falló; el error ya se ha mostrado.</returns>
    public static async Task<bool> RunAsync(Window? owner, string title, Action<Job> work)
    {
        var job = new Job(title);
        Active.Add(job);
        try { await Task.Run(() => work(job)); return true; }
        catch (OperationCanceledException) { return false; }
        catch (Exception ex) when (ex is not PasswordRequiredException and not ArchiveBombException) { Log.Error(title, ex); Dialogs.Error(owner, title, ex.Message); return false; }
        finally { Active.Remove(job); }
    }
}
