using SBrain.Service.Reading;
using YamlDotNet.RepresentationModel;

namespace SBrain.Vault.Tests;

/// <summary>
/// Issue #42, DIAG-016 y ADR-0121: <see cref="MermaidDefinitionFilter"/> retira de la definición de un bloque Mermaid lo que el
/// motor leería como configuración (directivas <c>%%{ … }%%</c> y frontmatter salvo <c>title</c>), porque el componente de
/// Ph4Blazor no admite la configuración segura de S-Brain. Cada prueba cubre un caso de la especificación del filtro.
/// </summary>
[TestClass]
public sealed class MermaidDefinitionFilterTests
{
    private static string Strip(string fuente) => MermaidDefinitionFilter.Strip(fuente).ReplaceLineEndings("\n");

    // ---------- Sin cambios ----------

    [TestMethod]
    [Description("Issue #42, DIAG-016: un texto normal, con comentarios %% y porcentajes, no cambia")]
    [DataRow("flowchart TD\nA --> B")]
    [DataRow("flowchart TD\n%% un comentario normal\nA -->|50%| B\nB --> C[100%%]")]
    [DataRow("sequenceDiagram\nA->>B: hola { llaves } y }%% sueltas")]
    public void TextoNormalNoCambia(string fuente)
    {
        Assert.AreEqual(fuente, Strip(fuente));
    }

    [TestMethod]
    [Description("Issue #42, DIAG-016: la cadena vacía se devuelve vacía y nunca lanza")]
    public void CadenaVaciaSeDevuelveVacia()
    {
        Assert.AreEqual("", MermaidDefinitionFilter.Strip(""));
    }

    [TestMethod]
    [Description("Issue #42, DIAG-016: un frontmatter sin cierre queda intacto, también el que solo es «---»")]
    [DataRow("---")]
    [DataRow("---\n")]
    [DataRow("---\ntitle: X\nflowchart TD\nA --> B")]
    [DataRow("---\nconfig:\n  theme: dark\nflowchart TD")]
    public void FrontmatterSinCierreQuedaIntacto(string fuente)
    {
        Assert.AreEqual(fuente, Strip(fuente));
    }

    // ---------- Directivas ----------

    [TestMethod]
    [Description("Issue #42, DIAG-016: se quita una directiva de una línea y el resto del texto no se toca")]
    public void QuitaUnaDirectivaDeUnaLinea()
    {
        Assert.AreEqual("\nflowchart TD\nA --> B",
            Strip("%%{init: {\"securityLevel\": \"loose\", \"theme\": \"dark\"}}%%\nflowchart TD\nA --> B"));
        Assert.AreEqual("flowchart TD\nA --> B", Strip("flowchart TD%%{init:{}}%%\nA --> B").Replace("\n\n", "\n"));
    }

    [TestMethod]
    [Description("Issue #42, DIAG-016: se quita una directiva que ocupa varias líneas")]
    public void QuitaUnaDirectivaMultilinea()
    {
        const string fuente = "%%{\n  init: {\n    \"securityLevel\": \"loose\"\n  }\n}%%\nflowchart TD\nA --> B";
        Assert.AreEqual("\nflowchart TD\nA --> B", Strip(fuente));
        Assert.DoesNotContain("securityLevel", Strip(fuente));
    }

    [TestMethod]
    [Description("Issue #42, DIAG-016: una directiva sin cierre llega hasta el final del texto, como la lee Mermaid")]
    public void QuitaUnaDirectivaSinCierreHastaElFinal()
    {
        Assert.AreEqual("flowchart TD\n", Strip("flowchart TD\n%%{init: {\"securityLevel\": \"loose\"}\nA --> B"));
    }

    [TestMethod]
    [Description("Issue #42, DIAG-016: quitar una directiva no puede dejar otra al descubierto, se repite hasta que el texto no cambia")]
    [DataRow("%%%%{a}%%{init:{}}%%", "")]
    [DataRow("%%%%{a}%%{b}%%flowchart TD", "flowchart TD")]
    [DataRow("%%%%{a}%%{b}flowchart TD", "")] // la directiva que queda al descubierto no tiene cierre y llega al final
    [DataRow("%%{a}%%%%{b}%%flowchart TD", "flowchart TD")]
    public void RepiteHastaQueElTextoNoCambia(string fuente, string esperado)
    {
        var resultado = Strip(fuente);
        Assert.AreEqual(esperado, resultado);
        Assert.DoesNotContain("%%{", resultado, "Control: no puede quedar ninguna apertura de directiva.");
    }

