using SBrain.Vault;

namespace SBrain.Service;

/// <summary>
/// Lo que se sabe de una página nueva antes de abrir el editor (UI-038): el slug derivado del título (VAULT-012), si ya
/// existe y si la carpeta de <c>wiki/</c> es válida. Con todo válido, <see cref="Href"/> lleva al editor en modo
/// creación.
/// </summary>
/// <param name="Folder">Carpeta normalizada, siempre empezando por <c>wiki</c>.</param>
/// <param name="Slug">Slug derivado del título; vacío si el título no da ninguno.</param>
/// <param name="SlugValid">Si el slug cumple VAULT-021 (de 1 a 80 caracteres, minúsculas, dígitos y guiones).</param>
/// <param name="SlugExists">Si ya hay una página con ese slug en el vault (el sistema no añade sufijos, VAULT-012).</param>
/// <param name="FolderValid">Si la carpeta cumple los nombres de <c>wiki/</c>.</param>
public sealed record NewPagePlan(string Vault, string Folder, string Type, string Title, string Slug, bool SlugValid,
    bool SlugExists, bool FolderValid)
{
    /// <summary>Si se puede abrir el editor: título, slug y carpeta válidos y el slug libre.</summary>
    public bool CanCreate => SlugValid && !SlugExists && FolderValid && FrontmatterDraft.Types.Contains(Type);

    /// <summary>Ruta del editor en modo creación, o <c>null</c> si no se puede crear.</summary>
    public string? Href => CanCreate ? ShellRoutes.EditorNew(Vault, Slug, Folder, Type, Title) : null;

    /// <summary>Carpeta tal como la escribe el propietario: sin <c>wiki/</c> delante se entiende dentro de <c>wiki/</c>.</summary>
    public static string NormalizeFolder(string? folder)
    {
        var text = (folder ?? "").Trim().Trim('/').Replace('\\', '/');
        return text.Length == 0 || text == "wiki" ? "wiki"
            : text.StartsWith("wiki/", StringComparison.Ordinal) ? text : "wiki/" + text;
    }

    /// <summary>Carpetas de <c>wiki/</c> con páginas del vault, más la raíz, ordenadas.</summary>
    internal static IReadOnlyList<string> Folders(ContentSnapshot snapshot, VaultRevision target) =>
        ["wiki", .. snapshot.Catalog(target).Pages.Select(page => page.Path[..page.Path.LastIndexOf('/')])
            .Where(folder => folder != "wiki").Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];

    internal static NewPagePlan Create(ContentSnapshot snapshot, string vault, string? folder, string? type, string? title)
    {
        var normalized = NormalizeFolder(folder);
        var text = (title ?? "").Trim();
        var slug = PageNames.DeriveSlug(text);
        var exists = snapshot.Find(vault) is { } target &&
            snapshot.Catalog(target).Pages.Any(page => page.Slug == slug) && slug.Length > 0;
        return new(vault, normalized, type ?? "", text, slug, PageNames.IsValid(slug), exists,
            VaultPages.IsWikiFolder(normalized));
    }
}
