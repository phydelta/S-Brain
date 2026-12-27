using AngleSharp.Dom;
using AngleSharp.Html.Parser;
using SBrain.Service;
using SBrain.Vault;

namespace SBrain.Vault.Tests;

/// <summary>
/// Issue #42: el render del cuerpo de una página (<see cref="PageRenderer"/>). Los diagramas Mermaid van en el sitio de su
/// bloque (DIAG-004, criterio 1), el HTML del contenido no se ejecuta (SEC-036, SEC-037) y las referencias se distinguen
/// (UI-015, UI-017 a UI-019). Cada prueba nombra el requisito que comprueba.
/// </summary>
[TestClass]
public sealed class PageRendererTests
{
    private static ReadingWorld s_world = null!;

    [ClassInitialize]
    public static void Prepare(TestContext _) => s_world = ReadingWorld.CreateSynthetic();

    [ClassCleanup]
    public static void Clean() => s_world.Dispose();

    // ---------- Ayudas ----------

    private static VaultPage PageOf(string body) => new("wiki/x.md", "x", body, body, "es",
        new(PageType.Concept, "X", null, null, null, null, null, null, null, null), false);

    private static RenderedPage Render(string markdown, PageRenderContext? context = null) =>
        PageRenderer.Render(PageOf(markdown), context ?? new PageRenderContext());

    private static string Html(string markdown) => string.Concat(Render(markdown).Segments.OfType<HtmlSegment>().Select(item => item.Html));

    private static IElement Body(string html) => new HtmlParser().ParseDocument("<body>" + html + "</body>").Body!;

    private static string Html(RenderedPage page) => string.Concat(page.Segments.OfType<HtmlSegment>().Select(item => item.Html));

    /// <summary>Forma de la secuencia de segmentos: <c>H</c> para HTML y <c>D</c> para un diagrama.</summary>
    internal static string Shape(IEnumerable<PageSegment> segments) =>
        string.Concat(segments.Select(segment => segment is DiagramSegment ? 'D' : 'H'));

    private static string Text(RenderedPage page) => Body(Html(page)).TextContent;

    // ---------- DIAG-004 / criterio 1: los diagramas en el orden del documento ----------

    [TestMethod]
    [Description("Issue #42, criterio 1 y DIAG-004: varios diagramas intercalados con HTML salen en el orden del documento")]
    public void Diag004_LosDiagramasSalenIntercaladosEnElOrdenDelDocumento()
    {
        var page = s_world.Read(s_world.Personal, "diagramas").Body;

        // Primer párrafo, D(flowchart), párrafo+tabla, D(sequence), D(state), párrafo+código, D(graph X), lista+cita+final.
        Assert.AreEqual("HDHDDHDH", Shape(page.Segments));
        var diagramas = page.Segments.OfType<DiagramSegment>().Select(item => item.Block.Source).ToArray();
        StringAssert.StartsWith(diagramas[0], "flowchart TD");
        StringAssert.StartsWith(diagramas[1], "sequenceDiagram");
        StringAssert.StartsWith(diagramas[2], "stateDiagram-v2");
        StringAssert.StartsWith(diagramas[3], "graph LR\n  X --> Y");
        // Los textos de entre medias caen en el segmento que les corresponde.
        var html = page.Segments.Select(item => item is HtmlSegment segment ? segment.Html : "").ToArray();
        StringAssert.Contains(html[0], "Primer párrafo");
        StringAssert.Contains(html[2], "Entre uno y dos");
        StringAssert.Contains(html[2], "<table>");
        StringAssert.Contains(html[5], "Tras el tercero");
        StringAssert.Contains(html[5], "no es un diagrama");
        StringAssert.Contains(html[7], "Final.");
        Assert.IsFalse(html.Where((_, index) => index != 5).Any(item => item.Contains("Tras el tercero")));
    }

    [TestMethod]
    [Description("Issue #42, criterio 1: el orden no depende de los saltos de línea (CRLF)")]
    public void Diag004_ElOrdenEsElMismoConSaltosDeLineaCrlf()
    {
        var lf = s_world.Read(s_world.Personal, "diagramas").Body;
        var crlf = s_world.Read(s_world.Personal, "diagramas-crlf").Body;
        Assert.AreEqual("HDHDDHDH", Shape(crlf.Segments));
        CollectionAssert.AreEqual(lf.Segments.OfType<DiagramSegment>().Select(item => item.Block.Source.ReplaceLineEndings("\n")).ToArray(),
            crlf.Segments.OfType<DiagramSegment>().Select(item => item.Block.Source.ReplaceLineEndings("\n")).ToArray());
    }

    [TestMethod]
    [Description("Issue #42, criterio 1: cada segmento de diagrama lleva el bloque del núcleo cuya línea es la de su fence")]
    public void Diag004_ElBloqueDeCadaSegmentoCorrespondeALaLineaDeSuFenceEnElMarkdownCompleto()
    {
        var page = s_world.Page(s_world.Personal, "diagramas");
        var lines = page.Markdown.ReplaceLineEndings("\n").Split('\n');
        var diagramas = s_world.Read(s_world.Personal, "diagramas").Body.Segments.OfType<DiagramSegment>().ToArray();
        foreach (var segmento in diagramas)
        {
            var fence = lines[segmento.Block.Line - 1].TrimStart();
            Assert.IsTrue(fence.StartsWith("```mermaid", StringComparison.Ordinal) || fence.StartsWith("~~~mermaid", StringComparison.Ordinal),
                $"La línea {segmento.Block.Line} del Markdown completo no abre un bloque Mermaid: «{lines[segmento.Block.Line - 1]}».");
        }
        // Control positivo: el desfase de las líneas del cuerpo es real (el frontmatter ocupa líneas).
        Assert.IsGreaterThan(1, page.BodyStartLine);
        Assert.AreEqual(page.Markdown.ReplaceLineEndings("\n").Split('\n')[page.BodyStartLine - 1], page.Body.ReplaceLineEndings("\n").Split('\n')[0]);
    }

