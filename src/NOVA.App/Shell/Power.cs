using Nova.App.Files;
using Nova.App.Ui;

namespace Nova.App.Shell;

static class Power
{
    public static readonly (string Name, string Glyph, string Words, Action Run)[] All =
    [
        ("Bloquear", "\uE72E", "lock equipo sesion", () => Native.LockWorkStation()),
        ("Suspender", "\uE708", "dormir sleep", () => System.Windows.Forms.Application.SetSuspendState(System.Windows.Forms.PowerState.Suspend, false, false)),
        ("Cerrar sesión", "\uF3B1", "logout salir usuario", () => Ask("Cerrar sesión", "/l")),
        ("Reiniciar", "\uE777", "restart reboot equipo", () => Ask("Reiniciar", "/r /t 0")),
        ("Apagar", "\uE7E8", "shutdown equipo", () => Ask("Apagar", "/s /t 0")),
    ];

    static void Ask(string what, string args)
    {
        if (!Dialogs.Confirm(null, $"¿{what}?", "Guarda antes lo que tengas a medias.", what)) return;
        App.FlushSettings(); Launch.Open("shutdown.exe", args);
    }

    public static System.Windows.Controls.ContextMenu Menu() => Make.Menu([.. All.Select(p => Make.Item(p.Name, p.Run, p.Glyph))]);
}
