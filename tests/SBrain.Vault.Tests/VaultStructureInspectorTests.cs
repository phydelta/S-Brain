using SBrain.Vault;

namespace SBrain.Vault.Tests;

[TestClass]
public sealed class VaultStructureInspectorTests
{
    [TestMethod]
    [Description("VAULT-001 - estructura válida")]
    public void InspectValidStructure_ReturnsNoStructuralDiagnostics()
    {
        using var temp = new TemporaryRepository();
        var vault = temp.CreateValidVault("personal");

        var result = new VaultStructureInspector().Inspect(vault);

        Assert.AreEqual(1, result.Vaults.Count);
        Assert.AreEqual(0, result.Diagnostics.Count);
    }

    [TestMethod]
    [Description("VAULT-001 - index.md ausente")]
    public void InspectMissingIndex_ReturnsIndependentDiagnostic()
    {
        using var temp = new TemporaryRepository();
        var vault = temp.CreateValidVault("personal");
        File.Delete(Path.Combine(vault.FolderPath, "index.md"));

        var result = new VaultStructureInspector().Inspect(vault);

        var diagnostic = Assert.ContainsSingle(result.Diagnostics);
        AssertMissingRequiredFile(diagnostic, vault, "index.md");
    }

    [TestMethod]
    [Description("VAULT-001 - log.md ausente")]
    public void InspectMissingLog_ReturnsIndependentDiagnostic()
    {
        using var temp = new TemporaryRepository();
        var vault = temp.CreateValidVault("personal");
        File.Delete(Path.Combine(vault.FolderPath, "log.md"));

        var result = new VaultStructureInspector().Inspect(vault);

        var diagnostic = Assert.ContainsSingle(result.Diagnostics);
        AssertMissingRequiredFile(diagnostic, vault, "log.md");
    }

    [TestMethod]
    [Description("VAULT-001 - schema/AGENTS.md ausente")]
    public void InspectMissingSchemaAgents_ReturnsIndependentDiagnostic()
    {
        using var temp = new TemporaryRepository();
        var vault = temp.CreateValidVault("personal");
        File.Delete(Path.Combine(vault.FolderPath, "schema", "AGENTS.md"));

        var result = new VaultStructureInspector().Inspect(vault);

        var diagnostic = Assert.ContainsSingle(result.Diagnostics);
        AssertMissingRequiredFile(diagnostic, vault, "schema/AGENTS.md");
    }

    [TestMethod]
    [Description("VAULT-001 - directorios opcionales ausentes")]
    public void InspectWithoutWikiAndRaw_ReturnsNoDiagnostic()
    {
        using var temp = new TemporaryRepository();
        var vault = temp.CreateValidVault("personal");

        var result = new VaultStructureInspector().Inspect(vault);

        Assert.AreEqual(0, result.Diagnostics.Count);
    }

    [TestMethod]
    [Description("VAULT-002 - entrada raíz inesperada")]
    public void InspectUnexpectedRootEntry_ReturnsDiagnosticAndDoesNotInspectIt()
    {
        using var temp = new TemporaryRepository();
        var vault = temp.CreateValidVault("personal");
        var unexpectedPath = Path.Combine(vault.FolderPath, "notas.txt");
        File.WriteAllText(unexpectedPath, "no debe interpretarse");

        var result = new VaultStructureInspector().Inspect(vault);

        var diagnostic = Assert.ContainsSingle(result.Diagnostics);
        Assert.AreEqual(vault.RepositoryPath, diagnostic.Repository);
        Assert.AreEqual(vault.FolderPath, diagnostic.Folder);
        Assert.AreEqual("root", diagnostic.Field);
        Assert.AreEqual("notas.txt", diagnostic.Path);
        Assert.AreEqual("VAULT-002", diagnostic.Rule);
        Assert.AreEqual("unexpected-entry", diagnostic.Code);
    }