    [TestMethod]
    [Description("Issue #42, DIAG-002: solo los bloques delimitados con la palabra exacta «mermaid» son diagramas")]
    public void Diag002_SoloLosBloquesDelimitadosConLaPalabraExactaMermaidSonDiagramas()
    {
        var body = s_world.Read(s_world.Personal, "variantes").Body;
        // Son diagramas el de «mermaid titulo extra» y el de «~~~mermaid»; «Mermaid», «mermaidx» y el indentado son código.
        Assert.AreEqual("DHD", Shape(body.Segments));
        var html = Html(body);
        StringAssert.Contains(html, "language-Mermaid");
        StringAssert.Contains(html, "language-mermaidx");
        StringAssert.Contains(html, "mermaid indentado");
        // Control positivo: el núcleo cuenta exactamente los mismos dos bloques.
        Assert.HasCount(2, s_world.Page(s_world.Personal, "variantes").MermaidBlocks);
    }

    [TestMethod]
    [Description("Issue #42, DIAG-003: una página que solo tiene diagramas no genera segmentos HTML vacíos")]
    public void Diag003_UnaPaginaSoloDeDiagramasNoGeneraSegmentosHtmlVacios()
    {
        var body = s_world.Read(s_world.Personal, "solo-diagramas").Body;
        Assert.AreEqual("DD", Shape(body.Segments));
    }

    [TestMethod]
    [Description("Issue #42, DIAG-004: una página sin diagramas es un único segmento HTML")]
    public void Diag004_UnaPaginaSinDiagramasEsUnSoloSegmentoHtml()
    {
        Assert.AreEqual("H", Shape(s_world.Read(s_world.Personal, "mezcla").Body.Segments));
        Assert.IsEmpty(Render("").Segments);
    }

    [TestMethod]
    [Description("Issue #42, DIAG-004: un diagrama dentro de una lista o una cita se muestra como código con su fuente, sin perderse")]
    public void Diag004_UnDiagramaAnidadoEnListaOCitaSeMuestraAlMenosComoCodigoConSuFuente()
    {
        var page = s_world.Page(s_world.Personal, "diagramas");
        var body = s_world.Read(s_world.Personal, "diagramas").Body;
        // El núcleo cuenta seis bloques (también los anidados); el render dibuja los cuatro de primer nivel.
        Assert.HasCount(6, page.MermaidBlocks);
        Assert.AreEqual(4, body.Segments.OfType<DiagramSegment>().Count());
        var html = Html(body);
        foreach (var fuente in new[] { "N1 --&gt; N2", "Q1 --&gt; Q2" })
        {
            StringAssert.Contains(html, fuente, "La fuente de un diagrama anidado no puede perderse.");
        }
        Assert.AreEqual(2, Body(html).QuerySelectorAll("pre > code.language-mermaid").Length);
    }

    [TestMethod]
    [Description("Issue #42, DIAG-004: los diagramas no se reconstruyen desde HTML, así que un bloque con HTML en su fuente sigue siendo datos")]
    public void Diag004_ElTextoDeUnDiagramaNuncaLlegaComoHtml()
    {
        var page = s_world.Read(s_world.Personal, "diagramas").Body;
        Assert.IsFalse(Html(page).Contains("flowchart TD", StringComparison.Ordinal), "La fuente de un diagrama de primer nivel no debe estar en el HTML.");
        Assert.IsFalse(Html(page).Contains("sequenceDiagram", StringComparison.Ordinal));
    }

    [TestMethod]
    [Description("Issue #42, control positivo: la comprobación de orden detecta los diagramas amontonados al final (el defecto original)")]
    public void Diag004_ControlPositivo_LaFormaDetectaLosDiagramasAlFinal()
    {
        var alFinal = new PageSegment[] { new HtmlSegment("a"), new HtmlSegment("b"), new DiagramSegment(null!), new DiagramSegment(null!) };
        var enSuSitio = new PageSegment[] { new HtmlSegment("a"), new DiagramSegment(null!), new HtmlSegment("b"), new DiagramSegment(null!) };
        Assert.AreEqual("HHDD", Shape(alFinal));
        Assert.AreNotEqual(Shape(alFinal), Shape(enSuSitio));
        Assert.AreEqual("HDHD", Shape(enSuSitio));
    }

    [TestMethod]
    [Description("Issue #42, DIAG-018: un bloque que declara accTitle y accDescr los usa como título y descripción accesibles")]
    public void Diag018_ElBloqueConAccTitleYAccDescrDeclaradosLosUsaComoTituloYDescripcion()
    {
        // El snapshot del servicio se construye sin validador (ServiceContent.Pages), igual que este.
        var body = s_world.Read(s_world.Personal, "diagrama-accesible").Body;
        var bloque = Assert.ContainsSingle(body.Segments.OfType<DiagramSegment>()).Block;
        Assert.AreEqual("Título propio del bloque", bloque.AccessibleTitle, "DIAG-018: si el bloque declara accTitle, se usa.");
        Assert.AreEqual("Descripción propia del bloque", bloque.AccessibleDescription, "DIAG-018: si declara accDescr, se usa.");
    }

    [TestMethod]
    [Description("Issue #42, DIAG-018: sin accTitle el título del diagrama es el de la página")]
    public void Diag018_SinAccTitleElTituloEsElDeLaPagina()
    {
        var bloque = s_world.Read(s_world.Personal, "diagramas").Body.Segments.OfType<DiagramSegment>().First().Block;
        Assert.AreEqual("Diagramas intercalados", bloque.AccessibleTitle);
        Assert.IsFalse(string.IsNullOrWhiteSpace(bloque.AccessibleDescription));
    }

    // ---------- SEC-036: el HTML del contenido no se ejecuta ----------

    private static readonly HashSet<string> AllowedTags = new(StringComparer.OrdinalIgnoreCase)
    {
        "p", "h1", "h2", "h3", "h4", "h5", "h6", "a", "ul", "ol", "li", "table", "thead", "tbody", "tfoot", "tr", "th", "td",
        "blockquote", "pre", "code", "em", "strong", "del", "hr", "br", "span", "div", "sup", "sub", "input", "img"
    };

