using ZXing;
using ZXing.Common;
using ZXing.QrCode.Internal;

namespace Nova.Core.Tools;

/// <summary>Crear y leer códigos QR (y leer también códigos de barras), con ZXing.</summary>
public static class QrCodes
{
    /// <summary>Más es imposible: el QR más grande admite 2.953 letras.</summary>
    public const int MaxText = 2900;

    /// <returns>Los cuadros, con el margen blanco que necesitan las cámaras; null si no cabe.</returns>
    public static bool[,]? Make(string text)
    {
        try
        {
            var hints = new Dictionary<EncodeHintType, object> { [EncodeHintType.CHARACTER_SET] = "UTF-8" }; var level = text.Length < 300 ? ErrorCorrectionLevel.M : ErrorCorrectionLevel.L;
            var m = Encoder.encode(text, level, hints).Matrix; const int margin = 4; var cells = new bool[m.Width + 2 * margin, m.Height + 2 * margin];
            for (int y = 0; y < m.Height; y++) for (int x = 0; x < m.Width; x++) cells[x + margin, y + margin] = m[x, y] == 1;
            return cells;
        }
        catch (WriterException) { return null; }
    }

    /// <summary>El texto con el que los móviles se conectan a una red.</summary>
    public static string Wifi(string name, string password, bool hidden)
    {
        static string E(string s) => string.Concat(s.Select(c => c is '\\' or ';' or ',' or ':' or '"' ? $"\\{c}" : $"{c}"));
        return $"WIFI:T:{(password.Length == 0 ? "nopass" : "WPA")};S:{E(name)};{(password.Length == 0 ? "" : $"P:{E(password)};")}{(hidden ? "H:true;" : "")};";
    }

    /// <param name="bgra">Imagen de 32 bits.</param>
    public static List<string> Read(byte[] bgra, int width, int height)
    {
        if (width < 21 || height < 21) return []; // el QR más pequeño tiene 21 cuadros de lado
        var source = new RGBLuminanceSource(bgra, width, height, RGBLuminanceSource.BitmapFormat.BGRA32);
        var hints = new Dictionary<DecodeHintType, object> { [DecodeHintType.TRY_HARDER] = true, [DecodeHintType.CHARACTER_SET] = "UTF-8", [DecodeHintType.ALSO_INVERTED] = true };
        foreach (LuminanceSource s in new LuminanceSource[] { source, source.invert() })
        {
            var many = new ZXing.Multi.QrCode.QRCodeMultiReader().decodeMultiple(new BinaryBitmap(new HybridBinarizer(s)), hints); if (many is { Length: > 0 }) return [.. many.Select(r => r.Text).Distinct()];
            if (new MultiFormatReader().decode(new BinaryBitmap(new HybridBinarizer(s)), hints) is { } one) return [one.Text];
        }
        return [];
    }
}