    [TestMethod]
    [Description("Issue #42, DIAG-016: las directivas se quitan también cuando la configuración está dentro del frontmatter conservado")]
    public void QuitaLasDirectivasDelTitulo()
    {
        Assert.AreEqual("---\ntitle: \"a  b\"\n---\nflowchart TD", Strip("---\ntitle: \"a %%{init:{}}%% b\"\n---\nflowchart TD"));
    }

    // ---------- Frontmatter ----------

    [TestMethod]
    [Description("Issue #42, DIAG-016: el frontmatter se sustituye por otro que solo conserva el título, como cadena entre comillas")]
    public void ConservaSoloElTituloDelFrontmatter()
    {
        const string fuente = "---\ntitle: Mi mapa\nconfig:\n  securityLevel: loose\n  theme: dark\n---\nflowchart TD\nA --> B";
        Assert.AreEqual("---\ntitle: \"Mi mapa\"\n---\nflowchart TD\nA --> B", Strip(fuente));
    }

    [TestMethod]
    [Description("Issue #42, DIAG-016: se admiten espacios o líneas en blanco antes del frontmatter")]
    [DataRow("\n\n---\ntitle: X\n---\nflowchart TD")]
    [DataRow("   \n  ---\ntitle: X\n---\nflowchart TD")]
    [DataRow("\r\n---\r\ntitle: X\r\n---\r\nflowchart TD")]
    public void AdmiteEspaciosYLineasEnBlancoAntesDelFrontmatter(string fuente)
    {
        Assert.AreEqual("---\ntitle: \"X\"\n---\nflowchart TD", Strip(fuente));
    }

    [TestMethod]
    [Description("Issue #42, DIAG-016: un frontmatter sin título se quita entero")]
    public void QuitaElFrontmatterSinTitulo()
    {
        Assert.AreEqual("flowchart TD", Strip("---\nconfig:\n  theme: dark\n---\nflowchart TD"));
        Assert.AreEqual("flowchart TD", Strip("---\n---\nflowchart TD"));
    }

    [TestMethod]
    [Description("Issue #42, DIAG-016: un título que no es escalar, nulo o vacío quita el frontmatter entero")]
    [DataRow("title: [a, b]")]
    [DataRow("title:\n  clave: valor")]
    [DataRow("title:")]
    [DataRow("title: ~")]
    [DataRow("title: null")]
    [DataRow("title: \"\"")]
    [DataRow("title: '   '")]
    public void QuitaElFrontmatterSiElTituloNoEsUnEscalarUtil(string yaml)
    {
        Assert.AreEqual("flowchart TD", Strip($"---\n{yaml}\nconfig:\n  theme: dark\n---\nflowchart TD"));
    }

    [TestMethod]
    [Description("Issue #42, DIAG-016: un frontmatter con YAML inválido se quita entero y no lanza")]
    [DataRow("title: [sin cerrar")]
    [DataRow("title: Uno\n  mal: sangrado: dos")]
    [DataRow("- una\n- lista\n")]
    public void QuitaElFrontmatterConYamlInvalido(string yaml)
    {
        string resultado = "";
        Assert.IsNull(Record.Exception(() => resultado = Strip($"---\n{yaml}\n---\nflowchart TD")), "Strip no debe lanzar.");
        Assert.AreEqual("flowchart TD", resultado);
    }

    [TestMethod]
    [Description("Issue #42, DIAG-016: un frontmatter que aparece tras quitar una directiva también se reduce al título")]
    public void ReduceElFrontmatterQueQuedaTrasUnaDirectiva()
    {
        Assert.AreEqual("---\ntitle: \"T\"\n---\nflowchart TD",
            Strip("%%{init: {\"securityLevel\": \"loose\"}}%%\n---\ntitle: T\nconfig: {securityLevel: loose}\n---\nflowchart TD"));
        Assert.AreEqual("flowchart TD",
            Strip("%%{init: {}}%%\n---\nconfig: {securityLevel: loose}\n---\nflowchart TD"));
    }

