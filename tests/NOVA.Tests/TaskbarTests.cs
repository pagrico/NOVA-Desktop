using Nova.App.Shell;

namespace Nova.Tests;

/// <summary>La tecla Windows es delicada: un error aquí dejaría sin Win+E, Win+L o con el teclado «pegado».</summary>
public class WinKeyTests
{
    const int Win = 0x5B, A = 0x41, E = 0x45;
    readonly WinKeyState keys = new();
    uint now = 1000;
    WinAction Down(int vk, bool modifiers = false) => keys.OnKey(vk, true, now += 30, modifiers);
    WinAction Up(int vk) => keys.OnKey(vk, false, now += 30);

    [Fact]
    public void Alone_opens_the_menu_even_if_held()
    {
        Assert.Equal(WinAction.Pass, Down(Win)); Assert.Equal(WinAction.Pass, Down(Win));
        Assert.Equal(WinAction.Menu, Up(Win));
        Down(Win); Assert.Equal(WinAction.Menu, Up(Win));
    }

    [Fact]
    public void Windows_n_is_ours_only_while_nova_shows_the_notices()
    {
        const int N = 0x4E;
        WinKeyState.TakesN = false; Down(Win); Assert.Equal(WinAction.Pass, Down(N)); Up(N); Assert.Equal(WinAction.Pass, Up(Win));
        WinKeyState.TakesN = true;
        try { Down(Win); Assert.Equal(WinAction.Notices, Down(N)); Assert.Equal(WinAction.Swallow, Down(N)); Assert.Equal(WinAction.Swallow, Up(N)); Assert.Equal(WinAction.Pass, Up(Win)); Assert.Equal(WinAction.Pass, Down(N)); }
        finally { WinKeyState.TakesN = false; }
    }

    [Fact]
    public void Windows_and_a_number_presses_a_dock_icon_and_can_be_repeated()
    {
        const int One = 0x31, Three = 0x33;
        WinKeyState.TakesDigits = false; Down(Win); Assert.Equal(WinAction.Pass, Down(One)); Up(One); Up(Win);
        WinKeyState.TakesDigits = true;
        try
        {
            Down(Win); Assert.Equal(WinAction.Slot, Down(One)); Assert.Equal(WinAction.Swallow, Down(One)); Assert.Equal(WinAction.Swallow, Up(One));
            Assert.Equal(WinAction.Slot, Down(One)); Up(One); Assert.Equal(WinAction.Slot + 2, Down(Three)); Up(Three);
            Assert.Equal(WinAction.Pass, Down(E)); Up(E); Assert.Equal(WinAction.Pass, Down(One)); Up(One); Assert.Equal(WinAction.Pass, Up(Win)); // ya es otra combinación, y al soltar no sale el menú
            Assert.Equal(WinAction.Pass, Down(One)); // sin Windows es un 1
        }
        finally { WinKeyState.TakesDigits = false; }
    }

    [Fact]
    public void Other_combinations_reach_windows_untouched()
    {
        Down(Win); Assert.Equal(WinAction.Pass, Down(E)); Assert.Equal(WinAction.Pass, Up(E)); Assert.Equal(WinAction.Pass, Up(Win));
        Assert.Equal(WinAction.Pass, Down(A)); Assert.Equal(WinAction.Pass, Up(A));
    }

    [Theory, InlineData(true), InlineData(false)]
    public void Win_A_opens_the_centre_and_never_types_an_a(bool letterFirst)
    {
        Down(Win); Assert.Equal(WinAction.Center, Down(A)); Assert.Equal(WinAction.Swallow, Down(A));
        if (letterFirst) { Assert.Equal(WinAction.Swallow, Up(A)); Assert.Equal(WinAction.Pass, Up(Win)); }
        else { Assert.Equal(WinAction.Pass, Up(Win)); Assert.Equal(WinAction.Swallow, Up(A)); }
        Assert.Equal(WinAction.Pass, Down(A));
    }

    [Fact]
    public void With_ctrl_or_shift_first_it_is_not_the_menu() { Down(Win, modifiers: true); Assert.Equal(WinAction.Pass, Up(Win)); }

    [Fact]
    public void After_locking_the_computer_the_next_press_works()
    {
        Down(Win); Down(0x4C); // Windows+L: al bloquear no llega el aviso de que se soltó
        now += 60_000;
        Down(Win); Assert.Equal(WinAction.Menu, Up(Win));
    }

    [Fact]
    public void Tray_paths_with_a_folder_id_are_resolved()
    {
        Assert.Equal(Path.Combine(Environment.SystemDirectory, "x.exe"), Tasks.Resolve(@"{1AC14E77-02E7-4E5D-B744-2EB1AE5198B7}\x.exe"), ignoreCase: true);
        Assert.Null(Tasks.Resolve(@"{no-es-un-id}\x.exe")); Assert.Equal(@"C:\a.exe", Tasks.Resolve(@"C:\a.exe"));
    }

    [Fact]
    public void Windows_itself_is_never_offered_nor_ended()
    {
        Assert.DoesNotContain(Tasks.Background(), a => a.Exe.EndsWith("explorer.exe", StringComparison.OrdinalIgnoreCase));
        Assert.False(Tasks.End("Explorador", Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe")));
    }
}

public class GuardTests
{
    [Fact]
    public void Startup_task_is_valid_with_any_path()
    {
        var x = System.Xml.Linq.XDocument.Parse(DesktopShell.StartupTask(@"C:\Tom & Jerry <1>\NOVA.exe", "S-1-5-21")); string V(string n) => x.Descendants().First(e => e.Name.LocalName == n).Value;
        Assert.Equal((@"C:\Tom & Jerry <1>\NOVA.exe", "--background", "PT0S", "LeastPrivilege"), (V("Command"), V("Arguments"), V("ExecutionTimeLimit"), V("RunLevel")));
        Assert.DoesNotContain(x.Descendants(), e => e.Name.LocalName == "Delay");
    }

    [Theory, InlineData(0, false), InlineData(1, false), InlineData(-1, false), InlineData(unchecked((int)0xC000013A), false), InlineData(unchecked((int)0xC0000005), true), InlineData(unchecked((int)0xE0434352), true)]
    public void Only_a_failure_reopens_nova(int code, bool reopen) => Assert.Equal(reopen, Taskbar.Crashed(code));
}

/// <summary>Confundir una ventana normal con una a pantalla completa hace desaparecer el dock.</summary>
public class FullscreenTests
{
    static readonly System.Drawing.Rectangle Screen = new(2560, 0, 2560, 1440);
    static bool Full(int x, int y, int w, int h, bool zoomed = false, bool framed = false) => WindowTracker.FillsScreen(new(x, y, w, h), Screen, zoomed, framed);

    [Fact]
    public void Only_what_really_covers_the_screen_counts()
    {
        Assert.True(Full(2560, 0, 2560, 1440)); // juego sin bordes, vídeo del navegador
        Assert.True(Full(2552, -31, 2576, 1479, framed: true)); // juego antiguo que esconde su título por arriba
        Assert.False(Full(2552, -8, 2576, 1456, zoomed: true)); // maximizada
        Assert.False(Full(2553, 0, 2574, 1447, framed: true)); // colocada a todo el monitor por una distribución de ventanas
        Assert.False(Full(0, 0, 2560, 1440)); // en el otro monitor
        Assert.False(Full(2560, 0, 2560, 1392));
    }
}
