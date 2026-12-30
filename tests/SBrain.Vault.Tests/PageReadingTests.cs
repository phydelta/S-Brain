using System.Globalization;
using System.Resources;
using System.Text.RegularExpressions;
using SBrain.Service;
using SBrain.Vault;

namespace SBrain.Vault.Tests;

/// <summary>
/// Issue #42: el modelo de lectura que usa la web, sin componentes ni navegador. Los enlaces entrantes salen del grafo del
/// núcleo (UI-020, LNK-015), los metadatos del frontmatter y del historial de Git (UI-016, FM-020, FM-021, ALC-027), las
/// vistas previas de las referencias (UI-018, UI-019), el catálogo (IDX-013), la cronología (IDX-028) y el inicio del
/// vault (UI-013). También los textos es/en y las rutas del marco.
/// </summary>
[TestClass]
public sealed class PageReadingTests
{
    private static ReadingWorld s_world = null!;
    private static ReadingWorld s_demo = null!;

    [ClassInitialize]
    public static void Prepare(TestContext _)
    {
        s_world = ReadingWorld.CreateSynthetic();
        s_demo = ReadingWorld.CreateDemo();
    }

    [ClassCleanup]
    public static void Clean()
    {
        s_world.Dispose();
        s_demo.Dispose();
        s_lectura?.Dispose();
        s_lectura = null;
    }

    /// <summary>Textos reales de <c>ReadingTexts.resx</c> (o <c>.en.resx</c>) para comprobar el contenido, no solo la clave.</summary>
    private static Func<string, string> Texts(string culture)
    {
        var resources = new ResourceManager("SBrain.Service.Resources.ReadingTexts", typeof(ReadingTexts).Assembly);
        return key => resources.GetString(key, CultureInfo.GetCultureInfo(culture)) ?? throw new AssertFailedException($"Falta la clave {key} ({culture}).");
    }

    // ---------- UI-020 y criterio 2: enlaces entrantes = modelo del núcleo ----------

    [TestMethod]
    [Description("Issue #42, criterio 2 y UI-020: los enlaces entrantes de cada página coinciden con ReferenceGraph.Backlinks del núcleo")]
    public void Ui020_LosEnlacesEntrantesDeCadaPaginaCoincidenConLosBacklinksDelNucleo()
    {
        var comprobadas = 0;
        var conEntrantes = 0;
        foreach (var world in new[] { s_world, s_demo })
        {
            var graph = world.Snapshot.Graph!;
            foreach (var target in world.Snapshot.Vaults)
            {
                foreach (var page in world.Snapshot.Catalog(target).Pages.Where(item => item.Frontmatter.Type is not null && world.Snapshot.Catalog(target).Find(item.Slug) is not null))
                {
                    var self = new ReferencePage(target.Vault.Name, page.Path, page.Slug);
                    var esperados = graph.Backlinks(self).Where(from => from != self).Select(from => (from.Vault, from.Slug))
                        .Order().ToArray();
                    var obtenidos = world.Read(target, page.Slug).Backlinks.SelectMany(group => group.Entries)
                        .Select(entry => (entry.Vault, entry.Slug)).Distinct().Order().ToArray();
                    CollectionAssert.AreEqual(esperados, obtenidos, $"{target.Vault.Name}:{page.Slug}");
                    comprobadas++;
                    conEntrantes += esperados.Length > 0 ? 1 : 0;
                }
            }
        }
        // La comparación no es vacía: hay muchas páginas y bastantes con enlaces entrantes.
        Assert.IsGreaterThan(30, comprobadas);
        Assert.IsGreaterThan(15, conEntrantes);
    }

    [TestMethod]
    [Description("Issue #42, UI-020: los enlaces entrantes se agrupan por vault y por clase, con el título de la página de origen, sin duplicados ni la propia página")]
    public void Ui020_LosEnlacesEntrantesSeAgrupanPorVaultYClaseConElTituloDeOrigen()
    {
        var grupos = s_world.Read(s_world.Personal, "nota-a").Backlinks;
        var resumen = grupos.Select(group => $"{group.Vault}/{group.Kind}: " +
            string.Join(", ", group.Entries.Select(entry => $"{entry.Title} <{entry.Vault}:{entry.Slug}> {entry.Href}"))).ToArray();
        CollectionAssert.AreEqual(new[]
        {
            "personal/Wikilink: Enlaza a A <personal:enlaza-a-a> /vault/personal/page/enlaza-a-a, Inicio de pruebas <personal:inicio> /vault/personal/page/inicio, Posiciones <personal:posiciones> /vault/personal/page/posiciones",
            "personal/BasedOn: Basada en A <personal:basada-en-a> /vault/personal/page/basada-en-a",
            "vecino/Wikilink: Neighbor links <vecino:enlaza-a-personal> /vault/vecino/page/enlaza-a-personal, Twice <vecino:enlaza-dos-veces> /vault/vecino/page/enlaza-dos-veces",
            "vecino/BasedOn: Neighbor links <vecino:enlaza-a-personal> /vault/vecino/page/enlaza-a-personal"
        }, resumen, string.Join("\n", resumen));
        // «enlaza-dos-veces» enlaza dos veces (con y sin sección) y sale una; «nota-a» se enlaza a sí misma y no sale.
        Assert.IsFalse(grupos.SelectMany(group => group.Entries).Any(entry => entry.Slug == "nota-a"));
        Assert.AreEqual(1, grupos.SelectMany(group => group.Entries).Count(entry => entry.Slug == "enlaza-dos-veces"));
    }

    [TestMethod]
    [Description("Issue #42, LNK-015 y UI-020: las citas, los embeds y las referencias rotas no son enlaces entrantes")]
    public void Lnk015_LasCitasLosEmbedsYLasReferenciasRotasNoCuentanComoEntrantes()
    {
        // «inicio» cita [@manual] pero solo la página de la fuente, «manual-resumen», es destino de ese tipo de referencia: no aparece.
        var delResumen = s_world.Read(s_world.Personal, "manual-resumen").Backlinks;
        Assert.IsEmpty(delResumen.SelectMany(group => group.Entries).Where(entry => entry.Slug is "inicio" or "cita-a-a"));
        // Una página a la que solo apunta una referencia rota no tiene entrantes.
        Assert.IsEmpty(s_world.Read(s_world.Personal, "huerfana").Backlinks);
        // Control positivo: la página con wikilinks resueltos sí los tiene.
        Assert.IsNotEmpty(s_world.Read(s_world.Personal, "nota-a").Backlinks);
        // «inicio» tiene un wikilink con sección inexistente a nota-a: cuenta (el destino existe).
        Assert.IsTrue(s_world.Read(s_world.Personal, "nota-a").Backlinks.SelectMany(group => group.Entries).Any(entry => entry.Slug == "inicio"));
    }

