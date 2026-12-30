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

    [TestMethod]
    [Description("REPO-023 - home es opcional y admite cualquier slug")]
    [DataRow("version: 1\nlanguage: es\n", null)]
    [DataRow("version: 1\nlanguage: es\nhome: inicio\n", "inicio")]
    [DataRow("version: 1\nlanguage: es\nhome: '2026'\n", "2026")]
    [DataRow("version: 1\nlanguage: es\nhome: a23456789-a23456789-a23456789-a23456789-a23456789-a23456789-a23456789-a23456789a\n",
        "a23456789-a23456789-a23456789-a23456789-a23456789-a23456789-a23456789-a23456789a")]
    public void LoadHome_ValidSlug(string yaml, string? home)
    {
        var result = new VaultLoader().LoadText(yaml);

        Assert.IsTrue(result.IsValid, string.Join("; ", result.Errors));
        Assert.AreEqual(home, result.Config!.Home);
    }

    [TestMethod]
    [Description("REPO-023/ALC-026 - un home no válido se rechaza con su línea")]
    [DataRow("Inicio", "invalid_format")]
    [DataRow("wiki/inicio", "invalid_format")]
    [DataRow("personal:inicio", "invalid_format")]
    [DataRow("a--b", "invalid_format")]
    [DataRow("\"\"", "invalid_format")]
    [DataRow("\"inicio\\n\"", "invalid_format")]
    [DataRow("a23456789-a23456789-a23456789-a23456789-a23456789-a23456789-a23456789-a23456789ab", "invalid_format")]
    [DataRow("2026", "invalid_type")]
    [DataRow("null", "invalid_type")]
    [DataRow("[inicio]", "invalid_type")]
    public void LoadInvalidHome_ReturnsErrorWithLine(string value, string code)
    {
        var result = new VaultLoader().LoadText($"version: 1\nlanguage: es\n\nhome: {value}\ntitle: Casa\n");

        AssertError(result, "home", "$.home", code);
        Assert.AreEqual(4, result.Errors.Single().Line);
    }

    [TestMethod]
    [Description("REPO-024 - solo cambia el valor de home, byte a byte")]
    [DataRow("version: 1\r\nhome: inicio   # inicio\r\nlanguage: es\r\ntitle: inicio\r\n", "version: 1\r\nhome: nuevo   # inicio\r\nlanguage: es\r\ntitle: inicio\r\n", DisplayName = "CRLF y comentario")]
    [DataRow("\uFEFFversion: 1\nlanguage: es\ntitle: \"🙂 inicio\"\nhome: 'inicio'", "\uFEFFversion: 1\nlanguage: es\ntitle: \"🙂 inicio\"\nhome: 'nuevo'", DisplayName = "BOM, comillas y sin salto final")]
    [DataRow("{version: 1, home: inicio, language: es}\n", "{version: 1, home: nuevo, language: es}\n", DisplayName = "en una línea")]
    [DataRow("version: 1\nlanguage: es\ntitle: &t inicio\nhome: *t\n", "version: 1\nlanguage: es\ntitle: &t inicio\nhome: \"nuevo\"\n", DisplayName = "alias")]
    [DataRow("version: 1\nlanguage: &l es\ntitle: *l\nhome: inicio\n", "version: 1\nlanguage: &l es\ntitle: *l\nhome: nuevo\n", DisplayName = "tras un alias")]
    [DataRow("version: 1\nlanguage: es\nhome: &inicio inicio\n", "version: 1\nlanguage: es\nhome: &inicio nuevo\n", DisplayName = "ancla")]
    [DataRow("version: 1\nlanguage: es\nhome: \"\\x69nicio\" # x\n", "version: 1\nlanguage: es\nhome: \"nuevo\" # x\n", DisplayName = "escape")]
    [DataRow("version: 1\nlanguage: es\nhome: >-\n  inicio\ntitle: T\n", "version: 1\nlanguage: es\nhome: >-\n  nuevo\ntitle: T\n", DisplayName = "bloque")]
    [DataRow("version: 1\nlanguage: es\nlint:\n  exceptions:\n    - {rule: broken-link, path: home, item: inicio, reason: home}\nhome: inicio\n", "version: 1\nlanguage: es\nlint:\n  exceptions:\n    - {rule: broken-link, path: home, item: inicio, reason: home}\nhome: nuevo\n", DisplayName = "tras un mapa anidado")]
    [DataRow("version: 1\nlanguage: es\nhome: &h inicio\ntitle: *h\n", null, DisplayName = "ancla usada en otra clave")]
    public void ReplaceHome_ChangesNothingElse(string yaml, string? expected)
    {
        var result = HomeText.Replace(PageDocument.Utf8.GetBytes(yaml), "inicio", "nuevo");

        Assert.AreEqual(expected, result is null ? null : PageDocument.Utf8.GetString(result));
    }

    [TestMethod]
    [Description("REPO-024 - un slug que parece un número se escribe entre comillas")]
    public void ReplaceHome_QuotesNumericSlug()
    {
        var result = HomeText.Replace("version: 1\nlanguage: es\nhome: inicio # x\n"u8.ToArray(), "inicio", "2026");

        Assert.AreEqual("version: 1\nlanguage: es\nhome: \"2026\" # x\n", PageDocument.Utf8.GetString(result!));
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
