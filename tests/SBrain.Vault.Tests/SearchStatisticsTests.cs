using System.Text;
using Microsoft.Data.Sqlite;
using SBrain.Service;
using SBrain.Vault;

namespace SBrain.Vault.Tests;

/// <summary>Issue #24, SRCH-027: búsquedas por vault y día en los últimos 30 días, sin el texto de las consultas.</summary>
[TestClass]
public sealed class SearchStatisticsTests
{
    [TestMethod]
    [Description("SRCH-027: la ventana son los últimos 30 días, hoy incluido, y los días que salen se borran")]
    public void Srch027_LaVentanaRotaYOlvidaLosDiasQueSalen()
    {
        var directorio = Directory.CreateTempSubdirectory("sbrain-estadisticas-");
        try
        {
            var reloj = new VaultInstallationTests.RelojManual();
            var fichero = Path.Combine(directorio.FullName, "estado.db");
            var estadisticas = new SearchStatistics(fichero, reloj);
            estadisticas.Record(["alfa", "beta"], empty: false);
            estadisticas.Record(["alfa"], empty: true);
            CollectionAssert.AreEqual(new[] { new SearchUsage("alfa", 2, 1), new SearchUsage("beta", 1, 0) }, estadisticas.Read().ToArray());

            reloj.Avanzar(TimeSpan.FromDays(29));
            estadisticas.Record(["beta"], empty: true);
            CollectionAssert.AreEqual(new[] { new SearchUsage("alfa", 2, 1), new SearchUsage("beta", 2, 1) },
                new SearchStatistics(fichero, reloj).Read().ToArray(), "El día 30 todavía cuenta, y se conserva al reabrir.");

            reloj.Avanzar(TimeSpan.FromDays(1));
            CollectionAssert.AreEqual(new[] { new SearchUsage("beta", 1, 1) }, estadisticas.Read().ToArray());
            Assert.AreEqual(3, Filas(fichero), "Leer no borra.");
            estadisticas.Record(["beta"], empty: false);
            Assert.AreEqual(2, Filas(fichero), "Solo quedan los dos días de beta que siguen en la ventana.");
        }
        finally
        {
            directorio.Delete(recursive: true);
        }
    }

    [TestMethod]
    [Description("SRCH-027: una búsqueda federada cuenta una vez en cada vault consultado; la consulta no queda en el estado")]
    public async Task Srch027_UnaBusquedaFederadaCuentaEnCadaVaultYNoGuardaElTexto()
    {
        using var mundo = ReadingWorld.CreateSynthetic();
        await using var servicio = await RunningInstallation.StartAsync(mundo);
        const string Ausente = "zanfonadesaparecida";
        var limite = DateTime.UtcNow.AddSeconds(30);
        while (servicio.Installation.Search(new("nota"), count: false).Error is not null && DateTime.UtcNow < limite)
        {
            await Task.Delay(100);
        }
        Assert.IsEmpty(servicio.Installation.SearchUsage(), "Una búsqueda que no es de una persona o un agente no cuenta.");

        Assert.IsNull(servicio.Installation.Search(new("nota")).Error);
        Assert.IsNull(servicio.Installation.Search(new(Ausente, Vaults: ["personal"])).Error);
        CollectionAssert.AreEqual(new[] { new SearchUsage("personal", 2, 1), new SearchUsage("vecino", 1, 0) },
            servicio.Installation.SearchUsage().ToArray());

        foreach (var fichero in Directory.EnumerateFiles(servicio.Options.DataDirectory, "*.db*"))
        {
            using var flujo = new FileStream(fichero, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var memoria = new MemoryStream();
            flujo.CopyTo(memoria);
            Assert.IsLessThan(0, memoria.ToArray().AsSpan().IndexOf(Encoding.UTF8.GetBytes(Ausente)), Path.GetFileName(fichero));
        }
    }

    private static long Filas(string fichero)
    {
        using var conexion = new SqliteConnection($"Data Source={fichero};Pooling=False");
        conexion.Open();
        using var orden = conexion.CreateCommand();
        orden.CommandText = "SELECT COUNT(*) FROM search_stats";
        return (long)orden.ExecuteScalar()!;
    }
}
