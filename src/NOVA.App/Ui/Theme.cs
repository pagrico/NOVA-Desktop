using System.Windows;
using System.Windows.Media;
using Nova.Core;

namespace Nova.App.Ui;

public sealed record Palette(string Name, string Accent, string Bg, string Panel, string Raised, string Hover, string Line, string Text, string Dim, bool Dark = true, bool Glass = false);

public static class Theme
{
    public static readonly Palette[] All =
    [
        new("Minimal Dark", "#7C8CFF", "#0E1014", "#15181E", "#1D2129", "#252A34", "#262B35", "#ECEEF4", "#8B93A5"),
        new("Minimal Light", "#4C5FE8", "#F4F5F8", "#FFFFFF", "#ECEEF3", "#E3E6EE", "#DDE0E8", "#171A21", "#687083", Dark: false),
        new("Modern Glass", "#8AB4FF", "#A612151C", "#C01A1E27", "#33FFFFFF", "#2EFFFFFF", "#2AFFFFFF", "#F4F6FB", "#B4BDCE", Glass: true),
        new("Midnight", "#5B8CFF", "#05070D", "#0A0E18", "#111828", "#18213A", "#172036", "#E6ECFA", "#7584A6"),
        new("Architecture", "#D98A5B", "#1A1917", "#22201E", "#2D2A27", "#383430", "#38342F", "#F0EBE3", "#A09688"),
        new("Cyber", "#00E5D4", "#0A0713", "#120D20", "#1D1533", "#2A1F4A", "#30235A", "#F0EAFF", "#9384BD"),
        new("Productivity", "#5CC98B", "#101513", "#171D1A", "#1F2723", "#28322D", "#28322D", "#E9F1EC", "#869A8F"),
        new("Custom", "#7C8CFF", "", "", "", "", "", "", ""),
    ];

    public static Palette Current { get; private set; } = All[0];
    public static event Action? Changed;

    public static Color Parse(string hex, string fallback = "#7C8CFF")
    {
        try { return (Color)ColorConverter.ConvertFromString(hex); }
        catch (FormatException) { return (Color)ColorConverter.ConvertFromString(fallback); }
    }

    static double Luma(Color c) => (0.299 * c.R + 0.587 * c.G + 0.114 * c.B) / 255;
    static Color Mix(Color a, Color b, double t) => Color.FromRgb((byte)(a.R + (b.R - a.R) * t), (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));

    static Palette Custom(string background, string accent)
    {
        var bg = Parse(background, "#14161C"); bg.A = 255;
        bool dark = Luma(bg) < 0.5;
        var ink = dark ? Colors.White : Colors.Black;
        string S(double t) => Mix(bg, ink, t).ToString();
        return new("Custom", accent, bg.ToString(), S(0.03), S(0.07), S(0.12), S(0.11), S(0.93), S(0.55), dark);
    }

    public static void Apply(Look look)
    {
        var p = look.Theme == "Custom" ? Custom(look.CustomBackground, look.Accent) : All.FirstOrDefault(t => t.Name == look.Theme) ?? All[0];
        Current = p;
        var r = Application.Current.Resources;
        void Set(string key, Color c) { var b = new SolidColorBrush(c); b.Freeze(); r[key] = b; }
        Set("Bg", Parse(p.Bg)); Set("Panel", Parse(p.Panel)); Set("Raised", Parse(p.Raised)); Set("Hover", Parse(p.Hover)); Set("Line", Parse(p.Line)); Set("Text", Parse(p.Text)); Set("Dim", Parse(p.Dim));
        var accent = Parse(look.Accent, p.Accent); accent.A = 255;
        Set("Accent", accent);
        Set("OnAccent", Luma(accent) > 0.55 ? Color.FromRgb(16, 18, 24) : Colors.White);
        Set("AccentSoft", Color.FromArgb(56, accent.R, accent.G, accent.B));
        var glass = Parse(p.Panel); glass.A = (byte)(255 * Math.Clamp(look.WidgetOpacity, 0.05, 1)); Set("Glass", glass);
        var dock = glass; dock.A = (byte)(255 * Math.Clamp(look.Dock.Opacity, 0.05, 1)); Set("DockGlass", dock);
        Set("GlassLine", p.Dark ? Color.FromArgb(38, 255, 255, 255) : Color.FromArgb(28, 0, 0, 0));
        // Los menús flotan sobre cualquier fondo: en los temas de cristal necesitan más cuerpo para leerse.
        if (p.Glass) Set("Panel", Color.FromArgb(0xF2, 0x1A, 0x1E, 0x27));
        // Los avisos heredan los colores de quien los muestra, y un widget sin fondo cambia los suyos: llevan claves propias.
        r["Tip"] = r["Panel"]; r["TipText"] = r["Text"]; r["TipLine"] = r["Line"];
        r["Radius"] = new CornerRadius(look.CornerRadius);
        r["RadiusS"] = new CornerRadius(Math.Min(9, look.CornerRadius * 0.6));
        Changed?.Invoke();
    }
}
