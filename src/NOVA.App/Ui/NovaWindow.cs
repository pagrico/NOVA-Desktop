using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using Nova.App.Shell;

namespace Nova.App.Ui;

/// <summary>Ventana con barra de título propia, esquinas de Windows 11 y fondo acrílico en los temas de cristal.</summary>
public class NovaWindow : Window
{
    public static readonly DependencyProperty TitleContentProperty = DependencyProperty.Register(nameof(TitleContent), typeof(object), typeof(NovaWindow));
    public object? TitleContent { get => GetValue(TitleContentProperty); set => SetValue(TitleContentProperty, value); }

    /// <summary>Ventanas abiertas y con qué botón del dock van. Se consulta desde otros hilos.</summary>
    public static readonly System.Collections.Concurrent.ConcurrentDictionary<nint, string> Opened = new();
    /// <summary>Lo que no son Ajustes sale de NOVA Files: comparar, duplicados, ordenar…</summary>
    protected virtual string DockId => "nova:files";

    public NovaWindow()
    {
        SetResourceReference(StyleProperty, typeof(NovaWindow));
        Theme.Changed += Decorate;
        Closed += (_, _) => Theme.Changed -= Decorate;
        SourceInitialized += (_, _) => { var h = new WindowInteropHelper(this).Handle; Opened[h] = DockId; Closed += (_, _) => Opened.TryRemove(h, out _); HwndSource.FromHwnd(new WindowInteropHelper(this).Handle)!.CompositionTarget.BackgroundColor = Colors.Transparent; Decorate(); };
    }

    /// <summary>Ventana secundaria sencilla: título a la izquierda y Esc para cerrar.</summary>
    public NovaWindow(string title, double width, double height, Window? owner = null) : this()
    {
        Title = title; Width = width; Height = height;
        Owner = owner; WindowStartupLocation = owner is null ? WindowStartupLocation.CenterScreen : WindowStartupLocation.CenterOwner;
        TitleContent = new TextBlock { Text = title, FontWeight = FontWeights.SemiBold, Margin = new(20, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape && e.OriginalSource is not TextBox { Text.Length: > 0 }) Close(); };
    }

    public override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        if (Owner is not null) ((Button)GetTemplateChild("PART_Min")).Visibility = Visibility.Collapsed; // depende de otra ventana: no tiene sitio en el dock
        ((Button)GetTemplateChild("PART_Min")).Click += (_, _) => WindowState = WindowState.Minimized;
        ((Button)GetTemplateChild("PART_Max")).Click += (_, _) => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
        ((Button)GetTemplateChild("PART_Close")).Click += (_, _) => Close();
    }

    Rect before; WindowState stateBefore;
    public bool IsFullscreen { get; private set; }
    /// <summary>Todo el monitor en el que está, sin barra de título. El dock se aparta solo.</summary>
    public void SetFullscreen(bool on)
    {
        if (on == IsFullscreen) return; var title = (UIElement)GetTemplateChild("PART_Title"); var h = new WindowInteropHelper(this).Handle;
        if (on)
        {
            stateBefore = WindowState; before = RestoreBounds; var area = Displays.At(ScreenCenter(h)).Bounds; WindowState = WindowState.Normal; IsFullscreen = true; title.Visibility = Visibility.Collapsed; ResizeMode = ResizeMode.NoResize; int square = 1; Native.DwmSetWindowAttribute(h, 33, ref square, 4);
            Native.SetWindowPos(h, 0, area.Left, area.Top, area.Width, area.Height, Native.SWP_NOZORDER | Native.SWP_FRAMECHANGED);
        }
        else { IsFullscreen = false; title.Visibility = Visibility.Visible; ResizeMode = ResizeMode.CanResize; Decorate(); (Left, Top, Width, Height) = (before.Left, before.Top, before.Width, before.Height); WindowState = stateBefore; }
        FullscreenChanged?.Invoke();
    }
    public event Action? FullscreenChanged;
    static System.Drawing.Point ScreenCenter(nint h) { Native.GetWindowRect(h, out var r); return new((r.Left + r.Right) / 2, (r.Top + r.Bottom) / 2); }

    void Decorate()
    {
        var h = new WindowInteropHelper(this).Handle;
        if (h == 0) return;
        int dark = Theme.Current.Dark ? 1 : 0, round = 2, backdrop = Theme.Current.Glass ? 3 : 1;
        Native.DwmSetWindowAttribute(h, 20, ref dark, 4);
        Native.DwmSetWindowAttribute(h, 33, ref round, 4);
        Native.DwmSetWindowAttribute(h, 38, ref backdrop, 4); // Windows 10 lo ignora y queda el color del tema
    }
}
