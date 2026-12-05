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
    public void MermaidWebIncluyeDocumentoDedicadoYSinCdn()
    {
        var root = FindRepository(AppContext.BaseDirectory);
        var render = Path.Combine(root, "src", "SBrain.Service", "wwwroot", "mermaid", "render.html");
        var script = Path.Combine(root, "src", "SBrain.Service", "wwwroot", "mermaid", "render.mjs");
        Assert.IsTrue(File.Exists(render));
        Assert.IsTrue(File.Exists(script));
        StringAssert.Contains(File.ReadAllText(render), "Content-Security-Policy");
        var source = File.ReadAllText(script);
        Assert.IsFalse(source.Contains("cdn.", StringComparison.OrdinalIgnoreCase));
        Assert.IsFalse(source.Contains("https://", StringComparison.OrdinalIgnoreCase));
    }

    [TestMethod]
    public void DemostracionDockerIncluyeComposeVaultYCredencialLocal()
    {
        var root = FindRepository(AppContext.BaseDirectory);
        Assert.IsTrue(File.Exists(Path.Combine(root, "Dockerfile")));
        Assert.IsTrue(File.Exists(Path.Combine(root, "compose.yaml")));
        Assert.IsTrue(File.Exists(Path.Combine(root, "docker", "docker-entrypoint.sh")));
        Assert.IsTrue(File.Exists(Path.Combine(root, "deploy", "docker-demo", "owner-password.txt")));
        Assert.IsTrue(File.Exists(Path.Combine(root, "deploy", "docker-demo", "vault", "demo", "vault.yaml")));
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
