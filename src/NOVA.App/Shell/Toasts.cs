using System.Runtime.InteropServices;
using System.Windows.Automation;
using Nova.Core;
using Windows.UI.Notifications;
using Windows.UI.Notifications.Management;

namespace Nova.App.Shell;

/// <param name="App">Identificador de Windows de la aplicación; vacío en los avisos de NOVA.</param>
sealed record Notice(uint Id, string App, string AppName, string Title, string Text, DateTime When)
{
    public string Launch => @"shell:AppsFolder\" + App;
}

/// <summary>
/// Lee las notificaciones de Windows y esconde su ventana emergente mientras NOVA enseña la suya. No cambia ninguna opción de Windows: la ventana
/// se vuelve transparente solo mientras está en pantalla. Ante cualquier duda (alarmas, llamadas, respuestas escritas, un fallo) se deja ver la de Windows.
/// </summary>
static class Toasts
{
    const int Layered = 0x80000, ClickThrough = 0x20; const uint Cloaked = 0x8017, Uncloaked = 0x8018;
    [DllImport("user32.dll")] static extern bool UnhookWinEvent(nint hook);
    [DllImport("user32.dll")] static extern bool SetLayeredWindowAttributes(nint h, uint key, byte alpha, uint flags);
    [DllImport("user32.dll")] static extern bool GetLayeredWindowAttributes(nint h, out uint key, out byte alpha, out uint flags);
    [DllImport("user32.dll")] static extern bool AllowSetForegroundWindow(int pid);
    [StructLayout(LayoutKind.Sequential)] struct MSG { public nint h; public uint msg; public nint w, l; public uint time; public POINT p; }
    [DllImport("user32.dll")] static extern int GetMessage(out MSG m, nint h, uint min, uint max);
    [DllImport("user32.dll")] static extern bool PostThreadMessage(uint thread, uint msg, nint w, nint l);
    [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();

    static readonly Native.WinEventProc Changed = OnChange; // referencia viva: si la recoge el GC, Windows llama a memoria liberada
    /// <summary>known: ya leídas. seen: ya han pasado por la ventana de Windows.</summary>
    static readonly HashSet<uint> known = [], seen = [];
    static volatile nint popup; static volatile bool wanted, shown; static uint thread; static int round; static Action<Notice, string[]>? arrived;

    /// <param name="show">Aviso nuevo y los botones que trae.</param>
    /// <returns>false si Windows no deja leer las notificaciones.</returns>
    public static async Task<bool> StartAsync(Action<Notice, string[]> show)
    {
        if (wanted) return true;
        wanted = true; arrived = show; Restore();
        if (await ReadAsync() is not { } now) { wanted = false; Log.Info("Windows no permite leer las notificaciones"); return false; }
        known.UnionWith(now.Select(n => n.Id)); popup = Windows().FirstOrDefault(IsPopup);
        if (popup != 0) { Veil(popup); Unveil(popup); } // cerrada no se nota, y así la primera de verdad no espera a que se compile este código
        if (!wanted || thread != 0) return true;
        // Hilo propio: aunque la interfaz esté ocupada, la ventana de Windows se esconde antes de que llegue a verse.
        var ready = new TaskCompletionSource<uint>();
        new Thread(() =>
        {
            ready.SetResult(GetCurrentThreadId()); var hook = Native.SetWinEventHook(Cloaked, Uncloaked, 0, Changed, 0, 0, 0);
            while (GetMessage(out _, 0, 0, 0) > 0) { }
            UnhookWinEvent(hook);
        }) { IsBackground = true, Name = "NOVA notificaciones", Priority = ThreadPriority.Highest }.Start();
        thread = await ready.Task; if (!wanted) Stop();
        return true;
    }

    public static void Stop() { wanted = shown = false; round++; if (thread != 0) PostThreadMessage(thread, 0x12, 0, 0); thread = 0; Restore(); }

    /// <summary>Devuelve la ventana de Windows a su estado normal, también si un NOVA anterior se cerró a medias.</summary>
    public static void Restore()
    {
        foreach (var h in Windows())
            if ((Native.GetWindowLongPtr(h, Native.GWL_EXSTYLE) & Layered) != 0 && GetLayeredWindowAttributes(h, out _, out var alpha, out _) && alpha == 0 && IsShell(h)) Unveil(h);
    }

    static IEnumerable<nint> Windows() { for (nint h = 0; (h = Native.FindWindowEx(0, h, "Windows.UI.Core.CoreWindow", null)) != 0;) yield return h; }

    static void Veil(nint h) { Native.AddExStyle(h, Layered | ClickThrough); SetLayeredWindowAttributes(h, 0, 0, 2); }
    static void Unveil(nint h) { SetLayeredWindowAttributes(h, 0, 255, 2); Native.AddExStyle(h, 0, Layered | ClickThrough); }

    static bool IsShell(nint h) { Native.GetWindowThreadProcessId(h, out var pid); return Native.ProcessPath(pid)?.EndsWith("ShellExperienceHost.exe", StringComparison.OrdinalIgnoreCase) == true; }
    /// <summary>La ventana de avisos mide cero de alto mientras está cerrada; las demás del mismo proceso conservan su tamaño.</summary>
    static bool IsPopup(nint h) => Native.ClassName(h) == "Windows.UI.Core.CoreWindow" && Native.GetWindowRect(h, out var r) && r.Height == 0 && r.Width > 0 && IsShell(h);

    static void OnChange(nint hook, uint ev, nint h, int obj, int child, uint thread, uint time)
    {
        if (obj != 0 || !wanted) return;
        if (ev == Cloaked) { if (h == popup) { shown = false; Unveil(h); } else if (IsPopup(h)) popup = h; }
        else if (ev == Uncloaked && (h == popup || IsPopup(h))) { popup = h; shown = true; Veil(h); System.Windows.Application.Current?.Dispatcher.BeginInvoke(() => _ = Watch(h)); }
    }

    /// <summary>Mientras la ventana de Windows está abierta busca avisos nuevos; pueden llegar varios seguidos. Cerrada no hace nada.</summary>
    static async Task Watch(nint h)
    {
        int mine = ++round; bool found = false;
        try
        {
            for (int i = 0; ; i++)
            {
                bool last = !shown || mine != round; // una pasada más tras cerrarse, por si se cerró antes de leerlo
                var reading = ReadAsync(true); var views = last ? [] : await Task.Run(() => Views(h)); var list = await reading;
                if (!wanted) return;
                if (list is null) { Unveil(h); return; }
                var fresh = list.Where(n => !known.Contains(n.Id)).ToList(); bool blind = views.Count == 0 && !last && !found; // aún se está pintando; entre un aviso y el siguiente también se queda vacía
                if (blind && i < 8) { await Task.Delay(20); continue; }
                if (blind || views.Any(v => v.WindowsOnly)) Unveil(h); else if (found && shown && views.Count > 0) Veil(h);
                foreach (var n in list) if (views.Count > 0 && Find(views, n) is not null) seen.Add(n.Id);
                foreach (var n in fresh) { known.Add(n.Id); found = true; var v = Find(views, n); if (!blind && v?.WindowsOnly != true) arrived?.Invoke(n, v?.Buttons ?? []); }
                if (!found && i >= 8) Unveil(h); // se ha actualizado un aviso que ya estaba: lo enseña Windows
                if (last) return;
                await Task.Delay(found ? 1200 : 40);
            }
        }
        catch (Exception ex) { Log.Error("Notificaciones", ex); Unveil(h); }
    }

    // ---------- Lo que hay en la ventana de Windows ----------

    /// <param name="WindowsOnly">Alarma, llamada o aviso en el que se escribe: NOVA no puede sustituirlo.</param>
    sealed record View(AutomationElement Element, string Name, bool WindowsOnly, string[] Buttons);

    static PropertyCondition Id(string id) => new(AutomationElement.AutomationIdProperty, id);
    static readonly Condition Toast = new OrCondition(Id("NormalToastView"), Id("PriorityToastView")), Input = new OrCondition(new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Edit), new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.ComboBox));

    static List<View> Views(nint h)
    {
        var all = new List<View>();
        try
        {
            foreach (AutomationElement e in AutomationElement.FromHandle(h).FindAll(TreeScope.Descendants, Toast))
                all.Add(new(e, e.Current.Name, e.Current.AutomationId == "PriorityToastView" || e.FindFirst(TreeScope.Descendants, Input) is not null, [.. e.FindAll(TreeScope.Descendants, Id("VerbButton")).Cast<AutomationElement>().Select(b => b.Current.Name)]));
        }
        catch (Exception ex) when (ex is ElementNotAvailableException or COMException or InvalidOperationException) { } // se cerró mientras se leía
        return all;
    }
    static View? Find(List<View> views, Notice n)
    {
        var same = views.Where(v => v.Name.Contains(n.Title) && (n.App.Length == 0 || v.Name.Contains(n.AppName))).ToList();
        return same.FirstOrDefault(v => v.Name.Contains(n.Text)) ?? same.FirstOrDefault();
    }

    /// <summary>Hace lo mismo que pulsar el aviso de Windows, o uno de sus botones. Solo se puede mientras Windows lo tiene en pantalla o en espera.</summary>
    public static Task<bool> PressAsync(Notice n, string? button)
    {
        if (!shown) return Task.FromResult(false);
        var limit = DateTime.Now.AddSeconds(seen.Contains(n.Id) ? 0 : 6);
        return Task.Run(() =>
        {
            try
            {
                // Windows enseña una ráfaga de una en una: se pasa a su historial lo que esté delante hasta llegar a la pulsada.
                AutomationElement? e; string front = ""; var since = DateTime.Now; bool waited = false;
                while (true)
                {
                    var views = Views(popup); if ((e = Find(views, n)?.Element) is not null) break;
                    if (DateTime.Now >= limit || views.Any(v => v.WindowsOnly)) return false;
                    waited = true; var name = views.FirstOrDefault()?.Name ?? ""; if (name != front) { front = name; since = DateTime.Now; }
                    // Recién aparecido, Windows no hace caso al botón: se le da un momento, y se insiste si sigue ahí.
                    if (name.Length > 0 && DateTime.Now - since > TimeSpan.FromMilliseconds(350)) { since = DateTime.Now; if (views[0].Element.FindFirst(TreeScope.Descendants, Id("DismissButton")) is { } next) Invoke(next); }
                    Thread.Sleep(60);
                }
                if (waited) Thread.Sleep(350);
                var target = button is null ? e : e.FindAll(TreeScope.Descendants, Id("VerbButton")).Cast<AutomationElement>().FirstOrDefault(b => b.Current.Name == button); if (target is null) return false;
                AllowSetForegroundWindow(-1); Invoke(target); return true;
            }
            catch (Exception ex) when (ex is ElementNotAvailableException or ElementNotEnabledException or COMException or InvalidOperationException) { Log.Info("Aviso ya cerrado: " + ex.GetType().Name); return false; }
        });
        static void Invoke(AutomationElement e) => ((InvokePattern)e.GetCurrentPattern(InvokePattern.Pattern)).Invoke();
    }

    // ---------- Historial: es el de Windows, NOVA no guarda ninguna copia ----------

    static readonly System.Collections.Concurrent.ConcurrentDictionary<uint, Notice?> read = [];
    /// <param name="quick">No vuelve a leer las que ya conoce: preguntar los datos de cada una es lo que más tarda.</param>
    /// <returns>De la más nueva a la más antigua; null si Windows no lo permite.</returns>
    public static Task<List<Notice>?> ReadAsync(bool quick = false) => Task.Run(async () =>
    {
        try
        {
            var l = UserNotificationListener.Current; if (l.GetAccessStatus() != UserNotificationListenerAccessStatus.Allowed) return null;
            if (!quick) read.Clear();
            return (List<Notice>?)[.. (await l.GetNotificationsAsync(NotificationKinds.Toast)).Select(n => read.GetOrAdd(n.Id, _ => Map(n))).OfType<Notice>().Where(Wanted).OrderByDescending(n => n.When)];
        }
        catch (Exception ex) { Log.Error("Leer notificaciones", ex); return null; }
    });

