using System.Runtime.InteropServices;
using System.Text;

namespace Nova.App.Shell;

[StructLayout(LayoutKind.Sequential)]
public struct RECT { public int Left, Top, Right, Bottom; public readonly int Width => Right - Left; public readonly int Height => Bottom - Top; }
[StructLayout(LayoutKind.Sequential)]
public struct POINT { public int X, Y; }

static class Native
{
    public const int GWL_EXSTYLE = -20, GWLP_HWNDPARENT = -8;
    public const int WS_EX_TOOLWINDOW = 0x80, WS_EX_NOACTIVATE = 0x08000000, WS_EX_APPWINDOW = 0x40000;
    public const uint SWP_NOSIZE = 1, SWP_NOMOVE = 2, SWP_NOZORDER = 4, SWP_NOACTIVATE = 0x10, SWP_FRAMECHANGED = 0x20;
    public const int WM_COMMAND = 0x111, WM_HOTKEY = 0x312, WM_CLIPBOARDUPDATE = 0x31D, WM_WINDOWPOSCHANGING = 0x46, WM_DEVICECHANGE = 0x219, WM_DISPLAYCHANGE = 0x7E, WM_DPICHANGED = 0x2E0, WM_MOUSEACTIVATE = 0x21;

    public delegate bool EnumWindowsProc(nint hwnd, nint l);
    public delegate void WinEventProc(nint hook, uint ev, nint hwnd, int obj, int child, uint thread, uint time);

