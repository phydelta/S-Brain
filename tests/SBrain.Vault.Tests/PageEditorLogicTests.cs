using System.Text;
using Phydelta.Ph4Blazor.Integrations.CodeEditor;
using SBrain.Service;
using SBrain.Vault;

namespace SBrain.Vault.Tests;

/// <summary>
/// Issue #43: lógica pura del editor de páginas (sin instalación ni navegador). Reescritura del frontmatter con el
/// cuerpo intacto (FM-022, UI-032, UI-034), colocación de los errores en su línea (UI-037), formato de la barra
/// (UI-032) y plan de una página nueva (UI-038, VAULT-012).
/// </summary>
[TestClass]
public sealed class PageEditorLogicTests
{
    private static ReadingWorld s_world = null!;

    [ClassInitialize]
    public static void Prepare(TestContext _) => s_world = ReadingWorld.CreateSynthetic();

    [ClassCleanup]
    public static void Clean() => s_world.Dispose();

    private const string Cuerpo = "# Título del cuerpo\r\nLínea con espacios al final   \r\n\r\n\t[[nota-a]] y tabulador\r\n\r\n```mermaid\r\nflowchart TD\r\n  A --> B\r\n```\r\nSin salto final";

    private static string Pagina(string frontmatter = "type: concept\ntitle: Original\n", string cuerpo = Cuerpo, string eol = "\n") =>
        "---" + eol + frontmatter.Replace("\n", eol) + "---" + eol + cuerpo;

    // ---------- FrontmatterText (UI-032, UI-034, FM-022) ----------

    [TestMethod]
    [Description("Issue #43, UI-032, FM-022: reescribir el frontmatter deja el cuerpo byte a byte igual, también con CRLF, espacios finales y sin salto final")]
    [DataRow("\n")]
    [DataRow("\r\n")]
    public void Ui032_ApplyDejaElCuerpoByteAByteIgual(string eol)
    {
        var original = Pagina(eol: eol);
        var read = FrontmatterText.Read(original, "personal");
        Assert.IsTrue(read.Available);
        read.Draft.Title = "Título nuevo";
        read.Draft.Summary = "Resumen nuevo";
        read.Draft.Tags = ["uno", "dos"];

        var result = FrontmatterText.Apply(original, read.Draft);

        var bodyStart = FrontmatterText.BodyStart(result);
        Assert.IsGreaterThan(0, bodyStart);
        Assert.AreEqual(Cuerpo, result[bodyStart..], "El cuerpo no puede cambiar ni un byte.");
        Assert.AreEqual(Encoding.UTF8.GetByteCount(Cuerpo), Encoding.UTF8.GetByteCount(result[bodyStart..]));
        StringAssert.Contains(result, "title: Título nuevo");
        Assert.AreNotEqual(original, result);
    }

    [TestMethod]
    [Description("Issue #43, UI-034, FM-022: Read(Apply(x)) devuelve los valores editados en todos los campos del formulario")]
    public void Ui034_LeerTrasAplicarDevuelveLosValoresEditados()
    {
        var draft = new FrontmatterDraft
        {
            Type = "source", Title = "Fuente editada", Summary = "Resumen", Language = "en", Source = "manual",
            Sources = ["manual", "vecino:guia"], BasedOn = ["base"], Tags = ["alfa", "beta"]
        };

        var texto = FrontmatterText.Apply(Pagina(), draft);
        var read = FrontmatterText.Read(texto, "personal");

        Assert.IsTrue(read.Available);
        Assert.IsNull(read.Problem);
        Assert.AreEqual("source", read.Draft.Type);
        Assert.AreEqual("Fuente editada", read.Draft.Title);
        Assert.AreEqual("Resumen", read.Draft.Summary);
        Assert.AreEqual("en", read.Draft.Language);
        Assert.AreEqual("manual", read.Draft.Source);
        CollectionAssert.AreEqual(new[] { "manual", "vecino:guia" }, read.Draft.Sources.ToArray());
        CollectionAssert.AreEqual(new[] { "base" }, read.Draft.BasedOn.ToArray());
        CollectionAssert.AreEqual(new[] { "alfa", "beta" }, read.Draft.Tags.ToArray());
        Assert.AreEqual(Cuerpo, texto[FrontmatterText.BodyStart(texto)..]);
    }

