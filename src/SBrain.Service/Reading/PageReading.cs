using System.Globalization;
using SBrain.Vault;

namespace SBrain.Service;

/// <summary>Enlace de los metadatos de una página (<c>sources</c>, <c>based_on</c>, <c>source</c>).</summary>
public sealed record MetadataLink(string Label, string? Href, bool Broken);

/// <summary>Metadatos de la página (UI-016) tal como los expone el núcleo: frontmatter, fechas e historial calculado
/// (último cambio y si está revisada, ALC-027) a partir de Git.</summary>
public sealed record PageMetadata(
    PageType? Type,
    string Language,
    string? Summary,
    IReadOnlyList<string> Tags,
    MetadataLink? Source,
    IReadOnlyList<MetadataLink> Sources,
    IReadOnlyList<MetadataLink> BasedOn,
    DateTimeOffset? Created,
    DateTimeOffset? Updated,
    VaultChangeAttribution? Change,
    IReadOnlyList<string> Errors);

/// <param name="Contexts">Texto que rodea a cada enlace del cuerpo (UI-070), sin repetir; vacío en <c>based_on</c>.</param>
public sealed record BacklinkEntry(string Vault, string Slug, string Title, string Href, IReadOnlyList<string>? Contexts = null);

/// <summary>Referencias entrantes de un vault y una clase (enlace o <c>based_on</c>), UI-020.</summary>
public sealed record BacklinkGroup(string Vault, ReferenceKind Kind, IReadOnlyList<BacklinkEntry> Entries);

/// <summary>Contenido de la vista previa de una referencia (UI-018, UI-019, UI-066).</summary>
/// <param name="Title">Título de la página de destino o de la fuente, o el destino si no existe.</param>
/// <param name="Summary">Resumen de la página, si lo tiene.</param>
/// <param name="Reason">Motivo si la referencia está rota o no disponible.</param>
/// <param name="CreateHref">Si el destino no existe, enlace para crearlo con ese slug.</param>
/// <param name="Type">Tipo de la página de un enlace, si existe.</param>
/// <param name="Page">La página del enlace, si existe.</param>
/// <param name="Section">Ancla de la sección del enlace, si lleva a una.</param>
public sealed record ReferencePreview(string Title, string? Summary, string? Reason, string? CreateHref,
    PageType? Type = null, (string Vault, string Slug)? Page = null, string? Section = null);

/// <summary>
/// Todo lo que la vista de una página necesita para leerse, calculado con el modelo del núcleo: el cuerpo en
/// segmentos, los metadatos, los enlaces entrantes y la vista previa de cada referencia. No depende de componentes ni
/// del navegador, para probarse sin ellos.
/// </summary>
internal sealed class PageReading
{
    private readonly ContentSnapshot _snapshot;
    private readonly Func<string, string> _text;
    private readonly IReadOnlySet<string> _unavailable;

    private PageReading(ContentSnapshot snapshot, VaultRevision target, VaultPage page, Func<string, string> text,
        IReadOnlySet<string> unavailable, RenderedPage body, PageMetadata metadata, IReadOnlyList<BacklinkGroup> backlinks)
    {
        (_snapshot, Target, Page, _text, _unavailable) = (snapshot, target, page, text, unavailable);
        (Body, Metadata, Backlinks) = (body, metadata, backlinks);
    }

    internal VaultRevision Target { get; }
    internal VaultPage Page { get; }
    internal RenderedPage Body { get; }
    internal PageMetadata Metadata { get; }
    internal IReadOnlyList<BacklinkGroup> Backlinks { get; }

    /// <param name="unavailable">Nombres de los vaults que existen pero no están disponibles (REPO-013).</param>
    /// <param name="text">Textos localizados por clave (<c>Reading_*</c>).</param>
    internal static PageReading Build(ContentSnapshot snapshot, VaultRevision target, VaultPage page,
        IReadOnlySet<string> unavailable, Func<string, string> text)
    {
        var graph = snapshot.Graph;
        var vault = target.Vault.Name;
        var references = graph?.References.Where(item => item.From.Vault == vault && item.From.Path == page.Path).ToArray() ?? [];
        PageSummary? Find(string name, string slug) => FindPage(snapshot, name, slug);
        var body = RenderBody(snapshot, page, references, unavailable, text);
        return new(snapshot, target, page, text, unavailable, body,
            ReadMetadata(target, page, references, Find), ReadBacklinks(snapshot, graph, target, page));
    }

