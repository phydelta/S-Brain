using System.Globalization;

namespace SBrain.Vault.Tests;

/// <summary>
/// Fija para todas las pruebas la cultura por defecto del servicio (<c>es</c>, <c>UseRequestLocalization</c> en
/// <c>Program.cs</c>). Los textos internos de Ph4Blazor están en inglés salvo con cultura española: sin esto, las pruebas
/// dependerían del idioma de la máquina.
/// </summary>
[TestClass]
public static class TestCulture
{
    [AssemblyInitialize]
    public static void Fijar(TestContext _)
    {
        var cultura = CultureInfo.GetCultureInfo("es");
        CultureInfo.DefaultThreadCurrentCulture = cultura;
        CultureInfo.DefaultThreadCurrentUICulture = cultura;
    }
}
