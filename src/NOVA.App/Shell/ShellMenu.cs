using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using Nova.Core;

namespace Nova.App.Shell;

/// <summary>Menú contextual clásico de Windows, con las entradas de otros programas (Git, antivirus…).</summary>
static class ShellMenu
{
    [ComImport, Guid("000214E6-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IShellFolder
    {
        void ParseDisplayName(nint h, nint pbc, [MarshalAs(UnmanagedType.LPWStr)] string name, out uint eaten, out nint pidl, ref uint attrs);
        void EnumObjects(nint h, uint flags, out nint e);
        void BindToObject(nint pidl, nint pbc, in Guid riid, out nint o);
        void BindToStorage(nint pidl, nint pbc, in Guid riid, out nint o);
        [PreserveSig] int CompareIDs(nint l, nint a, nint b);
        void CreateViewObject(nint h, in Guid riid, out nint o);
        void GetAttributesOf(uint n, [MarshalAs(UnmanagedType.LPArray)] nint[] pidls, ref uint attrs);
        void GetUIObjectOf(nint h, uint n, [MarshalAs(UnmanagedType.LPArray)] nint[] pidls, in Guid riid, nint reserved, [MarshalAs(UnmanagedType.Interface)] out object o);
    }

    [ComImport, Guid("000214e4-0000-0000-c000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IContextMenu
    {
        [PreserveSig] int QueryContextMenu(nint menu, uint index, uint first, uint last, uint flags);
        [PreserveSig] int InvokeCommand(ref CMINVOKECOMMANDINFO info);
        [PreserveSig] int GetCommandString(nint id, uint flags, nint r, nint name, uint max);
    }

    [ComImport, Guid("bcfce0a0-ec17-11d0-8d10-00a0c90f2719"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IContextMenu3
    {
        [PreserveSig] int QueryContextMenu(nint menu, uint index, uint first, uint last, uint flags);
        [PreserveSig] int InvokeCommand(ref CMINVOKECOMMANDINFO info);
        [PreserveSig] int GetCommandString(nint id, uint flags, nint r, nint name, uint max);
        [PreserveSig] int HandleMenuMsg(uint msg, nint w, nint l);
        [PreserveSig] int HandleMenuMsg2(uint msg, nint w, nint l, out nint result);
    }

    [StructLayout(LayoutKind.Sequential)]
    struct CMINVOKECOMMANDINFO { public int cbSize; public uint fMask; public nint hwnd, lpVerb, lpParameters, lpDirectory; public int nShow; public uint dwHotKey; public nint hIcon; }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int SHParseDisplayName(string name, nint pbc, out nint pidl, uint sfgao, out uint attrs);
    [DllImport("shell32.dll")] static extern int SHBindToParent(nint pidl, in Guid riid, [MarshalAs(UnmanagedType.Interface)] out IShellFolder folder, out nint child);

    public static void Show(Window owner, IReadOnlyList<string> paths)
    {
        var hwnd = new WindowInteropHelper(owner).Handle;
        var pidls = new List<nint>(); var children = new List<nint>();
        IShellFolder? folder = null; nint menu = 0;
        try
        {
            foreach (var p in paths)
            {
                if (SHParseDisplayName(p, 0, out var pidl, 0, out _) != 0) continue;
                pidls.Add(pidl);
                if (SHBindToParent(pidl, typeof(IShellFolder).GUID, out var f, out var child) != 0) continue;
                folder ??= f; children.Add(child);
            }
            if (folder is null) return;
            folder.GetUIObjectOf(hwnd, (uint)children.Count, [.. children], typeof(IContextMenu).GUID, 0, out var o);
            var cm = (IContextMenu)o;
            menu = Native.CreatePopupMenu();
            cm.QueryContextMenu(menu, 0, 1, 0x7FFF, 0x4);
            // Los submenús «Enviar a» y «Abrir con» se rellenan con mensajes que hay que reenviar.
            var cm3 = o as IContextMenu3;
            nint Hook(nint h, int msg, nint w, nint l, ref bool handled)
            {
                if (cm3 is not null && msg is 0x117 or 0x2B or 0x2C or 0x120 && cm3 is not null && cm3.HandleMenuMsg2((uint)msg, w, l, out var r) == 0) { handled = true; return r; }
                return 0;
            }
            var source = HwndSource.FromHwnd(hwnd)!;
            source.AddHook(Hook);
            Native.GetCursorPos(out var pt);
            int cmd = Native.TrackPopupMenuEx(menu, 0x100, pt.X, pt.Y, hwnd, 0);
            source.RemoveHook(Hook);
            if (cmd <= 0) return;
            var info = new CMINVOKECOMMANDINFO { cbSize = Marshal.SizeOf<CMINVOKECOMMANDINFO>(), hwnd = hwnd, lpVerb = cmd - 1, nShow = 1 };
            cm.InvokeCommand(ref info);
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException) { Log.Error("Menú de Windows", ex); }
        finally
        {
            if (menu != 0) Native.DestroyMenu(menu);
            foreach (var p in pidls) Marshal.FreeCoTaskMem(p);
        }
    }
}