    private static readonly HashSet<string> AllowedAttributes = new(StringComparer.OrdinalIgnoreCase)
    {
        "id", "class", "lang", "title", "aria-label", "aria-hidden", "tabindex", "data-sb-preview", "href", "rel",
        "type", "disabled", "checked", "src", "alt", "loading"
    };

    /// <summary>Lista cerrada de SEC-036: solo estos elementos y atributos, sin <c>style</c> ni manejadores <c>on*</c>, enlaces
    /// solo a <c>http</c>, <c>https</c>, <c>mailto</c> o a la propia web, los externos con <c>rel</c> seguro, las imágenes
    /// solo desde la descarga aislada del propio vault (UI-047) y las casillas siempre deshabilitadas. Devuelve las violaciones encontradas (vacío = el HTML es seguro).</summary>
    internal static List<string> Violations(string html)
    {
        var problems = new List<string>();
        foreach (var element in Body(html).QuerySelectorAll("*"))
        {
            if (!AllowedTags.Contains(element.LocalName))
            {
                problems.Add($"elemento no permitido <{element.LocalName}>");
            }
            foreach (var attribute in element.Attributes)
            {
                if (!AllowedAttributes.Contains(attribute.Name))
                {
                    problems.Add($"atributo no permitido {attribute.Name} en <{element.LocalName}>");
                }
            }
            if (element.LocalName == "a" && element.GetAttribute("href") is { } href)
            {
                var clean = new string(href.Where(character => !char.IsControl(character) && !char.IsWhiteSpace(character)).ToArray());
                var colon = clean.IndexOf(':');
                var scheme = colon > 0 && !clean[..colon].Any(character => character is '/' or '?' or '#')
                    ? clean[..colon].ToLowerInvariant() : null;
                if (clean.StartsWith("//", StringComparison.Ordinal) || clean.StartsWith('\\') || scheme is not (null or "http" or "https" or "mailto"))
                {
                    problems.Add($"enlace no permitido href=\"{href}\"");
                }
                if (scheme is "http" or "https" or "mailto" && !(element.GetAttribute("rel") ?? "").Split(' ').Contains("noopener"))
                {
                    problems.Add($"enlace externo sin rel=noopener: {href}");
                }
            }
            if (element.HasAttribute("src") && (element.LocalName != "img" || element.GetAttribute("src") is not { } source ||
                !source.StartsWith("/owner/images/", StringComparison.Ordinal) || source.Contains("..", StringComparison.Ordinal)))
            {
                problems.Add($"imagen o recurso ajeno a la web: {element.GetAttribute("src")}");
            }
            if (element.LocalName == "input" && (element.GetAttribute("type") != "checkbox" || !element.HasAttribute("disabled")))
            {
                problems.Add("casilla que podría marcarse o campo que no es una casilla");
            }
        }
        return problems;
    }

    [TestMethod]
    [Description("Issue #42, SEC-036 control positivo: la comprobación de lista cerrada detecta HTML peligroso")]
    public void Sec036_ControlPositivo_LaComprobacionDetectaHtmlPeligroso()
    {
        var problemas = Violations("<p onclick=\"x()\">a</p><script>x</script><img src=\"https://e.example/p.png\">" +
            "<a href=\"javascript:alert(1)\">j</a><a href=\"//e.example\">p</a><a href=\"https://e.example\">sin rel</a>" +
            "<input type=\"checkbox\"><div style=\"position:fixed\">s</div><iframe src=\"https://e.example\"></iframe>");
        Assert.IsGreaterThanOrEqualTo(8, problemas.Count, string.Join("; ", problemas));
        Assert.IsEmpty(Violations("<p class=\"a\">ok <a href=\"https://e.example\" rel=\"noopener noreferrer\">x</a></p>"));
    }

    [TestMethod]
    [DataRow("<script>alert('xss')</script>")]
    [DataRow("<img src=\"https://evil.example/x.png\" onerror=\"alert(1)\">")]
    [DataRow("<iframe src=\"https://evil.example\"></iframe>")]
    [DataRow("<a href=\"javascript:alert(1)\" onclick=\"alert(2)\">html crudo</a>")]
    [DataRow("<style>body{display:none}</style>")]
    [DataRow("<div style=\"position:fixed;inset:0\">estilo</div>")]
    [DataRow("<form action=\"https://evil.example\"><input name=\"x\"><button>enviar</button></form>")]
    [DataRow("<object data=\"https://evil.example\"></object> <embed src=\"https://evil.example\"> <link rel=\"stylesheet\" href=\"https://evil.example/x.css\">")]
    [DataRow("<svg onload=\"alert(1)\"><script>alert(2)</script></svg>")]
    [DataRow("<math><mtext><script>alert(1)</script></mtext></math>")]
    [DataRow("<details open ontoggle=\"alert(1)\"><summary>x</summary></details>")]
    [DataRow("<meta http-equiv=\"refresh\" content=\"0;url=https://evil.example\">")]
    [DataRow("<base href=\"https://evil.example/\">")]
    [DataRow("<!-- <script>alert(1)</script> -->")]
    [DataRow("<div>\n\n<script>alert(1)</script>\n\n</div>")]
    [DataRow("texto <b onmouseover=\"alert(1)\">negrita</b> y <a href=\"x\" target=\"_blank\">enlace</a>")]
    [DataRow("&lt;script&gt;alert(1)&lt;/script&gt; &#60;script&#62; &#x3C;img src=x onerror=alert(1)&#x3E;")]
    [Description("Issue #42, SEC-036: el HTML escrito en el contenido se muestra como texto, nunca como elementos")]
    public void Sec036_ElHtmlDelContenidoNoLlegaComoElementosNiAtributos(string markdown)
    {
        var html = Html(markdown);
        Assert.IsEmpty(Violations(html), $"{string.Join("; ", Violations(html))}\nHTML: {html}");
        // El texto sigue ahí (visible), solo que escapado: nada se pierde en silencio.
        Assert.IsFalse(string.IsNullOrWhiteSpace(Body(html).TextContent) && !markdown.StartsWith("<!--", StringComparison.Ordinal), html);
    }

