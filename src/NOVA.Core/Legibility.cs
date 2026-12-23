namespace Nova.Core;

/// <summary>Color del texto de un widget sin fondo. Auto mira el fondo de escritorio que tiene debajo.</summary>
public enum TextInk { Auto, Light, Dark }
public enum TextGlow { Soft, None, Strong }

/// <summary>Contraste entre el texto y el fondo de escritorio, según WCAG.</summary>
public static class Legibility
{
    public static double Luminance(byte r, byte g, byte b)
    {
        static double L(byte v) { double c = v / 255.0; return c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4); }
        return 0.2126 * L(r) + 0.7152 * L(g) + 0.0722 * L(b);
    }
    public static double Contrast(double a, double b) => (Math.Max(a, b) + 0.05) / (Math.Min(a, b) + 0.05);

    /// <summary>Texto claro mientras se lea (3:1, el mínimo para texto grande); con más luz detrás, oscuro.</summary>
    public static bool LightText(double background) => Contrast(1, background) >= 3;

    /// <summary>Qué parte de la imagen queda bajo una zona de la pantalla, con el fondo ajustado a «Rellenar». Entre 0 y 1.</summary>
    public static (double Left, double Top, double Right, double Bottom) Under(double imageW, double imageH, double screenW, double screenH, double x, double y, double w, double h)
    {
        double k = Math.Max(screenW / imageW, screenH / imageH), wide = imageW * k, high = imageH * k, dx = (wide - screenW) / 2, dy = (high - screenH) / 2;
        double X(double v) => Math.Clamp((v + dx) / wide, 0, 1); double Y(double v) => Math.Clamp((v + dy) / high, 0, 1);
        return (X(x), Y(y), X(x + w), Y(y + h));
    }
}
