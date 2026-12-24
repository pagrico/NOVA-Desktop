using System.Globalization;
using System.Text.RegularExpressions;

namespace Nova.Core;

public enum ClipKind { Text, Link, Color, Image, Files }

/// <summary>Algo que se ha copiado.</summary>
public sealed class Clip
{
    /// <summary>El texto; en imágenes y archivos, una descripción.</summary>
    public string Text { get; set; } = "";
    /// <summary>El mismo texto con su formato, tal como lo dio el programa de origen.</summary>
    public string? Html { get; set; }
    public string? Rtf { get; set; }
    /// <summary>En PNG: una captura 4K sin comprimir ocupa 33 MB.</summary>
    public byte[]? Image { get; set; }
    public string[]? Files { get; set; }
    public DateTime When { get; set; }
    /// <summary>Programa del que se copió.</summary>
    public string Source { get; set; } = "";
    public bool Pinned { get; set; }
    /// <summary>Categoría del usuario; vacío: ninguna.</summary>
    public string Group { get; set; } = "";

    [System.Text.Json.Serialization.JsonIgnore] public ClipKind Kind => Image is not null ? ClipKind.Image : Files is not null ? ClipKind.Files : ClipText.KindOf(Text);
    /// <summary>Lo fijado y lo que tiene categoría no caduca ni se borra solo.</summary>
    [System.Text.Json.Serialization.JsonIgnore] public bool Kept => Pinned || Group.Length > 0;
    public bool Same(Clip o) => Image is not null || o.Image is not null ? Image is not null && o.Image is not null && Image.AsSpan().SequenceEqual(o.Image) : Files is not null || o.Files is not null ? Files is not null && o.Files is not null && Files.SequenceEqual(o.Files) : Text == o.Text;
}

public enum ClipSave { Nothing, Kept, All }

public sealed class ClipSettings
{
    public string Hotkey { get; set; } = "Win+Alt+V";
    public bool Texts { get; set; } = true;
    public bool Images { get; set; } = true;
    public bool Files { get; set; } = true;
    public int Max { get; set; } = 60;
    /// <summary>Horas que se conserva lo que no está fijado; 0: mientras NOVA siga abierto.</summary>
    public int Hours { get; set; }
    public ClipSave Save { get; set; }
    /// <summary>No guardar tarjetas, cuentas bancarias ni claves.</summary>
    public bool SkipSensitive { get; set; } = true;
    public List<string> Ignored { get; set; } = [];
    public List<string> Groups { get; set; } = [];

    /// <summary>Quita lo caducado y lo que pasa del límite. De más nuevo a más viejo.</summary>
    /// <returns>Si ha quitado algo.</returns>
    public bool Prune(List<Clip> clips, DateTime now)
    {
        int images = 0, count = 0; // las imágenes pesan: solo las ocho últimas
        return clips.RemoveAll(c => !c.Kept && (Hours > 0 && now - c.When > TimeSpan.FromHours(Hours) || c.Image is not null && ++images > 8 || ++count > Max)) > 0;
    }
}

public static partial class ClipText
{
    public static ClipKind KindOf(string text)
    {
        var t = text.Trim(); if (t.Length is 0 or > 2000 || t.Contains('\n')) return ClipKind.Text;
        if (ColorOf(t) is not null) return ClipKind.Color;
        return !t.Contains(' ') && (t.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || t.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) && Uri.TryCreate(t, UriKind.Absolute, out _) ? ClipKind.Link : ClipKind.Text;
    }

    /// <summary>«#7C8CFF», «#fff» o «rgb(124, 140, 255)»; null si no es un color.</summary>
    public static (byte R, byte G, byte B)? ColorOf(string text)
    {
        var t = text.Trim();
        if (Hex().IsMatch(t))
        {
            var h = t[1..]; if (h.Length == 3) h = string.Concat(h.Select(c => $"{c}{c}")); byte At(int i) => byte.Parse(h.AsSpan(i, 2), NumberStyles.HexNumber);
            return (At(0), At(2), At(4));
        }
        if (Rgb().Match(t) is { Success: true } m && byte.TryParse(m.Groups[1].Value, out var r) && byte.TryParse(m.Groups[2].Value, out var g) && byte.TryParse(m.Groups[3].Value, out var b)) return (r, g, b);
        return null;
    }

    /// <summary>Si parece una tarjeta, una cuenta bancaria o una clave. Mejor no guardar algo inofensivo que guardar una clave.</summary>
    public static bool IsSensitive(string text)
    {
        if (text.Length > 20_000) return false;
        if (text.Contains("PRIVATE KEY-----") || Secret().IsMatch(text)) return true;
        foreach (Match m in Digits().Matches(text)) { var d = string.Concat(m.Value.Where(char.IsAsciiDigit)); if (d.Length is >= 13 and <= 19 && Luhn(d)) return true; }
        foreach (Match m in Iban().Matches(text)) if (IsIban(m.Value)) return true;
        return false;
    }

    static bool Luhn(string d)
    {
        if (d.Distinct().Count() == 1) return false; // «0000 0000 0000 0000» cumple la cuenta, pero no es de nadie
        int sum = 0; for (int i = 0; i < d.Length; i++) { int v = d[^(i + 1)] - '0'; if (i % 2 == 1 && (v *= 2) > 9) v -= 9; sum += v; }
        return sum % 10 == 0;
    }

    static bool IsIban(string text)
    {
        var t = text.Replace(" ", "").ToUpperInvariant(); if (t.Length is < 15 or > 34) return false;
        int rest = 0; foreach (var c in t[4..] + t[..4]) rest = char.IsAsciiDigit(c) ? (rest * 10 + c - '0') % 97 : (rest * 100 + c - 'A' + 10) % 97;
        return rest == 1;
    }

    [GeneratedRegex(@"^#([0-9a-fA-F]{3}|[0-9a-fA-F]{6}|[0-9a-fA-F]{8})$")] private static partial Regex Hex();
    [GeneratedRegex(@"^rgba?\(\s*(\d{1,3})\s*[, ]\s*(\d{1,3})\s*[, ]\s*(\d{1,3})\s*([,/][^)]*)?\)$")] private static partial Regex Rgb();
    [GeneratedRegex(@"(?<![\d.,-])\d(?:[ -]?\d){12,18}(?![\d.,-]*\d)")] private static partial Regex Digits();
    [GeneratedRegex(@"\b[A-Za-z]{2}\d{2}(?: ?[A-Za-z0-9]{4}){2,7}(?: ?[A-Za-z0-9]{1,3})?\b")] private static partial Regex Iban();
    [GeneratedRegex(@"\b(gh[pousr]_[A-Za-z0-9]{30,}|github_pat_\w{30,}|sk-[A-Za-z0-9_-]{20,}|AKIA[0-9A-Z]{16}|AIza[\w-]{30,}|xox[abprs]-[\w-]{10,}|eyJ[\w-]{10,}\.eyJ[\w-]{10,}\.[\w-]{10,})")] private static partial Regex Secret();
}
