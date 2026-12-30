using SBrain.Service;
using SBrain.Vault;

namespace SBrain.Vault.Tests;

/// <summary>
/// Escenarios de la lectura de páginas (#42): un repositorio Git temporal con dos vaults sintéticos
/// (<c>personal</c> y <c>vecino</c>, con páginas hechas para ejercitar enlaces, citas, diagramas y HTML hostil) y otro
/// con el vault de ejemplo «Huerto urbano» (#45) copiado tal cual desde <c>deploy/docker-demo/vault</c>. Todo es local:
/// ni red ni datos del propietario.
/// </summary>
internal sealed class ReadingWorld : IDisposable
{
    private readonly DerivedFixture _fixture = new();

    internal ContentSnapshot Snapshot { get; private set; } = null!;
    internal VaultRevision Personal { get; private set; } = null!;
    internal VaultRevision Vecino { get; private set; } = null!;
    internal string Repo => _fixture.Repo;
    internal DerivedFixture Fixture => _fixture;

    internal static string FindRoot()
    {
        for (var current = new DirectoryInfo(AppContext.BaseDirectory); current is not null; current = current.Parent)
        {
            if (File.Exists(Path.Combine(current.FullName, "SBrain.sln")))
            {
                return current.FullName;
            }
        }
        throw new DirectoryNotFoundException("No se encuentra la raíz del repositorio (SBrain.sln).");
    }

    internal static string DemoDirectory() => Path.Combine(FindRoot(), "deploy", "docker-demo", "vault");

    /// <summary>Instantánea sobre el commit actual del repositorio, como la que construye el servicio.</summary>
    internal static ContentSnapshot Snapshot_(DerivedFixture fixture, string commit, out VaultRevision[] revisions)
    {
        var vaults = new VaultDiscoverer().DiscoverRepository(fixture.Repo).Vaults;
        revisions = [.. vaults.OrderBy(vault => vault.Name, StringComparer.Ordinal).Select(vault => new VaultRevision(vault, commit))];
        var key = string.Join('\n', revisions.Select(item => $"{item.Vault.Name}@{item.Commit}"));
        return new ContentSnapshot(key, revisions, 100L * 1024 * 1024);
    }

