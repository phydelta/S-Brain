using SBrain.Vault;

namespace SBrain.Vault.Tests;

[TestClass]
public sealed class VaultDiscoveryTests
{
    [TestMethod]
    [Description("REPO-014/REPO-015 - carpeta válida")]
    public void DiscoverValidTopLevelVault_ReturnsTypedVault()
    {
        using var temp = new TemporaryRepository();
        temp.CreateMarker("personal");

        var result = new VaultDiscoverer().Discover(temp.Path);

        Assert.AreEqual(1, result.Vaults.Count);
        Assert.AreEqual("personal", result.Vaults[0].Name);
        Assert.AreEqual("es", result.Vaults[0].Config.Language);
        Assert.AreEqual(0, result.Diagnostics.Count);
    }

    [TestMethod]
    [Description("REPO-014 - carpeta sin marcador")]
    public void DiscoverFolderWithoutMarker_IgnoresIt()
    {
        using var temp = new TemporaryRepository();
        Directory.CreateDirectory(Path.Combine(temp.Path, "docs"));

        var result = new VaultDiscoverer().Discover(temp.Path);

        Assert.AreEqual(0, result.Vaults.Count);
        Assert.AreEqual(0, result.Diagnostics.Count);
    }

    [TestMethod]
    [Description("REPO-014 - raíz y niveles anidados excluidos")]
    public void DiscoverRootAndNestedMarkers_ExcludesThem()
    {
        using var temp = new TemporaryRepository();
        File.WriteAllText(
            Path.Combine(temp.Path, "vault.yaml"),
            "version: 1\nlanguage: es\n");
        Directory.CreateDirectory(Path.Combine(temp.Path, "group", "nested"));
        temp.CreateMarker(Path.Combine("group", "nested"));

        var result = new VaultDiscoverer().Discover(temp.Path);

        Assert.AreEqual(0, result.Vaults.Count);
        Assert.AreEqual(0, result.Diagnostics.Count);
    }

    [TestMethod]
    [Description("REPO-015/REPO-019 - nombre inválido")]
    public void DiscoverInvalidVaultName_ReturnsStructuredDiagnostic()
    {
        using var temp = new TemporaryRepository();
        temp.CreateMarker("Invalid_Name");

        var result = new VaultDiscoverer().Discover(temp.Path);

        Assert.AreEqual(0, result.Vaults.Count);
        var diagnostic = Assert.ContainsSingle(result.Diagnostics);
        Assert.AreEqual("Invalid_Name", Path.GetFileName(diagnostic.Folder));
        Assert.AreEqual("name", diagnostic.Field);
        Assert.AreEqual("$.name", diagnostic.Path);
        Assert.AreEqual("REPO-015", diagnostic.Rule);
        Assert.AreEqual("invalid_vault_name", diagnostic.Code);
    }

    [TestMethod]
    [Description("REPO-018/REPO-019 - marcador inválido")]
    public void DiscoverInvalidMarker_ReturnsStructuredDiagnostic()
    {
        using var temp = new TemporaryRepository();
        temp.CreateMarker("broken", "version: 2\nlanguage: es\n");

        var result = new VaultDiscoverer().Discover(temp.Path);

        Assert.AreEqual(0, result.Vaults.Count);
        Assert.IsTrue(result.Diagnostics.Any(diagnostic =>
            diagnostic.Folder == Path.Combine(temp.Path, "broken") &&
            diagnostic.Field == "version" &&
            diagnostic.Path == "$.version" &&
            diagnostic.Rule == "REPO-019" &&
            diagnostic.Code == "unsupported_version"));
    }

    [TestMethod]
    [Description("REPO-019 - mezcla válida e inválida aislada")]
    public void DiscoverMixedVaults_ReturnsValidVaultsAndDiagnostics()
    {
        using var temp = new TemporaryRepository();
        temp.CreateMarker("zeta");
        temp.CreateMarker("Broken_Name");
        temp.CreateMarker("alpha", "version: 1\n");

        var result = new VaultDiscoverer().Discover(temp.Path);

        Assert.AreEqual(1, result.Vaults.Count);
        Assert.AreEqual("zeta", result.Vaults[0].Name);
        CollectionAssert.Contains(
            result.Diagnostics.Select(diagnostic => diagnostic.Rule).ToArray(),
            "REPO-015");
        CollectionAssert.Contains(
            result.Diagnostics.Select(diagnostic => diagnostic.Rule).ToArray(),
            "REPO-019");
    }

    [TestMethod]
    [Description("REPO-014 - resultados y diagnósticos deterministas")]
    public void DiscoverRepeatedly_ReturnsSameDeterministicOrder()
    {
        using var temp = new TemporaryRepository();
        temp.CreateMarker("charlie");
        temp.CreateMarker("bravo");
        temp.CreateMarker("alpha");

        var discoverer = new VaultDiscoverer();
        var first = discoverer.Discover(temp.Path);
        var second = discoverer.Discover(temp.Path);

        CollectionAssert.AreEqual(
            first.Vaults.Select(vault => vault.Name).ToArray(),
            second.Vaults.Select(vault => vault.Name).ToArray());
        CollectionAssert.AreEqual(
            first.Vaults.Select(vault => vault.Name).ToArray(),
            new[] { "alpha", "bravo", "charlie" });
    }

    private sealed class TemporaryRepository : IDisposable
    {
        public string Path { get; } =
            System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"sbrain-{Guid.NewGuid():N}");

        public TemporaryRepository()
        {
            Directory.CreateDirectory(Path);
        }

        public void CreateMarker(string relativeFolder, string? marker = null)
        {
            var folder = System.IO.Path.Combine(Path, relativeFolder);
            Directory.CreateDirectory(folder);
            File.WriteAllText(
                System.IO.Path.Combine(folder, "vault.yaml"),
                marker ?? "version: 1\nlanguage: es\n");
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
