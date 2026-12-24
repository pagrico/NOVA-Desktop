using System.IO;
using System.Runtime.InteropServices;
using Nova.Core;

namespace Nova.App.Shell;

[ComImport, Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IShellItem
{
    [return: MarshalAs(UnmanagedType.Interface)] object BindToHandler(nint pbc, in Guid bhid, in Guid riid);
    IShellItem GetParent();
    [PreserveSig] int GetDisplayName(uint sigdn, [MarshalAs(UnmanagedType.LPWStr)] out string? name);
    uint GetAttributes(uint mask);
    int Compare(IShellItem other, uint hint);
}

[ComImport, Guid("947aab5f-0a5c-4c13-b4d6-4bf7836fc9f8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IFileOperation
{
    uint Advise(IFileOperationProgressSink sink);
    void Unadvise(uint cookie);
    void SetOperationFlags(uint flags);
    void SetProgressMessage([MarshalAs(UnmanagedType.LPWStr)] string s);
    void SetProgressDialog(nint dialog);
    void SetProperties(nint props);
    void SetOwnerWindow(nint hwnd);
    void ApplyPropertiesToItem(IShellItem item);
    void ApplyPropertiesToItems(nint items);
    void RenameItem(IShellItem item, [MarshalAs(UnmanagedType.LPWStr)] string name, IFileOperationProgressSink? sink);
    void RenameItems(nint items, [MarshalAs(UnmanagedType.LPWStr)] string name);
    void MoveItem(IShellItem item, IShellItem dest, [MarshalAs(UnmanagedType.LPWStr)] string? name, IFileOperationProgressSink? sink);
    void MoveItems(nint items, IShellItem dest);
    void CopyItem(IShellItem item, IShellItem dest, [MarshalAs(UnmanagedType.LPWStr)] string? name, IFileOperationProgressSink? sink);
    void CopyItems(nint items, IShellItem dest);
    void DeleteItem(IShellItem item, IFileOperationProgressSink? sink);
    void DeleteItems(nint items);
    void NewItem(IShellItem dest, uint attributes, [MarshalAs(UnmanagedType.LPWStr)] string name, [MarshalAs(UnmanagedType.LPWStr)] string? template, IFileOperationProgressSink? sink);
    [PreserveSig] int PerformOperations();
    [return: MarshalAs(UnmanagedType.Bool)] bool GetAnyOperationsAborted();
}

[ComImport, Guid("04b0f1a7-9490-44bc-96e1-4296a31252e2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IFileOperationProgressSink
{
    void StartOperations();
    void FinishOperations(int hr);
    void PreRenameItem(uint flags, IShellItem item, [MarshalAs(UnmanagedType.LPWStr)] string? name);
    void PostRenameItem(uint flags, IShellItem item, [MarshalAs(UnmanagedType.LPWStr)] string? name, int hr, IShellItem? created);
    void PreMoveItem(uint flags, IShellItem item, IShellItem dest, [MarshalAs(UnmanagedType.LPWStr)] string? name);
    void PostMoveItem(uint flags, IShellItem item, IShellItem dest, [MarshalAs(UnmanagedType.LPWStr)] string? name, int hr, IShellItem? created);
    void PreCopyItem(uint flags, IShellItem item, IShellItem dest, [MarshalAs(UnmanagedType.LPWStr)] string? name);
    void PostCopyItem(uint flags, IShellItem item, IShellItem dest, [MarshalAs(UnmanagedType.LPWStr)] string? name, int hr, IShellItem? created);
    void PreDeleteItem(uint flags, IShellItem item);
    void PostDeleteItem(uint flags, IShellItem item, int hr, IShellItem? created);
    void PreNewItem(uint flags, IShellItem dest, [MarshalAs(UnmanagedType.LPWStr)] string? name);
    void PostNewItem(uint flags, IShellItem dest, [MarshalAs(UnmanagedType.LPWStr)] string? name, [MarshalAs(UnmanagedType.LPWStr)] string? template, uint attributes, int hr, IShellItem? created);
    void UpdateProgress(uint total, uint done);
    void ResetTimer();
    void PauseTimer();
    void ResumeTimer();
}

/// <summary>
/// Copiar, mover y borrar con el motor de Windows (IFileOperation): progreso, velocidad, pausa, conflictos, permisos
/// de administrador puntuales y papelera ya resueltos. Cada operación va en su propio hilo; la interfaz nunca espera.
/// </summary>
static class ShellOps
{
    enum Kind { Copy, Move, Delete }
    sealed record UndoStep(Kind Kind, List<(string From, string To)> Items);
    static readonly Stack<UndoStep> UndoStack = new();

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
    static extern void SHCreateItemFromParsingName(string path, nint pbc, in Guid riid, [MarshalAs(UnmanagedType.Interface)] out IShellItem item);
    static IShellItem Item(string path) { SHCreateItemFromParsingName(path, 0, typeof(IShellItem).GUID, out var i); return i; }
    static string? PathOf(IShellItem? i) => i is not null && i.GetDisplayName(0x80058000, out var p) == 0 ? p : null;

    /// <summary>Nombre que muestra Windows: «WhatsApp» y no «WhatsApp.Root».</summary>
    public static string? DisplayName(string path)
    {
        try { return Item(path).GetDisplayName(0, out var n) == 0 ? n : null; }
        catch (Exception ex) when (ex is COMException or IOException or ArgumentException) { return null; }
    }

    const uint AllowUndo = 0x40, NoConfirmMkdir = 0x200, NoConfirmation = 0x10, RenameOnCollision = 8, WantNukeWarning = 0x4000, RecycleOnDelete = 0x80000;

    /// <summary>Rutas creadas en el destino (vacío si el usuario canceló todo).</summary>
    public static Task<List<string>> CopyAsync(IEnumerable<string> paths, string dest) => TransferAsync(Kind.Copy, paths, dest);
    public static Task<List<string>> MoveAsync(IEnumerable<string> paths, string dest) => TransferAsync(Kind.Move, paths, dest);

    static async Task<List<string>> TransferAsync(Kind kind, IEnumerable<string> paths, string dest)
    {
        var list = paths.ToList();
        bool sameFolder = list.All(p => string.Equals(Path.GetDirectoryName(p), Path.TrimEndingDirectorySeparator(dest), StringComparison.OrdinalIgnoreCase));
        if (kind == Kind.Move && sameFolder) return [];
        var done = await RunAsync(AllowUndo | NoConfirmMkdir | (sameFolder ? RenameOnCollision : 0), op =>
        {
            var target = Item(dest);
            foreach (var p in list) if (kind == Kind.Copy) op.CopyItem(Item(p), target, null, null); else op.MoveItem(Item(p), target, null, null);
        });
        Push(new(kind, done));
        return [.. done.Select(d => d.To)];
    }

    public static async Task DeleteAsync(IEnumerable<string> paths, bool permanent)
    {
        var list = paths.ToList();
        // Permanente: sin banderas, para que Windows pida siempre confirmación.
        var done = await RunAsync(permanent ? WantNukeWarning : AllowUndo | NoConfirmation | WantNukeWarning | RecycleOnDelete, op => { foreach (var p in list) op.DeleteItem(Item(p), null); });
        if (!permanent) Push(new(Kind.Delete, done));
    }

    public static async Task<string?> RenameAsync(string path, string name)
    {
        var done = await RunAsync(AllowUndo, op => op.RenameItem(Item(path), name, null));
        Push(new(Kind.Move, done));
        return done.Count > 0 ? done[0].To : null;
    }

    static void Push(UndoStep step) { if (step.Items.Count > 0) lock (UndoStack) UndoStack.Push(step); }
    public static void PushRename(IEnumerable<(string From, string To)> items) => Push(new(Kind.Move, [.. items]));

    /// <returns>Descripción de lo deshecho, o null si no había nada.</returns>
    public static async Task<string?> UndoAsync()
    {
        UndoStep? step;
        lock (UndoStack) if (!UndoStack.TryPop(out step)) return null;
        switch (step.Kind)
        {
            case Kind.Copy: await RunAsync(AllowUndo | NoConfirmation | RecycleOnDelete, op => { foreach (var i in step.Items.Where(i => Exists(i.To))) op.DeleteItem(Item(i.To), null); }); return $"Copia deshecha ({step.Items.Count})";
            case Kind.Move: await RunAsync(AllowUndo | NoConfirmMkdir, op => { foreach (var i in step.Items.Where(i => Exists(i.To))) op.MoveItem(Item(i.To), Item(Path.GetDirectoryName(i.From)!), Path.GetFileName(i.From), null); }); return $"Movimiento deshecho ({step.Items.Count})";
            default: var set = step.Items.Select(i => i.To).ToHashSet(StringComparer.OrdinalIgnoreCase); await RecycleBin.RestoreAsync(set.Contains); return $"Restaurado de la papelera ({step.Items.Count})";
        }
    }

    static bool Exists(string p) => File.Exists(p) || Directory.Exists(p);

    static Task<List<(string From, string To)>> RunAsync(uint flags, Action<IFileOperation> prepare) => Sta.Run(() =>
    {
        var op = (IFileOperation)Activator.CreateInstance(Type.GetTypeFromCLSID(new("3ad05575-8857-4850-9277-11b85bdb8e09"))!)!;
        var sink = new Sink();
        try
        {
            op.SetOperationFlags(flags);
            var cookie = op.Advise(sink);
            prepare(op);
            int hr = op.PerformOperations();
            op.Unadvise(cookie);
            // Cancelar o que el usuario omita un archivo no es un error: Windows ya se lo ha mostrado.
            if (hr < 0 && hr is not (unchecked((int)0x80270000) or unchecked((int)0x800704C7))) Log.Info($"IFileOperation 0x{hr:X8}");
            return sink.Done;
        }
        finally { Marshal.FinalReleaseComObject(op); }
    });

    [ComVisible(true)]
    sealed class Sink : IFileOperationProgressSink
    {
        public readonly List<(string From, string To)> Done = [];
        void Add(IShellItem item, IShellItem? created, int hr) { if (hr >= 0 && PathOf(item) is { } from && PathOf(created) is { } to) Done.Add((from, to)); }
        public void PostRenameItem(uint f, IShellItem i, string? n, int hr, IShellItem? c) => Add(i, c, hr);
        // Solo los elementos de primer nivel: Windows avisa también de cada archivo interior.
        public void PostMoveItem(uint f, IShellItem i, IShellItem d, string? n, int hr, IShellItem? c) => AddTop(i, c, hr);
        public void PostCopyItem(uint f, IShellItem i, IShellItem d, string? n, int hr, IShellItem? c) => AddTop(i, c, hr);
        public void PostDeleteItem(uint f, IShellItem i, int hr, IShellItem? c) => Add(i, c, hr);
        void AddTop(IShellItem i, IShellItem? c, int hr)
        {
            int before = Done.Count;
            Add(i, c, hr);
            if (Done.Count == before) return;
            var last = Done[^1];
            Done.RemoveAt(before);
            if (Done.Any(d => last.From.StartsWith(d.From + "\\", StringComparison.OrdinalIgnoreCase))) return;
            Done.RemoveAll(d => d.From.StartsWith(last.From + "\\", StringComparison.OrdinalIgnoreCase));
            Done.Add(last);
        }
        public void StartOperations() { }
        public void FinishOperations(int hr) { }
        public void PreRenameItem(uint f, IShellItem i, string? n) { }
        public void PreMoveItem(uint f, IShellItem i, IShellItem d, string? n) { }
        public void PreCopyItem(uint f, IShellItem i, IShellItem d, string? n) { }
        public void PreDeleteItem(uint f, IShellItem i) { }
        public void PreNewItem(uint f, IShellItem d, string? n) { }
        public void PostNewItem(uint f, IShellItem d, string? n, string? t, uint a, int hr, IShellItem? c) { }
        public void UpdateProgress(uint t, uint d) { }
        public void ResetTimer() { }
        public void PauseTimer() { }
        public void ResumeTimer() { }
    }
}

/// <summary>El shell de Windows exige hilos STA; así no se usa el de la interfaz.</summary>
static class Sta
{
    public static Task<T> Run<T>(Func<T> work)
    {
        var tcs = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        var t = new Thread(() => { try { tcs.SetResult(work()); } catch (Exception ex) { tcs.SetException(ex); } }) { IsBackground = true, Name = "NOVA shell" };
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
        return tcs.Task;
    }

    static readonly System.Collections.Concurrent.BlockingCollection<Action> queue = StartQueue();
    static System.Collections.Concurrent.BlockingCollection<Action> StartQueue()
    {
        var q = new System.Collections.Concurrent.BlockingCollection<Action>();
        var t = new Thread(() => { foreach (var work in q.GetConsumingEnumerable()) work(); }) { IsBackground = true, Name = "NOVA consultas al shell" };
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
        return q;
    }
    /// <summary>Para «Shell.Application» y similares: todas en un mismo hilo que no termina. Con uno por llamada, el que acababa se llevaba el objeto que otro estaba usando.</summary>
    public static Task<T> Ask<T>(Func<T> work)
    {
        var tcs = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        queue.Add(() => { try { tcs.SetResult(work()); } catch (Exception ex) { tcs.SetException(ex); } });
        return tcs.Task;
    }
}

public sealed record DeletedItem(string BinPath, string Name, string OriginalFolder, DateTime Deleted, long Size, bool IsFolder);

static class RecycleBin
{
    public static Task<List<DeletedItem>> ListAsync() => Sta.Ask(() =>
    {
        var result = new List<DeletedItem>();
        ForEach(i =>
        {
            DateTime when = i.ExtendedProperty("System.Recycle.DateDeleted") is DateTime d ? DateTime.SpecifyKind(d, DateTimeKind.Utc).ToLocalTime() : default;
            string path = i.Path;
            result.Add(new(path, i.Name, i.ExtendedProperty("System.Recycle.DeletedFrom") as string ?? "", when, Convert.ToInt64(i.ExtendedProperty("System.Size") ?? 0L), Directory.Exists(path)));
        });
        return result;
    });

    public static Task<int> RestoreAsync(Func<string, bool> which) => Sta.Ask(() =>
    {
        int n = 0;
        ForEach(i => { if (which((string)i.Path)) { i.InvokeVerb("undelete"); n++; } });
        return n;
    });

    /// <summary>El propio Windows pide confirmación antes de vaciarla.</summary>
    public static Task EmptyAsync() => Sta.Run(() => Native.SHEmptyRecycleBin(0, null, 0));

    static void ForEach(Action<dynamic> action)
    {
        dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application")!)!;
        dynamic items = shell.NameSpace(10).Items();
        var all = new List<dynamic>();
        foreach (var i in items) all.Add(i);
        foreach (var i in all) action(i);
    }
}
