using System.Runtime.CompilerServices;
namespace Nova.Tests;
static class Setup
{
    /// <summary>Las pruebas nunca tocan la configuración real del usuario.</summary>
    [ModuleInitializer]
    internal static void UseTemporaryData() => Environment.SetEnvironmentVariable("NOVA_DATA", Directory.CreateTempSubdirectory("nova-data-").FullName);
}
