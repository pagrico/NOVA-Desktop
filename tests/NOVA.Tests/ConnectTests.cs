using System.Net;
using Nova.Core;

namespace Nova.Tests;

public class ConnectTests
{
    [Fact]
    public void Solo_lo_de_la_red_se_pregunta_aparte()
    {
        Assert.True(NetPath.Slow(@"\\nas\fotos")); Assert.False(NetPath.Slow(Path.GetTempPath())); Assert.False(NetPath.Slow("shell:AppsFolder\\x")); Assert.False(NetPath.Slow("nova:start")); Assert.False(NetPath.Slow(""));
        Assert.True(NetPath.FolderExists(Path.GetTempPath()).IsCompleted); // lo local contesta al momento: los iconos no parpadean
    }

    [Theory, InlineData(@"nas\fotos", @"\\nas\fotos"), InlineData("smb://nas/fotos/2024/", @"\\nas\fotos\2024"), InlineData("192.168.1.5", @"\\192.168.1.5"), InlineData(@" \\NAS-1\Mis cosas ", @"\\NAS-1\Mis cosas"), InlineData(@"D:\Compartido\", @"D:\Compartido"), InlineData("ftp://nas/x", null), InlineData("", null), InlineData("..", null), InlineData(@"\\nas\..\x", null), InlineData("mi equipo raro", null), InlineData(@"nas\a|b", null)]
    public void Entiende_lo_que_se_escribe(string text, string? path) => Assert.Equal(path, NetPath.Normalize(text));

    [Fact]
    public void Distingue_equipo_de_carpeta() { Assert.True(NetPath.IsHost(@"\\nas")); Assert.False(NetPath.IsHost(@"\\nas\fotos")); Assert.False(NetPath.IsHost(@"C:\x")); Assert.Equal("nas", NetPath.Host(@"\\nas\fotos")); Assert.False(NetPath.IsNetwork(@"\\?\C:\x")); }

    [Fact]
    public void Solo_pregunta_a_la_red_propia()
    {
        string[] Of(string ip, int prefix) => [.. NetPath.Neighbours(IPAddress.Parse(ip), prefix).Select(a => a.ToString())]; var home = Of("192.168.1.77", 24); Assert.Equal((254, "192.168.1.1", "192.168.1.254"), (home.Length, home[0], home[^1]));
        var big = Of("10.20.30.40", 8); Assert.Equal((254, "10.20.30.1"), (big.Length, big[0])); Assert.Equal(["172.16.0.5", "172.16.0.6"], Of("172.16.0.6", 30)); Assert.Equal(1022, Of("192.168.3.9", 22).Length);
    }

    /// <summary>Con un hilo por llamada, el que terminaba se llevaba el objeto de Windows que otro estaba usando.</summary>
    [Fact]
    public async Task Preguntar_a_Windows_a_la_vez_no_falla() { for (int i = 0; i < 8; i++) await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => Nova.App.Connect.Storage.PortablesAsync())); }
}