    [DllImport("user32.dll")] public static extern bool EnumWindows(EnumWindowsProc cb, nint l);
    [DllImport("user32.dll")] public static extern bool IsWindowVisible(nint h);
    [DllImport("user32.dll")] public static extern bool IsIconic(nint h);
    [DllImport("user32.dll")] public static extern bool ShowWindow(nint h, int cmd);
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(nint h);
    [DllImport("user32.dll")] public static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] public static extern bool GetWindowRect(nint h, out RECT r);
    [DllImport("user32.dll")] public static extern bool GetCursorPos(out POINT p);
    [DllImport("user32.dll")] public static extern nint WindowFromPoint(POINT p);
    [DllImport("user32.dll")] public static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(nint h, out uint pid);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetWindowTextLength(nint h);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(nint h, StringBuilder s, int n);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetClassName(nint h, StringBuilder s, int n);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern nint FindWindow(string? cls, string? title);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern nint FindWindowEx(nint parent, nint after, string? cls, string? title);
    [DllImport("user32.dll")] public static extern nint SendMessageTimeout(nint h, int msg, nint w, nint l, uint flags, uint ms, out nint result);
    [DllImport("user32.dll")] public static extern bool PostMessage(nint h, int msg, nint w, nint l);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int RegisterWindowMessage(string s);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] public static extern nint GetWindowLongPtr(nint h, int i);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] public static extern nint SetWindowLongPtr(nint h, int i, nint v);
    [DllImport("user32.dll")] public static extern bool SetWindowPos(nint h, nint after, int x, int y, int w, int hh, uint flags);
    [DllImport("user32.dll")] public static extern bool RegisterHotKey(nint h, int id, uint mods, uint vk);
    [DllImport("user32.dll")] public static extern bool UnregisterHotKey(nint h, int id);
    [DllImport("user32.dll")] public static extern bool AddClipboardFormatListener(nint h);
    [DllImport("user32.dll")] public static extern nint SetWinEventHook(uint min, uint max, nint mod, WinEventProc cb, uint pid, uint tid, uint flags);
    [DllImport("user32.dll")] public static extern bool DestroyIcon(nint h);
    [DllImport("user32.dll")] public static extern void keybd_event(byte vk, byte scan, uint flags, nint extra);
    [DllImport("user32.dll")] public static extern nint CreatePopupMenu();
    [DllImport("user32.dll")] public static extern bool DestroyMenu(nint m);
    [DllImport("user32.dll")] public static extern int TrackPopupMenuEx(nint m, uint flags, int x, int y, nint h, nint p);
    [DllImport("user32.dll")] public static extern bool LockWorkStation();
    [DllImport("dwmapi.dll")] public static extern int DwmSetWindowAttribute(nint h, int attr, ref int v, int size);
    [DllImport("dwmapi.dll")] public static extern int DwmGetWindowAttribute(nint h, int attr, out int v, int size);
    [DllImport("dwmapi.dll")] public static extern int DwmGetWindowAttribute(nint h, int attr, out RECT v, int size);
    [DllImport("gdi32.dll")] public static extern bool DeleteObject(nint h);
    [DllImport("kernel32.dll")] public static extern nint OpenProcess(uint access, bool inherit, uint pid);
    [DllImport("kernel32.dll")] public static extern bool CloseHandle(nint h);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] public static extern bool QueryFullProcessImageName(nint h, uint flags, StringBuilder s, ref int size);
    [DllImport("shell32.dll")] public static extern nint SHAppBarMessage(uint msg, ref APPBARDATA d);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] public static extern int SHEmptyRecycleBin(nint h, string? root, uint flags);

    [StructLayout(LayoutKind.Sequential)]
    public struct APPBARDATA { public int cbSize; public nint hWnd; public uint uCallbackMessage, uEdge; public RECT rc; public nint lParam; }

    /// <summary>Windows da la escala correcta cuando la ventana ya está en su monitor. Si ya lo está no se mueve: se vería saltar a la esquina.</summary>
    public static void MoveToMonitor(nint h, System.Drawing.Rectangle area)
    {
        if (!System.Windows.Forms.Screen.FromHandle(h).Bounds.Contains(area.Location)) SetWindowPos(h, 0, area.Left + 10, area.Top + 10, 0, 0, SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE);
    }

    /// <summary>Alt+F4 no destruye las piezas del escritorio (dock, widgets, menú): se quedarían sin volver hasta reiniciar NOVA.</summary>
    /// <param name="instead">Lo que hace en su lugar; null: nada.</param>
    public static void NoUserClose(System.Windows.Window w, Action? instead = null) => w.SourceInitialized += (_, _) =>
        System.Windows.Interop.HwndSource.FromHwnd(new System.Windows.Interop.WindowInteropHelper(w).Handle)!.AddHook((nint _, int msg, nint wp, nint _, ref bool handled) => { if (msg == 0x112 && (wp & 0xFFF0) == 0xF060) { handled = true; instead?.Invoke(); } return 0; }); // WM_SYSCOMMAND, SC_CLOSE

    /// <summary>Ventana abierta pero sin dibujar, para colocarla antes de que se vea.</summary>
    public static void Cloak(nint h, bool on) { int v = on ? 1 : 0; DwmSetWindowAttribute(h, 13, ref v, 4); }

    public static string Title(nint h) { var s = new StringBuilder(256); GetWindowText(h, s, 256); return s.ToString(); }
    /// <summary>Pulsa y suelta una combinación, por ejemplo Windows+N.</summary>
    public static void Press(params byte[] keys) { foreach (var k in keys) keybd_event(k, 0, 0, 0); foreach (var k in keys.Reverse()) keybd_event(k, 0, 2, 0); }
    public static string ClassName(nint h) { var s = new StringBuilder(128); GetClassName(h, s, 128); return s.ToString(); }

    public static string? ProcessPath(uint pid)
    {
        var p = OpenProcess(0x1000, false, pid); // PROCESS_QUERY_LIMITED_INFORMATION: funciona sin ser administrador
        if (p == 0) return null;
        try { var s = new StringBuilder(1024); int n = s.Capacity; return QueryFullProcessImageName(p, 0, s, ref n) ? s.ToString() : null; }
        finally { CloseHandle(p); }
    }

    public static void AddExStyle(nint h, int add, int remove = 0) => SetWindowLongPtr(h, GWL_EXSTYLE, (GetWindowLongPtr(h, GWL_EXSTYLE) | add) & ~remove);
}
