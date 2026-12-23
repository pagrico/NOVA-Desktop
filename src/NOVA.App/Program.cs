using System.IO;
using System.IO.Pipes;
using Nova.Core;
using Velopack;

namespace Nova.App;

static class Program
{
    const string Name = "NOVA.Desktop";

    [STAThread]
    static void Main(string[] args)
    {
        if (args is ["--guard", var owner, var hide]) { Shell.Taskbar.Guard(int.Parse(owner), hide == "1"); return; }
        // Debe ir primero: Velopack arranca la app con argumentos propios al instalar, actualizar o desinstalar.
        VelopackApp.Build().OnBeforeUninstallFastCallback(_ => App.UndoSystemChanges()).Run();

        // Las pruebas usan su propia instancia, separada de la que tenga abierta el usuario.
        var id = Name + (Environment.GetEnvironmentVariable("NOVA_DATA") is null ? "" : ".prueba");
        using var single = new Mutex(true, id, out bool first);
        if (!first) { Send(id, args); return; }
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Log.Error("Fallo no controlado", (Exception)e.ExceptionObject);
        TaskScheduler.UnobservedTaskException += (_, e) => { Log.Error("Tarea", e.Exception); e.SetObserved(); };
        var app = new App { Arguments = args };
        app.InitializeComponent();
        _ = Listen(id, app);
        app.Run();
    }

    static void Send(string id, string[] args)
    {
        try { using var pipe = new NamedPipeClientStream(".", id, PipeDirection.Out, PipeOptions.CurrentUserOnly); pipe.Connect(2000); using var w = new StreamWriter(pipe); w.Write(args.FirstOrDefault() ?? ""); }
        catch (Exception ex) when (ex is IOException or TimeoutException or UnauthorizedAccessException) { Log.Error("Segunda instancia", ex); }
    }

    static async Task Listen(string id, App app)
    {
        while (true)
        {
            try
            {
                await using var pipe = new NamedPipeServerStream(id, PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await pipe.WaitForConnectionAsync(); using var r = new StreamReader(pipe); var path = await r.ReadToEndAsync();
                _ = app.Dispatcher.BeginInvoke(() => App.OpenArgument(path));
            }
            catch (IOException ex) { Log.Error("Canal entre instancias", ex); await Task.Delay(1000); }
        }
    }
}