    /// <summary>Vaults sintéticos <c>personal</c> y <c>vecino</c>.</summary>
    internal static ReadingWorld CreateSynthetic()
    {
        var world = new ReadingWorld();
        var f = world._fixture;
        // SourceRepository exige el filtro LFS completo; DerivedFixture lo deja con --skip-smudge.
        f.Git("lfs", "install", "--local", "--skip-repo", "--force");
        f.CreateVault("personal", "es");
        f.CreateVault("vecino", "en");

        f.Write("personal/raw/notas/manual.md", "# Manual\n\nTexto de la fuente.\n");
        f.Write("vecino/raw/notas/guia.md", "# Guide\n\nSource text.\n");
        f.Write("personal/raw/assets/plano.svg", "<svg xmlns=\"http://www.w3.org/2000/svg\"/>");

        f.Write("personal/wiki/manual-resumen.md", Note("Resumen del manual", "Qué dice el manual.\n",
            "source: manual\nsummary: Resumen visible del manual.\n", "source"));
        f.Write("personal/wiki/base.md", Note("Base", "Página base.\n", "summary: Resumen de la base.\n"));
        f.Write("personal/wiki/nota-a.md", Note("Nota A",
            "# Nota A\n\nIntro.\n\n## Sección uno\n\nTexto uno.\n\n## Sección dos\n\nTexto dos con [[nota-a]] a sí misma.\n",
            "summary: Resumen de la nota A.\ntags: [alfa, beta]\nsources: [manual]\nbased_on: [base]\n"));
        f.Write("personal/wiki/enlaza-a-a.md", Note("Enlaza a A", "Ve a [[nota-a]] y otra vez a [[nota-a#Sección uno]].\n"));
        f.Write("personal/wiki/basada-en-a.md", Note("Basada en A", "Contenido.\n", "based_on: [nota-a]\n"));
        f.Write("personal/wiki/cita-a-a.md", Note("Cita sin enlace", "Solo cita [@manual].\n", "sources: [manual]\n"));
        f.Write("personal/wiki/huerfana.md", Note("Huérfana", "Nadie me enlaza.\n"));

        f.Write("vecino/wiki/guia-vecino.md", Note("Guía del vecino", "Guía.\n", "summary: Resumen de la guía.\n"));
        f.Write("vecino/wiki/a/repetido.md", Note("Repetido uno", "Uno.\n"));
        f.Write("vecino/wiki/b/repetido.md", Note("Repetido dos", "Dos.\n"));
        f.Write("vecino/wiki/enlaza-a-personal.md", Note("Neighbor links", "See [[personal:nota-a]].\n",
            "based_on: [personal:nota-a]\n"));
        f.Write("vecino/wiki/enlaza-dos-veces.md", Note("Twice", "See [[personal:nota-a]] and [[personal:nota-a#Sección dos]].\n"));
        f.Write("vecino/wiki/guia-resumen.md", Note("Guide summary", "Summary page.\n", "source: guia\n", "source"));
        // Una página del vecino enlazada solo desde personal, para los destinos entre vaults.
        f.Write("personal/wiki/inicio.md", Note("Inicio de pruebas", Home, "sources: [manual]\n"));
        f.Write("personal/wiki/mezcla.md", Note("Mezcla", Mixed));
        f.Write("personal/wiki/seguridad.md", Note("Seguridad", Hostile));
        f.Write("personal/wiki/diagramas.md", Note("Diagramas intercalados", Diagrams, "engine: mermaid\n", "diagram"));
        f.Write("personal/wiki/diagramas-crlf.md", Note("Diagramas CRLF", Diagrams, "engine: mermaid\n", "diagram")
            .ReplaceLineEndings("\r\n"));

        f.Write("personal/wiki/solo-diagramas.md", Note("Solo diagramas", OnlyDiagrams, "engine: mermaid\n", "diagram"));
        f.Write("personal/wiki/variantes.md", Note("Variantes de fence", Variants));
        f.Write("personal/wiki/posiciones.md", Note("Posiciones", Positions));
        f.Write("personal/wiki/diagrama-accesible.md", Note("Diagrama accesible", Accessible, "engine: mermaid\n", "diagram"));
        f.Write("personal/wiki/rota-meta.md", Note("Metadatos rotos", "Contenido.\n", "sources: [falsa]\nbased_on: [fantasma]\n"));
        f.Write("personal/wiki/averiada.md", "---\ntype: incorrecto\ntitle: Averiada\n---\nContenido.\n");
        f.Write("personal/log.md", File.ReadAllText(f.Prepare("personal/log.md")).TrimEnd() + "\n\n" +
            "## [2026-01-02] register | raw/notas/manual.md\n\n- source: manual\n\n" +
            "## [2026-01-03] ingest | Manual de ejemplo\n\n- source: manual\n- created: fantasma-borrada, manual-resumen, nota-a\n- summary: Se resume el manual.\n\n" +
            // Sin el orden canónico de IDX-017 (las listas van ordenadas): la cronología no la muestra.
            "## [2026-01-04] ingest | Entrada fuera de gramática\n\n- source: manual\n- created: nota-a, base\n");

        world.Commit();
        // Dos páginas escritas por actores distintos, con el pie de commit que escribe el sistema (UI-016).
        f.Write("personal/wiki/escrita-por-agente.md", Note("Escrita por agente", "Texto.\n"));
        f.Git("add", "-A");
        f.Git("commit", "--quiet", "-m", VaultCommitMessage.Format(new VaultSyncCommit(VaultSyncOperation.WritePage, "personal",
            Page: "escrita-por-agente", Actor: VaultSyncActor.Agent, Token: "agente-lectura")));
        f.Write("personal/wiki/escrita-por-propietario.md", Note("Escrita por propietario", "Texto.\n"));
        f.Git("add", "-A");
        f.Git("commit", "--quiet", "-m", VaultCommitMessage.Format(new VaultSyncCommit(VaultSyncOperation.WritePage, "personal",
            Page: "escrita-por-propietario", Actor: VaultSyncActor.Owner)));
        world.Commit();
        return world;
    }

