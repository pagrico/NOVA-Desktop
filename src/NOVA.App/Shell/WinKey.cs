using System.Runtime.InteropServices;
using Nova.Core;

namespace Nova.App.Shell;

enum WinAction { Pass, Swallow, Menu, Center }

/// <summary>Decide qué hacer con cada pulsación. Solo «Windows» suelta y Windows+A son de NOVA; el resto de combinaciones sigue igual.</summary>
sealed class WinKeyState
{
    const int A = 0x41;
    bool held, alone, masked; uint last;

    public WinAction OnKey(int vk, bool down, uint time, bool otherModifiers = false)
    {
        if (vk is 0x5B or 0x5C)
        {
            if (!down) { bool wasHeld = held; held = false; return wasHeld && alone ? WinAction.Menu : WinAction.Pass; }
            // Tras bloquear el equipo Windows no avisa de que se soltó: un hueco largo es una pulsación nueva.
            if (!held || time - last > 1000) { held = true; alone = !otherModifiers; masked = false; }
            last = time;
            return WinAction.Pass;
        }
        if (vk == A && masked && (held || !down)) { if (!down && !held) masked = false; return WinAction.Swallow; }
        if (!held || !down) return WinAction.Pass;
        if (vk == A && alone) { alone = false; masked = true; return WinAction.Center; }
        alone = false;
        return WinAction.Pass;
    }
}

/// <summary>Escucha la tecla Windows en un hilo propio, para que nada de la interfaz retrase el teclado. No guarda ni registra lo que se teclea.</summary>
static class WinKey
{
    [StructLayout(LayoutKind.Sequential)] struct KBDLL { public int vk, scan; public uint flags, time; public nint extra; }
    [StructLayout(LayoutKind.Sequential)] struct INPUT { public int type; public KEYBD ki; public long pad; }
    [StructLayout(LayoutKind.Sequential)] struct KEYBD { public ushort vk, scan; public uint flags, time; public nint extra; }
    [StructLayout(LayoutKind.Sequential)] struct MSG { public nint h; public uint msg; public nint w, l; public uint time; public POINT p; }
    delegate nint HookProc(int code, nint w, nint l);
    [DllImport("user32.dll", SetLastError = true)] static extern nint SetWindowsHookEx(int id, HookProc proc, nint module, uint thread);
    [DllImport("user32.dll")] static extern bool UnhookWindowsHookEx(nint h);
    [DllImport("user32.dll")] static extern nint CallNextHookEx(nint h, int code, nint w, nint l);
    [DllImport("user32.dll")] static extern int GetMessage(out MSG m, nint h, uint min, uint max);
    [DllImport("user32.dll")] static extern bool PostThreadMessage(uint thread, uint msg, nint w, nint l);
    [DllImport("user32.dll")] static extern uint SendInput(uint n, INPUT[] i, int size);
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int vk);
    [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern nint GetModuleHandle(string? name);

    const nint Mine = 0x4E4F5641; // «NOVA»: marca lo que inyecta la propia aplicación
    static uint thread; static HookProc? proc;

    public static void Start(Action<WinAction> pressed)
    {
        if (proc is not null) return;
        var state = new WinKeyState(); nint hook = 0;
        HookProc mine = proc = (code, w, l) =>
        {
            if (code < 0) return CallNextHookEx(hook, code, w, l);
            var k = Marshal.PtrToStructure<KBDLL>(l);
            if (k.extra == Mine || RemoteSession()) return CallNextHookEx(hook, code, w, l);
            bool Down(int vk) => (GetAsyncKeyState(vk) & 0x8000) != 0;
            var action = state.OnKey(k.vk, w is 0x100 or 0x104, k.time, k.vk is 0x5B or 0x5C && (Down(0x10) || Down(0x11) || Down(0x12)));
            if (action == WinAction.Pass) return CallNextHookEx(hook, code, w, l);
            // Una tecla sin función entre bajar y soltar evita que Windows abra su menú Inicio.
            if (action == WinAction.Menu) Send((0xE8, 0), (0xE8, 2), ((ushort)k.vk, 3)); else if (action == WinAction.Center) Send((0xE8, 0), (0xE8, 2));
            if (action is WinAction.Menu or WinAction.Center) pressed(action);
            return 1;
        };
        var t = new Thread(() =>
        {
            thread = GetCurrentThreadId();
            hook = SetWindowsHookEx(13, mine, GetModuleHandle(null), 0);
            if (hook == 0) { Log.Info($"Tecla Windows no disponible: {Marshal.GetLastWin32Error()}"); return; }
            while (GetMessage(out _, 0, 0, 0) > 0) { }
            UnhookWindowsHookEx(hook); GC.KeepAlive(mine);
        }) { IsBackground = true, Name = "NOVA tecla Windows", Priority = ThreadPriority.Highest };
        t.Start();
    }

    public static void Stop() { if (proc is null) return; PostThreadMessage(thread, 0x12, 0, 0); proc = null; }

    /// <summary>Windows solo deja pasar al frente a quien acaba de recibir o enviar una pulsación; la tecla sin función cumple ese papel.</summary>
    public static void BringToFront(nint window) { Send((0xE8, 0), (0xE8, 2)); Native.SetForegroundWindow(window); }

    /// <summary>En Escritorio remoto a pantalla completa la tecla pertenece al otro equipo.</summary>
    static bool RemoteSession() => Native.ClassName(Native.GetForegroundWindow()) == "TscShellContainerClass";

    static void Send(params (ushort Vk, uint Flags)[] keys) =>
        SendInput((uint)keys.Length, [.. keys.Select(k => new INPUT { type = 1, ki = new() { vk = k.Vk, flags = k.Flags, extra = Mine } })], Marshal.SizeOf<INPUT>());
}
