using System.Text;
using Markdig.Syntax;

namespace SBrain.Vault;

/// <summary>Referencia de una página a otra página o a un fichero de <c>raw/</c>, sin sus repeticiones dentro de la
/// página.</summary>
public sealed record VaultIncomingReference(string Vault, string Slug, ReferenceKind Kind)
{
    /// <summary>La página en la forma <c>ref</c> (IDX-017): con prefijo solo si es de otro vault.</summary>
    public string Ref(string vault) => Vault == vault ? Slug : $"{Vault}:{Slug}";
}

/// <summary>
/// Busca y reescribe referencias leyendo solo las páginas de los commits dados. A diferencia del grafo, no consulta el
/// catálogo de fuentes ni depende de que el destino exista: sirve antes del cambio y también después, para completar un
/// renombrado en otro repositorio.
/// </summary>
internal static class VaultReferenceScan
{
    /// <summary>Páginas que enlazan una página o se basan en ella (VAULT-019). No cuentan sus enlaces a sí misma.</summary>
    internal static IReadOnlyList<VaultIncomingReference> ToPage(IEnumerable<VaultRevision> vaults, string vault, string slug) =>
        Distinct(AllToPage(vaults, vault, slug));

    /// <summary>Cuántas veces, por vault.</summary>
    internal static IReadOnlyDictionary<string, int> CountToPage(IEnumerable<VaultRevision> vaults, string vault, string slug) =>
        AllToPage(vaults, vault, slug).CountBy(item => item.Vault).ToDictionary(StringComparer.Ordinal);

    private static IEnumerable<VaultIncomingReference> AllToPage(IEnumerable<VaultRevision> vaults, string vault, string slug) =>
        Find(vaults, slug, (kind, target, value) => kind is ReferenceKind.Wikilink or ReferenceKind.BasedOn &&
            target == vault && value == slug).Where(item => item.Vault != vault || item.Slug != slug);

    /// <summary>Páginas que citan una fuente (LNK-016).</summary>
    internal static IReadOnlyList<VaultIncomingReference> ToSource(IEnumerable<VaultRevision> vaults, string vault, string citeKey) =>
        Distinct(Find(vaults, citeKey, (kind, target, value) =>
            kind is ReferenceKind.Citation or ReferenceKind.Sources or ReferenceKind.Source && target == vault && value == citeKey));

    /// <summary>Páginas que incrustan una imagen (LNK-009).</summary>
    /// <param name="image">Ruta relativa a <c>raw/assets/</c>.</param>
    internal static IReadOnlyList<VaultIncomingReference> ToImage(IEnumerable<VaultRevision> vaults, string vault, string image) =>
        Distinct(Find(vaults, image, (kind, target, value) => kind == ReferenceKind.Embed && target == vault && value == image));

    private static IEnumerable<VaultIncomingReference> Find(IEnumerable<VaultRevision> vaults, string text,
        Func<ReferenceKind, string, string, bool> matches)
    {
        foreach (var (vault, path, content) in Pages(vaults, text))
        {
            var slug = Path.GetFileNameWithoutExtension(path);
            var document = PageDocument.Parse(path, content, vault);
            foreach (var reference in document.References.Where(item => matches(Kind(item.Field), item.Vault, item.Slug)))
            {
                yield return new(vault, slug, Kind(reference.Field));
            }
            foreach (var token in ReferenceMarkdown.References(document.ReferenceBody).Where(item => item.Vault is not null &&
                         matches(item.Kind, item.Vault.Length == 0 ? vault : item.Vault, item.Target)))
            {
                yield return new(vault, slug, token.Kind);
            }
        }
    }

    private static VaultIncomingReference[] Distinct(IEnumerable<VaultIncomingReference> references) =>
        references.Distinct().OrderBy(item => item.Vault, StringComparer.Ordinal).ThenBy(item => item.Slug, StringComparer.Ordinal)
            .ThenBy(item => item.Kind).ToArray();

