using System.Text;
using SBrain.Mcp;
using SBrain.Service;
using SBrain.Service.Reading;

namespace SBrain.Vault.Tests;

/// <summary>Issue #89 (GHSA-r5w3-c3gf-w53h): un YAML malicioso se rechaza sin terminar el proceso ni bloquearlo.</summary>
[TestClass]
public sealed class YamlSafetyTests
{
    private const string Ciclo = "? &a [*a]\n: valor\n";
    private const string CicloDoble = "? &a [*a, *a]\n: valor\n";
    private const string CicloEnMapa = "? &a {b: *a}\n: valor\n";

    public required TestContext TestContext { get; set; }

    /// <summary>Con un desbordamiento de pila, el proceso de pruebas termina; con un hash exponencial, vence el plazo.</summary>
    public static IEnumerable<(string Nombre, string Yaml)> Maliciosos =>
    [
        ("ciclo del aviso", Ciclo),
        ("ciclo con dos alias", CicloDoble),
        ("ciclo en un mapa", CicloEnMapa),
        ("clave anidada con ciclo", "? {x: {y: &a [*a, *a]}}\n: valor\n"),
        ("alias exponenciales en una clave", Exponencial() + "? *a40\n: valor\n"),
        ("alias exponenciales dentro de una clave", Exponencial() + "? [*a40]\n: valor\n"),
        ("ancla que se redefine", "a: &a texto\n" + Exponencial() + "b: &a [*a40, *a40]\n? *a\n: valor\n"),
        ("anidamiento profundo", "a: " + new string('[', 5000) + new string(']', 5000) + "\n"),
        ("anidamiento profundo en una clave", "? " + new string('[', 5000) + new string(']', 5000) + "\n: valor\n")
    ];

    [TestMethod]
    [Timeout(20_000)]
    [DynamicData(nameof(Maliciosos))]
    public void VaultYaml_SeRechazaConUnErrorDeValidacion(string nombre, string yaml)
    {
        var resultado = new VaultLoader().LoadText("version: 1\nlanguage: es\n" + yaml);

        Assert.IsNull(resultado.Config, nombre);
        Assert.IsNotEmpty(resultado.Errors, nombre);
        Assert.IsNull(LintExceptionText.Add("version: 1\nlanguage: es\n" + yaml,
            new VaultLintException("broken-link", "wiki/a.md", null, "Motivo")), nombre);
    }

    [TestMethod]
    [Timeout(20_000)]
    [DynamicData(nameof(Maliciosos))]
    public void Frontmatter_SeRechazaConUnErrorDeValidacion(string nombre, string yaml)
    {
        foreach (var bloque in new[] { yaml, "extra:\n  " + yaml.TrimEnd('\n').Replace("\n", "\n  ") + "\n" })
        {
            var pagina = PageDocument.Parse("wiki/a.md", $"---\ntype: concept\ntitle: Nota\n{bloque}---\ncuerpo\n", "casa");
            Assert.IsNotEmpty(pagina.Diagnostics, nombre);
        }
    }

    [TestMethod]
    [Timeout(20_000)]
    [DynamicData(nameof(Maliciosos))]
    public void DiagramaMermaid_SeQuedaSinCabecera(string nombre, string yaml) =>
        Assert.AreEqual("flowchart TD\nA-->B\n",
            MermaidDefinitionFilter.Strip($"---\n{yaml}---\nflowchart TD\nA-->B\n"), nombre);

    [TestMethod]
    [Timeout(20_000)]
    [DynamicData(nameof(Maliciosos))]
    public void ConfiguracionDelServicio_SeRechaza(string nombre, string yaml)
    {
        const string Repos = "version: 1\nrepos:\n  - id: alfa\n    remote: https://github.com/owner/alfa.git\n    provider: github\n";
        EnCarpeta(carpeta =>
        {
            var repos = Path.Combine(carpeta, "repos.yaml");
            var ajustes = Path.Combine(carpeta, "settings.yaml");
            File.WriteAllText(repos, Repos + yaml);
            Assert.Throws<InvalidDataException>(() => InstallationOptions.LoadRepositories(repos), nombre);
            File.WriteAllText(repos, Repos);
            File.WriteAllText(ajustes, yaml);
            Assert.Throws<InvalidDataException>(() => InstallationOptions.Load(repos, ajustes, carpeta), nombre);
        });
    }

