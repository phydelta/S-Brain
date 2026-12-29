using System.Text.RegularExpressions;
using SBrain.Mcp;
using SBrain.Service;

namespace SBrain.Vault.Tests;

/// <summary>Versión del sistema (DEP-045), común al servicio y al proceso MCP (DEP-037).</summary>
[TestClass]
public sealed class SystemVersionTests
{
    [TestMethod]
    public void Servicio_y_proceso_MCP_declaran_la_misma_version() =>
        Assert.AreEqual(ServiceVersion.System, AdapterVersion.System);

    [TestMethod]
    public void La_version_conserva_el_sufijo_preliminar_y_no_incluye_el_commit() =>
        Assert.IsTrue(Regex.IsMatch(ServiceVersion.System, @"\A\d+\.\d+\.\d+(-[0-9a-z.]+)?\z"), ServiceVersion.System);

    [TestMethod]
    public void La_imagen_y_el_Compose_de_referencia_declaran_la_version_del_sistema()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (folder is not null && !File.Exists(Path.Combine(folder.FullName, "SBrain.sln")))
        {
            folder = folder.Parent;
        }

        Assert.IsNotNull(folder, "No se encontró la raíz del repositorio.");
        StringAssert.Contains(File.ReadAllText(Path.Combine(folder.FullName, "Dockerfile")),
            $"org.opencontainers.image.version=\"{ServiceVersion.System}\"");
        StringAssert.Contains(File.ReadAllText(Path.Combine(folder.FullName, "deploy", "docker-compose.yml")),
            $"image: sbrain:{ServiceVersion.System}\n", "DEP-020: el Compose de referencia fija la versión.");
    }
}