    /// <summary>Render del cuerpo con el contexto de la lectura. Lo comparten la vista de la página y la vista previa
    /// del editor (UI-033), para que no puedan diferir.</summary>
    internal static RenderedPage RenderBody(ContentSnapshot snapshot, VaultPage page, IReadOnlyList<VaultReference> references,
        IReadOnlySet<string> unavailable, Func<string, string> text) =>
        PageRenderer.Render(page, new PageRenderContext
        {
            References = references,
            FindPage = (name, slug) => FindPage(snapshot, name, slug),
            UnavailableVaults = unavailable,
            Text = text
        });

    private static PageSummary? FindPage(ContentSnapshot snapshot, string vault, string slug) =>
        snapshot.Find(vault) is { } target && snapshot.Catalog(target).Find(slug) is { } page
            ? new(page.Frontmatter.Title ?? page.Slug, page.Frontmatter.Summary, page.Frontmatter.Type) : null;

    private static PageMetadata ReadMetadata(VaultRevision target, VaultPage page, VaultReference[] references,
        Func<string, string, PageSummary?> find)
    {
        var frontmatter = page.Frontmatter;
        var errors = PageDocument.Parse(page.Path, page.Markdown, target.Vault.Name).Diagnostics
            .Select(item => item.Field == "$" ? item.Message : $"{item.Field}: {item.Message}").ToArray();
        MetadataLink[] Links(ReferenceKind kind) => references.Where(item => item.Kind == kind)
            .OrderBy(item => item.Position.Line).ThenBy(item => item.Position.Column).Select(item =>
            {
                var broken = item.State != ReferenceState.Resolved;
                if (kind == ReferenceKind.BasedOn)
                {
                    var title = find(item.TargetVault, item.Target)?.Title ?? item.Target;
                    return new MetadataLink(title, broken ? null : ShellRoutes.VaultPage(item.TargetVault, item.Target), broken);
                }
                var label = item.TargetVault == target.Vault.Name ? item.Target : item.TargetVault + ":" + item.Target;
                return new MetadataLink(label, broken ? null : ShellRoutes.Source(item.TargetVault, item.Target), broken);
            }).ToArray();

        DateTimeOffset? created = null, updated = null;
        VaultChangeAttribution? change = null;
        try
        {
            var history = VaultPageHistory.Read(target.Vault, page.Path, target.Commit);
            created = ParseDate(history.Dates.Created);
            updated = ParseDate(history.Dates.Updated);
            change = history.Attribution;
        }
        catch (Exception error) when (error is IOException or ArgumentException or InvalidOperationException)
        {
            // Sin historial calculable se muestra el resto de los metadatos; no es un error de la página.
        }
        return new(frontmatter.Type, page.Language, frontmatter.Summary, frontmatter.Tags ?? [],
            Links(ReferenceKind.Source).FirstOrDefault(), Links(ReferenceKind.Sources), Links(ReferenceKind.BasedOn),
            created, updated, change, errors);
    }