    [TestMethod]
    [Description("Issue #43, UI-034, FM-022: el mapa extra se conserva sin cambios mientras el formulario no lo toque y se reescribe si se edita")]
    public void Ui034_ElMapaExtraSeConservaYSePuedeEditar()
    {
        var original = Pagina("type: concept\ntitle: Con extra\nextra:\n  clave: valor\n  lista:\n    - a\n    - b\n");
        var read = FrontmatterText.Read(original, "personal");
        StringAssert.Contains(read.Draft.ExtraText, "clave: valor");

        read.Draft.Title = "Con extra, retitulada";
        var tras = FrontmatterText.Apply(original, read.Draft);
        var otraVez = FrontmatterText.Read(tras, "personal");
        Assert.AreEqual(read.Draft.ExtraText, otraVez.Draft.ExtraText, "Editar otro campo no puede alterar extra.");
        StringAssert.Contains(otraVez.Draft.ExtraText, "- a");

        read.Draft.ExtraText = "clave: otro valor";
        var editado = FrontmatterText.Read(FrontmatterText.Apply(original, read.Draft), "personal");
        StringAssert.Contains(editado.Draft.ExtraText, "clave: otro valor");
        Assert.DoesNotContain("lista", editado.Draft.ExtraText);
    }

    [TestMethod]
    [Description("Issue #43, UI-034: un YAML que no se puede leer deja el formulario no disponible y manda el texto; control positivo con YAML válido")]
    public void Ui034_UnYamlInvalidoDejaElFormularioNoDisponible()
    {
        var invalido = FrontmatterText.Read("---\ntype: concept\n  mal: sangrado\n---\ncuerpo\n", "personal");
        Assert.IsFalse(invalido.Available);
        Assert.AreEqual("invalid", invalido.Problem);

        var valido = FrontmatterText.Read("---\ntitle: Cerrado\ntype: concept\n---\ncuerpo\n", "personal");
        Assert.IsTrue(valido.Available, "Control positivo: el mismo bloque bien formado sí se lee.");
        Assert.AreEqual("Cerrado", valido.Draft.Title);
    }

    [TestMethod]
    [Description("Issue #43, UI-034, UI-037: una lista sin cerrar mientras se escribe no hace fallar la lectura del formulario: lo deja no disponible")]
    public void Ui034_UnaListaSinCerrarNoHaceFallarLaLectura()
    {
        var read = FrontmatterText.Read("---\ntitle: [sin cerrar\ntype: concept\n---\ncuerpo\n", "personal");

        Assert.IsFalse(read.Available);
        Assert.AreEqual("invalid", read.Problem);
    }

    [TestMethod]
    [Description("Issue #43, UI-034: sin bloque de frontmatter el formulario no está disponible y Apply lo antepone sin tocar el texto")]
    public void Ui034_SinBloqueNoHayFormularioYApplyLoAntepone()
    {
        const string sinBloque = "Solo texto.\r\n\r\nSegunda línea\r\n";
        var read = FrontmatterText.Read(sinBloque, "personal");
        Assert.IsFalse(read.Available);
        Assert.AreEqual("missing", read.Problem);
        Assert.AreEqual(-1, FrontmatterText.BodyStart(sinBloque));

        var tras = FrontmatterText.Apply(sinBloque, new FrontmatterDraft { Type = "concept", Title = "Antepuesto" });

        Assert.StartsWith("---\n", tras);
        Assert.EndsWith(sinBloque, tras);
        var cuerpo = tras[FrontmatterText.BodyStart(tras)..];
        Assert.AreEqual(sinBloque, cuerpo);
        Assert.AreEqual("Antepuesto", FrontmatterText.Read(tras, "personal").Draft.Title);
    }

    [TestMethod]
    [Description("Issue #43, UI-034: cambiar de tipo conserva los campos que el nuevo tipo no admite y los señala (UnsupportedKeys)")]
    public void Ui034_CambiarDeTipoSenalaLasClavesNoAdmitidasSinPerderlas()
    {
        var read = FrontmatterText.Read(Pagina("type: source\ntitle: Resumen\nsource: manual\n"), "personal");
        Assert.AreEqual("manual", read.Draft.Source);
        Assert.IsEmpty(read.Draft.UnsupportedKeys(), "Una fuente admite source.");

        read.Draft.Type = "concept";
        CollectionAssert.AreEqual(new[] { "source" }, read.Draft.UnsupportedKeys().ToArray());
        Assert.AreEqual("manual", read.Draft.Source, "El valor no se pierde al cambiar de tipo.");

        read.Draft.Engine = "mermaid";
        CollectionAssert.AreEqual(new[] { "source", "engine" }, read.Draft.UnsupportedKeys().ToArray());
        read.Draft.Type = "diagram";
        CollectionAssert.AreEqual(new[] { "source" }, read.Draft.UnsupportedKeys().ToArray());
        read.Draft.Source = "";
        Assert.IsEmpty(read.Draft.UnsupportedKeys());
    }

