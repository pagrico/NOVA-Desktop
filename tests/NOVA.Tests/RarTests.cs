using Nova.Core.Archives;

namespace Nova.Tests;

/// <summary>Muestras RAR5 reales: una sólida y otra con nombres cifrados (contraseña «clave»).</summary>
public class RarTests
{
    static string Fixture(string name) => Path.Combine(AppContext.BaseDirectory, "fixtures", name);

    [Theory, InlineData("comprimido.rar", null), InlineData("cifrado.rar", "clave")]
    public void Real_rar5_extracts(string name, string? password)
    {
        using var t = new TempDir();
        Assert.Equal(2, ArchiveService.List(Fixture(name), password).Count(i => !i.IsDirectory));
        var r = ArchiveService.Extract(Fixture(name), t["out"], password: password);
        Assert.Equal(2, r.Files); Assert.Empty(r.Damaged);
        Assert.Equal(5000, File.ReadAllLines(t[@"out\docs\numeros.txt"]).Length);
    }

    [Theory, InlineData(null), InlineData("mala")]
    public void Wrong_password_asks_for_one(string? password) => Assert.Throws<PasswordRequiredException>(() => ArchiveService.List(Fixture("cifrado.rar"), password));
}