    /// <summary>Páginas con enlaces o <c>based_on</c> a <paramref name="slug"/>, ya reescritas para que apunten a
    /// <paramref name="newSlug"/> (LNK-018).</summary>
    internal static IEnumerable<(string Vault, string Path, byte[] Content)> Rewrite(IEnumerable<VaultRevision> vaults,
        string vault, string slug, string newSlug)
    {
        foreach (var (name, path, content) in Pages(vaults, slug))
        {
            if (Rewrite(name, path, content, vault, slug, newSlug) is { } rewritten)
            {
                yield return (name, path, rewritten);
            }
        }
    }

    /// <summary>La página con las referencias cambiadas, o <c>null</c> si no tiene ninguna. En el cuerpo solo cambia el
    /// slug de cada wikilink. El frontmatter se escribe en su forma canónica (FM-022); si no es válido, solo se cambian
    /// los elementos de <c>based_on</c>.</summary>
    private static byte[]? Rewrite(string pageVault, string path, string content, string vault, string slug, string newSlug)
    {
        content = content.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').TrimStart('\uFEFF');
        var document = PageDocument.Parse(path, content, pageVault);
        var body = new StringBuilder(document.Body);
        var links = document.ReferenceBody.Descendants<ReferenceMarkdown.ReferenceInline>()
            .Where(inline => inline.Tokens is [{ Kind: ReferenceKind.Wikilink, Vault: { } prefix } token] &&
                token.Target == slug && (prefix.Length == 0 ? pageVault : prefix) == vault)
            // El destino empieza tras «[[» y, si lo hay, el prefijo con sus dos puntos.
            .Select(inline => inline.Span.Start + 2 + (inline.Tokens[0].Vault is { Length: > 0 } prefix ? prefix.Length + 1 : 0))
            .OrderDescending().ToArray();
        foreach (var start in links)
        {
            body.Remove(start, slug.Length).Insert(start, newSlug);
        }

        var based = document.References.Where(item => item.Field == "based_on" && item.Vault == vault && item.Slug == slug).ToArray();
        if (links.Length == 0 && based.Length == 0)
        {
            return null;
        }

        string Renamed(string value) => value[..^slug.Length] + newSlug;
        if (document.Diagnostics.Count == 0)
        {
            var values = based.Select(item => item.Value).ToHashSet(StringComparer.Ordinal);
            return (document with
            {
                Body = body.ToString(),
                Frontmatter = document.Frontmatter with
                {
                    BasedOn = document.Frontmatter.BasedOn?.Select(value => values.Contains(value) ? Renamed(value) : value).ToArray()
                }
            }).Serialize();
        }

        var lines = content[..^document.Body.Length].Split('\n');
        foreach (var item in based.OrderByDescending(item => item.Position.Line).ThenByDescending(item => item.Position.Column))
        {
            var line = lines[item.Position.Line - 1];
            var at = line.IndexOf(item.Value, item.Position.Column - 1, StringComparison.Ordinal);
            if (at >= 0)
            {
                lines[item.Position.Line - 1] = line[..at] + Renamed(item.Value) + line[(at + item.Value.Length)..];
            }
        }

        return Encoding.UTF8.GetBytes(string.Join('\n', lines) + body);
    }

    private static ReferenceKind Kind(string field) => field switch
    {
        "based_on" => ReferenceKind.BasedOn,
        "sources" => ReferenceKind.Sources,
        _ => ReferenceKind.Source
    };

    private static IEnumerable<(string Vault, string Path, string Content)> Pages(IEnumerable<VaultRevision> vaults, string text)
    {
        var bytes = Encoding.UTF8.GetBytes(text);
        foreach (var (vault, commit) in vaults)
        {
            var files = new VaultGitFiles(vault.RepositoryPath, new SourceGit(vault.RepositoryPath));
            foreach (var (path, content) in files.Wiki(commit, vault.Name))
            {
                // Analizar una página cuesta mucho más que descartarla.
                if (content.AsSpan().IndexOf(bytes) < 0)
                {
                    continue;
                }

                string page;
                try
                {
                    page = PageDocument.Utf8.GetString(content);
                }
                catch (DecoderFallbackException)
                {
                    continue; // No es una página legible: sus referencias tampoco se resuelven.
                }

                yield return (vault.Name, path, page);
            }
        }
    }
}