    [TestMethod]
    [Description("Issue #43, UI-038, FM-013: una página nueva solo lleva las claves obligatorias de su tipo")]
    [DataRow("concept", "Idea", new[] { "type", "title" })]
    [DataRow("entity", "Persona", new[] { "type", "title" })]
    [DataRow("source", "Resumen", new[] { "type", "title", "source" })]
    [DataRow("diagram", "Esquema", new[] { "type", "title", "engine" })]
    public void Ui038_NewPageSoloLleva_LasClavesObligatoriasDelTipo(string tipo, string titulo, string[] claves)
    {
        var texto = FrontmatterText.NewPage(tipo, titulo);

        var presentes = FrontmatterText.KeyLines(texto).Keys.Order(StringComparer.Ordinal).ToArray();
        CollectionAssert.AreEqual(claves.Order(StringComparer.Ordinal).ToArray(), presentes);
        CollectionAssert.AreEquivalent(FrontmatterDraft.RequiredKeys(tipo).ToArray(), claves);
        var read = FrontmatterText.Read(texto, "personal");
        Assert.AreEqual(tipo, read.Draft.Type);
        Assert.AreEqual(titulo, read.Draft.Title);
        if (tipo == "diagram")
        {
            Assert.AreEqual("mermaid", read.Draft.Engine);
        }
    }

    [TestMethod]
    [Description("Issue #43, UI-037: KeyLines da la línea de cada clave de primer nivel, con CRLF y BOM, sin contar claves anidadas; sin bloque está vacío")]
    public void Ui037_KeyLinesDaLaLineaDeCadaClave()
    {
        var texto = "﻿---\r\ntype: concept\r\ntitle: T\r\nextra:\r\n  title: anidada\r\ntags: [a]\r\n---\r\ncuerpo: no es clave\r\n";
        var lineas = FrontmatterText.KeyLines(texto);

        Assert.AreEqual(2, lineas["type"]);
        Assert.AreEqual(3, lineas["title"], "La clave anidada title no pisa la de primer nivel.");
        Assert.AreEqual(4, lineas["extra"]);
        Assert.AreEqual(6, lineas["tags"]);
        Assert.IsFalse(lineas.ContainsKey("cuerpo"));
        Assert.IsEmpty(FrontmatterText.KeyLines("sin bloque\ntype: concept\n"));
    }

    // ---------- EditorIssues.Map (UI-037) ----------

    private static PageDiagnostic Diag(string campo, string codigo, PageDiagnosticSeverity gravedad = PageDiagnosticSeverity.Error,
        int? linea = null, int? columna = null) =>
        new("wiki/p.md", campo, "$." + campo, "Mensaje " + codigo, codigo)
        {
            Line = linea, Column = columna, Severity = gravedad
        };

    [TestMethod]
    [Description("Issue #43, UI-037: cada diagnóstico del frontmatter va a la línea de su clave, el del cuerpo a su línea explícita y lo demás a la 1")]
    public void Ui037_MapColocaCadaProblemaEnSuLinea()
    {
        const string texto = "---\ntype: inventado\ntitle: T\nlang: fr\n---\nCuerpo\n\n[[roto]]\n";
        var issues = EditorIssues.Map(texto,
        [
            Diag("lang", "unsupported_language"),
            Diag("type", "invalid_enum"),
            Diag("", "mermaid-invalid", linea: 8, columna: 3),
            Diag("title", "required_missing_en_otra_clave_desconocida"),
            Diag("campo-desconocido", "otro", PageDiagnosticSeverity.Warning)
        ]);

        Assert.HasCount(5, issues, "Todos los diagnósticos salen a la vez.");
        var porCodigo = issues.ToDictionary(issue => issue.Code);
        Assert.AreEqual(2, porCodigo["invalid_enum"].Line);
        Assert.AreEqual("type", porCodigo["invalid_enum"].Field);
        Assert.AreEqual(4, porCodigo["unsupported_language"].Line);
        Assert.AreEqual(3, porCodigo["required_missing_en_otra_clave_desconocida"].Line);
        Assert.AreEqual(8, porCodigo["mermaid-invalid"].Line);
        Assert.AreEqual(3, porCodigo["mermaid-invalid"].Column);
        Assert.IsNull(porCodigo["mermaid-invalid"].Field);
        Assert.AreEqual(1, porCodigo["otro"].Line);
        Assert.AreEqual(1, porCodigo["otro"].Column);
        Assert.AreEqual(EditorIssueSeverity.Warning, porCodigo["otro"].Severity);
        Assert.AreEqual(EditorIssueSeverity.Error, porCodigo["invalid_enum"].Severity);
        CollectionAssert.AreEqual(issues.Select(issue => issue.Line).Order().ToArray(), issues.Select(issue => issue.Line).ToArray(),
            "Ordenados por línea.");
    }