    [TestMethod]
    [Description("Issue #42, UI-020: en el vault de ejemplo la página huérfana no tiene entrantes y el hub tiene muchos")]
    public void Ui020_ElVaultDeEjemploTieneUnaHuerfanaYUnPaginaDeEntradaMuyEnlazada()
    {
        Assert.IsEmpty(s_demo.Read(s_demo.Demo, "nota-suelta").Backlinks);
        var hub = s_demo.Read(s_demo.Demo, "huerto-urbano").Backlinks.SelectMany(group => group.Entries).Select(entry => entry.Slug).Distinct().ToArray();
        Assert.IsGreaterThanOrEqualTo(10, hub.Length);
    }

    // ---------- #108, UI-070: texto que rodea a cada referencia entrante ----------

    private static ReadingWorld? s_lectura;

    private static ReadingWorld Lectura108 => s_lectura ??= ReadingWorld.CreateLecture();

    private static BacklinkEntry Entrante(string vault, string slug, ReferenceKind clase = ReferenceKind.Wikilink) =>
        Lectura108.Read(Lectura108.Personal, "destino").Backlinks
            .Single(grupo => grupo.Vault == vault && grupo.Kind == clase).Entries.Single(entrada => entrada.Slug == slug);

    [TestMethod]
    [Description("Issue #108, UI-070: el contexto es el texto del párrafo, encabezado, elemento de lista o fila de tabla, sin sintaxis markdown; el wikilink sin alias muestra el título del destino y la cita se omite")]
    [DataRow("sin-alias", "Antes Página destino después.")]
    [DataRow("con-alias", "Antes el sitio después.")]
    [DataRow("formato", "Un texto con énfasis, tachado, código y un enlace junto a Página destino.")]
    [DataRow("cita", "Según el Página destino vale.")]
    [DataRow("tabla", "Tomate · ver Página destino")]
    [DataRow("tabla-alias", "alias en tabla · celda")]
    [DataRow("lista", "segundo con Página destino")]
    [DataRow("encabezado", "Sobre Página destino")]
    [DataRow("nota-al-pie", "La nota cita Página destino.")]
    [DataRow("basada-y-enlaza", "Enlaza Página destino.")]
    public void Ui070_ElContextoEsElTextoQueRodeaAlEnlaceSinSintaxis(string origen, string esperado) =>
        CollectionAssert.AreEqual(new[] { esperado }, Entrante("personal", origen).Contexts!.ToArray());

    [TestMethod]
    [Description("Issue #108, UI-070: dos enlaces en el mismo párrafo dan un contexto; en párrafos distintos, uno por párrafo y en su orden")]
    public void Ui070_UnContextoPorParrafoSinRepetir()
    {
        CollectionAssert.AreEqual(new[] { "Página destino y otra vez aquí." }, Entrante("personal", "un-parrafo").Contexts!.ToArray());
        CollectionAssert.AreEqual(new[] { "Primero Página destino.", "Segundo allí." }, Entrante("personal", "dos-parrafos").Contexts!.ToArray());
    }

    [TestMethod]
    [Description("Issue #108, UI-070: con finales de línea CRLF el contexto se localiza igual, también en una tabla")]
    public void Ui070_ConCrlfElContextoSeLocalizaIgual()
    {
        // Control: la página leída tiene de verdad CRLF.
        Assert.Contains("\r\n", File.ReadAllText(Path.Combine(Lectura108.Repo, "personal", "wiki", "crlf.md")));
        CollectionAssert.AreEqual(new[] { "Primera línea con Página destino dentro.", "fila · z" },
            Entrante("personal", "crlf").Contexts!.ToArray());
    }

    [TestMethod]
    [Description("Issue #108, UI-070 y UI-020: based_on no tiene contexto y la agrupación por vault y clase se mantiene; desde otro vault se resuelven los títulos de cada destino")]
    public void Ui070_BasedOnSinContextoYEnlaceDesdeOtroVault()
    {
        Assert.IsEmpty(Entrante("personal", "solo-basada", ReferenceKind.BasedOn).Contexts!);
        Assert.IsEmpty(Entrante("personal", "basada-y-enlaza", ReferenceKind.BasedOn).Contexts!);
        CollectionAssert.AreEqual(new[] { "See Página destino and Local neighbor here." }, Entrante("vecino", "desde-fuera").Contexts!.ToArray());
        CollectionAssert.AreEqual(new[] { "personal/Wikilink", "personal/BasedOn", "vecino/Wikilink" },
            Lectura108.Read(Lectura108.Personal, "destino").Backlinks.Select(grupo => $"{grupo.Vault}/{grupo.Kind}").ToArray());
    }

    [TestMethod]
    [Description("Issue #108, UI-070: un enlace con texto en blanco al final de un párrafo largo, tras el que se omite una cita, no rompe el contexto")]
    public void Ui070_UnEnlaceEnBlancoAntesDeUnaCitaAlFinalNoLanza()
    {
        var grupo = Assert.ContainsSingle(Lectura108.Read(Lectura108.Personal, "destino-blanco").Backlinks);
        var contexto = Assert.ContainsSingle(Assert.ContainsSingle(grupo.Entries).Contexts!);
        Assert.IsLessThanOrEqualTo(200, contexto.Length);
        Assert.StartsWith("…", contexto);
        Assert.EndsWith("antes039", contexto);
    }

    [TestMethod]
    [Description("Issue #108, UI-070: en un párrafo largo el contexto tiene 200 caracteres como máximo, contiene el enlace y no parte palabras")]
    public void Ui070_UnParrafoLargoSeRecortaAlrededorDelEnlace()
    {
        var contexto = Assert.ContainsSingle(Entrante("personal", "largo").Contexts!);
        Assert.IsLessThanOrEqualTo(LinkContext.MaxLength, contexto.Length);
        Assert.IsGreaterThan(150, contexto.Length, "Se aprovecha el espacio.");
        Assert.Contains("antes079 Página destino tras000", contexto);
        Assert.StartsWith("…", contexto);
        Assert.EndsWith("…", contexto);
        var enteras = (ReadingWorld.Palabras("antes", 80) + " Página destino " + ReadingWorld.Palabras("tras", 80)).Split(' ').ToHashSet();
        Assert.IsTrue(contexto.Trim('…').Split(' ').All(enteras.Contains), contexto);
    }