    /// <summary>Vaults para la lectura centrada en el contenido (#108): <c>personal</c>, con una página <c>destino</c> y una
    /// página de origen por cada forma de enlazarla (UI-070, UI-071) y dos con encabezados (UI-068); <c>vecino</c>, que la
    /// enlaza desde otro vault; y <c>orden</c>, con carpetas y títulos para anterior y siguiente (UI-063).</summary>
    internal static ReadingWorld CreateLecture()
    {
        var world = new ReadingWorld();
        var f = world._fixture;
        f.Git("lfs", "install", "--local", "--skip-repo", "--force");
        f.CreateVault("personal", "es");
        f.CreateVault("vecino", "en");
        f.CreateVault("orden", "es");

        void Origen(string slug, string cuerpo, string campos = "") =>
            f.Write($"personal/wiki/{slug}.md", Note("Origen " + slug, cuerpo, campos));

        f.Write("personal/wiki/destino.md", Note("Página destino", "Vuelve a [[sin-alias]].\n"));
        Origen("sin-alias", "Antes [[destino]] después.\n");
        Origen("con-alias", "Antes [[destino|el sitio]] después.\n");
        Origen("formato", "Un **texto** con *énfasis*, ~~tachado~~, `código` y [un enlace](https://example.org) junto a **[[destino]]**.\n");
        Origen("cita", "Según [@manual, p. 3] el [[destino]] vale [@manual].\n");
        Origen("tabla", "| Cultivo | Nota |\n|---|---|\n| Tomate | ver [[destino]] |\n| Otra | fila |\n");
        Origen("tabla-alias", "| Enlace | Nota |\n|---|---|\n| [[destino\\|alias en tabla]] | celda |\n");
        Origen("lista", "- primero\n- segundo con [[destino]]\n- tercero\n");
        Origen("encabezado", "## Sobre [[destino]]\n\nTexto aparte.\n");
        Origen("nota-al-pie", "Texto con nota[^1].\n\n[^1]: La nota cita [[destino]].\n");
        Origen("un-parrafo", "[[destino]] y otra vez [[destino|aquí]].\n");
        Origen("dos-parrafos", "Primero [[destino]].\n\nPárrafo sin enlace.\n\nSegundo [[destino|allí]].\n");
        f.Write("personal/wiki/crlf.md", Note("Origen crlf",
            "Primera línea\ncon [[destino]] dentro.\n\n| a | b |\n|---|---|\n| [[destino|fila]] | z |\n").ReplaceLineEndings("\r\n"));
        Origen("largo", $"{Palabras("antes", 80)} [[destino]] {Palabras("tras", 80)}\n");
        Origen("solo-basada", "Sin enlaces en el cuerpo.\n", "based_on: [destino]\n");
        Origen("basada-y-enlaza", "Enlaza [[destino]].\n", "based_on: [destino]\n");

        // Un enlace con texto en blanco al final de un párrafo largo, seguido de una cita que se omite.
        f.Write("personal/wiki/destino-blanco.md", Note("Destino en blanco", "Texto.\n"));
        Origen("blanco", $"{Palabras("antes", 40)} [[destino-blanco| ]] [@clave]\n");

        // Dos páginas del mismo vault con el mismo slug, basadas en la misma.
        f.Write("personal/wiki/doble-slug.md", Note("Doble slug", "Texto.\n"));
        f.Write("personal/wiki/a/x.md", Note("Equis uno", "Uno.\n", "based_on: [doble-slug]\n"));
        f.Write("personal/wiki/b/x.md", Note("Equis dos", "Dos.\n", "based_on: [doble-slug]\n"));

        // Dos páginas con el mismo título y más conexiones de las que el mapa enseña de entrada.
        f.Write("personal/wiki/gemela-a.md", Note("Gemela", "Texto.\n"));
        f.Write("personal/wiki/gemela-b.md", Note("Gemela", "Texto.\n"));
        for (var numero = 0; numero < 13; numero++)
        {
            f.Write($"personal/wiki/hacia-gemelas-{numero:00}.md", Note($"Hacia gemelas {numero:00}", "[[gemela-a]] y [[gemela-b]].\n"));
        }

        f.Write("vecino/wiki/local.md", Note("Local neighbor", "Text.\n"));
        f.Write("vecino/wiki/desde-fuera.md", Note("From outside", "See [[personal:destino]] and [[local]] here.\n"));

        f.Write("personal/wiki/indice-niveles.md", Note("Índice por niveles",
            "# Uno\n\n## Dos\n\n### Tres\n\n#### Cuatro\n\n##### Cinco\n\n## Otra de dos\n"));
        f.Write("personal/wiki/indice-uno.md", Note("Índice de uno", "# Uno\n\n## Dos\n\n#### Cuatro\n"));

        foreach (var (ruta, titulo) in new[]
        {
            ("zeta", "zeta"), ("arbol", "Árbol"), ("alfa", "Alfa"),
            ("dir/c", "Gamma"), ("dir/a", "álamo"), ("dir/b", "Beta"),
            ("dir/sub/sola", "Sola"), ("otra/x", "Aaa en otra carpeta")
        })
        {
            f.Write($"orden/wiki/{ruta}.md", Note(titulo, "Texto.\n"));
        }
        world.Commit();
        return world;
    }

