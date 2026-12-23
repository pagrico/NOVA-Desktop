using Nova.Core;
using Xunit;

namespace Nova.Tests;

public class WebLinkTests
{
    [Theory]
    [InlineData("youtube.com", "https://youtube.com")] [InlineData("  https://www.netflix.com/browse?a=1 ", "https://www.netflix.com/browse?a=1")] [InlineData("http://localhost:8096", "http://localhost:8096")]
    [InlineData("", null)] [InlineData("hola", null)] [InlineData("ver una serie", null)] [InlineData("file:///C:/Windows/notepad.exe", null)] [InlineData("javascript:alert(1)", null)] [InlineData("ms-settings://x.y", null)] [InlineData("https://usuario:clave@banco.es", null)]
    public void Solo_acepta_direcciones_web(string text, string? expected) => Assert.Equal(expected, WebLinks.Normalize(text));

    [Theory]
    [InlineData("https://play.hbomax.com/x", "HBO Max")] [InlineData("https://youtube.com/@canal", "YouTube")] [InlineData("https://music.youtube.com", "YouTube Music")] [InlineData("https://www.bbc.co.uk", "Bbc")] [InlineData("https://elpais.com", "Elpais")] [InlineData("http://192.168.1.5:8096", "192.168.1.5")]
    public void Pone_un_nombre_razonable(string url, string name) => Assert.Equal(name, WebLinks.NameOf(url));

    [Fact]
    public void Prefiere_el_logo_mas_grande_y_descarta_lo_que_no_sirve()
    {
        const string html = """<link rel="icon" sizes="32x32" href="/a.png"><link rel='apple-touch-icon' href='b.png?x=1&amp;y=2'><LINK REL=icon SIZES=512x512 HREF=//cdn.x.com/c.png><link rel="mask-icon" href="/m.svg"><link rel="icon" href="/d.svg"><link rel="icon" href="data:image/png;base64,AA"><link rel="stylesheet" href="/e.css"><link rel="icon" sizes="900x900" href="file:///C:/f.png">""";
        Assert.Equal(["https://cdn.x.com/c.png", "https://x.com/es/b.png?x=1&y=2", "https://x.com/a.png", "https://x.com/apple-touch-icon.png", "https://x.com/favicon.ico"], WebLinks.Icons(html, new("https://x.com/es/")));
    }

    [Fact] public void Las_incluidas_son_validas() => Assert.All(WebLinks.Presets, p => { Assert.Equal(p.Url, WebLinks.Normalize(p.Url)); Assert.Equal(p.Name, WebLinks.NameOf(p.Url)); });
}