    [TestMethod]
    [Description("Issue #108, UI-070: el recorte no pasa de 200 con el enlace al principio, en medio o al final, y marca con puntos suspensivos lo omitido")]
    [DataRow(0, false, true)]
    [DataRow(60, true, true)]
    [DataRow(120, true, false)]
    public void Ui070_ElRecorteConservaElEnlaceEnCualquierPosicion(int antes, bool cortaPrincipio, bool cortaFinal)
    {
        var previas = ReadingWorld.Palabras("a", antes);
        var texto = $"{previas} ENLACE {ReadingWorld.Palabras("b", 120 - antes)}".Trim();
        var recorte = LinkContext.Crop(texto, texto.IndexOf("ENLACE", StringComparison.Ordinal), "ENLACE".Length);
        Assert.IsLessThanOrEqualTo(200, recorte.Length);
        Assert.Contains("ENLACE", recorte);
        Assert.AreEqual(cortaPrincipio, recorte.StartsWith('…'), recorte);
        Assert.AreEqual(cortaFinal, recorte.EndsWith('…'), recorte);
        var enteras = texto.Split(' ').ToHashSet();
        Assert.IsTrue(recorte.Trim('…').Split(' ').All(enteras.Contains), recorte);
    }

    [TestMethod]
    [Description("Issue #108, UI-070: 200 caracteres van enteros y 201 se recortan")]
    public void Ui070_ElLimiteSonDoscientosCaracteres()
    {
        var justo = "ENLACE " + new string('a', 193);
        Assert.AreEqual(justo, LinkContext.Crop(justo, 0, 6));
        var pasado = justo + "a";
        var recorte = LinkContext.Crop(pasado, 0, 6);
        Assert.IsLessThanOrEqualTo(200, recorte.Length);
        Assert.AreNotEqual(pasado, recorte);
        Assert.EndsWith("…", recorte);
    }

    [TestMethod]
    [Description("Issue #108, UI-070: sin espacios y con emojis, en cualquier posición del enlace: 200 como máximo, el enlace dentro y sin partir un par sustituto")]
    public void Ui070_SinEspaciosYConEmojisNoSeParteNingunCaracter()
    {
        var emojis = string.Concat(Enumerable.Repeat("😀", 150));
        foreach (var relleno in new[] { emojis, "x" + emojis, new string('a', 300), string.Concat(Enumerable.Repeat("ab 😀😀 ", 45)) })
        {
            // Posiciones que no parten un par sustituto del propio relleno.
            foreach (var posicion in Enumerable.Range(0, relleno.Length + 1)
                         .Where(indice => indice == relleno.Length || !char.IsLowSurrogate(relleno[indice])))
            {
                var texto = relleno.Insert(posicion, "ENLACE");
                var recorte = LinkContext.Crop(texto, posicion, 6);
                Assert.IsLessThanOrEqualTo(200, recorte.Length, $"posición {posicion}");
                Assert.Contains("ENLACE", recorte, $"posición {posicion}");
                // Codificar en UTF-8 estricto falla con un par sustituto partido.
                new System.Text.UTF8Encoding(false, true).GetByteCount(recorte);
            }
        }
    }

    [TestMethod]
    [Description("Issue #108, UI-070: un enlace de más de 200 caracteres se recorta a 200 desde su principio")]
    public void Ui070_UnEnlaceMasLargoQueElMaximoSeRecorta()
    {
        var enlace = ReadingWorld.Palabras("largo", 40);
        var texto = $"Antes {enlace} después";
        var recorte = LinkContext.Crop(texto, 6, enlace.Length);
        Assert.IsLessThanOrEqualTo(200, recorte.Length);
        Assert.Contains("largo000 largo001", recorte);
        Assert.EndsWith("…", recorte);
    }

    [TestMethod]
    [Description("Issue #108, UI-070: en el vault de ejemplo y en los sintéticos, todo enlace entrante de cuerpo tiene contexto, de 200 caracteres o menos y sin sintaxis de wikilink ni de cita")]
    public void Ui070_TodoEnlaceEntranteDeCuerpoTieneContexto()
    {
        foreach (var world in new[] { s_demo, s_world, Lectura108 })
        {
            var comprobadas = 0;
            foreach (var target in world.Snapshot.Vaults)
            {
                var catalogo = world.Snapshot.Catalog(target);
                foreach (var page in catalogo.Pages.Where(item => catalogo.Find(item.Slug) is not null))
                {
                    foreach (var entrada in world.Read(target, page.Slug).Backlinks.Where(grupo => grupo.Kind == ReferenceKind.Wikilink)
                                 .SelectMany(grupo => grupo.Entries))
                    {
                        var caso = $"{entrada.Vault}:{entrada.Slug} -> {page.Slug}";
                        Assert.IsNotEmpty(entrada.Contexts!, caso);
                        foreach (var contexto in entrada.Contexts!)
                        {
                            Assert.IsFalse(string.IsNullOrWhiteSpace(contexto), caso);
                            Assert.IsLessThanOrEqualTo(200, contexto.Length, caso);
                            Assert.DoesNotContain("[[", contexto, caso);
                            Assert.DoesNotContain("[@", contexto, caso);
                        }
                        comprobadas++;
                    }
                }
            }
            // Control: la comprobación no es vacía.
            Assert.IsGreaterThan(world == s_demo ? 30 : 4, comprobadas);
        }
    }

    // ---------- #108, UI-071: los dos lados del mapa ----------

    [TestMethod]
    [Description("Issue #108, UI-071: entrantes y salientes van separados; la página con referencias en los dos sentidos está en los dos lados y las varias clases van en un solo nodo")]
    public void Ui071_ElMapaSeparaEntrantesDeSalientes()
    {
        var world = Lectura108;
        var mapa = ConnectionMap.Of(LocalGraph.Build(world.Snapshot, "personal", world.Page(world.Personal, "destino"), 1));
        CollectionAssert.AreEqual(new[] { "Origen sin-alias" }, mapa.Outgoing.Select(lado => lado.Node.Label).ToArray());
        Assert.Contains("Origen sin-alias", mapa.Incoming.Select(lado => lado.Node.Label));
        Assert.Contains("From outside (vecino)", mapa.Incoming.Select(lado => lado.Node.Label));
        CollectionAssert.AreEqual(new[] { GraphEdgeKind.Link, GraphEdgeKind.BasedOn },
            mapa.Incoming.Single(lado => lado.Node.Label == "Origen basada-y-enlaza").Kinds.ToArray());
        Assert.HasCount(mapa.Incoming.Count, mapa.Incoming.Select(lado => lado.Node.Id).Distinct());

        // Las fuentes citadas solo están en el lado de salida.
        var nota = ConnectionMap.Of(LocalGraph.Build(s_world.Snapshot, "personal", s_world.Page(s_world.Personal, "nota-a"), 1));
        CollectionAssert.AreEqual(new[] { "Base", "manual" }, nota.Outgoing.Select(lado => lado.Node.Label).ToArray());
        Assert.IsFalse(nota.Incoming.Any(lado => lado.Node.IsSource || lado.Node.Label is "Base" or "Nota A"));
    }