    [TestMethod]
    [Description("Issue #43, UI-037: una clave ausente del bloque y una línea fuera del texto se acotan a líneas válidas")]
    public void Ui037_MapAcotaLasLineasAlTexto()
    {
        var issues = EditorIssues.Map("---\ntype: concept\n---\nx", [Diag("title", "required_missing"), Diag("", "lejos", linea: 99, columna: 0)]);

        Assert.AreEqual(1, issues.Single(issue => issue.Code == "required_missing").Line, "Sin la clave en el bloque, cae en la línea 1.");
        var lejos = issues.Single(issue => issue.Code == "lejos");
        Assert.AreEqual(4, lejos.Line, "El texto tiene 4 líneas.");
        Assert.AreEqual(1, lejos.Column, "La columna mínima es 1.");
    }

    [TestMethod]
    [Description("Issue #43, UI-037: ToMargin traduce cada problema con línea a una marca del editor con su gravedad; los de la descripción no van al margen")]
    public void Ui037_ToMarginTraduceLosProblemasConLinea()
    {
        var issues = new[]
        {
            new EditorIssue(3, 5, "falla", "a", EditorIssueSeverity.Error),
            new EditorIssue(7, null, "aviso", "b", EditorIssueSeverity.Warning),
            new EditorIssue(null, null, "descripción", "c", EditorIssueSeverity.Error, "description")
        };

        var margen = EditorIssues.ToMargin(issues);

        Assert.HasCount(2, margen);
        Assert.AreEqual(3, margen[0].Line);
        Assert.AreEqual(5, margen[0].Column);
        Assert.AreEqual("falla", margen[0].Message);
        Assert.AreEqual(CodeDiagnosticSeverity.Error, margen[0].Severity);
        Assert.AreEqual(7, margen[1].Line);
        Assert.AreEqual(1, margen[1].Column);
        Assert.AreEqual(CodeDiagnosticSeverity.Warning, margen[1].Severity);
    }

    // ---------- MarkdownFormat (UI-032) ----------

    [TestMethod]
    [Description("Issue #43, UI-032: cada botón de formato envuelve la selección o inserta un fragmento de Markdown, y todos están definidos")]
    public void Ui032_MarkdownFormatDefineTodasLasOrdenes()
    {
        foreach (var kind in Enum.GetValues<MarkdownFormatKind>())
        {
            var format = MarkdownFormat.For(kind);
            var envuelve = format.Before is not null && format.After is not null;
            Assert.AreNotEqual(envuelve, format.Insert is not null, $"{kind}: envuelve o inserta, no ambas cosas.");
        }
        Assert.AreEqual(new MarkdownFormat("**", "**", null), MarkdownFormat.For(MarkdownFormatKind.Bold));
        Assert.AreEqual(new MarkdownFormat("*", "*", null), MarkdownFormat.For(MarkdownFormatKind.Italic));
        Assert.AreEqual("[", MarkdownFormat.For(MarkdownFormatKind.Link).Before);
        Assert.AreEqual("](https://)", MarkdownFormat.For(MarkdownFormatKind.Link).After);
        Assert.AreEqual("[[", MarkdownFormat.For(MarkdownFormatKind.Wikilink).Before);
        Assert.AreEqual("]]", MarkdownFormat.For(MarkdownFormatKind.Wikilink).After);
        StringAssert.Contains(MarkdownFormat.For(MarkdownFormatKind.Mermaid).Insert, "```mermaid");
        StringAssert.Contains(MarkdownFormat.For(MarkdownFormatKind.Table).Insert, "| --- | --- |");
        Assert.Throws<ArgumentOutOfRangeException>(() => MarkdownFormat.For((MarkdownFormatKind)99));
    }

