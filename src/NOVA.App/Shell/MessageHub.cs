using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using Nova.Core;

namespace Nova.App.Shell;

/// <summary>Ventana invisible que recibe los avisos de Windows: atajos globales, portapapeles, unidades y reinicio del Explorador.</summary>
sealed class MessageHub
{
    readonly HwndSource source = new(new HwndSourceParameters("NOVA") { Width = 0, Height = 0, WindowStyle = 0 });
    readonly Dictionary<int, Action> hotkeys = [];
    readonly int taskbarCreated = Native.RegisterWindowMessage("TaskbarCreated");
    readonly int shellHook = Native.RegisterWindowMessage("SHELLHOOK");
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool RegisterShellHookWindow(nint h);
    readonly Native.WinEventProc foregroundProc, moveProc; // referencia viva: si la recoge el GC, Windows llama a memoria liberada

    public event Action? ClipboardChanged, DrivesChanged, DisplayChanged, ExplorerRestarted, ForegroundChanged, WallpaperChanged;
    /// <summary>Una ventana pide atención (parpadeo en la barra de Windows).</summary>
    public event Action<nint>? Flashed;
    /// <summary>Se ha creado una ventana; puede que aún no se vea.</summary>
    public event Action<nint>? WindowOpened;
    /// <summary>El usuario empieza (true) o termina (false) de mover o cambiar de tamaño una ventana.</summary>
    public event Action<nint, bool>? WindowMoving;

    public MessageHub()
    {
        source.AddHook(Hook);
        Native.AddClipboardFormatListener(source.Handle);
        RegisterShellHookWindow(source.Handle);
        var dispatcher = Dispatcher.CurrentDispatcher;
        foregroundProc = (_, _, _, _, _, _, _) => dispatcher.BeginInvoke(DispatcherPriority.Background, () => ForegroundChanged?.Invoke());
        Native.SetWinEventHook(3, 3, 0, foregroundProc, 0, 0, 0);
        moveProc = (_, ev, h, _, _, _, _) => dispatcher.BeginInvoke(DispatcherPriority.Input, () => WindowMoving?.Invoke(h, ev == 0xA));
        Native.SetWinEventHook(0xA, 0xB, 0, moveProc, 0, 0, 0);
    }

    /// <returns>false si la combinación no es válida o ya la usa otro programa.</returns>
    public bool SetHotkey(int id, string combo, Action action)
    {
        Native.UnregisterHotKey(source.Handle, id); hotkeys.Remove(id);
        if (string.IsNullOrWhiteSpace(combo)) return true;
        if (!TryParse(combo, out var mods, out var vk) || !Native.RegisterHotKey(source.Handle, id, mods | 0x4000, vk)) { Log.Info($"Atajo no disponible: {combo}"); return false; }
        hotkeys[id] = action;
        return true;
    }

    public static bool TryParse(string combo, out uint mods, out uint vk)
    {
        mods = vk = 0;
        foreach (var part in combo.Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
            switch (part.ToLowerInvariant())
            {
                case "alt": mods |= 1; break;
                case "ctrl" or "control": mods |= 2; break;
                case "shift" or "mayús": mods |= 4; break;
                case "win": mods |= 8; break;
                case var k:
                    if (k.Length == 1 && char.IsDigit(k[0])) k = "D" + k;
                    if (!Enum.TryParse<Key>(k, true, out var key)) return false;
                    vk = (uint)KeyInterop.VirtualKeyFromKey(key); break;
            }
        return mods != 0 && vk != 0;
    }

    nint Hook(nint h, int msg, nint w, nint l, ref bool handled)
    {
        if (msg == Native.WM_HOTKEY && hotkeys.TryGetValue((int)w, out var a)) { handled = true; a(); }
        else if (msg == Native.WM_CLIPBOARDUPDATE) ClipboardChanged?.Invoke();
        else if (msg == Native.WM_DEVICECHANGE && w is 0x8000 or 0x8004) DrivesChanged?.Invoke();
        else if (msg == 0x1A && w == 0x14) WallpaperChanged?.Invoke(); // WM_SETTINGCHANGE, SPI_SETDESKWALLPAPER
        else if (msg is Native.WM_DISPLAYCHANGE or Native.WM_DPICHANGED) DisplayChanged?.Invoke();
        else if (msg == shellHook && w == 0x8006) Flashed?.Invoke(l);
        else if (msg == shellHook && w == 1) WindowOpened?.Invoke(l);
        else if (msg == taskbarCreated) ExplorerRestarted?.Invoke();
        return 0;
    }
}