    // ---------- #108, UI-063: anterior y siguiente ----------

    [TestMethod]
    [Description("Issue #108, UI-063: anterior y siguiente de la misma carpeta en el orden del árbol; en los extremos y en una página sola no hay")]
    [DataRow("alfa", null, "arbol")]
    [DataRow("arbol", "alfa", "zeta")]
    [DataRow("zeta", "arbol", null)]
    [DataRow("a", null, "b")]
    [DataRow("b", "a", "c")]
    [DataRow("c", "b", null)]
    [DataRow("sola", null, null)]
    [DataRow("x", null, null)]
    [DataRow("no-existe", null, null)]
    public void Ui063_AnteriorYSiguienteSiguenElOrdenDelArbol(string slug, string? anterior, string? siguiente)
    {
        var target = Lectura108.Snapshot.Find("orden")!;
        var vecinas = VaultOverview.Neighbours(Lectura108.Snapshot.Tree(target), slug);
        Assert.AreEqual((anterior, siguiente), (vecinas.Previous?.Slug, vecinas.Next?.Slug));
    }

    // ---------- UI-016: metadatos ----------

    [TestMethod]
    [Description("Issue #42, UI-016: tipo, idioma, resumen, etiquetas, fuentes, based_on y fechas de una página")]
    public void Ui016_LosMetadatosDeUnaPaginaCompletaSalenDelFrontmatterYDeGit()
    {
        var meta = s_world.Read(s_world.Personal, "nota-a").Metadata;
        Assert.AreEqual(PageType.Concept, meta.Type);
        Assert.AreEqual("es", meta.Language);
        Assert.AreEqual("Resumen de la nota A.", meta.Summary);
        CollectionAssert.AreEqual(new[] { "alfa", "beta" }, meta.Tags.ToArray());
        Assert.AreEqual(new MetadataLink("manual", "/fuentes/personal/manual", false), Assert.ContainsSingle(meta.Sources));
        Assert.AreEqual(new MetadataLink("Base", "/vault/personal/page/base", false), Assert.ContainsSingle(meta.BasedOn));
        Assert.IsNull(meta.Source);
        Assert.IsEmpty(meta.Errors);
        Assert.IsNotNull(meta.Created);
        Assert.IsNotNull(meta.Updated);
        Assert.IsLessThanOrEqualTo(meta.Updated.Value, meta.Created.Value);
        Assert.IsLessThan(TimeSpan.FromDays(1), (DateTimeOffset.UtcNow - meta.Created.Value).Duration());
        // El idioma por página es el del vault cuando no lo declara.
        Assert.AreEqual("en", s_world.Read(s_world.Vecino, "guia-vecino").Metadata.Language);
    }

    [TestMethod]
    [Description("Issue #42, UI-016: una página de fuente muestra su fuente como enlace; un enlace a algo que no existe se marca roto")]
    public void Ui016_LaFuenteYLosEnlacesRotosDeLosMetadatos()
    {
        var fuente = s_world.Read(s_world.Personal, "manual-resumen").Metadata;
        Assert.AreEqual(PageType.Source, fuente.Type);
        Assert.AreEqual(new MetadataLink("manual", "/fuentes/personal/manual", false), fuente.Source);
        var rota = s_world.Read(s_world.Personal, "rota-meta").Metadata;
        Assert.AreEqual(new MetadataLink("falsa", null, true), Assert.ContainsSingle(rota.Sources));
        Assert.AreEqual(new MetadataLink("fantasma", null, true), Assert.ContainsSingle(rota.BasedOn));
        // Una fuente del mismo vault se muestra con su cite-key a secas.
        Assert.AreEqual("guia", s_world.Read(s_world.Vecino, "guia-resumen").Metadata.Source!.Label);
    }

    [TestMethod]
    [Description("Issue #42, UI-016 y FM-006: un frontmatter inválido muestra sus errores y no inventa tipo")]
    public void Ui016_UnFrontmatterInvalidoMuestraSusErrores()
    {
        var meta = s_world.Read(s_world.Personal, "averiada").Metadata;
        Assert.IsNull(meta.Type);
        Assert.IsNotEmpty(meta.Errors);
        Assert.IsTrue(meta.Errors.All(error => !string.IsNullOrWhiteSpace(error)));
        // Control positivo: una página válida no tiene errores.
        Assert.IsEmpty(s_world.Read(s_world.Personal, "nota-a").Metadata.Errors);
    }

    [TestMethod]
    [Description("Issue #42, UI-016, SEC-043 y FM-021: quién hizo el último cambio (agente con el nombre de su token, o propietario) y si está revisada")]
    public void Ui016_ElUltimoCambioIndicaActorTokenYSiEstaRevisada()
    {
        var agente = s_world.Read(s_world.Personal, "escrita-por-agente").Metadata.Change!;
        Assert.AreEqual(VaultSyncActor.Agent, agente.Actor);
        Assert.AreEqual("agente-lectura", agente.Token);
        Assert.IsFalse(agente.IsReviewed, "FM-021: lo escrito por un agente está sin revisar.");
        Assert.IsFalse(agente.IsExternal);
        var propietario = s_world.Read(s_world.Personal, "escrita-por-propietario").Metadata.Change!;
        Assert.AreEqual(VaultSyncActor.Owner, propietario.Actor);
        Assert.IsTrue(propietario.IsReviewed);
        Assert.IsFalse(propietario.IsExternal);
        // Un cambio hecho fuera del sistema (sin los pies de commit) se marca como externo.
        Assert.IsTrue(s_world.Read(s_world.Personal, "nota-a").Metadata.Change!.IsExternal);
    }

    // ---------- UI-018 / UI-019: vista previa de las referencias ----------

    private static PageReading Lectura(params string[] unavailable) =>
        PageReading.Build(s_world.Snapshot, s_world.Personal, s_world.Page(s_world.Personal, "inicio"),
            new HashSet<string>(unavailable, StringComparer.Ordinal), Texts("es"));

