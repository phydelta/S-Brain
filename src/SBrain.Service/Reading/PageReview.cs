using System.Globalization;
using SBrain.Vault;

namespace SBrain.Service;

/// <summary>Página en una lista del vault, con su último cambio (FM-020) y si está revisada (FM-021).</summary>
/// <param name="Updated"><c>null</c> si no se puede calcular.</param>
internal sealed record PageRow(string Slug, string Title, PageType? Type, string Folder, string Href,
    DateTimeOffset? Updated, VaultChangeAttribution? Change, IReadOnlyList<string> Diagrams);

/// <summary>Listas de páginas de un vault (UI-014, UI-022) y su marca de revisión (UI-021).</summary>
internal sealed class PageReview(ServiceContent content, VaultInstallation installation, IMermaidValidator? mermaid = null)
{
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, string> _diagrams = new(StringComparer.Ordinal);

    /// <summary>Páginas del vault, por título; <c>null</c> si el vault no está disponible.</summary>
    /// <param name="diagrams">Calcula el tipo de cada bloque Mermaid (DIAG-021): la primera vez, pasa por el parser.</param>
    internal IReadOnlyList<PageRow>? Pages(string vault, bool diagrams = false)
    {
        var snapshot = content.Read();
        if (snapshot.Find(vault) is not { } target)
        {
            return null;
        }
        var states = snapshot.States(target);
        return snapshot.Catalog(target).Pages.Select(page => new PageRow(page.Slug, page.Frontmatter.Title ?? page.Slug,
                page.Frontmatter.Type, VaultOverview.FolderOf(page.Path), ShellRoutes.VaultPage(vault, page.Slug),
                states.GetValueOrDefault(page.Path) is { } state ? DateTimeOffset.Parse(state.Updated, CultureInfo.InvariantCulture) : null,
                states.GetValueOrDefault(page.Path)?.Attribution,
                diagrams ? page.MermaidBlocks.Select(block => TypeOf(block.Source)).Distinct(StringComparer.Ordinal).ToArray() : []))
            .OrderBy(row => row.Title, StringComparer.CurrentCultureIgnoreCase).ThenBy(row => row.Slug, StringComparer.Ordinal).ToArray();
    }

    /// <summary>Páginas no revisadas, de la más antigua a la más reciente (UI-022).</summary>
    internal IReadOnlyList<PageRow>? Unreviewed(string vault) => Pages(vault)?
        .Where(row => row.Change is { IsReviewed: false }).OrderBy(row => row.Updated).ToArray();

    /// <summary>Marca una página como revisada sin editarla (FM-021).</summary>
    /// <param name="base">Commit en el que se vio la página: si ha cambiado después, el resultado es <c>Stale</c>.</param>
    internal Task<OwnerWriteResult> MarkAsync(string vault, string slug, string @base) =>
        installation.WriteAsync(vault, _ => new(VaultOperationChanges.Review(vault, @base, slug), []));

    /// <summary>Tipo de un bloque según el parser; vacío si no es válido o no se puede saber ahora.</summary>
    private string TypeOf(string source)
    {
        if (_diagrams.TryGetValue(source, out var known))
        {
            return known;
        }
        var validation = mermaid?.Validate(source);
        var type = validation is { Status: MermaidValidationStatus.Valid, DiagramType: { } name } ? name : "";
        if (validation?.Status is MermaidValidationStatus.Valid or MermaidValidationStatus.Invalid)
        {
            _diagrams.TryAdd(source, type);
        }
        return type;
    }
}