    [TestMethod]
    [Description("Issue #42, DIAG-016: un título con comillas, barra invertida y salto de línea sale escapado y se lee igual que el original")]
    public void EscapaElTituloConComillasBarraInvertidaYSaltoDeLinea()
    {
        const string titulo = "Dijo \"hola\" \\ adiós\ny fin\ttab";
        const string fuente = "---\ntitle: \"Dijo \\\"hola\\\" \\\\ adiós\\ny fin\\ttab\"\n---\nflowchart TD";
        var resultado = Strip(fuente);
        Assert.AreEqual("---\ntitle: \"Dijo \\\"hola\\\" \\\\ adiós\\ny fin\\ttab\"\n---\nflowchart TD", resultado);
        // El YAML emitido se interpreta exactamente como el título original: una sola clave, un solo escalar.
        var yaml = new YamlStream();
        yaml.Load(new StringReader(resultado.Split("\n---\n")[0].TrimStart('-').TrimStart()));
        var mapa = (YamlMappingNode)yaml.Documents[0].RootNode;
        Assert.HasCount(1, mapa.Children);
        Assert.AreEqual(titulo, ((YamlScalarNode)mapa.Children[new YamlScalarNode("title")]).Value);
    }

    [TestMethod]
    [Description("Issue #42, DIAG-016: un título que intenta cerrar la cadena y añadir claves no puede inyectar configuración")]
    public void UnTituloHostilNoInyectaClavesNiCierraElFrontmatter()
    {
        const string fuente = "---\ntitle: \"x\\\"\\n---\\nconfig: {securityLevel: loose}\"\n---\nflowchart TD";
        var resultado = Strip(fuente);
        var lineas = resultado.Split('\n');
        Assert.HasCount(4, lineas, "Frontmatter de una sola línea de título y el diagrama: " + resultado);
        Assert.AreEqual("---", lineas[0]);
        Assert.AreEqual("---", lineas[2]);
        Assert.AreEqual("flowchart TD", lineas[3]);
        Assert.DoesNotContain("\ntitle", lineas[1]);
        Assert.StartsWith("title: \"", lineas[1]);
    }

    // ---------- Entradas patológicas ----------

    [TestMethod]
    [Description("Issue #42, DIAG-016: una entrada que no converge devuelve la cadena vacía en vez de lanzar; con menos vueltas sí converge (control positivo)")]
    public void UnaEntradaQueNoConvergeDevuelveCadenaVacia()
    {
        var pocas = string.Concat(Enumerable.Repeat("---\n---\n", 10)) + "flowchart TD";
        var muchas = string.Concat(Enumerable.Repeat("---\n---\n", 100)) + "flowchart TD";
        Assert.AreEqual("flowchart TD", Strip(pocas), "Control positivo: la misma forma con pocas repeticiones converge.");
        Assert.AreEqual("", Strip(muchas));
    }

    [TestMethod]
    [Description("Issue #42, DIAG-016: entradas hostiles y grandes no lanzan y terminan en un tiempo razonable")]
    public void EntradasHostilesNoLanzanYTerminanRapido()
    {
        var entradas = new[]
        {
            new string('%', 200_000),
            string.Concat(Enumerable.Repeat("%%{", 50_000)),
            string.Concat(Enumerable.Repeat("%%{a}%%", 30_000)) + "flowchart TD",
            new string('%', 3_000) + string.Concat(Enumerable.Repeat("{a}%%", 3_000)),
            "---\n" + new string(' ', 200_000),
            new string(' ', 200_000) + "---\ntitle: x\n---\nflowchart TD",
            "---\ntitle: " + new string('"', 100_000) + "\n---\n",
        };
        foreach (var entrada in entradas)
        {
            var reloj = System.Diagnostics.Stopwatch.StartNew();
            var resultado = MermaidDefinitionFilter.Strip(entrada);
            reloj.Stop();
            Assert.IsNotNull(resultado);
            Assert.DoesNotContain("%%{", resultado, StringComparison.Ordinal);
            Assert.IsLessThan(TimeSpan.FromSeconds(10), reloj.Elapsed, $"Tardó {reloj.Elapsed} con una entrada de {entrada.Length} caracteres.");
        }
    }

    /// <summary>Ejecuta una acción y devuelve la excepción que lanza, si lanza alguna.</summary>
    private static class Record
    {
        public static Exception? Exception(Action accion)
        {
            try
            {
                accion();
                return null;
            }
            catch (Exception error)
            {
                return error;
            }
        }
    }
}