    [TestMethod]
    [Description("Issue #42, UI-017/UI-018: la vista previa de un wikilink válido es el título y el resumen de su página")]
    public void Ui018_LaVistaPreviaDeUnWikilinkValidoMuestraTituloYResumen()
    {
        var vista = Lectura().Preview("page|Resolved|personal|nota-a|")!;
        Assert.AreEqual("Nota A", vista.Title);
        Assert.AreEqual("Resumen de la nota A.", vista.Summary);
        Assert.IsNull(vista.Reason);
        Assert.IsNull(vista.CreateHref);
        Assert.AreEqual(("personal", "nota-a"), vista.Page);
        Assert.IsNotNull(vista.Type);
        Assert.IsNull(vista.Section);
    }

    [TestMethod]
    [Description("Issue #109, UI-066 y UI-067: la dirección de un enlace a otra página da lo mismo que su clave, con su sección")]
    public void Ui066_LaVistaPreviaAdmiteLaDireccionDeUnEnlace()
    {
        var lectura = Lectura();
        Assert.AreEqual(lectura.Preview("page|Resolved|personal|nota-a|"), lectura.Preview("/vault/personal/page/nota-a"));
        var seccion = lectura.Preview("page|Resolved|personal|nota-a|Sección dos")!;
        Assert.IsNotNull(seccion.Section);
        Assert.AreEqual(seccion, lectura.Preview("/vault/personal/page/nota-a#" + Uri.EscapeDataString(seccion.Section)));
        Assert.IsNull(lectura.Preview("page|MissingSection|personal|nota-a|No está")!.Section);
        Assert.IsNull(lectura.Preview("/vault/personal/page/inicio"), "Es la propia página.");
        Assert.IsNull(lectura.Preview("/vault/personal/page/no-existe"));
        Assert.IsNull(lectura.Preview("/fuentes/personal/manual"));
    }

    [TestMethod]
    [Description("Issue #42, UI-018: la vista previa de cada tipo de referencia rota da el motivo; una página inexistente ofrece crearla")]
    public void Ui018_LaVistaPreviaDeUnaReferenciaRotaDaElMotivoYOfreceCrear()
    {
        var lectura = Lectura();
        var seccion = lectura.Preview("page|MissingSection|personal|nota-a|Sección que no existe")!;
        Assert.AreEqual("Nota A", seccion.Title);
        StringAssert.Contains(seccion.Reason, "Sección que no existe");
        var falta = lectura.Preview("page|MissingTarget|personal|fantasma|")!;
        Assert.AreEqual("fantasma", falta.Title);
        Assert.AreEqual("/editar/personal/fantasma", falta.CreateHref);
        StringAssert.Contains(falta.Reason, "fantasma");
        var ambigua = lectura.Preview("page|Ambiguous|vecino|repetido|")!;
        StringAssert.Contains(ambigua.Reason, "repetido");
        StringAssert.Contains(ambigua.Reason, "vecino");
        Assert.IsNull(ambigua.CreateHref, "Una referencia ambigua no se resuelve creando la página.");
        Assert.IsNull(lectura.Preview("page|MissingTarget|noexiste|algo|")!.CreateHref, "No se ofrece crear en un vault que no existe.");
    }

    [TestMethod]
    [Description("Issue #42, UI-018 y REPO-013: una referencia a un vault no disponible dice cuál es y no ofrece crear la página")]
    public void Ui018_LaVistaPreviaDeUnVaultNoDisponibleDiceCualEsYNoOfreceCrear()
    {
        var vista = Lectura("remoto").Preview("unavailable|MissingTarget|remoto|algo|")!;
        StringAssert.Contains(vista.Reason, "remoto");
        Assert.IsNull(vista.CreateHref);
        // Distinta de la rota: otro motivo.
        var rota = Lectura().Preview("page|MissingTarget|remoto|algo|")!;
        Assert.AreNotEqual(rota.Reason, vista.Reason);
    }

    [TestMethod]
    [Description("Issue #42, UI-019: la vista previa de una cita muestra el título y el resumen de la página de la fuente")]
    public void Ui019_LaVistaPreviaDeUnaCitaMuestraElTituloYElResumenDeLaPaginaDeLaFuente()
    {
        var vista = Lectura().Preview("cite|Resolved|personal|manual|")!;
        Assert.AreEqual("Resumen del manual", vista.Title);
        Assert.AreEqual("Resumen visible del manual.", vista.Summary);
        Assert.IsNull(vista.Reason);
        // Una cita rota explica el motivo.
        var rota = Lectura().Preview("cite|MissingTarget|personal|falsa|")!;
        Assert.AreEqual("@falsa", rota.Title);
        StringAssert.Contains(rota.Reason, "falsa");
    }

    [TestMethod]
    [Description("Issue #42, UI-019: si la fuente aún no tiene página de resumen, la vista previa lo dice en lugar de callarlo")]
    public void Ui019_UnaFuenteSinPaginaDeResumenSeAvisaComoPendiente()
    {
        // En el vault de ejemplo «cosechas-de-ejemplo» está registrada y ninguna página la resume.
        var lectura = s_demo.Read(s_demo.Demo, "huerto-urbano");
        var vista = lectura.Preview("cite|Resolved|demo|cosechas-de-ejemplo|")!;
        Assert.AreEqual("@cosechas-de-ejemplo", vista.Title);
        Assert.IsNull(vista.Summary);
        Assert.IsFalse(string.IsNullOrWhiteSpace(vista.Reason));
    }

    [TestMethod]
    [Description("Issue #42, UI-018: la vista previa de una imagen embebida que falta lo explica")]
    public void Ui018_LaVistaPreviaDeUnEmbedRotoDaElMotivo()
    {
        var vista = Lectura().Preview("embed|MissingTarget|personal|falta.png|")!;
        Assert.AreEqual("falta.png", vista.Title);
        StringAssert.Contains(vista.Reason, "falta.png");
    }

    // ---------- IDX-013: catálogo ----------