    [TestMethod]
    [DataRow("[js](javascript:alert(1))")]
    [DataRow("[JS](JaVaScRiPt:alert(2))")]
    [DataRow("[data](data:text/html;base64,PHNjcmlwdD4=)")]
    [DataRow("[vb](vbscript:msgbox(1))")]
    [DataRow("[file](file:///etc/passwd)")]
    [DataRow("[ftp](ftp://evil.example/x)")]
    [DataRow("[tel](tel:123)")]
    [DataRow("[blob](blob:https://evil.example/uuid)")]
    [DataRow("[ent](&#106;avascript:alert(1))")]
    [DataRow("[tab](java&#9;script:alert(3))")]
    [DataRow("[salto](jav&#10;ascript:alert(4))")]
    [DataRow("[ctl](java&#1;script:alert(4))")]
    [DataRow("[espacio]( javascript:alert(5))")]
    [DataRow("[angular](<javascript:alert(6)>)")]
    [DataRow("[protocolo](//evil.example/x)")]
    [DataRow("[barra](\\\\evil.example\\x)")]
    [DataRow("[ref][r]\n\n[r]: javascript:alert(7)")]
    [DataRow("![img](javascript:alert(8))")]
    [DataRow("<javascript:alert(9)>")]
    [Description("Issue #42, SEC-036: los enlaces con esquema distinto de http, https y mailto se eliminan; el texto se conserva")]
    public void Sec036_LosEnlacesConEsquemasNoPermitidosNoGeneranEnlace(string markdown)
    {
        var html = Html(markdown);
        Assert.IsEmpty(Body(html).QuerySelectorAll("a"), $"No debe haber enlaces: {html}");
        Assert.IsEmpty(Violations(html));
        Assert.IsFalse(string.IsNullOrWhiteSpace(Body(html).TextContent), "El texto del enlace se conserva.");
    }

    [TestMethod]
    [DataRow("[a](http://example.org/a?b=1&c=2)", "http://example.org/a?b=1&c=2", true)]
    [DataRow("[a](HTTPS://example.org)", "HTTPS://example.org", true)]
    [DataRow("[a](mailto:a@example.org)", "mailto:a@example.org", true)]
    [DataRow("<https://auto.example/x>", "https://auto.example/x", true)]
    [DataRow("<a@example.org>", "mailto:a@example.org", true)]
    [DataRow("www.example.org", "http://www.example.org", true)]
    [DataRow("[a](/vault/personal/page/nota-a)", "/vault/personal/page/nota-a", false)]
    [DataRow("[a](#sec-algo)", "#sec-algo", false)]
    [DataRow("[a](?q=1)", "?q=1", false)]
    [DataRow("[a](otra/pagina.md)", "otra/pagina.md", false)]
    [Description("Issue #42, SEC-036/SEC-037: se admiten http, https, mailto y la propia web; los externos llevan rel=noopener noreferrer")]
    public void Sec036_LosEnlacesPermitidosSeConservanYLosExternosLlevanRelSeguro(string markdown, string href, bool external)
    {
        var html = Html(markdown);
        var enlace = Assert.ContainsSingle(Body(html).QuerySelectorAll("a"));
        Assert.AreEqual(href, System.Net.WebUtility.HtmlDecode(enlace.GetAttribute("href")!), html);
        var rel = (enlace.GetAttribute("rel") ?? "").Split(' ');
        Assert.AreEqual(external, rel.Contains("noopener") && rel.Contains("noreferrer"), html);
        Assert.IsEmpty(Violations(html));
    }

    [TestMethod]
    [Description("Issue #42, SEC-037: una imagen de Markdown no carga ningún recurso: no hay <img> y el texto alternativo queda visible")]
    public void Sec037_UnaImagenDeMarkdownNoGeneraImgYDejaElTextoAlternativo()
    {
        foreach (var markdown in new[] { "![externa](https://evil.example/pixel.png)", "![local](/ruta/local.png)", "![rel](a.png \"título\")",
            "[![enlazada](a.png)](https://ok.example)", "![ref][i]\n\n[i]: https://evil.example/p.png" })
        {
            var html = Html(markdown);
            Assert.IsEmpty(Body(html).QuerySelectorAll("img, picture, source, svg"), html);
            Assert.IsEmpty(Violations(html), html);
        }
        StringAssert.Contains(Body(Html("![texto alternativo](https://evil.example/p.png)")).TextContent, "texto alternativo");
    }

    [TestMethod]
    [Description("Issue #42, SEC-037: una imagen del contenido con URL externa se muestra como un enlace, no como imagen")]
    public void Sec037_UnaImagenExternaSeMuestraComoEnlace()
    {
        var html = Html("![imagen externa](https://evil.example/pixel.png)");
        var enlace = Assert.ContainsSingle(Body(html).QuerySelectorAll("a"), "SEC-037: «DEBE mostrarse como un enlace, no como imagen».");
        Assert.AreEqual("https://evil.example/pixel.png", enlace.GetAttribute("href"));
        StringAssert.Contains(enlace.GetAttribute("rel"), "noopener");
        StringAssert.Contains(enlace.TextContent, "imagen externa");
    }

    [TestMethod]
    [Description("Issue #42, SEC-036: una cadena de información de bloque de código con comillas o etiquetas no rompe el atributo class")]
    public void Sec036_LaCadenaDeInformacionDeUnBloqueDeCodigoQuedaEscapada()
    {
        foreach (var info in new[] { "a\"onmouseover=\"alert(1)", "\"><script>alert(1)</script>", "x' onfocus='alert(1)" })
        {
            var html = Html($"```{info}\ncodigo\n```");
            Assert.IsEmpty(Violations(html), html);
            Assert.IsEmpty(Body(html).QuerySelectorAll("script"));
        }
    }

    [TestMethod]
    [Description("Issue #42, SEC-036: una tabla con alineación no introduce el atributo style, fuera de la lista cerrada")]
    public void Sec036_UnaTablaConAlineacionNoIntroduceStyle()
    {
        var html = Html("| izq | der | centro |\n|:---|---:|:---:|\n| a | b | c |\n");
        Assert.IsEmpty(Violations(html), html);
    }