    /// <summary>Portadas (#111): <c>valida</c> declara una página de entrada que existe; <c>ausente</c>, una que no; <c>repetida</c>,
    /// un slug con dos páginas; y <c>sin-home</c>, ninguna.</summary>
    internal static ReadingWorld CreateHomes()
    {
        var world = new ReadingWorld();
        var f = world._fixture;
        f.Git("lfs", "install", "--local", "--skip-repo", "--force");
        foreach (var (vault, home) in new[] { ("valida", "home: entrada\n"), ("ausente", "home: no-existe\n"), ("repetida", "home: doble\n"), ("sin-home", "") })
        {
            f.CreateVault(vault, "es");
            f.Write($"{vault}/vault.yaml", "version: 1\nlanguage: es\n" + home);
            f.Write($"{vault}/wiki/entrada.md", Note("Empieza aquí", "Texto.\n", "summary: Por dónde empezar.\n"));
            f.Write($"{vault}/wiki/a/doble.md", Note("Doble uno", "Uno.\n", "summary: Resumen uno.\n"));
            f.Write($"{vault}/wiki/b/doble.md", Note("Doble dos", "Dos.\n", "summary: Resumen dos.\n"));
        }
        world.Commit();
        return world;
    }

    /// <summary>Palabras distintas, para comprobar que un recorte no parte ninguna.</summary>
    internal static string Palabras(string prefijo, int numero) =>
        string.Join(' ', Enumerable.Range(0, numero).Select(indice => $"{prefijo}{indice:000}"));

    internal void Commit()
    {
        var commit = _fixture.Commit();
        Snapshot = Snapshot_(_fixture, commit, out var revisions);
        Personal = revisions.SingleOrDefault(item => item.Vault.Name == "personal")!;
        Vecino = revisions.SingleOrDefault(item => item.Vault.Name == "vecino")!;
    }

    /// <summary>Vault de ejemplo copiado sin cambios (como lo carga el contenedor de demostración).</summary>
    internal static ReadingWorld CreateDemo()
    {
        var world = new ReadingWorld();
        CopyDirectory(DemoDirectory(), world._fixture.Repo);
        File.Move(Path.Combine(world._fixture.Repo, "gitattributes.demo"), Path.Combine(world._fixture.Repo, ".gitattributes"));
        world._fixture.Git("lfs", "install", "--local", "--skip-repo", "--force");
        world.Commit();
        return world;
    }

    internal VaultRevision Demo => Snapshot.Find("demo")!;

    internal VaultPage Page(VaultRevision target, string slug) =>
        Snapshot.Catalog(target).Find(slug) ?? throw new AssertFailedException($"No existe la página {target.Vault.Name}:{slug}.");

    internal PageReading Read(VaultRevision target, string slug, params string[] unavailable) =>
        PageReading.Build(Snapshot, target, Page(target, slug), new HashSet<string>(unavailable, StringComparer.Ordinal),
            key => "«" + key + "»");

    internal static string Note(string title, string body, string fields = "", string type = "concept") =>
        DerivedFixture.Note(title, body, fields, type);

    public void Dispose() => _fixture.Dispose();