    [TestMethod]
    [Description("Issue #42, IDX-013: el catálogo del vault de ejemplo tiene las mismas páginas y carpetas que su index.md")]
    public void Idx013_ElCatalogoCoincideConElIndiceDelVault()
    {
        var target = s_demo.Demo;
        var index = new VaultRepository(target.Vault.RepositoryPath).ReadIndex(target.Vault, target.Commit);
        var (tree, rows) = VaultOverview.Catalog("demo", index);
        Assert.HasCount(19, rows);
        var markdown = File.ReadAllText(Path.Combine(s_demo.Repo, "demo", "index.md"));
        var enIndice = Regex.Matches(markdown, @"\]\(wiki/([^)]+)\.md\)").Select(match => match.Groups[1].Value).Order().ToArray();
        CollectionAssert.AreEqual(enIndice, rows.Select(row => (row.Folder.Length == 0 ? "" : row.Folder + "/") + row.Slug).Order().ToArray());
        var carpetas = Regex.Matches(markdown, @"^## wiki/(.+)$", RegexOptions.Multiline).Select(match => match.Groups[1].Value).ToArray();
        CollectionAssert.AreEqual(carpetas, tree.Where(node => node.IsFolder).Select(node => node.Name).ToArray());
        Assert.AreEqual(19, tree.Sum(node => node.PageCount));
        Assert.IsTrue(rows.All(row => row.Href == $"/vault/demo/page/{row.Slug}"));
        Assert.IsTrue(rows.All(row => row.Type is not null && !string.IsNullOrWhiteSpace(row.Summary)));
        // Control positivo: sin páginas, ni filas ni árbol.
        Assert.IsEmpty(VaultOverview.Catalog("demo", []).Tree);
    }

    [TestMethod]
    [Description("Issue #42, IDX-013: el árbol anida carpetas, ordena carpetas antes que páginas y usa el slug si no hay título")]
    public void Idx013_ElArbolAnidaCarpetasOrdenaYUsaElSlugSiNoHayTitulo()
    {
        var paginas = new VaultIndexPage[]
        {
            new("wiki/zeta.md", "zeta", "Zeta", PageType.Concept, "Resumen z"),
            new("wiki/alfa.md", "alfa", "alfa minúscula", PageType.Entity, null),
            new("wiki/redes/vlan.md", "vlan", "VLAN", PageType.Concept, null),
            new("wiki/redes/capa2/stp.md", "stp", null, null, null),
            new("wiki/redes/capa2/mac.md", "mac", "MAC", PageType.Source, null),
            new("wiki/a b/c#d.md", "c#d", "Con símbolos", PageType.Diagram, null)
        };
        var (arbol, filas) = VaultOverview.Catalog("mi vault", paginas);
        Assert.AreEqual("redes", arbol[1].Name);
        CollectionAssert.AreEqual(new[] { "a b", "redes", "alfa minúscula", "Zeta" }, arbol.Select(nodo => nodo.Name).ToArray());
        var redes = arbol[1];
        CollectionAssert.AreEqual(new[] { "capa2", "VLAN" }, redes.Children.Select(nodo => nodo.Name).ToArray());
        CollectionAssert.AreEqual(new[] { "MAC", "stp" }, redes.Children[0].Children.Select(nodo => nodo.Name).ToArray(), "Sin título se usa el slug.");
        Assert.AreEqual(3, redes.PageCount);
        Assert.AreEqual("redes/capa2", filas.Single(fila => fila.Slug == "stp").Folder);
        Assert.AreEqual("", filas.Single(fila => fila.Slug == "zeta").Folder);
        Assert.AreEqual("/vault/mi%20vault/page/c%23d", filas.Single(fila => fila.Slug == "c#d").Href);
        Assert.IsNull(filas.Single(fila => fila.Slug == "stp").Type);
        Assert.IsTrue(arbol.Where(nodo => nodo.IsFolder).All(nodo => nodo.Href is null && nodo.Slug is null));
        Assert.AreEqual("redes/capa2", VaultOverview.FolderOf("wiki/redes/capa2/stp.md"));
        Assert.AreEqual("", VaultOverview.FolderOf("wiki/zeta.md"));
    }

    // ---------- IDX-028: cronología ----------

    [TestMethod]
    [Description("Issue #42, IDX-028: la cronología del vault de ejemplo lista sus entradas de la más reciente a la más antigua")]
    public void Idx028_LaCronologiaListaLasEntradasDeLogMdDeMasRecienteAMasAntigua()
    {
        var entradas = VaultOverview.Timeline(s_demo.Snapshot, s_demo.Demo, 2);
        CollectionAssert.AreEqual(new[] { "ingest", "ingest", "register", "register", "register" }, entradas.Select(item => item.Operation).ToArray());
        Assert.AreEqual("Diario del bancal", entradas[0].Title);
        Assert.AreEqual(new DateOnly(2026, 12, 3), entradas[0].Date);
        Assert.AreEqual("raw/documentos/ficha-siembra-tomate.pdf", entradas[^1].Title);
        // Las páginas que nombra la entrada y existen, con su título y enlace.
        var nombradas = entradas[0].Pages.Select(item => item.Slug).Order().ToArray();
        CollectionAssert.AreEqual(new[] { "bancal-comunitario", "compostaje", "control-biologico", "diario-del-bancal", "lechuga", "pulgon", "riego-por-goteo" }, nombradas);
        Assert.AreEqual("Pulgón", entradas[0].Pages.Single(item => item.Slug == "pulgon").Title);
        Assert.AreEqual("/vault/demo/page/pulgon", entradas[0].Pages.Single(item => item.Slug == "pulgon").Href);
        Assert.IsEmpty(entradas[^1].Pages);
        // El commit solo se calcula para las primeras N entradas (una lectura de Git cada una).
        Assert.IsTrue(entradas.Take(2).All(item => item.Commit is { Length: 40 }));
        Assert.IsTrue(entradas.Skip(2).All(item => item.Commit is null));
    }

    [TestMethod]
    [Description("Issue #42, IDX-028: las entradas fuera de gramática no se muestran y las páginas que ya no existen no se enlazan")]
    public void Idx028_LasEntradasInvalidasYLasPaginasBorradasNoSeMuestran()
    {
        var entradas = VaultOverview.Timeline(s_world.Snapshot, s_world.Personal, 10);
        // El log de «personal» tiene un registro, un ingest válido y una entrada fuera del orden canónico.
        CollectionAssert.AreEqual(new[] { "ingest", "register" }, entradas.Select(item => item.Operation).ToArray());
        Assert.DoesNotContain("Entrada fuera de gramática", entradas.Select(item => item.Title));
        var ingest = entradas[0];
        // «fantasma-borrada» ya no existe; «manual-resumen» y «nota-a» sí.
        CollectionAssert.AreEqual(new[] { "manual-resumen", "nota-a" }, ingest.Pages.Select(item => item.Slug).ToArray());
        Assert.IsEmpty(VaultOverview.Timeline(s_world.Snapshot, s_world.Vecino, 10));
    }