    private static DateTimeOffset? ParseDate(string value) =>
        DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) ? date : null;

    /// <summary>Enlaces entrantes de todos los vaults, agrupados por vault y por clase, con el título de la página de
    /// origen. Salen de <see cref="ReferenceGraph.IncomingReferences"/>, la misma fuente que los backlinks del núcleo.</summary>
    private static IReadOnlyList<BacklinkGroup> ReadBacklinks(ContentSnapshot snapshot, ReferenceGraph? graph,
        VaultRevision target, VaultPage page)
    {
        if (graph is null)
        {
            return [];
        }
        var self = new ReferencePage(target.Vault.Name, page.Path, page.Slug);
        return graph.IncomingReferences(self)
            .Where(item => item.From != self)
            .GroupBy(item => (item.From.Vault, item.Kind))
            .OrderBy(group => group.Key.Vault, StringComparer.Ordinal).ThenBy(group => group.Key.Kind)
            .Select(group => new BacklinkGroup(group.Key.Vault, group.Key.Kind,
                group.GroupBy(item => item.From)
                    .Select(item => new BacklinkEntry(item.Key.Vault, item.Key.Slug,
                        FindPage(snapshot, item.Key.Vault, item.Key.Slug)?.Title ?? item.Key.Slug,
                        ShellRoutes.VaultPage(item.Key.Vault, item.Key.Slug),
                        group.Key.Kind == ReferenceKind.Wikilink ? Contexts(item.Key, item) : []))
                    .OrderBy(entry => entry.Title, StringComparer.CurrentCultureIgnoreCase)
                    .ThenBy(entry => entry.Slug, StringComparer.Ordinal).ToArray()))
            .ToArray();

        string[] Contexts(ReferencePage from, IEnumerable<VaultReference> references)
        {
            if (snapshot.Find(from.Vault) is not { } source ||
                snapshot.Catalog(source).Pages.FirstOrDefault(item => item.Path == from.Path) is not { } origin)
            {
                return [];
            }
            var texts = snapshot.LinkContexts(from.Vault, origin);
            return [.. references.Select(item => texts.GetValueOrDefault((item.Position.Line, item.Position.Column))).OfType<string>().Distinct()];
        }
    }

    /// <summary>Vista previa de una referencia a partir de su clave (<see cref="PreviewKey"/>) o de la dirección de un enlace
    /// a una página; <c>null</c> si no es válida o si es esta misma página.</summary>
    internal ReferencePreview? Preview(string? key)
    {
        if (key?.StartsWith('/') == true)
        {
            return ShellRoutes.CurrentPage(key) is { } link && link != (Target.Vault.Name, Page.Slug) &&
                FindPage(_snapshot, link.Vault, link.Slug) is { } linked
                ? new(linked.Title, linked.Summary, null, null, linked.Type, link, key.IndexOf('#') is >= 0 and var hash ? Uri.UnescapeDataString(key[(hash + 1)..]) : null) : null;
        }
        if (!PreviewKey.TryParse(key, out var kind, out var state, out var vault, out var target, out var section))
        {
            return null;
        }
        var reason = ReasonFor(kind, state, vault, target, section);
        if (kind == "unavailable")
        {
            return new(target, null, reason, null);
        }
        if (kind == "cite")
        {
            if (state != ReferenceState.Resolved)
            {
                return new("@" + target, null, reason, null);
            }
            var summary = _snapshot.SummaryOf(vault, target) is { } evidence ? FindPage(_snapshot, vault, evidence.PageSlug) : null;
            return summary is null
                ? new("@" + target, null, _text("Reading_Reason_SourcePending"), null)
                : new(summary.Title, summary.Summary, null, null);
        }
        if (kind == "embed")
        {
            return new(target, null, reason, null);
        }
        var page = FindPage(_snapshot, vault, target);
        var create = state == ReferenceState.MissingTarget && !_unavailable.Contains(vault) && _snapshot.Find(vault) is not null
            ? ShellRoutes.Editor(vault, target) : null;
        return new(page?.Title ?? target, page?.Summary, reason, create, page?.Type, page is null ? null : (vault, target),
            state == ReferenceState.Resolved && section is not null ? PageRenderer.SectionAnchor(section) : null);
    }

    private string? ReasonFor(string kind, ReferenceState state, string vault, string target, string? section)
    {
        string Format(string key, params object?[] arguments) =>
            string.Format(CultureInfo.CurrentCulture, _text(key), arguments);
        if (kind == "unavailable")
        {
            return Format("Reading_Reason_Unavailable", vault);
        }
        return state switch
        {
            ReferenceState.Resolved => null,
            ReferenceState.MissingSection => Format("Reading_Reason_MissingSection", section ?? ""),
            ReferenceState.Ambiguous => Format("Reading_Reason_Ambiguous", target, vault),
            ReferenceState.Unreadable => _text("Reading_Reason_Unreadable"),
            ReferenceState.SelfReference => _text("Reading_Reason_SelfReference"),
            ReferenceState.InvalidSyntax => _text("Reading_Reason_InvalidSyntax"),
            _ => Format(kind switch
            {
                "cite" => "Reading_Reason_MissingSource",
                "embed" => "Reading_Reason_MissingImage",
                _ => "Reading_Reason_MissingPage"
            }, target, vault)
        };
    }
}
