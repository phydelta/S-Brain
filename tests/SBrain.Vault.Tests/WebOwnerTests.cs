using SBrain.Service;

namespace SBrain.Vault.Tests;

[TestClass]
public sealed class WebOwnerTests
{
    [TestMethod]
    public void ContrasenaPropietarioUsaHashSaladoYCaducaLaSesionAnterior()
    {
        var directory = Directory.CreateTempSubdirectory("sbrain-owner-");
        try
        {
            using var state = new InstallationState(directory.FullName);
            Assert.IsFalse(state.HasOwnerPassword());
            state.SetOwnerPassword("clave-propietario-12", DateTimeOffset.UtcNow);
            Assert.IsTrue(state.HasOwnerPassword());
            Assert.AreEqual(1, state.PasswordEpoch());
            Assert.IsTrue(state.AuthenticateOwner("clave-propietario-12", "127.0.0.1", DateTimeOffset.UtcNow));
            Assert.IsFalse(state.AuthenticateOwner("incorrecta", "127.0.0.1", DateTimeOffset.UtcNow));

            state.SetOwnerPassword("otra-clave-propietario", DateTimeOffset.UtcNow);
            Assert.AreEqual(2, state.PasswordEpoch());
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [TestMethod]
    public void IntentosFallidosBloqueanDuranteQuinceMinutos()
    {
        var directory = Directory.CreateTempSubdirectory("sbrain-owner-limit-");
        try
        {
            using var state = new InstallationState(directory.FullName);
            state.SetOwnerPassword("clave-propietario-12", DateTimeOffset.UtcNow);
            var now = DateTimeOffset.UtcNow;
            for (var i = 0; i < 5; i++)
            {
                Assert.IsFalse(state.AuthenticateOwner("incorrecta", "192.0.2.10", now));
            }
            Assert.IsTrue(state.OwnerLoginBlocked("192.0.2.10", now));
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [TestMethod]
    public void AgenteEmiteRevocaYExpiraSinGuardarElToken()
    {
        var directory = Directory.CreateTempSubdirectory("sbrain-agent-");
        try
        {
            using var state = new InstallationState(directory.FullName);
            var token = state.IssueAgent("portatil", 30, DateTimeOffset.UtcNow);
            StringAssert.StartsWith(token, "sbk_");
            Assert.AreEqual("portatil", state.AuthenticateAgent(token, DateTimeOffset.UtcNow));
            Assert.IsTrue(state.RevokeAgent("portatil"));
            Assert.IsNull(state.AuthenticateAgent(token, DateTimeOffset.UtcNow));

            var connection = new Microsoft.Data.Sqlite.SqliteConnection(
                new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder
                { DataSource = state.Database, Pooling = false }.ToString());
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT COUNT(*) FROM api_agents WHERE CAST(hash AS TEXT) LIKE '%sbk_%';";
            Assert.AreEqual(0L, Convert.ToInt64(command.ExecuteScalar()));
            connection.Dispose();
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [TestMethod]
    public void CopiaDelEstadoEsVerificableYSeConservanSoloLasCorrectas()
    {
        var directory = Directory.CreateTempSubdirectory("sbrain-backup-");
        try
        {
            using var state = new InstallationState(directory.FullName);
            state.SetOwnerPassword("clave-propietario-12", DateTimeOffset.UtcNow);
            var backups = Path.Combine(directory.FullName, "backups");
            var first = state.CreateBackup(backups, new DateTimeOffset(2026, 12, 5, 3, 0, 0, TimeSpan.Zero), 2);
            var second = state.CreateBackup(backups, new DateTimeOffset(2026, 12, 5, 3, 1, 0, TimeSpan.Zero), 2);
            var third = state.CreateBackup(backups, new DateTimeOffset(2026, 12, 5, 3, 2, 0, TimeSpan.Zero), 2);

            Assert.IsFalse(File.Exists(first));
            Assert.IsTrue(File.Exists(second));
            Assert.IsTrue(File.Exists(third));
            Assert.AreEqual(2, Directory.GetFiles(backups, "state-*.sqlite3").Length);
            using var copy = new Microsoft.Data.Sqlite.SqliteConnection(
                new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder
                { DataSource = third, Pooling = false }.ToString());
            copy.Open();
            using var check = copy.CreateCommand();
            check.CommandText = "PRAGMA quick_check;";
            Assert.AreEqual("ok", check.ExecuteScalar());
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [TestMethod]
    [Description("Issue #42, DIAG-015 y ADR-0121: la web dibuja Mermaid con el componente de Ph4Blazor y ya no conserva el render propio en iframe ni su copia de Mermaid")]
    public void MermaidWebUsaElComponenteDelPaqueteYNoConservaElRenderPropio()
    {
        var root = FindRepository(AppContext.BaseDirectory);
        var wwwroot = Path.Combine(root, "src", "SBrain.Service", "wwwroot");
        foreach (var retirado in new[] { "host.js", "render.html", "render.mjs" })
        {
            Assert.IsFalse(File.Exists(Path.Combine(wwwroot, "mermaid", retirado)), $"wwwroot/mermaid/{retirado} está retirado (ADR-0121).");
        }
        Assert.IsFalse(Directory.Exists(Path.Combine(wwwroot, "mermaid")), "Ya no hay un wwwroot/mermaid propio.");
        var proyecto = File.ReadAllText(Path.Combine(root, "src", "SBrain.Service", "SBrain.Service.csproj"));
        Assert.Contains("Phydelta.Ph4Blazor.Integrations.Diagrams", proyecto);
        Assert.DoesNotContain("PrepareMermaidWebAssets", proyecto);
        Assert.IsTrue(File.Exists(Path.Combine(root, "src", "SBrain.Service", "Components", "DiagramBlock.razor")));
        Assert.IsFalse(File.Exists(Path.Combine(root, "src", "SBrain.Service", "Components", "MermaidDiagram.razor")));
        Assert.IsFalse(File.ReadAllText(Path.Combine(root, "src", "SBrain.Service", "Components", "DiagramBlock.razor")).Contains("cdn.", StringComparison.OrdinalIgnoreCase));
    }

    [TestMethod]
    public void DemostracionDockerIncluyeComposeVaultYCredencialLocal()
    {
        var root = FindRepository(AppContext.BaseDirectory);
        var dockerfile = File.ReadAllText(Path.Combine(root, "Dockerfile"));
        var compose = File.ReadAllText(Path.Combine(root, "compose.yaml"));
        var settings = File.ReadAllText(Path.Combine(root, "deploy", "docker-demo", "config", "settings.yaml"));
        Assert.IsTrue(File.Exists(Path.Combine(root, "docker", "demo-entrypoint.sh")));
        Assert.Contains("entrypoint: [\"sbrain-demo\"]", compose);
        Assert.Contains("ENTRYPOINT [\"dotnet\", \"/app/SBrain.Service.dll\"]", dockerfile, "La demostración solo se activa de forma expresa.");
        Assert.IsTrue(File.Exists(Path.Combine(root, "deploy", "docker-demo", "owner-password.txt")));
        Assert.IsTrue(File.Exists(Path.Combine(root, "deploy", "docker-demo", "vault", "demo", "vault.yaml")));
        Assert.Contains("USER 10001:10001", dockerfile);
        Assert.Contains("HEALTHCHECK", dockerfile);
        Assert.IsFalse(dockerfile.Contains("ASPNETCORE_Kestrel"));
        Assert.Contains("read_only: true", compose);
        Assert.Contains("no-new-privileges:true", compose);
        Assert.Contains("cap_drop:", compose);
        Assert.Contains("sbrain-backups:/backups", compose);
        Assert.Contains("allow_http: true", settings);
    }

    private static string FindRepository(string start)
    {
        var directory = new DirectoryInfo(start);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "SBrain.sln")))
            {
                return directory.FullName;
            }
            directory = directory.Parent;
        }
        throw new DirectoryNotFoundException("No se encontró la raíz de SBrain.");
    }
}
