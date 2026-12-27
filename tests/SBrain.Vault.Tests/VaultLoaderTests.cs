using SBrain.Vault;

namespace SBrain.Vault.Tests;

[TestClass]
public sealed class VaultLoaderTests
{
    [TestMethod]
    [Description("REPO-018/ALC-026 - mínimo válido")]
    public void LoadMinimum_ValidTypedConfig()
    {
        var result = LoadFixture("minimum-valid.yaml");

        Assert.IsTrue(result.IsValid);
        Assert.IsNotNull(result.Config);
        Assert.AreEqual(1, result.Config!.Version);
        Assert.AreEqual("es", result.Config.Language);
        Assert.IsNull(result.Config.Title);
        Assert.IsNull(result.Config.Policy);
        Assert.IsNull(result.Config.Lint);
        Assert.AreEqual(0, result.Errors.Count);
    }

    [TestMethod]
    [Description("REPO-018 - título válido")]
    public void LoadTitle_ValidTypedConfig()
    {
        var result = LoadFixture("title-valid.yaml");

        Assert.IsTrue(result.IsValid);
        Assert.IsNotNull(result.Config);
        Assert.AreEqual("Personal", result.Config!.Title);
    }

    [TestMethod]
    [Description("REPO-018 - policy y lint válidos")]
    public void LoadPolicyAndLint_ValidTypedConfig()
    {
        var result = LoadFixture("policy-lint-valid.yaml");

        Assert.IsTrue(result.IsValid);
        Assert.IsNotNull(result.Config);
        Assert.IsNotNull(result.Config!.Policy);
        Assert.AreEqual(VaultWritePolicy.Propose, result.Config.Policy!.Operations["write_page"]);
        Assert.AreEqual(VaultWritePolicy.Direct, result.Config.Policy.PageTypes["source"]);
        Assert.IsNotNull(result.Config.Lint);
        Assert.AreEqual(1, result.Config.Lint!.Exceptions.Count);
        Assert.AreEqual("orphan-page", result.Config.Lint.Exceptions[0].Rule);
    }

    [TestMethod]
    [Description("REPO-019/ALC-026 - YAML inválido")]
    public void LoadInvalidYaml_ReturnsStructuredError()
    {
        var result = LoadFixture("invalid-yaml.yaml");

        Assert.IsFalse(result.IsValid);
        AssertError(result, "document", "$", "invalid_yaml");
    }

    [TestMethod]
    [Description("REPO-019/ALC-026 - una lista sin cerrar da invalid_yaml y no lanza excepción (YamlDotNet lanza InvalidOperationException)")]
    public void LoadUnclosedList_ReturnsInvalidYamlWithoutThrowing()
    {
        var directory = Path.Combine(Path.GetTempPath(), "sbrain-vault-yaml-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var invalido = Path.Combine(directory, "sin-cerrar.yaml");
            File.WriteAllText(invalido, "version: 1\nlanguage: [es\n");
            var valido = Path.Combine(directory, "cerrado.yaml");
            File.WriteAllText(valido, "version: 1\nlanguage: es\n");

            var result = new VaultLoader().LoadFile(invalido);

            Assert.IsFalse(result.IsValid);
            AssertError(result, "document", "$", "invalid_yaml");
            Assert.IsTrue(new VaultLoader().LoadFile(valido).IsValid, "Control positivo: el mismo documento cerrado se acepta.");
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [TestMethod]
    [Description("REPO-018/REPO-019 - versión no admitida")]
    public void LoadUnsupportedVersion_ReturnsStructuredError()
    {
        var result = LoadFixture("unsupported-version.yaml");

        Assert.IsFalse(result.IsValid);
        AssertError(result, "version", "$.version", "unsupported_version");
    }

    [TestMethod]
    [Description("REPO-018 - idioma ausente")]
    public void LoadMissingLanguage_ReturnsStructuredError()
    {
        var result = LoadFixture("missing-language.yaml");

        Assert.IsFalse(result.IsValid);
        AssertError(result, "language", "$.language", "required");
    }

    [TestMethod]
    [Description("REPO-018 - idioma demasiado corto")]
    public void LoadShortLanguage_ReturnsStructuredError()
    {
        var result = LoadFixture("short-language.yaml");

        Assert.IsFalse(result.IsValid);
        AssertError(result, "language", "$.language", "invalid_length");
    }

    [TestMethod]
    [Description("REPO-018 - tipo erróneo sin coerción")]
    public void LoadWrongType_ReturnsStructuredError()
    {
        var result = LoadFixture("wrong-type.yaml");

        Assert.IsFalse(result.IsValid);
        AssertError(result, "language", "$.language", "invalid_type");
    }

    [TestMethod]
    [Description("REPO-018 - campo desconocido")]
    public void LoadUnknownField_ReturnsStructuredError()
    {
        var result = LoadFixture("unknown-field.yaml");

        Assert.IsFalse(result.IsValid);
        AssertError(result, "future_field", "$.future_field", "unknown_field");
    }

    [TestMethod]
    [Description("REPO-018 - enum inválido")]
    public void LoadInvalidEnum_ReturnsStructuredError()
    {
        var result = LoadFixture("invalid-enum.yaml");

        Assert.IsFalse(result.IsValid);
        AssertError(result, "write_page", "$.policy.operations.write_page", "invalid_enum");
    }

    [TestMethod]
    [Description("REPO-018 - campo policy desconocido")]
    public void LoadUnknownNestedField_ReturnsStructuredError()
    {
        var result = LoadFixture("unknown-nested-field.yaml");

        Assert.IsFalse(result.IsValid);
        AssertError(result, "unexpected", "$.policy.operations.unexpected", "unknown_field");
    }

    [TestMethod]
    [Description("REPO-018 - versión con coerción prohibida")]
    public void LoadQuotedVersion_ReturnsStructuredError()
    {
        var result = LoadFixture("quoted-version.yaml");

        Assert.IsFalse(result.IsValid);
        AssertError(result, "version", "$.version", "unsupported_version");
    }

    [TestMethod]
    [Description("REPO-018 - campos duplicados")]
    public void LoadDuplicateField_ReturnsStructuredError()
    {
        var result = LoadFixture("duplicate-field.yaml");

        Assert.IsFalse(result.IsValid);
        AssertError(result, "document", "$", "invalid_yaml");
    }

    [TestMethod]
    [Description("REPO-014 - directorio sin vault.yaml")]
    public void LoadMissingDirectoryMarker_ReturnsStructuredError()
    {
        var result = new VaultLoader().LoadDirectory(Path.Combine(AppContext.BaseDirectory, "Fixtures", "missing"));

        Assert.IsFalse(result.IsValid);
        AssertError(result, "vault.yaml", "$", "missing_file");
    }

    private static VaultLoadResult LoadFixture(string fileName)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Fixtures", fileName);
        return new VaultLoader().LoadFile(path);
    }

    private static void AssertError(VaultLoadResult result, string field, string path, string code)
    {
        Assert.IsTrue(
            result.Errors.Any(error =>
                error.Field == field &&
                error.Path == path &&
                error.Code == code),
            $"No se encontró el error esperado: field={field}, path={path}, code={code}. " +
            $"Errores: {string.Join("; ", result.Errors.Select(error => $"{error.Field}@{error.Path}:{error.Code}"))}");
    }
}