    [TestMethod]
    [Timeout(20_000)]
    [DataRow(Ciclo)]
    [DataRow(CicloDoble)]
    [DataRow(CicloEnMapa)]
    public void ConfiguracionDelAdaptadorMcp_ElCicloDelAvisoNoTerminaElProceso(string yaml) => EnCarpeta(carpeta =>
    {
        var fichero = Path.Combine(carpeta, "mcp.yaml");
        File.WriteAllText(fichero, yaml);
        var errores = new List<string>();
        AdapterOptions.Load(fichero, _ => null, errores);
        Assert.IsNotEmpty(errores);
    });

    [TestMethod]
    public void VaultYaml_LosAliasQueNoSonClavesDeColeccionSeSiguenAdmitiendo()
    {
        var config = new VaultLoader().LoadText(
            "version: 1\nlanguage: &i es\ntitle: *i\npolicy:\n  operations: {ingest: propose}\n  page_types: {}\n").Config;
        Assert.AreEqual("es", config?.Title);

        var valorMapa = new VaultLoader().LoadText(
            "version: 1\nlanguage: es\npolicy:\n  operations: &o {}\n  page_types: *o\n");
        Assert.IsNotNull(valorMapa.Config, "Un alias a un mapa sirve de valor.");

        var claveTexto = new VaultLoader().LoadText("version: 1\nlanguage: &k title\n*k : Casa\n").Config;
        Assert.AreEqual("Casa", claveTexto?.Title, "Un alias a un texto sirve de clave.");
    }

    [TestMethod]
    [Description("Issue #89: mensajes y líneas idénticos a los de YamlDotNet 16.3.0")]
    [DataRow("version: 1\nlanguage: es\n%", 3, "While scanning a directive, could not find expected directive name.")]
    [DataRow("version:\n1\nlanguage: es\n", 3, "While scanning a simple key, could not find expected ':'.")]
    [DataRow("version: \"1\nlanguage: es\n", 1, "While scanning a multi-line double-quoted scalar, found wrong indentation.")]
    [DataRow("version: 1\nlanguage: {es\n", 3, "While parsing a flow mapping,  did not find expected ',' or '}'.")]
    [DataRow("version: 1\n\tlanguage: es\n", 1, "While scanning a plain scalar, found a tab character that violate indentation.")]
    [DataRow("version: [1\nlanguage: es\n", null, "Operation is not valid due to the current state of the object.")]
    public void VaultYaml_ConservaLosMensajesYLasLineas(string yaml, int? linea, string mensaje)
    {
        var error = Assert.ContainsSingle(new VaultLoader().LoadText(yaml).Errors);
        Assert.AreEqual(($"YAML inválido: {mensaje}", linea), (error.Message, error.Line));
    }

    [TestMethod]
    [Description("Issue #89: extra conserva su límite de 256 niveles, no el de 100 que trae YamlDotNet 18")]
    public void Frontmatter_ExtraAdmiteLosMismosNivelesQueAntes()
    {
        // El propio mapa extra cuenta como un nivel.
        static PageDocument Pagina(int niveles) => PageDocument.Parse("wiki/a.md",
            $"---\ntype: concept\ntitle: Nota\nextra: {{k: {new string('[', niveles - 1)}uno{new string(']', niveles - 1)}}}\n---\n", "casa");

        Assert.IsEmpty(Pagina(256).Diagnostics);
        Assert.AreEqual("El mapa YAML supera la profundidad de lectura admitida.", Assert.ContainsSingle(Pagina(257).Diagnostics).Message);
    }

    private static string Exponencial()
    {
        var texto = new StringBuilder("a0: &a0 [x, x]\n");
        for (var i = 1; i <= 40; i++)
        {
            texto.Append($"a{i}: &a{i} [*a{i - 1}, *a{i - 1}]\n");
        }
        return texto.ToString();
    }

    private static void EnCarpeta(Action<string> prueba)
    {
        var carpeta = Directory.CreateTempSubdirectory("sbrain-yaml-");
        try
        {
            prueba(carpeta.FullName);
        }
        finally
        {
            carpeta.Delete(recursive: true);
        }
    }
}