    [TestMethod]
    [Description("Issue #42, SEC-036: ninguna página de prueba, ni la hostil ni la que usa todo Markdown, genera elementos fuera de la lista cerrada")]
    public void Sec036_LasPaginasDePruebaCumplenLaListaCerrada()
    {
        foreach (var slug in new[] { "seguridad", "mezcla", "inicio", "posiciones", "nota-a", "variantes" })
        {
            var html = Html(s_world.Read(s_world.Personal, slug).Body);
            Assert.IsEmpty(Violations(html), $"{slug}: {string.Join("; ", Violations(html))}");
        }
        // La página hostil conserva el contenido como texto y sus enlaces legítimos.
        var hostil = Body(Html(s_world.Read(s_world.Personal, "seguridad").Body));
        Assert.IsNotEmpty(hostil.QuerySelectorAll("a[href^='https://example.org/a']"));
        Assert.IsNotEmpty(hostil.QuerySelectorAll("a[href^='mailto:a@example.org']"));
        StringAssert.Contains(hostil.TextContent, "<script>alert('xss')</script>");
    }

    // ---------- UI-015: variante de Markdown ----------

    [TestMethod]
    [Description("Issue #42, UI-015: tablas, tachado, listas de tareas, autoenlaces y notas al pie")]
    public void Ui015_RenderizaTablasTachadoTareasAutoenlacesYNotasAlPie()
    {
        var raiz = Body(Html(s_world.Read(s_world.Personal, "mezcla").Body));
        Assert.AreEqual(2, raiz.QuerySelectorAll("table thead th").Length);
        Assert.AreEqual("a", raiz.QuerySelector("table tbody td")!.TextContent);
        Assert.AreEqual("tachado", raiz.QuerySelector("del")!.TextContent);
        var casillas = raiz.QuerySelectorAll("li.task-list-item input[type=checkbox]");
        Assert.AreEqual(2, casillas.Length);
        Assert.IsTrue(casillas[0].HasAttribute("checked"));
        Assert.IsFalse(casillas[1].HasAttribute("checked"));
        Assert.IsNotNull(raiz.QuerySelector("a[href='https://example.org/ruta']"), "autoenlace");
        Assert.IsNotNull(raiz.QuerySelector("a.footnote-ref[href='#fn:1']"), "referencia de nota al pie");
        StringAssert.Contains(raiz.QuerySelector("div.footnotes li#fn\\:1")!.TextContent, "Texto de la nota.");
        Assert.IsNotNull(raiz.QuerySelector("blockquote"));
        Assert.IsNotNull(raiz.QuerySelector("pre > code.language-csharp"));
        // El HTML dentro de un bloque de código es texto.
        StringAssert.Contains(raiz.QuerySelector("pre code")!.TextContent, "<b>no es HTML</b>");
        Assert.IsEmpty(raiz.QuerySelectorAll("pre code b"));
    }

    [TestMethod]
    [Description("Issue #42, UI-015: las listas de tareas no se pueden marcar desde la vista de la página")]
    public void Ui015_LasCasillasDeLasTareasEstanDeshabilitadasYSinNombreDeCampo()
    {
        var html = Html("- [x] hecha\n- [ ] pendiente\n  - [ ] anidada\n1. [ ] numerada\n");
        var casillas = Body(html).QuerySelectorAll("input");
        Assert.AreEqual(4, casillas.Length);
        Assert.IsTrue(casillas.All(casilla => casilla.HasAttribute("disabled") && casilla.GetAttribute("type") == "checkbox"
            && !casilla.HasAttribute("name") && !casilla.HasAttribute("onclick") && !casilla.HasAttribute("onchange")), html);
        Assert.IsEmpty(Body(html).QuerySelectorAll("form, button, label"));
    }

    [TestMethod]
    [Description("Issue #42, UI-015: el resaltado y los callouts de Obsidian se muestran como texto")]
    public void Ui015_ElResaltadoYLosCalloutsSeMuestranComoTexto()
    {
        var raiz = Body(Html("Texto ==resaltado== aquí.\n\n> [!note] Título del aviso\n> cuerpo del aviso\n"));
        StringAssert.Contains(raiz.TextContent, "==resaltado==");
        Assert.IsEmpty(raiz.QuerySelectorAll("mark"));
        StringAssert.Contains(raiz.TextContent, "[!note] Título del aviso");
        var cita = raiz.QuerySelector("blockquote")!;
        Assert.IsEmpty(cita.QuerySelectorAll("[class]"), "Un callout no recibe clases ni estructura propia.");
    }

    [TestMethod]
    [Description("Issue #42, UI-015: los encabezados llevan ancla con prefijo sec- y se listan para el índice de la página")]
    public void Ui015_LosEncabezadosTienenAnclaConPrefijoSecYAlimentanElIndice()
    {
        var pagina = s_world.Read(s_world.Personal, "nota-a").Body;
        CollectionAssert.AreEqual(new[] { "Nota A", "Sección uno", "Sección dos" }, pagina.Headings.Select(item => item.Text).ToArray());
        CollectionAssert.AreEqual(new[] { 1, 2, 2 }, pagina.Headings.Select(item => item.Level).ToArray());
        Assert.IsTrue(pagina.Headings.All(item => item.Id.StartsWith(PageRenderer.HeadingIdPrefix, StringComparison.Ordinal)));
        Assert.HasCount(3, pagina.Headings.Select(item => item.Id).Distinct());
        var raiz = Body(Html(pagina));
        foreach (var encabezado in pagina.Headings)
        {
            var elemento = raiz.QuerySelector($"[id='{encabezado.Id}']");
            Assert.IsNotNull(elemento, $"No hay un elemento con id={encabezado.Id}.");
            Assert.AreEqual(encabezado.Level, int.Parse(elemento.LocalName[1..]));
            var ancla = elemento.QuerySelector("a.heading-anchor");
            Assert.IsNotNull(ancla);
            Assert.AreEqual("#" + encabezado.Id, Uri.UnescapeDataString(ancla.GetAttribute("href")!));
            Assert.IsFalse(string.IsNullOrWhiteSpace(ancla.GetAttribute("aria-label")), "El enlace del ancla necesita nombre accesible.");
        }
    }

