using System.Text;
using SBrain.Vault;

namespace SBrain.Service;

/// <summary>Reglas de entrada de una fuente compartidas por <c>ops/register_source</c> y la web (UI-045, UI-046): la
/// misma validación de argumentos, la misma búsqueda del repositorio del vault y el mismo nombre derivado (ING-002),
/// de modo que la web no repite ninguna regla.</summary>
internal static class SourceIntake
{
    /// <summary>Longitud máxima de la nota de ingest (ING-004).</summary>
    public const int MaxNote = 2000;

    /// <summary>Extensiones de texto de BIN-002, las únicas válidas al pegar texto.</summary>
    public static IReadOnlyList<string> TextExtensions => SourcePaths.TextExtensions;

    /// <summary>Nombre de la fuente (<c>cite_key</c>) que el núcleo deriva del nombre original (ING-002).</summary>
    public static string DeriveName(string originalName) =>
        SourcePaths.DeriveSlug(Path.GetFileNameWithoutExtension(originalName));

    /// <summary>Extensión que el núcleo toma del nombre original, en minúsculas y sin punto.</summary>
    public static string ExtensionOf(string originalName) => SourcePaths.Extension(originalName).ToLowerInvariant();

    public static bool IsTextExtension(string extension) => SourcePaths.IsText(extension);

    /// <summary>El nombre original es un nombre de fichero sin ruta (el núcleo lo exige).</summary>
    public static bool OriginalNameValid(string originalName) =>
        originalName.Length > 0 && originalName.IndexOfAny(['/', '\\', '\0']) < 0;

    /// <summary>El nombre (<c>cite_key</c>) es un slug portable de 1 a 80 caracteres (ING-002).</summary>
    public static bool NameValid(string citeKey) => SourcePaths.IsSlug(citeKey) && SourcePaths.IsPortableSegment(citeKey);

    /// <summary>Ruta que tendrá la fuente en el vault, como la calcula el núcleo.</summary>
    public static string PreviewPath(string? folder, string citeKey, string extension)
    {
        var clean = string.IsNullOrWhiteSpace(folder) ? "" : folder.Trim('/') + "/";
        return $"raw/{clean}{citeKey}.{extension}";
    }

    /// <summary>Argumentos que el núcleo no valida porque son del contrato: nota opcional de hasta 2 000 caracteres y
    /// nombre original no vacío.</summary>
    public static bool ArgumentsValid(string originalName, string? note) =>
        (note is null || note.Length <= MaxNote) && originalName.Length > 0;

    public static bool InlineFits(string content, InstallationOptions options) =>
        Encoding.UTF8.GetByteCount(content) <= options.SourceInlineBytes;

    /// <summary>Repositorios que contienen un vault con ese nombre (se leen como mucho dos: más de uno es un nombre
    /// duplicado, DEP-002).</summary>
    public static (RepositoryRuntime Repository, DiscoveredVault Vault)[] Candidates(VaultInstallation installation,
        string vaultName) =>
        installation.Repositories.SelectMany(repository => repository.ReadRevision()?.Vaults
                .Where(item => item.Vault.Name == vaultName).Select(item => (repository, item.Vault)) ?? [])
            .Take(2).ToArray();
}

/// <summary>Una fuente con lo que la lista y la vista de fuentes necesitan (ING-018).</summary>
internal sealed record SourceEntry(RegisteredSource Source, string? SourcePage, SourceTextInfo Text);

/// <summary>Página que cita una fuente o la resume.</summary>
internal sealed record SourcePageLink(string Vault, string Slug, string Title);

