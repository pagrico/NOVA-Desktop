using System.IO;
using System.Windows.Media.Imaging;
using Nova.App.Desktop;
using Xunit;

namespace Nova.Tests;

public class GifTests
{
    // 6x4, tres fotogramas: un punto rojo que avanza por la primera fila. En uno se borra el anterior; en el otro se queda.
    const string Clears = "R0lGODlhBgAEAIEAAAAAAP8AAAAAAAAAACH/C05FVFNDQVBFMi4wAwEAAAAh+QQJBQAAACwAAAAABgAEAAAIDAADABhIsKDBgwMDAgAh+QQJAAAAACwAAAAABgAEAIEAAAD/AAAAAAAAAAAIDQABBABAsKDBgwgBBAQAIfkECQwAAAAsAAAAAAYABACBAAAA/wAAAAAAAAAACA0AAQAIILCgwYMIAQQEADs=";
    const string Keeps = "R0lGODlhBgAEAIEAAAAAAP8AAAAAAAAAACH/C05FVFNDQVBFMi4wAwEAAAAh+QQFBQAAACwAAAAABgAEAAAIDAADABhIsKDBgwMDAgAh+QQFAAAAACwAAAAAAgABAIEAAAD/AAAAAAAAAAAIBQABBAgIACH5BAUMAAAALAEAAAACAAEAgQAAAP8AAAAAAAAAAAgFAAEECAgAOw==";

    [Theory, InlineData(Clears, "R..... .R.... ..R..."), InlineData(Keeps, "R..... RR.... RRR...")]
    public void Compone_cada_fotograma_como_un_navegador(string gif, string rows)
    {
        var frames = new GifBitmapDecoder(new MemoryStream(Convert.FromBase64String(gif)), BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad).Frames;
        var seen = new List<string>(); var lengths = new List<double>();
        foreach (var (px, length) in GifVideo.Compose(frames, 6, 4)) { seen.Add(string.Concat(Enumerable.Range(0, 6).Select(x => px[x * 4 + 3] == 0 ? '.' : px[x * 4 + 2] > 200 ? 'R' : '?'))); lengths.Add(length.TotalMilliseconds); }
        Assert.Equal(rows, string.Join(" ", seen));
        Assert.Equal([50, 100, 120], lengths); // sin pausa cuenta como 100 ms
    }
}