    [TestMethod]
    [Description("Issue #42, UI-017: el enlace a una sección apunta a un id que existe en la página de destino")]
    public void Ui017_ElEnlaceAUnaSeccionApuntaAlIdDelEncabezadoDeLaPaginaDeDestino()
    {
        var origen = Body(Html(s_world.Read(s_world.Personal, "inicio").Body));
        var destino = s_world.Read(s_world.Personal, "nota-a").Body.Headings;
        var enlace = origen.QuerySelector("a[href*='/nota-a#']:not(.sb-broken)")!;
        var fragmento = Uri.UnescapeDataString(enlace.GetAttribute("href")!.Split('#')[1]);
        Assert.IsTrue(destino.Any(item => item.Id == fragmento), $"El fragmento «{fragmento}» no coincide con ningún id de {string.Join(", ", destino.Select(item => item.Id))}.");
        Assert.AreEqual(PageRenderer.SectionAnchor("Sección dos"), fragmento);
    }

    [TestMethod]
    [Description("Issue #42, UI-017: un enlace a un encabezado con formato en línea apunta al id que genera ese encabezado")]
    public void Ui017_ElEnlaceAUnEncabezadoConFormatoApuntaAlIdGenerado()
    {
        var render = PageRenderer.Render(PageOf("## Con **negrita** y `código`\n\nTexto.\n"), new PageRenderContext());
        var encabezado = Assert.ContainsSingle(render.Headings);
        Assert.AreEqual(PageRenderer.SectionAnchor("Con negrita y código"), encabezado.Id);
        Assert.AreEqual("Con negrita y código", encabezado.Text);
    }

    // ---------- UI-017 a UI-019: wikilinks, referencias rotas y citas ----------

    private static IElement Inicio(params string[] unavailable) =>
        Body(Html(s_world.Read(s_world.Personal, "inicio", unavailable).Body));

    [TestMethod]
    [Description("Issue #42, UI-017: un wikilink válido es un enlace a su página, con el título de destino si no tiene texto")]
    public void Ui017_UnWikilinkValidoEnlazaASuPaginaConElTituloDeDestinoOElAlias()
    {
        var raiz = Inicio();
        var enlaces = raiz.QuerySelectorAll("a.sb-link[href='/vault/personal/page/nota-a']");
        CollectionAssert.AreEqual(new[] { "Nota A", "con alias" }, enlaces.Select(enlace => enlace.TextContent).ToArray());
        Assert.IsTrue(enlaces.All(enlace => !enlace.ClassList.Contains("sb-broken")));
        // A la sección que existe.
        var seccion = raiz.QuerySelector("a.sb-link[href*='nota-a#sec-']:not(.sb-broken)");
        Assert.IsNotNull(seccion);
    }

    [TestMethod]
    [Description("Issue #42, UI-017: un wikilink a otro vault enlaza a su página e indica el vault de destino")]
    public void Ui017_UnWikilinkAOtroVaultEnlazaEIndicaElVaultDeDestino()
    {
        var raiz = Inicio();
        var enlace = raiz.QuerySelector("a.sb-link[href='/vault/vecino/page/guia-vecino']")!;
        Assert.AreEqual("Guía del vecino", enlace.TextContent);
        var indicador = enlace.NextElementSibling!;
        Assert.AreEqual("span", indicador.LocalName);
        Assert.IsTrue(indicador.ClassList.Contains("sb-vault"));
        Assert.AreEqual("(vecino)", indicador.TextContent);
        // Un enlace al mismo vault no lleva indicador.
        Assert.IsFalse(raiz.QuerySelector("a.sb-link[href='/vault/personal/page/nota-a']")!.NextElementSibling?.ClassList.Contains("sb-vault") ?? false);
    }

    [TestMethod]
    [Description("Issue #42, UI-018: una referencia rota se distingue por clase, por símbolo y por texto para lectores de pantalla")]
    public void Ui018_UnaReferenciaRotaSeDistingueDeLaValidaMasAllaDelColor()
    {
        var raiz = Inicio();
        var valido = raiz.QuerySelector("a.sb-link[href='/vault/personal/page/nota-a']")!;
        var roto = raiz.QuerySelector("a.sb-link.sb-broken[href='/editar/personal/fantasma']")!;
        Assert.AreNotEqual(valido.ClassName, roto.ClassName);
        // Sin color: símbolo visible (oculto a lectores) y texto accesible.
        var marca = roto.NextElementSibling!;
        Assert.IsTrue(marca.ClassList.Contains("sb-mark"));
        Assert.AreEqual("true", marca.GetAttribute("aria-hidden"));
        Assert.AreEqual("⚠", marca.TextContent);
        var oculto = marca.NextElementSibling!;
        Assert.IsTrue(oculto.ClassList.Contains("visually-hidden"));
        StringAssert.Contains(oculto.TextContent, "Reading_Broken");
        // La válida no lleva marca ni texto oculto.
        Assert.IsFalse(valido.NextElementSibling?.ClassList.Contains("sb-mark") ?? false);
    }

    [TestMethod]
    [Description("Issue #42, UI-018: un wikilink a una página inexistente ofrece crearla con ese slug")]
    public void Ui018_UnWikilinkAUnaPaginaQueNoExisteOfreceCrearlaConEseSlug()
    {
        var raiz = Inicio();
        Assert.AreEqual("/editar/personal/fantasma", raiz.QuerySelector("a.sb-broken[data-sb-preview^='page|MissingTarget|personal|fantasma']")!.GetAttribute("href"));
        Assert.AreEqual("/editar/vecino/ausente", raiz.QuerySelector("a.sb-broken[data-sb-preview^='page|MissingTarget|vecino|ausente']")!.GetAttribute("href"));
    }