/// <summary>Lista y detalle de fuentes, calculados una sola vez para la API (<c>list_sources</c>) y para la web.</summary>
internal static class SourceListing
{
    /// <summary>Fuentes de los vaults dados, en el orden de la API (fecha de registro, vault y cite-key); con
    /// <paramref name="pendingOnly"/>, solo las que aún no tienen página <c>source</c> (ING-019). El texto
    /// extraído se calcula aparte, al consumir cada elemento.</summary>
    public static IEnumerable<(RegisteredSource Source, string? Page)> Ordered(ContentSnapshot snapshot,
        IEnumerable<string> vaults, bool pendingOnly) =>
        vaults.SelectMany(name =>
            {
                var catalog = snapshot.Catalogs[name];
                return catalog.Sources.Where(source => catalog.Find(source.CiteKey) is not null)
                    .Select(source => (Source: source, Page: snapshot.SummaryOf(name, source.CiteKey)?.PageSlug));
            })
            .Where(item => !pendingOnly || item.Page is null)
            .OrderBy(item => item.Source.RegisteredAt).ThenBy(item => item.Source.Vault, StringComparer.Ordinal)
            .ThenBy(item => item.Source.CiteKey, StringComparer.Ordinal);

    /// <summary>Entradas completas (con su texto) de un vault.</summary>
    public static IReadOnlyList<SourceEntry> Entries(ServiceContent content, ContentSnapshot snapshot, string vault,
        bool pendingOnly)
    {
        if (snapshot.Find(vault) is not { } target)
        {
            return [];
        }
        return Ordered(snapshot, [vault], pendingOnly)
            .Select(item => new SourceEntry(item.Source, item.Page, content.TextInfo(target, item.Source))).ToArray();
    }

    /// <summary>Páginas de cualquier vault que citan la fuente en sus <c>sources</c>, <c>based_on</c> o cuerpo, sin
    /// contar su página <c>source</c>.</summary>
    public static IReadOnlyList<SourcePageLink> CitedBy(ContentSnapshot snapshot, string vault, string citeKey)
    {
        var reference = new SourceReference(vault, citeKey);
        return (snapshot.Graph?.SourceEvidence ?? [])
            .Where(page => page.CitedSources.Contains(reference) && page.SummaryOf != reference)
            .OrderBy(page => page.Vault, StringComparer.Ordinal).ThenBy(page => page.PageSlug, StringComparer.Ordinal)
            .Select(page => Link(snapshot, page.Vault, page.PageSlug)).ToArray();
    }

    public static SourcePageLink Link(ContentSnapshot snapshot, string vault, string slug)
    {
        var title = snapshot.Find(vault) is { } target ? snapshot.Catalog(target).Find(slug)?.Frontmatter.Title : null;
        return new(vault, slug, string.IsNullOrWhiteSpace(title) ? slug : title);
    }
}

/// <summary>Fila de la lista de fuentes (UI-029): la fuente, su página <c>source</c> y las páginas que ya la citan.</summary>
internal sealed record SourceRow(SourceEntry Entry, SourcePageLink? Summary, IReadOnlyList<SourcePageLink> CitedBy)
{
    public RegisteredSource Source => Entry.Source;
    public bool Pending => Summary is null;
}

internal static class SourceRows
{
    /// <summary>Todas las fuentes del vault con su página y sus citas, en el orden de la API.</summary>
    public static IReadOnlyList<SourceRow> Of(ServiceContent content, ContentSnapshot snapshot, string vault) =>
        SourceListing.Entries(content, snapshot, vault, pendingOnly: false).Select(entry => new SourceRow(entry,
            entry.SourcePage is { } slug ? SourceListing.Link(snapshot, vault, slug) : null,
            SourceListing.CitedBy(snapshot, vault, entry.Source.CiteKey))).ToArray();

    /// <summary>Tamaño legible en la cultura actual (KiB, MiB…).</summary>
    public static string Size(long bytes)
    {
        string[] units = ["B", "KiB", "MiB", "GiB"];
        var value = (double)bytes;
        var unit = 0;
        while (value >= 1024 && unit < units.Length - 1)
        {
            value /= 1024;
            unit++;
        }
        return unit == 0 ? $"{bytes} B" : string.Create(System.Globalization.CultureInfo.CurrentCulture, $"{value:0.#} {units[unit]}");
    }

    public static string Date(DateTimeOffset value) =>
        value.UtcDateTime.ToString("yyyy-MM-dd HH:mm 'UTC'", System.Globalization.CultureInfo.InvariantCulture);
}
