using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Nova.App.Shell;

namespace Nova.App.Ui;

/// <summary>Entrada y salida de los paneles flotantes: aparecen subiendo un poco y se desvanecen al cerrar.</summary>
static class Reveal
{
    static readonly IEasingFunction Out = new CubicEase { EasingMode = EasingMode.EaseOut };
    static DoubleAnimation To(double from, double to, int ms) => new(from, to, TimeSpan.FromMilliseconds(ms)) { EasingFunction = Out };

    /// <summary>La ventana debe estar abierta y oculta con <see cref="Native.Cloak"/>.</summary>
    public static void Open(Window w, FrameworkElement plate, double slide)
    {
        var h = new WindowInteropHelper(w).Handle;
        if (App.Settings.Animations)
        {
            var scale = new ScaleTransform(); var move = new TranslateTransform();
            plate.RenderTransformOrigin = new(0.5, slide > 0 ? 1 : 0); plate.RenderTransform = new TransformGroup { Children = { scale, move } };
            // Se mueve como una imagen: si no, Windows reenfoca las letras poco a poco al parar y parece que tiemblan.
            plate.CacheMode = new BitmapCache(VisualTreeHelper.GetDpi(w).DpiScaleX) { SnapsToDevicePixels = true };
            var grow = To(0.965, 1, 260); grow.Completed += (_, _) => { if (plate.RenderTransform is TransformGroup g && g.Children[0] == scale) { plate.RenderTransform = null; plate.CacheMode = null; } }; scale.BeginAnimation(ScaleTransform.ScaleXProperty, grow); scale.BeginAnimation(ScaleTransform.ScaleYProperty, grow);
            move.BeginAnimation(TranslateTransform.YProperty, To(slide, 0, 260)); plate.BeginAnimation(UIElement.OpacityProperty, To(0, 1, 180));
        }
        else plate.BeginAnimation(UIElement.OpacityProperty, null);
        // Windows guarda la última imagen de la ventana: se destapa cuando ya hay un fotograma nuevo, o se vería la anterior un instante.
        int frames = 0;
        void Frame(object? s, EventArgs e) { if (++frames < 3) return; CompositionTarget.Rendering -= Frame; Native.Cloak(h, false); }
        CompositionTarget.Rendering += Frame;
    }

    /// <param name="stillClosing">false si se ha vuelto a abrir mientras se desvanecía.</param>
    public static void Close(Window w, FrameworkElement plate, Func<bool> stillClosing)
    {
        if (!App.Settings.Animations) { w.Hide(); return; }
        var fade = To(plate.Opacity, 0, 130); fade.Completed += (_, _) => { if (stillClosing()) w.Hide(); };
        plate.BeginAnimation(UIElement.OpacityProperty, fade);
    }
}