    [TestMethod]
    [Description("Issue #42, UI-018: una sección inexistente se marca rota pero enlaza a la página, y una ambigua no tiene destino")]
    public void Ui018_LaSeccionInexistenteYLaReferenciaAmbiguaSeMarcanRotas()
    {
        var raiz = Inicio();
        var seccion = raiz.QuerySelector("a.sb-broken[data-sb-preview^='page|MissingSection|personal|nota-a']")!;
        StringAssert.StartsWith(seccion.GetAttribute("href"), "/vault/personal/page/nota-a#sec-");
        Assert.IsTrue(seccion.NextElementSibling!.ClassList.Contains("sb-mark"));
        var ambigua = raiz.QuerySelector("[data-sb-preview^='page|Ambiguous|vecino|repetido']")!;
        Assert.AreEqual("span", ambigua.LocalName);
        Assert.IsNull(ambigua.GetAttribute("href"));
        Assert.AreEqual("0", ambigua.GetAttribute("tabindex"), "Sin enlace, sigue siendo enfocable para abrir su explicación con teclado.");
        Assert.IsTrue(ambigua.NextElementSibling!.ClassList.Contains("sb-mark"));
    }

    [TestMethod]
    [Description("Issue #42, UI-018 y REPO-013: una referencia a un vault no disponible se distingue de una rota y no ofrece crear")]
    public void Ui018_UnVaultNoDisponibleSeDistingueDeUnaReferenciaRota()
    {
        var conVaultCaido = Inicio("remoto");
        var noDisponible = conVaultCaido.QuerySelector("[data-sb-preview^='unavailable|']")!;
        Assert.IsTrue(noDisponible.ClassList.Contains("sb-unavailable"));
        Assert.IsFalse(noDisponible.ClassList.Contains("sb-broken"));
        Assert.AreEqual("span", noDisponible.LocalName);
        Assert.IsNull(noDisponible.GetAttribute("href"), "Con el vault caído no se puede crear la página.");
        Assert.AreEqual("⊘", noDisponible.NextElementSibling!.TextContent);
        StringAssert.Contains(noDisponible.NextElementSibling.NextElementSibling!.TextContent, "Reading_Unavailable");
        // Control positivo: sin declararlo no disponible, la misma referencia está rota y ofrece crear.
        var rota = Inicio().QuerySelector("a.sb-broken[href='/editar/remoto/algo']");
        Assert.IsNotNull(rota);
        Assert.IsNull(Inicio().QuerySelector(".sb-unavailable"));
    }

    [TestMethod]
    [Description("Issue #42, UI-019: una cita válida enlaza a su fuente con el localizador visible, también entre vaults")]
    public void Ui019_UnaCitaValidaEnlazaASuFuenteYMuestraElLocalizador()
    {
        var raiz = Inicio();
        var citas = raiz.QuerySelectorAll("span.sb-cite");
        Assert.AreEqual(3, citas.Length);
        var propia = citas[0];
        var enlace = propia.QuerySelector("a.sb-cite-link")!;
        Assert.AreEqual("@manual", enlace.TextContent);
        Assert.AreEqual(ShellRoutes.Source("personal", "manual"), enlace.GetAttribute("href"));
        Assert.AreEqual("p. 3", propia.QuerySelector(".sb-locator")!.TextContent.Trim());
        var vecina = citas[2].QuerySelector("a.sb-cite-link")!;
        Assert.AreEqual("@vecino:guia", vecina.TextContent);
        Assert.AreEqual("/fuentes/vecino/guia", vecina.GetAttribute("href"));
        Assert.AreEqual("cap. 2", citas[2].QuerySelector(".sb-locator")!.TextContent.Trim());
    }

    [TestMethod]
    [Description("Issue #42, UI-019/UI-018: una cita a una fuente que no existe se marca rota y no navega")]
    public void Ui019_UnaCitaRotaSeMarcaRotaYNoTieneDestino()
    {
        var rota = Inicio().QuerySelectorAll("span.sb-cite")[1].QuerySelector(".sb-cite-link")!;
        Assert.AreEqual("span", rota.LocalName);
        Assert.IsTrue(rota.ClassList.Contains("sb-broken"));
        Assert.IsNull(rota.GetAttribute("href"));
        Assert.AreEqual("@falsa", rota.TextContent);
        Assert.AreEqual("⚠", rota.NextElementSibling!.TextContent);
        Assert.IsTrue(rota.GetAttribute("data-sb-preview")!.StartsWith("cite|MissingTarget|", StringComparison.Ordinal));
    }

    [TestMethod]
    [Description("Issue #42, UI-019: la cita lleva a la entrada de la lista de fuentes con ese identificador")]
    public void Ui019_ElDestinoDeLaCitaCoincideConElAnclaDeLaListaDeFuentes()
    {
        Assert.AreEqual("fuente-personal-manual", ShellRoutes.SourceAnchor("personal", "manual"));
        Assert.AreEqual("/fuentes/personal/manual", ShellRoutes.Source("personal", "manual"));
        // La vista de fuentes pinta ese id (SourcesPage.razor): comprobación estática del marcado.
        var pagina = File.ReadAllText(Path.Combine(ReadingWorld.FindRoot(), "src", "SBrain.Service", "Components", "Pages", "SourcesPage.razor"));
        StringAssert.Contains(pagina, "SourceAnchor(");
    }

    [TestMethod]
    [Description("Issue #42, UI-015: UI-047: las imágenes embebidas del vault se cargan desde su descarga aislada y las que faltan se marcan rotas")]
    public void Ui015_LasImagenesEmbebidasSeCarganYLasQueFaltanSeMarcanRotas()
    {
        var raiz = Inicio();
        var presente = Assert.ContainsSingle(raiz.QuerySelectorAll("img").ToArray());
        Assert.AreEqual("/owner/images/personal/plano.svg", presente.GetAttribute("src"));
        Assert.AreEqual("plano.svg", presente.GetAttribute("alt"));
        var ausente = raiz.QuerySelector("span.sb-embed.sb-broken")!;
        Assert.AreEqual("falta.png", ausente.TextContent);
        Assert.AreEqual("⚠", ausente.NextElementSibling!.TextContent);
    }