    private static void CopyDirectory(string source, string target)
    {
        foreach (var directory in Directory.EnumerateDirectories(source, "*", SearchOption.AllDirectories))
        {
            Directory.CreateDirectory(Path.Combine(target, Path.GetRelativePath(source, directory)));
        }
        foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            File.Copy(file, Path.Combine(target, Path.GetRelativePath(source, file)), overwrite: true);
        }
    }

    // ----- Contenido de las páginas sintéticas -----

    private const string Home = """
        Wikilinks: [[nota-a]], [[nota-a|con alias]], [[nota-a#Sección dos]], [[nota-a#Sección que no existe]], [[fantasma]],
        [[vecino:guia-vecino]], [[vecino:ausente]], [[vecino:repetido]], [[remoto:algo]].

        Citas: [@manual, p. 3], [@falsa], [@vecino:guia, cap. 2].

        Embeds: ![[plano.svg]] y ![[falta.png]].
        """;

    private const string Mixed = """
        # Mezcla

        | Cabecera | Otra |
        |----------|------|
        | a        | b    |

        - [x] hecha
        - [ ] pendiente

        ~~tachado~~ y un autoenlace https://example.org/ruta y nota[^1].

        > una cita en bloque

        ```csharp
        var x = "<b>no es HTML</b>";
        ```

        [^1]: Texto de la nota.
        """;

    private const string Hostile = """
        # Seguridad

        <script>alert('xss')</script>

        <img src="https://evil.example/x.png" onerror="alert(1)">

        <iframe src="https://evil.example"></iframe>

        <a href="javascript:alert(1)" onclick="alert(2)">html crudo</a>

        <style>body{display:none}</style>

        <div style="position:fixed">estilo en línea</div>

        [js](javascript:alert(1)) y [JS](JaVaScRiPt:alert(2)) y [data](data:text/html;base64,PHNjcmlwdD4=) y [vb](vbscript:x)

        [tab](java&#9;script:alert(3)) y [nl](jav&#10;ascript:alert(4)) y [esp](  javascript:alert(5))

        [relativo al protocolo](//evil.example/x) y [barra](\\evil.example\x)

        ![imagen externa](https://evil.example/pixel.png) y ![local](/ruta/local.png)

        [externo](https://example.org/a?b=1&c=2 "Título <b>") [correo](mailto:a@example.org) [interno](/vault/personal/page/nota-a) [ancla](#sec-algo)

        <https://auto.example/x> y <javascript:alert(6)> y <a@example.org>

        `[[nota-a]]` en código y ```<script>alert(7)</script>``` en línea.
        """;

    private const string Diagrams = """
        Primer párrafo.

        ```mermaid
        flowchart TD
          A --> B
        ```

        Entre uno y dos hay <b>texto</b> y una tabla:

        | x | y |
        |---|---|
        | 1 | 2 |

        ```mermaid
        sequenceDiagram
          A->>B: hola
        ```

        ~~~mermaid
        stateDiagram-v2
          [*] --> S
        ~~~

        Tras el tercero.

        ```js
        console.log("no es un diagrama");
        ```

        ```mermaid
        graph LR
          X --> Y
        ```

        - elemento con diagrama anidado:

          ```mermaid
          graph LR
            N1 --> N2
          ```

        > cita con diagrama:
        >
        > ```mermaid
        > graph LR
        >   Q1 --> Q2
        > ```

        Final.
        """;

    private const string OnlyDiagrams = """
        ```mermaid
        flowchart TD
          A --> B
        ```

        ```mermaid
        pie
          "a" : 1
        ```
        """;

    private const string Variants = """
        ```mermaid titulo extra
        graph LR
          P --> Q
        ```

        ```Mermaid
        graph LR
          R --> S
        ```

        ```mermaidx
        graph LR
          T --> U
        ```

            mermaid indentado

        ~~~mermaid
        graph LR
          V --> W
        ~~~
        """;

    private const string Positions = """
        # Encabezado con [[nota-a]] y `código`

        | Col [[nota-a]] | Otra |
        |---|---|
        | [[base]] | [[nota-a\|alias en tabla]] y [@manual] |
        | ñandú 😀 [[base]] | x |

        - item [[nota-a]]
          - anidado [[base]] y [@manual, p. 1]
        1. numerado con **[[base]]** y *[[nota-a]]*

        > cita [[base]]
        > continúa [[nota-a]]
        > > doble [[base]]

        Línea con ñ y 😀 emoji [[nota-a]] y tab	[[base]] y [@manual] y ![[plano.svg]]

        Término con nota[^n] y [[base]].

        [^n]: Definición con [[nota-a]] y [@manual].

        * [ ] tarea con [[base]]
        """;

    private const string Accessible = """
        Explicación en prosa del diagrama.

        ```mermaid
        flowchart TD
          accTitle: Título propio del bloque
          accDescr: Descripción propia del bloque
          A --> B
        ```
        """;
}