    [TestMethod]
    [Description("Issue #43, UI-032, DIAG-020: el bloque Mermaid que inserta la barra es un diagrama que el núcleo reconoce y valida como página")]
    public void Ui032_ElBloqueMermaidInsertadoEsReconocidoPorElNucleo()
    {
        var insertado = MarkdownFormat.For(MarkdownFormatKind.Mermaid).Insert!;
        var texto = FrontmatterText.NewPage("concept", "Con diagrama") + insertado;

        var borrador = s_world.Snapshot.Pages(s_world.Personal).PreviewDraft("wiki/con-diagrama.md", texto);

        Assert.AreEqual("Con diagrama", borrador.Page.Frontmatter.Title);
        Assert.HasCount(1, borrador.Page.MermaidBlocks);
        StringAssert.Contains(borrador.Page.MermaidBlocks[0].Source, "flowchart TD");
    }

    // ---------- NewPagePlan (UI-038, VAULT-012) ----------

    [TestMethod]
    [Description("Issue #43, UI-038, VAULT-012: el slug se deriva del título y se avisa si ya existe; el plan válido lleva al editor en modo creación")]
    public void Ui038_NewPagePlanDerivaElSlugYAvisaSiExiste()
    {
        var libre = NewPagePlan.Create(s_world.Snapshot, "personal", "ideas", "concept", "  Una Idea Nueva  ");
        Assert.AreEqual("una-idea-nueva", libre.Slug);
        Assert.AreEqual("wiki/ideas", libre.Folder);
        Assert.IsTrue(libre.SlugValid);
        Assert.IsFalse(libre.SlugExists);
        Assert.IsTrue(libre.FolderValid);
        Assert.IsTrue(libre.CanCreate);
        Assert.IsNotNull(libre.Href);
        StringAssert.StartsWith(libre.Href, ShellRoutes.Editor("personal", "una-idea-nueva"));
        StringAssert.Contains(libre.Href, "carpeta=" + Uri.EscapeDataString("wiki/ideas"));
        StringAssert.Contains(libre.Href, "tipo=concept");
        StringAssert.Contains(libre.Href, "titulo=" + Uri.EscapeDataString("Una Idea Nueva"));

        var existente = NewPagePlan.Create(s_world.Snapshot, "personal", "", "concept", "Nota A");
        Assert.AreEqual("nota-a", existente.Slug);
        Assert.IsTrue(existente.SlugExists, "El sistema no añade sufijos: avisa y no deja crear.");
        Assert.IsFalse(existente.CanCreate);
        Assert.IsNull(existente.Href);
    }

    [TestMethod]
    [Description("Issue #43, UI-038: título sin slug válido, carpeta fuera de wiki/, tipo desconocido y vault inexistente impiden crear")]
    public void Ui038_NewPagePlanRechazaLoInvalido()
    {
        Assert.IsFalse(NewPagePlan.Create(s_world.Snapshot, "personal", "", "concept", "").CanCreate);
        Assert.IsFalse(NewPagePlan.Create(s_world.Snapshot, "personal", "", "concept", "!!!").SlugValid);
        Assert.IsFalse(NewPagePlan.Create(s_world.Snapshot, "personal", "../fuera", "concept", "Valida").FolderValid);
        Assert.IsFalse(NewPagePlan.Create(s_world.Snapshot, "personal", "", "inventado", "Valida").CanCreate);
        Assert.IsFalse(NewPagePlan.Create(s_world.Snapshot, "personal", "", "", "Valida").CanCreate);
        var sinVault = NewPagePlan.Create(s_world.Snapshot, "no-existe", "", "concept", "Nota A");
        Assert.IsFalse(sinVault.SlugExists);
        // Control positivo: el mismo título con todo válido sí se puede crear.
        Assert.IsTrue(NewPagePlan.Create(s_world.Snapshot, "personal", "", "concept", "Valida").CanCreate);
    }

    [TestMethod]
    [Description("Issue #43, UI-038: la carpeta se normaliza siempre dentro de wiki/")]
    [DataRow(null, "wiki")]
    [DataRow("", "wiki")]
    [DataRow("wiki", "wiki")]
    [DataRow("/redes/", "wiki/redes")]
    [DataRow("redes\\vlan", "wiki/redes/vlan")]
    [DataRow("wiki/redes", "wiki/redes")]
    public void Ui038_NormalizeFolder(string? entrada, string esperada) =>
        Assert.AreEqual(esperada, NewPagePlan.NormalizeFolder(entrada));
}