    [TestMethod]
    [Description("Issue #42, UI-017: ninguna referencia del núcleo queda sin pintar, esté donde esté (tabla, lista, cita, encabezado, nota al pie)")]
    public void Ui017_CadaReferenciaDelNucleoSePintaExactamenteUnaVez()
    {
        foreach (var slug in new[] { "inicio", "posiciones" })
        {
            var lectura = s_world.Read(s_world.Personal, slug);
            var esperadas = s_world.Snapshot.Graph!.References.Where(item => item.From.Slug == slug && item.From.Vault == "personal" &&
                item.Kind is ReferenceKind.Wikilink or ReferenceKind.Citation or ReferenceKind.Embed).ToArray();
            var raiz = Body(Html(lectura.Body));
            var pintadas = raiz.QuerySelectorAll(".sb-link, .sb-cite-link, .sb-embed");
            Assert.IsGreaterThan(10, esperadas.Length);
            Assert.AreEqual(esperadas.Length, pintadas.Length, $"{slug}: referencias del núcleo frente a elementos pintados.");
        }
        // El texto de una referencia no se queda como corchetes literales.
        Assert.DoesNotContain("[[", Body(Html(s_world.Read(s_world.Personal, "posiciones").Body)).TextContent);
    }

    [TestMethod]
    [Description("Issue #42, LNK-001: un wikilink dentro de código en línea no se enlaza")]
    public void Lnk001_UnWikilinkDentroDeCodigoNoSeEnlaza()
    {
        var raiz = Body(Html(s_world.Read(s_world.Personal, "seguridad").Body));
        Assert.AreEqual("[[nota-a]]", raiz.QuerySelectorAll("code").First().TextContent);
        Assert.IsEmpty(raiz.QuerySelectorAll(".sb-link"));
    }

    [TestMethod]
    [Description("Issue #42, UI-017: la vista previa de cada referencia viaja en data-sb-preview y se puede reconstruir")]
    public void Ui018_CadaReferenciaConVistaPreviaLlevaUnaClaveValida()
    {
        foreach (var elemento in Inicio().QuerySelectorAll("[data-sb-preview]"))
        {
            Assert.IsTrue(PreviewKey.TryParse(elemento.GetAttribute("data-sb-preview"), out var tipo, out _, out var vault, out var destino, out _),
                elemento.OuterHtml);
            Assert.IsTrue(tipo is "page" or "cite" or "embed" or "unavailable");
            Assert.IsFalse(string.IsNullOrEmpty(vault) || string.IsNullOrEmpty(destino));
            // Todo elemento con vista previa es enfocable: enlace o tabindex.
            Assert.IsTrue(elemento.LocalName == "a" && elemento.HasAttribute("href") || elemento.GetAttribute("tabindex") == "0", elemento.OuterHtml);
        }
    }

    // ---------- PreviewKey ----------

    private static VaultReference ReferenceTo(ReferenceState state, string vault, string target, string? section) =>
        new(new ReferencePage("origen", "wiki/o.md", "o"), ReferenceKind.Wikilink, new ReferencePosition(1, 1), state, vault, target,
            Section: section);

    [TestMethod]
    [DataRow("page", ReferenceState.Resolved, "personal", "nota-a", null)]
    [DataRow("page", ReferenceState.MissingSection, "personal", "nota-a", "Sección uno")]
    [DataRow("page", ReferenceState.MissingSection, "personal", "nota-a", "Con | barra")]
    [DataRow("page", ReferenceState.MissingTarget, "vecino", "carpeta/pagina", null)]
    [DataRow("page", ReferenceState.Ambiguous, "vecino", "repetido", null)]
    [DataRow("unavailable", ReferenceState.MissingTarget, "remoto", "algo", null)]
    [DataRow("cite", ReferenceState.Resolved, "personal", "manual", null)]
    [DataRow("embed", ReferenceState.MissingTarget, "personal", "falta.png", null)]
    [Description("Issue #42, UI-018: la clave de vista previa se escribe y se lee sin pérdida")]
    public void PreviewKey_SeEscribeYSeLeeSinPerdida(string tipo, ReferenceState estado, string vault, string destino, string? seccion)
    {
        var clave = PreviewKey.Format(tipo, ReferenceTo(estado, vault, destino, seccion));
        Assert.IsTrue(PreviewKey.TryParse(clave, out var kind, out var state, out var v, out var target, out var section), clave);
        Assert.AreEqual((tipo, estado, vault, destino, seccion), (kind, state, v, target, section));
    }

    [TestMethod]
    [DataRow(null)]
    [DataRow("")]
    [DataRow("page")]
    [DataRow("page|Resolved|personal|nota-a")]
    [DataRow("page|NoEsUnEstado|personal|nota-a|")]
    [DataRow("|||||")]
    [DataRow("a|b|c|d|e|f")]
    [Description("Issue #42: una clave que no es una clave se rechaza sin excepción")]
    public void PreviewKey_RechazaLasClavesMalformadas(string? clave)
    {
        // Control positivo en la misma prueba: una clave bien formada sí se acepta.
        Assert.IsTrue(PreviewKey.TryParse("page|Resolved|personal|nota-a|", out _, out _, out _, out _, out _));
        Assert.IsFalse(PreviewKey.TryParse(clave, out _, out _, out _, out _, out _), clave);
    }

    [TestMethod]
    [Description("Issue #42, UI-018: pedir la vista previa con una clave manipulada no falla ni revela nada de un vault que no existe")]
    public void PreviewKey_UnaClaveManipuladaNoFallaNiRevelaDatosInexistentes()
    {
        var lectura = s_world.Read(s_world.Personal, "inicio");
        foreach (var clave in new[] { "page|Resolved|noexiste|nota-a|", "page|Resolved|personal|../../etc/passwd|", "cite|Resolved|personal|noexiste|",
            "cite|Resolved|noexiste|x|", "embed|Resolved|personal|x|", "unavailable|Resolved|x|y|", "page|99|personal|noexiste|",
            new string('x', 5000), "page|Resolved|personal|" + new string('y', 5000) + "|" })
        {
            var preview = lectura.Preview(clave);
            if (preview is not null)
            {
                Assert.IsFalse(string.IsNullOrWhiteSpace(preview.Title), clave);
                Assert.IsNull(preview.Summary, $"No debe revelar un resumen inexistente: {clave}");
            }
        }
        Assert.IsNull(lectura.Preview(null));
    }
}
