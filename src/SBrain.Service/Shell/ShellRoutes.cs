namespace SBrain.Service;

/// <summary>Rutas del marco común. Concentradas aquí para que, cuando exista la vista que falta (estado), se
/// cambie un solo sitio.</summary>
public static class ShellRoutes
{
    public const string Home = "/";
    public const string Search = "/buscar";
    public const string Sources = "/fuentes";
    public const string Conflicts = "/conflictos";
    public const string Sync = "/sincronizacion";

    /// <summary>Crear un vault (UI-054).</summary>
    public const string CreateVault = "/crear-vault";

    /// <summary>Página de estado (NFR-040): todavía no existe; mientras tanto, la de sincronización es la más
    /// cercana (estado de los repositorios).</summary>
    public const string Status = Sync;

    /// <summary>Lista de propuestas (UI-051).</summary>
    public const string Proposals = "/propuestas";

    /// <summary>Una propuesta (UI-052), por su identificador.</summary>
    public static string Proposal(string id) => Proposals + "/" + Uri.EscapeDataString(id);

    /// <summary>Un fichero de una propuesta, por su posición.</summary>
    public static string ProposalFile(string id, int index) => $"/owner/proposals/{Uri.EscapeDataString(id)}/files/{index}";

    public static string Vault(string name) => "/vault/" + Uri.EscapeDataString(name);

    public static string VaultPage(string vault, string slug) =>
        Vault(vault) + "/page/" + string.Join('/', slug.Split('/').Select(Uri.EscapeDataString));

    /// <summary>Catálogo del vault por carpetas (IDX-013).</summary>
    public static string VaultIndex(string name) => Vault(name) + "/indice";

    /// <summary>Cronología del vault (IDX-028).</summary>
    public static string VaultTimeline(string name) => Vault(name) + "/cronologia";

    /// <summary>Páginas del vault por tipo, sin tipo o con diagramas (UI-014).</summary>
    public static string VaultPages(string name, string? view = null) =>
        Vault(name) + "/paginas" + (view is null ? "" : "?vista=" + Uri.EscapeDataString(view));

    /// <summary>Páginas no revisadas del vault (UI-022).</summary>
    public static string Unreviewed(string name) => Vault(name) + "/sin-revisar";

    /// <summary>Grafo del vault (UI-028).</summary>
    public static string VaultGraph(string name) => Vault(name) + "/grafo";

    /// <summary>Reglas y configuración del vault (UI-049).</summary>
    public static string VaultRules(string name) => Vault(name) + "/reglas";

    /// <summary>Historial de una página (UI-023).</summary>
    public static string PageHistory(string vault, string slug) => Vault(vault) + "/historial/" + Uri.EscapeDataString(slug);

    /// <summary>Panel de lint (LINT-034), limitado a un vault si se indica.</summary>
    public static string Lint(string? vault = null) => "/hallazgos" + (vault is null ? "" : "?vault=" + Uri.EscapeDataString(vault));

    /// <summary>Configuración en uso, versiones y estadísticas de la instalación (UI-057, SRCH-027).</summary>
    public const string Installation = "/instalacion";

    /// <summary>Tokens de API y descarga del proceso MCP (SEC-019, DEP-033).</summary>
    public const string Tokens = "/tokens";

    /// <summary>Ejecutable del proceso MCP para una plataforma, por su identificador de .NET.</summary>
    public static string McpDownload(string rid) => "/owner/mcp/" + rid;

    /// <summary>Imagen de <c>raw/assets/</c>, por su ruta relativa a esa carpeta.</summary>
    public static string Image(string vault, string path) =>
        "/owner/images/" + Uri.EscapeDataString(vault) + "/" + string.Join('/', path.Split('/').Select(Uri.EscapeDataString));

    /// <summary>Un conflicto (UI-053), por su repositorio y su identificador.</summary>
    public static string Conflict(string repository, string id) =>
        Conflicts + "/" + Uri.EscapeDataString(repository) + "/" + Uri.EscapeDataString(id);

    /// <summary>Vista de una fuente (UI-030).</summary>
    public static string Source(string vault, string citeKey) =>
        Sources + "/" + Uri.EscapeDataString(vault) + "/" + Uri.EscapeDataString(citeKey);

