using Phydelta.Ph4Blazor.Integrations.CodeEditor;
using SBrain.Vault;

namespace SBrain.Service;

/// <summary>
/// Sugerencias de enlaces, imágenes y citas mientras se escribe en el editor (UI-035, UI-036). Lo que se inserta cumple
/// la gramática de §6.4 y resuelve en la instantánea: los slugs y las cite-keys ambiguos no se ofrecen. No depende del
/// navegador.
/// </summary>
internal static class ReferenceCompletion
{
    private const string LinkTrigger = "[[";
    private const string CitationTrigger = "[@";
    private const int MaxItems = 50;

    /// <summary>El editor elige el disparador más cercano al cursor, así que <c>![[</c> llegaría siempre como
    /// <c>[[</c>: las imágenes se reconocen por el texto anterior.</summary>
    internal static readonly IReadOnlyList<string> Triggers = [LinkTrigger, CitationTrigger];

    /// <param name="slug">Página que se edita: sus secciones salen de <paramref name="text"/>, sin guardar.</param>
    internal static IReadOnlyList<CodeCompletionItem> Suggest(ContentSnapshot snapshot, string vault, string slug, string text,
        CodeCompletionContext context)
    {
        if (snapshot.Find(vault) is null)
        {
            return [];
        }
        return context.Trigger switch
        {
            CitationTrigger => Citations(snapshot, vault, context.Query),
            LinkTrigger when context.Query.Contains('|') => [],
            LinkTrigger when context.TextBeforeCursor.EndsWith("!" + LinkTrigger + context.Query, StringComparison.Ordinal) =>
                Images(snapshot, vault, context.Query),
            LinkTrigger when context.Query.Contains('#') => Sections(snapshot, vault, slug, text, context.Query),
            // Al elegir una página el cursor queda tras el cierre: con el slug completo se ofrecen ya sus secciones.
            LinkTrigger => [.. Pages(snapshot, vault, context.Query),
                .. Sections(snapshot, vault, slug, text, context.Query + "#", context.Query + "#")],
            _ => []
        };
    }

    private static IReadOnlyList<CodeCompletionItem> Pages(ContentSnapshot snapshot, string vault, string query)
    {
        var (target, prefix, words) = SplitVault(snapshot, vault, query);
        var catalog = snapshot.Catalog(target);
        return Rank(catalog.Pages.Where(page => catalog.Find(page.Slug) is not null), words,
            page => page.Slug, page => page.Frontmatter.Title,
            page => new CodeCompletionItem(page.Frontmatter.Title ?? page.Slug)
            {
                Detail = prefix + page.Slug,
                Info = page.Frontmatter.Summary,
                InsertText = prefix + page.Slug + "]]"
            });
    }

    private static IReadOnlyList<CodeCompletionItem> Sections(ContentSnapshot snapshot, string vault, string slug, string text,
        string query, string labelPrefix = "")
    {
        var hash = query.IndexOf('#');
        var reference = query[..hash];
        if (!PageNames.TrySplitReference(reference, vault, out var targetVault, out var targetSlug) ||
            snapshot.Find(targetVault) is not { } target)
        {
            return [];
        }
        var markdown = targetVault == vault && targetSlug == slug
            ? text : snapshot.Catalog(target).Find(targetSlug)?.Markdown;
        if (markdown is null)
        {
            return [];
        }
        var words = Words(query[(hash + 1)..]);
        // En el orden del documento, que es como se busca una sección.
        return PageDocument.Parse("wiki/" + targetSlug + ".md", markdown, targetVault).LinkableSections()
            .Distinct(StringComparer.Ordinal).Where(section => Matches(SearchText.Normalize(section), words)).Take(MaxItems)
            .Select(section => new CodeCompletionItem(labelPrefix + section) { InsertText = reference + "#" + section + "]]" }).ToArray();
    }

    private static IReadOnlyList<CodeCompletionItem> Images(ContentSnapshot snapshot, string vault, string query)
    {
        var (target, prefix, words) = SplitVault(snapshot, vault, query);
        return Rank(snapshot.Images(target), words, image => image, _ => null,
            image => new CodeCompletionItem(prefix + image) { InsertText = prefix + image + "]]" });
    }

    private static IReadOnlyList<CodeCompletionItem> Citations(ContentSnapshot snapshot, string vault, string query)
    {
        // [@una, p. 3; @otra]: se completa la última cita y se conserva lo ya escrito.
        var start = query.LastIndexOf(';') + 1;
        var item = query[start..];
        var written = query[..start] + item[..(item.Length - item.TrimStart(' ').Length)];
        item = item.TrimStart(' ');
        if (item.Contains(',') || start > 0 && item.Length > 0 && item[0] != '@')
        {
            return [];
        }
        if (start > 0)
        {
            written += "@";
            item = item.TrimStart('@');
        }
        var (target, prefix, words) = SplitVault(snapshot, vault, item);
        if (!snapshot.Catalogs.TryGetValue(target.Vault.Name, out var sources))
        {
            return [];
        }
        var pages = snapshot.Catalog(target);
        string? Title(RegisteredSource source) => snapshot.SummaryOf(source.Vault, source.CiteKey) is { } summary
            ? pages.Find(summary.PageSlug)?.Frontmatter.Title : null;
        return Rank(sources.Sources.Where(source => sources.Find(source.CiteKey) is not null), words,
            source => source.CiteKey, Title,
            source => new CodeCompletionItem(prefix + source.CiteKey)
            {
                Detail = Title(source),
                InsertText = written + prefix + source.CiteKey + "]"
            });
    }

    /// <summary>Separa el prefijo <c>vault:</c> si nombra un vault disponible; si no, los dos puntos son parte del texto
    /// buscado (un título puede llevarlos).</summary>
    private static (VaultRevision Target, string Prefix, string[] Words) SplitVault(ContentSnapshot snapshot, string vault,
        string query)
    {
        var colon = query.IndexOf(':');
        return colon > 0 && snapshot.Find(query[..colon]) is { } other
            ? (other, query[..(colon + 1)], Words(query[(colon + 1)..]))
            : (snapshot.Find(vault)!, "", Words(query));
    }

    private static string[] Words(string query) =>
        SearchText.Normalize(query).Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private static bool Matches(string normalized, string[] words) =>
        words.All(word => normalized.Contains(word, StringComparison.Ordinal));

    /// <summary>Elementos cuya clave o título contienen todas las palabras, sin distinguir mayúsculas ni tildes; primero
    /// los que empiezan por la primera.</summary>
    private static CodeCompletionItem[] Rank<T>(IEnumerable<T> items, string[] words, Func<T, string> key,
        Func<T, string?> title, Func<T, CodeCompletionItem> create) =>
        items.Select(item => (Item: item, Key: key(item), Title: SearchText.Normalize(title(item) ?? "")))
            .Where(entry => Matches(entry.Key + "\n" + entry.Title, words))
            .OrderBy(entry => words.Length == 0 || entry.Key.StartsWith(words[0], StringComparison.Ordinal) ||
                entry.Title.StartsWith(words[0], StringComparison.Ordinal) ? 0 : 1)
            .ThenBy(entry => entry.Title.Length == 0 ? entry.Key : entry.Title, StringComparer.Ordinal)
            .ThenBy(entry => entry.Key, StringComparer.Ordinal)
            .Take(MaxItems).Select(entry => create(entry.Item)).ToArray();
}
