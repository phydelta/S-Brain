using System.Text;

namespace SBrain.Vault;

/// <summary>Reglas de dominio del conjunto de un ingest (ING-023, ING-024, ING-027) y de un archivado (QRY-011, QRY-012).</summary>
internal static class VaultSetRules
{
    internal static List<string> Check(string repositoryPath, VaultSyncCommit operation, DiscoveredVault vault,
        string candidateTree, IReadOnlyList<string> paths, string? before, IReadOnlyDictionary<string, VaultRevision> effective,
        IReadOnlyDictionary<string, string> commits, Func<string, string, bool> sourceExists, IMermaidValidator? mermaid)
    {
        var errors = new List<string>();
        if (before is null)
        {
            errors.Add($"{operation.Vault}: el vault no tiene una revisión conocida.");
            return errors;
        }

        var files = new VaultGitFiles(repositoryPath, new SourceGit(repositoryPath));
        var others = effective.Values.Select(item => item.Vault).Where(item => item.Name != vault.Name).ToArray();
        var prefix = vault.Name + "/";
        var pages = new List<(string Path, string Slug, bool Created, PageDocument Document)>();
        foreach (var path in paths.Where(path => path.StartsWith(prefix + "wiki/", StringComparison.Ordinal)))
        {
            if (files.Read(candidateTree, path) is not { } bytes)
            {
                continue;
            }
            var relative = path[prefix.Length..];
            try
            {
                pages.Add((path, relative[(relative.LastIndexOf('/') + 1)..^3], files.Read(before, path) is null,
                    PageDocument.Parse(relative, PageDocument.Utf8.GetString(bytes), vault.Name)));
            }
            catch (DecoderFallbackException)
            {
                // La validación de la página ya informa de la codificación.
            }
        }

        if (operation.Operation == VaultSyncOperation.Ingest)
        {
            var key = operation.Source ?? "";
            if (!sourceExists(vault.Name, key))
            {
                errors.Add($"source: la fuente '{key}' no está registrada en el vault '{vault.Name}'.");
            }
            var prior = SourcePages(new VaultPages(vault, sourceExists, others, mermaid,
                new Dictionary<string, string>(commits, StringComparer.Ordinal) { [vault.Name] = before }), vault.Name, key);
            var after = SourcePages(new VaultPages(vault, sourceExists, others, mermaid, commits), vault.Name, key);
            if (prior.Length > 0)
            {
                errors.Add($"source: la fuente '{key}' ya tiene la página source '{prior[0]}'; volver a ingerirla (ING-037) no está disponible en v0.");
            }
            else if (after.Length == 0)
            {
                errors.Add($"changes: el conjunto debe crear la página source de la fuente '{key}' (ING-023).");
            }
            else if (after.Length > 1)
            {
                errors.Add($"changes: la fuente '{key}' quedaría con varias páginas source: {string.Join(", ", after)} (ING-023).");
            }
            errors.AddRange(pages.Where(page => page.Created && !Cites(page.Document, vault.Name, key))
                .Select(page => $"{page.Path}: la página nueva debe citar la fuente '{key}' (ING-024)."));
        }
        else
        {
            var answers = pages.Where(page => page.Document.Frontmatter.Type == PageType.Synthesis).ToArray();
            if (answers.Length != 1)
            {
                errors.Add($"changes: el conjunto debe escribir exactamente una página synthesis de respuesta; tiene {answers.Length} (QRY-011).");
            }
            else if (answers[0].Slug != operation.Page)
            {
                errors.Add($"{answers[0].Path}: la respuesta no coincide con la página '{operation.Page}' de la operación.");
            }
            else if (answers[0].Document.Frontmatter is { BasedOn: not { Count: > 0 }, Sources: not { Count: > 0 } })
            {
                errors.Add($"{answers[0].Path}: la respuesta debe tener 'based_on' o 'sources' no vacío (QRY-012).");
            }
            errors.AddRange(pages.Where(page => page.Created && page.Document.Frontmatter.Type != PageType.Synthesis)
                .Select(page => $"{page.Path}: archivar una respuesta solo puede crear la página de respuesta (QRY-011)."));
        }
        return errors;
    }

    private static string[] SourcePages(VaultPages reader, string vault, string key) =>
        reader.Inspect().Pages.Where(page => page.Frontmatter.Type == PageType.Source &&
                page.Frontmatter.Source is { } value && PageNames.TrySplitReference(value, vault, out var target, out var slug) &&
                target == vault && slug == key)
            .Select(page => page.Path).ToArray();

    private static bool Cites(PageDocument document, string vault, string key) =>
        document.References.Any(reference => reference.Field is "source" or "sources" &&
            reference.Vault == vault && reference.Slug == key) ||
        ReferenceMarkdown.References(document.ReferenceBody).Any(token => token.Kind == ReferenceKind.Citation &&
            token.Vault is { } target && (target.Length == 0 ? vault : target) == vault && token.Target == key);
}