    [TestMethod]
    [Description("VAULT-001/VAULT-002 - mezcla válida e inválida")]
    public void InspectMixedVaults_PreservesValidAndInvalidResults()
    {
        using var temp = new TemporaryRepository();
        var valid = temp.CreateValidVault("alpha");
        var invalid = temp.CreateValidVault("bravo");
        File.Delete(Path.Combine(invalid.FolderPath, "log.md"));
        File.WriteAllText(Path.Combine(valid.FolderPath, "extra.md"), "extra");

        var result = new VaultStructureInspector().Inspect(
            new[] { valid, invalid });

        Assert.AreEqual(2, result.Vaults.Count);
        Assert.AreEqual(2, result.Diagnostics.Count);
        CollectionAssert.AreEqual(
            new[] { "VAULT-002", "VAULT-001" },
            result.Diagnostics.Select(diagnostic => diagnostic.Rule).ToArray());
    }

    [TestMethod]
    [Description("VAULT-001/VAULT-002 - resultados deterministas")]
    public void InspectRepeatedly_ReturnsSameDeterministicOrder()
    {
        using var temp = new TemporaryRepository();
        var bravo = temp.CreateValidVault("bravo");
        var alpha = temp.CreateValidVault("alpha");
        File.Delete(Path.Combine(bravo.FolderPath, "index.md"));
        File.WriteAllText(Path.Combine(alpha.FolderPath, "z.txt"), "extra");

        var inspector = new VaultStructureInspector();
        var first = inspector.Inspect(new[] { bravo, alpha });
        var second = inspector.Inspect(new[] { bravo, alpha });

        CollectionAssert.AreEqual(
            first.Vaults.Select(vault => vault.Name).ToArray(),
            second.Vaults.Select(vault => vault.Name).ToArray());
        CollectionAssert.AreEqual(
            first.Vaults.Select(vault => vault.Name).ToArray(),
            new[] { "alpha", "bravo" });
        CollectionAssert.AreEqual(
            first.Diagnostics.Select(diagnostic => diagnostic.Code).ToArray(),
            second.Diagnostics.Select(diagnostic => diagnostic.Code).ToArray());
    }

    private static void AssertMissingRequiredFile(
        VaultDiscoveryDiagnostic diagnostic,
        DiscoveredVault vault,
        string expectedPath)
    {
        Assert.AreEqual(vault.RepositoryPath, diagnostic.Repository);
        Assert.AreEqual(vault.FolderPath, diagnostic.Folder);
        Assert.AreEqual("structure", diagnostic.Field);
        Assert.AreEqual(expectedPath, diagnostic.Path);
        Assert.AreEqual("VAULT-001", diagnostic.Rule);
        Assert.AreEqual("required-file-missing", diagnostic.Code);
    }

    private sealed class TemporaryRepository : IDisposable
    {
        public string Path { get; } =
            System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"sbrain-{Guid.NewGuid():N}");

        public TemporaryRepository()
        {
            Directory.CreateDirectory(Path);
        }

        public DiscoveredVault CreateValidVault(string name)
        {
            var folder = System.IO.Path.Combine(Path, name);
            Directory.CreateDirectory(folder);
            File.WriteAllText(
                System.IO.Path.Combine(folder, "vault.yaml"),
                "version: 1\nlanguage: es\n");
            File.WriteAllText(System.IO.Path.Combine(folder, "index.md"), $"# Índice — {name}\n\n" +
                "> Generado por S-Brain a partir de las páginas de `wiki/`. No lo edites: se regenera con cada cambio.\n");
            File.WriteAllText(System.IO.Path.Combine(folder, "log.md"), $"# Registro — {name}\n\n" +
                "> Lo escribe S-Brain al confirmar cada operación. No lo edites.\n");
            Directory.CreateDirectory(System.IO.Path.Combine(folder, "schema"));
            File.WriteAllText(
                System.IO.Path.Combine(folder, "schema", "AGENTS.md"),
                "");

            return new DiscoveredVault(
                name,
                Path,
                folder,
                new VaultConfig(
                    Version: 1,
                    Language: "es",
                    Title: null,
                    Policy: null,
                    Lint: null));
        }

        public void Dispose()
        {
            if (Directory.Exists(Path))
            {
                Directory.Delete(Path, true);
            }
        }
    }
}