    [TestMethod]
    [Description("Issue #42, IDX-028: el filtro por operación y por fechas incluye los extremos y sin criterios deja todo")]
    public void Idx028_ElFiltroPorOperacionYFechasIncluyeLosExtremos()
    {
        TimelineEntry Entry(string operation, int month, int day) => new(new DateOnly(2026, month, day), operation, $"{operation} {month}-{day}",
            new Dictionary<string, string>(), [], null);
        var todas = new[] { Entry("ingest", 3, 1), Entry("register", 2, 1), Entry("ingest", 1, 15), Entry("delete", 1, 1) };
        Assert.HasCount(4, VaultOverview.Filter(todas, null, null, null).ToArray());
        Assert.HasCount(4, VaultOverview.Filter(todas, new HashSet<string>(), null, null).ToArray(), "Sin operaciones, todas.");
        CollectionAssert.AreEqual(new[] { "ingest 3-1", "ingest 1-15" }, VaultOverview.Filter(todas, new HashSet<string> { "ingest" }, null, null).Select(item => item.Title).ToArray());
        CollectionAssert.AreEqual(new[] { "ingest 3-1", "register 2-1" }, VaultOverview.Filter(todas, null, new DateOnly(2026, 2, 1), null).Select(item => item.Title).ToArray(), "desde incluye el día.");
        CollectionAssert.AreEqual(new[] { "ingest 1-15", "delete 1-1" }, VaultOverview.Filter(todas, null, null, new DateOnly(2026, 1, 15)).Select(item => item.Title).ToArray(), "hasta incluye el día.");
        Assert.IsEmpty(VaultOverview.Filter(todas, new HashSet<string> { "ingest" }, new DateOnly(2026, 2, 1), new DateOnly(2026, 2, 28)).ToArray());
        Assert.HasCount(2, VaultOverview.Filter(todas, new HashSet<string> { "ingest", "delete" }, new DateOnly(2026, 1, 1), new DateOnly(2026, 1, 31)).ToArray());
    }

    // ---------- UI-013: inicio del vault ----------

    [TestMethod]
    [Description("Issue #42, UI-013: el inicio del vault de ejemplo muestra título, idioma, páginas, fuentes pendientes y últimas entradas")]
    public void Ui013_ElInicioDelVaultDeEjemploMuestraSusDatos()
    {
        var inicio = VaultOverview.Home(s_demo.Snapshot, s_demo.Demo, null);
        Assert.AreEqual("demo", inicio.Name);
        Assert.AreEqual("Huerto urbano (vault de ejemplo)", inicio.Title);
        Assert.AreEqual("es", inicio.Language);
        Assert.AreEqual(19, inicio.PageCount);
        Assert.AreEqual(1, inicio.PendingSources, "«cosechas-de-ejemplo» está registrada y sin página de resumen.");
        Assert.IsNull(inicio.Findings, "Sin resultados del lint no se inventan cifras.");
        Assert.AreEqual(VaultOverview.HomeEntries, inicio.LastEntries.Count);
        Assert.AreEqual("Diario del bancal", inicio.LastEntries[0].Title);
        // Sin título en vault.yaml se usa el nombre.
        Assert.AreEqual("vecino", VaultOverview.Home(s_world.Snapshot, s_world.Vecino, null).Title);
        Assert.AreEqual(0, VaultOverview.Home(s_world.Snapshot, s_world.Personal, null).PendingSources);
    }

    [TestMethod]
    [Description("Issue #42, UI-013 y LINT-035: los hallazgos del lint se cuentan por severidad y solo los del vault")]
    public void Ui013_LosHallazgosSeCuentanPorSeveridadYSoloLosDelVault()
    {
        LintFinding Finding(string id, string vault, string severity) => new(id, "broken-link", severity, "m", new string('a', 40), "demo", vault, "wiki/x.md");
        var lint = new LintRunResult(new LintSnapshot(DateTimeOffset.UtcNow, new Dictionary<string, string>(),
            [Finding("1", "demo", "warning"), Finding("2", "demo", "warning"), Finding("3", "demo", "error"), Finding("4", "otro", "error"),
             Finding("5", "demo", "info")]));
        var inicio = VaultOverview.Home(s_demo.Snapshot, s_demo.Demo, lint);
        CollectionAssert.AreEquivalent(new Dictionary<string, int> { ["warning"] = 2, ["error"] = 1, ["info"] = 1 }, inicio.Findings!.ToDictionary());
        // Sin hallazgos en el vault: diccionario vacío (se dice «sin hallazgos»), no nulo.
        var vacio = VaultOverview.Home(s_demo.Snapshot, s_demo.Demo, new LintRunResult(new LintSnapshot(DateTimeOffset.UtcNow, new Dictionary<string, string>(), [])));
        Assert.IsEmpty(vacio.Findings!);
        // Un lint que falló no tiene resultados.
        Assert.IsNull(VaultOverview.Home(s_demo.Snapshot, s_demo.Demo, new LintRunResult(null, "falló")).Findings);
    }

    [TestMethod]
    [Description("Issue #111, UI-072: las páginas salen agrupadas por carpeta, en el orden del árbol, y las de una subcarpeta en su propio grupo")]
    public void Ui072_LasPaginasSeAgrupanPorCarpetaEnElOrdenDelArbol()
    {
        var grupos = VaultOverview.Home(Lectura108.Snapshot, Lectura108.Snapshot.Find("orden")!, null).Folders;
        CollectionAssert.AreEqual(new[] { "dir/sub: Sola", "dir: álamo, Beta, Gamma", "otra: Aaa en otra carpeta", ": Alfa, Árbol, zeta" },
            grupos.Select(grupo => $"{grupo.Folder}: {string.Join(", ", grupo.Pages.Select(pagina => pagina.Name))}").ToArray());
        Assert.IsEmpty(VaultOverview.ByFolder([]).ToArray());
    }

    // ---------- Textos y rutas ----------

    private static Dictionary<string, string> Claves(string fichero) =>
        System.Xml.Linq.XDocument.Load(Path.Combine(ReadingWorld.FindRoot(), "src", "SBrain.Service", "Resources", fichero)).Root!.Elements("data")
            .ToDictionary(d => (string)d.Attribute("name")!, d => (string?)d.Element("value") ?? "");

    private static string[] Marcadores(string valor) => Regex.Matches(valor, @"\{\d+[^}]*\}").Select(match => match.Value).Order().ToArray();