    /// <summary><c>id</c> de la fila de una fuente en la lista de fuentes.</summary>
    public static string SourceAnchor(string vault, string citeKey) => "fuente-" + vault + "-" + citeKey;

    /// <summary>Descarga del original de una fuente: endpoint autenticado con la cookie del propietario (SEC-039).</summary>
    public static string SourceDownload(string vault, string citeKey) =>
        "/owner/sources/" + Uri.EscapeDataString(vault) + "/" + Uri.EscapeDataString(citeKey) + "/original";

    /// <summary>Subir ficheros como fuentes (UI-045), con el vault preseleccionado si se indica.</summary>
    public static string SourceUpload(string? vault = null) =>
        Sources + "/subir" + (vault is null ? "" : "?vault=" + Uri.EscapeDataString(vault));

    /// <summary>Pegar texto como fuente (UI-046), con el vault preseleccionado si se indica.</summary>
    public static string SourcePaste(string? vault = null) =>
        Sources + "/pegar" + (vault is null ? "" : "?vault=" + Uri.EscapeDataString(vault));

    public static string Editor(string vault, string slug) =>
        "/editar/" + Uri.EscapeDataString(vault) + "/" + string.Join('/', slug.Split('/').Select(Uri.EscapeDataString));

    /// <summary>Editor con el contenido de una versión anterior de la página (UI-025).</summary>
    public static string EditorRestore(string vault, string slug, string commit) => Editor(vault, slug) + "?version=" + commit;

    /// <summary>Editor en modo creación (UI-038): la página con ese slug no existe todavía y se crea al guardar, en la
    /// carpeta y con el tipo y el título indicados.</summary>
    public static string EditorNew(string vault, string slug, string folder, string type, string title) =>
        Editor(vault, slug) + "?carpeta=" + Uri.EscapeDataString(folder) + "&tipo=" + Uri.EscapeDataString(type) +
        "&titulo=" + Uri.EscapeDataString(title);

    /// <summary>Estado de un repositorio (UI-055): su sección de la página de sincronización.</summary>
    public static string Repository(string id) => Sync + "#repo-" + Uri.EscapeDataString(id);

    /// <summary>Búsqueda con la consulta y, si se indica, el vault al que se limita (UI-026).</summary>
    public static string SearchFor(string query, string? vault) =>
        Search + "?q=" + Uri.EscapeDataString(query) + (vault is null ? "" : "&vault=" + Uri.EscapeDataString(vault));

    /// <summary>Vault actual según la ruta (<c>/vault/{v}</c>, <c>/editar/{v}/…</c>, <c>/buscar?vault={v}</c> o
    /// <c>/hallazgos?vault={v}</c>), o <c>null</c> si la vista no es de un vault.</summary>
    public static string? CurrentVault(string relativePath)
    {
        var queryStart = relativePath.IndexOfAny(['?', '#']);
        var path = queryStart < 0 ? relativePath : relativePath[..queryStart];
        var parts = path.Trim('/').Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length >= 2 && parts[0] is "vault" or "editar")
        {
            return Uri.UnescapeDataString(parts[1]);
        }
        if ((parts is ["buscar"] or ["hallazgos"]) && queryStart >= 0 && relativePath[queryStart] == '?')
        {
            var query = relativePath[(queryStart + 1)..];
            var hash = query.IndexOf('#');
            foreach (var pair in (hash < 0 ? query : query[..hash]).Split('&'))
            {
                if (pair.StartsWith("vault=", StringComparison.Ordinal) && pair.Length > 6)
                {
                    return Uri.UnescapeDataString(pair[6..].Replace('+', ' '));
                }
            }
        }
        return null;
    }

    /// <summary>Página que muestra la vista actual (<c>/vault/{v}/page/{slug}</c>), o <c>null</c> si no es una
    /// página.</summary>
    public static (string Vault, string Slug)? CurrentPage(string relativePath)
    {
        var end = relativePath.IndexOfAny(['?', '#']);
        var parts = (end < 0 ? relativePath : relativePath[..end]).Trim('/').Split('/');
        return parts is ["vault", { Length: > 0 } vault, "page", .. { Length: > 0 } slug]
            ? (Uri.UnescapeDataString(vault), string.Join('/', slug.Select(Uri.UnescapeDataString)))
            : null;
    }
}