#if DEBUG // las pruebas solo miran las suyas, nunca las del usuario
    static bool Wanted(Notice n) => Environment.GetEnvironmentVariable("NOVA_ONLY_NOTICES") is not { } only || n.AppName == only;
#else
    static bool Wanted(Notice n) => true;
#endif

    static Notice? Map(UserNotification n)
    {
        try
        {
            var lines = n.Notification.Visual.GetBinding(KnownNotificationBindings.ToastGeneric)?.GetTextElements().Select(t => t.Text.Trim()).Where(t => t.Length > 0).ToList() ?? [];
            string app = "", name = ""; try { app = n.AppInfo.AppUserModelId; name = n.AppInfo.DisplayInfo.DisplayName; } catch (Exception ex) when (ex is COMException or NullReferenceException or NotImplementedException) { } // Windows no sabe de qué aplicación es
            return new(n.Id, app, name.Length > 0 ? name : "Windows", lines.FirstOrDefault() ?? "", string.Join("\n", lines.Skip(1)), n.CreationTime.LocalDateTime);
        }
        catch (Exception ex) when (ex is COMException or NullReferenceException) { return null; } // la aplicación ya no está
    }

    public static Task RemoveAsync(IEnumerable<uint> ids) => Task.Run(() =>
    {
        foreach (var id in ids) try { UserNotificationListener.Current.RemoveNotification(id); } catch (Exception ex) when (ex is COMException or ArgumentException) { } // ya no estaba
    });
}