    [TestMethod]
    [Description("Issue #42, UI-008: ReadingTexts en español e inglés tienen las mismas claves, ningún valor vacío y los mismos marcadores de formato")]
    public void Ui008_LosTextosDeLecturaEnEsYEnTienenLasMismasClavesSinVaciosYConLosMismosMarcadores()
    {
        var es = Claves("ReadingTexts.resx");
        var en = Claves("ReadingTexts.en.resx");
        Assert.IsGreaterThan(80, es.Count);
        CollectionAssert.AreEquivalent(es.Keys.ToList(), en.Keys.ToList());
        foreach (var (clave, valor) in es)
        {
            Assert.IsFalse(string.IsNullOrWhiteSpace(valor), $"es/{clave} vacío.");
            Assert.IsFalse(string.IsNullOrWhiteSpace(en[clave]), $"en/{clave} vacío.");
            CollectionAssert.AreEqual(Marcadores(valor), Marcadores(en[clave]), $"Marcadores de formato distintos en {clave}.");
        }
        // Control positivo: la comparación detecta una clave que falta y un marcador que difiere.
        var incompleto = new Dictionary<string, string>(en);
        incompleto.Remove("Reading_Broken");
        CollectionAssert.AreNotEquivalent(es.Keys.ToList(), incompleto.Keys.ToList());
        CollectionAssert.AreNotEqual(Marcadores("Hola {0}"), Marcadores("Hola"));
        // Los textos con marcadores existen de verdad (la prueba de marcadores no es vacía).
        Assert.IsTrue(es.Any(par => Marcadores(par.Value).Length > 0));
    }

    [TestMethod]
    [Description("Issue #42, UI-008: toda clave Reading_* que usa el código existe en los recursos, también las que se componen con un valor")]
    public void Ui008_TodaClaveReadingQueUsaElCodigoExisteEnLosRecursos()
    {
        var es = Claves("ReadingTexts.resx");
        var fuentes = Directory.EnumerateFiles(Path.Combine(ReadingWorld.FindRoot(), "src", "SBrain.Service"), "*.*", SearchOption.AllDirectories)
            .Where(ruta => (ruta.EndsWith(".razor") || ruta.EndsWith(".cs")) && !ruta.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")
                && !ruta.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}"))
            .ToArray();
        var usadas = fuentes.SelectMany(ruta => Regex.Matches(File.ReadAllText(ruta), "\"(Reading_[A-Za-z0-9_]+)\"").Select(match => match.Groups[1].Value)).ToHashSet();
        Assert.IsGreaterThan(40, usadas.Count);
        foreach (var clave in usadas)
        {
            if (clave.EndsWith('_'))
            {
                continue; // prefijo de una clave compuesta: se comprueba abajo con sus valores
            }
            Assert.IsTrue(es.ContainsKey(clave), $"El código usa {clave} y no existe en ReadingTexts.resx.");
        }
        // Claves compuestas: una por valor de cada enumeración.
        foreach (var tipo in Enum.GetValues<PageType>()) Assert.IsTrue(es.ContainsKey($"Reading_Type_{tipo}"), $"Reading_Type_{tipo}");
        foreach (var actor in Enum.GetValues<VaultSyncActor>()) Assert.IsTrue(es.ContainsKey($"Reading_Actor_{actor}"), $"Reading_Actor_{actor}");
        foreach (var clase in new[] { ReferenceKind.Wikilink, ReferenceKind.BasedOn }) Assert.IsTrue(es.ContainsKey($"Reading_Backlinks_{clase}"), $"Reading_Backlinks_{clase}");
        foreach (var operacion in Enum.GetValues<VaultLogOperation>()) Assert.IsTrue(es.ContainsKey($"Reading_Op_{operacion.ToString().ToLowerInvariant()}"), $"Reading_Op_{operacion}");
        foreach (var clase in Enum.GetValues<GraphEdgeKind>()) Assert.IsTrue(es.ContainsKey($"Reading_Graph_{clase}"), $"Reading_Graph_{clase}");
        foreach (var saltos in new[] { 1, 2 }) Assert.IsTrue(es.ContainsKey($"Reading_Graph_Hops_{saltos}"), $"Reading_Graph_Hops_{saltos}");
        foreach (var severidad in LintCatalogSeverities()) Assert.IsTrue(es.ContainsKey($"Reading_Severity_{severidad}"), $"Reading_Severity_{severidad}");
    }

    private static IEnumerable<string> LintCatalogSeverities() => ["error", "warning", "info"];

    [TestMethod]
    [Description("Issue #42, UI-002: el marco gana «Índice» y «Cronología» en español e inglés")]
    public void Ui002_ElMarcoTieneLosTextosDeNavegacionDeIndiceYCronologia()
    {
        var es = Claves("ShellTexts.resx");
        var en = Claves("ShellTexts.en.resx");
        foreach (var clave in new[] { "Nav_Index", "Nav_Timeline" })
        {
            Assert.IsFalse(string.IsNullOrWhiteSpace(es.GetValueOrDefault(clave)), $"es/{clave}");
            Assert.IsFalse(string.IsNullOrWhiteSpace(en.GetValueOrDefault(clave)), $"en/{clave}");
            Assert.AreNotEqual(es[clave], en[clave], $"{clave} sin traducir");
        }
        CollectionAssert.AreEquivalent(es.Keys.ToList(), en.Keys.ToList());
    }

    [TestMethod]
    [Description("Issue #42, IDX-013/IDX-028/UI-019: las rutas nuevas del marco se escapan y se reconocen")]
    public void Ui002_LasRutasNuevasSeEscapanYSeReconocen()
    {
        Assert.AreEqual("/vault/demo/indice", ShellRoutes.VaultIndex("demo"));
        Assert.AreEqual("/vault/demo/cronologia", ShellRoutes.VaultTimeline("demo"));
        Assert.AreEqual("/vault/mi%20vault/indice", ShellRoutes.VaultIndex("mi vault"));
        Assert.AreEqual("/fuentes/demo/diario-del-bancal", ShellRoutes.Source("demo", "diario-del-bancal"));
        Assert.AreEqual("fuente-demo-diario-del-bancal", ShellRoutes.SourceAnchor("demo", "diario-del-bancal"));
        // El vault actual se deduce también de las vistas nuevas, y no se confunden con una página.
        Assert.AreEqual("demo", ShellRoutes.CurrentVault("/vault/demo/indice"));
        Assert.AreEqual("demo", ShellRoutes.CurrentVault("/vault/demo/cronologia"));
        Assert.AreEqual("mi vault", ShellRoutes.CurrentVault("/vault/mi%20vault/indice"));
        Assert.IsNull(ShellRoutes.CurrentPage("/vault/demo/indice"));
        Assert.IsNull(ShellRoutes.CurrentPage("/vault/demo/cronologia"));
        Assert.AreEqual(("demo", "pulgon"), ShellRoutes.CurrentPage("/vault/demo/page/pulgon"));
        // Control positivo: una página con carpeta se reconoce.
        Assert.AreEqual(("demo", "redes/vlan"), ShellRoutes.CurrentPage("/vault/demo/page/redes/vlan"));
    }
}
