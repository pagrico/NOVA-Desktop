using System.Text.RegularExpressions;
using Nova.Core.Quick;

namespace Nova.Core.Tools;

/// <param name="Factor">Cuántas unidades base son una de estas.</param>
/// <param name="Offset">Lo que se suma después de multiplicar; solo en temperaturas.</param>
public sealed record Unit(string Name, string Symbol, double Factor, string Words = "", double Offset = 0);

public sealed record UnitGroup(string Name, string Glyph, Unit[] Units);

public static partial class Units
{
    public static readonly UnitGroup[] All =
    [
        new("Longitud", "\uE9D2", [new("Kilómetros", "km", 1000), new("Metros", "m", 1), new("Centímetros", "cm", 0.01), new("Milímetros", "mm", 0.001), new("Millas", "mi", 1609.344), new("Yardas", "yd", 0.9144), new("Pies", "ft", 0.3048, "pie"), new("Pulgadas", "in", 0.0254, "\" inch"), new("Millas náuticas", "nmi", 1852)]),
        new("Peso", "\uE9F5", [new("Toneladas", "t", 1000), new("Kilogramos", "kg", 1, "kilo kilos"), new("Gramos", "g", 0.001), new("Miligramos", "mg", 1e-6), new("Libras", "lb", 0.45359237, "lbs"), new("Onzas", "oz", 0.028349523125), new("Arrobas", "@", 11.502)]),
        new("Temperatura", "\uE9CA", [new("Celsius", "°C", 1, "c grados centigrados", 273.15), new("Fahrenheit", "°F", 5.0 / 9, "f", 459.67 * 5 / 9), new("Kelvin", "K", 1)]),
        new("Datos", "\uEDA2", [new("Bytes", "B", 1), new("Kilobytes", "KB", 1024), new("Megabytes", "MB", 1048576, "megas"), new("Gigabytes", "GB", 1073741824, "gigas"), new("Terabytes", "TB", 1099511627776, "teras"), new("Megabits", "Mb", 125000, "mbit"), new("Gigabits", "Gb", 125000000, "gbit")]),
        new("Velocidad", "\uEC4A", [new("Kilómetros por hora", "km/h", 1 / 3.6, "kmh"), new("Metros por segundo", "m/s", 1), new("Millas por hora", "mph", 0.44704), new("Nudos", "kn", 1852 / 3600.0)]),
        new("Superficie", "\uE809", [new("Kilómetros cuadrados", "km²", 1e6, "km2"), new("Hectáreas", "ha", 10000), new("Metros cuadrados", "m²", 1, "m2"), new("Centímetros cuadrados", "cm²", 1e-4, "cm2"), new("Acres", "ac", 4046.8564224), new("Pies cuadrados", "ft²", 0.09290304, "ft2")]),
        new("Volumen", "\uE945", [new("Metros cúbicos", "m³", 1000, "m3"), new("Litros", "l", 1), new("Mililitros", "ml", 0.001), new("Galones (EE. UU.)", "gal", 3.785411784, "galon galones"), new("Pintas (EE. UU.)", "pt", 0.473176473, "pinta pintas"), new("Tazas (EE. UU.)", "cup", 0.2365882365, "taza tazas"), new("Onzas líquidas", "fl oz", 0.0295735295625, "floz")]),
        new("Tiempo", "\uE823", [new("Años", "a", 31557600, "ano anos"), new("Semanas", "sem", 604800), new("Días", "d", 86400), new("Horas", "h", 3600), new("Minutos", "min", 60), new("Segundos", "s", 1, "seg"), new("Milisegundos", "ms", 0.001)]),
        new("Energía", "\uE945", [new("Kilovatios hora", "kWh", 3.6e6), new("Kilocalorías", "kcal", 4184, "calorias"), new("Kilojulios", "kJ", 1000), new("Julios", "J", 1), new("BTU", "BTU", 1055.05585262)]),
        new("Presión", "\uE9D9", [new("Bares", "bar", 1e5), new("Atmósferas", "atm", 101325), new("Hectopascales", "hPa", 100, "mbar"), new("Pascales", "Pa", 1), new("PSI", "psi", 6894.757293168)]),
    ];

    public static double Convert(double value, Unit from, Unit to) => (value * from.Factor + from.Offset - to.Offset) / to.Factor;

    /// <summary>Sin ceros de relleno ni la cola que dejan los decimales binarios.</summary>
    public static string Show(double v) => Math.Abs(v) is > 0 and (< 1e-6 or >= 1e15) ? v.ToString("0.######e+0") : Math.Round(v, Math.Clamp(9 - (int)Math.Floor(Math.Log10(Math.Max(Math.Abs(v), 1e-6))), 0, 12)).ToString("#,0.############");

    /// <summary>«10 km en millas», «72 f a c», «3,5 gb to mb».</summary>
    public static (double Value, Unit From, Unit To, double Result)? Parse(string text)
    {
        if (Phrase().Match(text.Trim()) is not { Success: true } m || !Calculator.TryEvaluate(m.Groups[1].Value, out var value)) return null;
        foreach (var g in All) if (Find(g, m.Groups[2].Value) is { } from && Find(g, m.Groups[3].Value) is { } to) return (value, from, to, Convert(value, from, to));
        return null;
    }

    static Unit? Find(UnitGroup g, string word)
    {
        word = word.Trim(); if (g.Units.FirstOrDefault(u => u.Symbol == word) is { } exact) return exact; // «Mb» y «MB» no son lo mismo
        var f = Fuzzy.Fold(word); return g.Units.FirstOrDefault(u => Fuzzy.Fold(u.Symbol) == f || Fuzzy.Fold(u.Name) == f || Fuzzy.Fold(u.Name).TrimEnd('s') == f.TrimEnd('s') || u.Words.Split(' ').Contains(f));
    }

    [GeneratedRegex(@"^(-?[\d.,]+(?:\s*[-+*/]\s*[\d.,]+)*)\s*(\D.*?)\s+(?:en|a|to|in|=)\s+(\D.*)$", RegexOptions.IgnoreCase)] private static partial Regex Phrase();
}
