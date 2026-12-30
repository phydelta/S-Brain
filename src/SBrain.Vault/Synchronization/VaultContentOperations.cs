using System.Text;

namespace SBrain.Vault;

/// <summary>Lo que dejaría una operación de renombrar, borrar o retirar, para enseñarlo antes de confirmarla.</summary>
/// <param name="Path">Página o fichero de <c>raw/</c>, relativo al vault.</param>
/// <param name="Title">Título de la página, o su slug si no tiene uno válido; <c>null</c> en un fichero de <c>raw/</c>.</param>
/// <param name="CiteKey">Cite-key si es una fuente.</param>
/// <param name="References">Páginas de todos los vaults que la referencian.</param>
public sealed record VaultImpact(string Path, string? Title, string? CiteKey, IReadOnlyList<VaultIncomingReference> References);

/// <summary>Renombrar (VAULT-018), borrar (VAULT-019) y retirar (BIN-014). Dependen de las páginas de todos los vaults, así
/// que reciben los commits de la instalación.</summary>
public static class VaultContentOperations
{
    private const string Placeholder = "invalido";
    private const string NotRetirable =
        "path: el nombre del fichero no cumple las reglas de raw/ y no se puede anotar en log.md; elimínelo con una edición externa.";

    internal static bool Handles(string operation) =>
        operation is VaultWritePolicies.RenamePage or VaultWritePolicies.DeletePage or VaultWritePolicies.RetireSource;

    /// <summary>Página que se renombra o se borra; <c>null</c> si no hay exactamente una con ese slug.</summary>
    public static VaultImpact? Page(IReadOnlyList<VaultRevision> vaults, string vault, string slug)
    {
        if (Single(vaults, vault) is not { } target || !PageNames.IsValid(slug) || Named(target, slug) is not [var path])
        {
            return null;
        }

        var title = PageDocument.Parse(path, Encoding.UTF8.GetString(Read(target, path)!), vault).Frontmatter.Title;
        return new(path, title ?? slug, null, VaultReferenceScan.ToPage(vaults, vault, slug));
    }

    /// <summary>Fuente o imagen que se retira; <c>null</c> si no es un fichero de <c>raw/</c> del vault.</summary>
    public static VaultImpact? Raw(IReadOnlyList<VaultRevision> vaults, string vault, string path)
    {
        if (Single(vaults, vault) is not { } target || !path.StartsWith("raw/", StringComparison.Ordinal))
        {
            return null;
        }

        var files = Names(target, "raw");
        if (!files.Contains(path, StringComparer.Ordinal))
        {
            return null;
        }

        if (SourcePaths.IsAsset(path))
        {
            return new(path, null, null, VaultReferenceScan.ToImage(vaults, vault, path["raw/assets/".Length..]));
        }

        var key = Path.GetFileNameWithoutExtension(path);
        // Con el nombre repetido las citas ya no se resuelven: retirar una de las fuentes no rompe ninguna.
        var ambiguous = files.Count(file => !SourcePaths.IsAsset(file) && Path.GetFileNameWithoutExtension(file) == key) > 1;
        return new(path, null, key, ambiguous || !PageNames.IsValid(key) ? [] : VaultReferenceScan.ToSource(vaults, vault, key));
    }

    /// <summary>Motivo por el que un fichero de <c>raw/</c> no se puede retirar, o <c>null</c>: uno añadido por edición
    /// externa con un nombre que no cumple las reglas no se puede anotar en <c>log.md</c> (IDX-022).</summary>
    public static string? RetireProblem(VaultImpact impact) => VaultLog.IsValidEntry(VaultLogOperation.Retire, impact.Path,
        impact.CiteKey is { } key ? new Dictionary<string, string> { ["source"] = key } : new Dictionary<string, string>())
        ? null : NotRetirable;

    /// <summary>Referencias entrantes de una página en cada vault, contando las repetidas dentro de una misma página
    /// (UI-043). No cuentan las que tiene a sí misma.</summary>
    public static IReadOnlyDictionary<string, int> CountReferences(IReadOnlyList<VaultRevision> vaults, string vault, string slug) =>
        VaultReferenceScan.CountToPage(vaults, vault, slug);

    /// <summary>Si alguna página del vault ya usa el slug.</summary>
    public static bool Exists(VaultRevision vault, string slug) => Named(vault, slug).Length > 0;

    /// <param name="vaults">Todos los vaults de la instalación, con los del repositorio en <paramref name="root"/>
    /// anclados a la versión que se va a cambiar.</param>
    internal static VaultOperationChanges.Prepared Prepare(VaultOperationRequest request, string root,
        IReadOnlyList<VaultRevision> vaults, DateOnly date, bool owner)
    {
        var (actor, token) = owner ? (VaultSyncActor.Owner, null) : (VaultSyncActor.Agent, request.Token);
        return request.Operation switch
        {
            VaultWritePolicies.RenamePage => Rename(request, root, vaults, date, actor, token),
            VaultWritePolicies.DeletePage => Delete(request, vaults, date, actor, token),
            VaultWritePolicies.RetireSource => Retire(request, vaults, date, actor, token),
            _ => throw new ArgumentException($"'{request.Operation}' no renombra, borra ni retira.", nameof(request))
        };
    }

    private static VaultOperationChanges.Prepared Rename(VaultOperationRequest request, string root,
        IReadOnlyList<VaultRevision> vaults, DateOnly date, VaultSyncActor actor, string? token)
    {
        var errors = new List<string>();
        var (vault, slug) = (request.Vault, request.Slug!);
        var impact = Page(vaults, vault, slug);
        var newSlug = request.NewSlug ?? slug;
        var newFolder = request.NewFolder ?? (impact is null ? "wiki" : impact.Path[..impact.Path.LastIndexOf('/')]);
        if (impact is null)
        {
            errors.Add($"slug: no hay una única página '{VaultFiles.SingleLine(slug)}' en el vault.");
        }
        if (!PageNames.IsValid(newSlug))
        {
            errors.Add($"new_slug: '{VaultFiles.SingleLine(newSlug)}' no es un slug válido.");
        }
        else if (newSlug != slug && Single(vaults, vault) is { } target && Exists(target, newSlug))
        {
            errors.Add($"new_slug: ya existe una página '{newSlug}' en el vault.");
        }
        if (!VaultPages.IsWikiFolder(newFolder))
        {
            errors.Add($"new_folder: '{VaultFiles.SingleLine(newFolder)}' no es una carpeta válida de wiki/.");
        }
        var path = $"{newFolder}/{newSlug}.md";
        if (impact?.Path == path)
        {
            errors.Add("new_slug: indique un slug o una carpeta distintos de los actuales.");
        }
        var commit = new VaultSyncCommit(VaultSyncOperation.Rename, vault, Page: errors.Count == 0 ? newSlug : Placeholder,
            From: errors.Count == 0 ? slug : Placeholder, Actor: actor, Token: token);
        if (errors.Count > 0)
        {
            return Failed(request, commit, errors);
        }

        var (from, title) = (impact!.Path, impact.Title!);
        var source = vaults.Single(item => item.Vault.Name == vault);
        // Mover sin cambiar el slug no toca ninguna otra página (VAULT-017).
        var rewritten = newSlug == slug ? [] : VaultReferenceScan.Rewrite(vaults, vault, slug, newSlug).ToArray();
        var moved = rewritten.Where(page => page.Vault == vault && page.Path == from).Select(page => page.Content)
            .FirstOrDefault() ?? Canonical(from, Read(source, from)!, vault);
        var local = vaults.Where(item => VaultSyncGit.PathEquals(item.Vault.RepositoryPath, root)).Select(item => item.Vault.Name)
            .ToHashSet(StringComparer.Ordinal);
        // Es un efecto del renombrado, también si lo pide un agente, que sigue sin poder escribir en vault.yaml (REPO-024).
        VaultSyncEdit[] marker = [];
        if (newSlug != slug && source.Vault.Config.Home == slug)
        {
            if (HomeText.Replace(Read(source, VaultFiles.Marker)!, slug, newSlug) is not { } home)
            {
                return Failed(request, commit, ["new_slug: es la página de entrada del vault y vault.yaml tiene un formato en el " +
                    "que no se puede cambiar solo home; edítelo a mano antes de renombrarla."]);
            }
            marker = [new($"{vault}/{VaultFiles.Marker}", home)];
        }
        VaultSyncEdit[] files =
        [
            new($"{vault}/{from}", null), new($"{vault}/{path}", moved),
            .. rewritten.Where(page => local.Contains(page.Vault) && (page.Vault != vault || page.Path != from))
                .Select(page => new VaultSyncEdit($"{page.Vault}/{page.Path}", page.Content)),
            .. marker
        ];
        var references = rewritten.Select(page => page.Vault == vault && page.Path == from ? newSlug
                : new VaultIncomingReference(page.Vault, Path.GetFileNameWithoutExtension(page.Path), default).Ref(vault))
            .Order(StringComparer.Ordinal).ToArray();
        var fields = new Dictionary<string, string>(StringComparer.Ordinal) { ["from"] = from, ["to"] = path };
        AddReferences(fields, "rewritten", references);
        commit = commit with
        {
            AdditionalVaults = files.Select(file => file.Path[..file.Path.IndexOf('/')]).Where(name => name != vault)
                .Distinct(StringComparer.Ordinal).ToArray()
        };
        var others = rewritten.Where(page => !local.Contains(page.Vault))
            .Select(page => new VaultProposalFile($"{page.Vault}:{page.Path}",
                Read(vaults.Single(item => item.Vault.Name == page.Vault), page.Path), page.Content, false));
        return Finish(request, commit, files, VaultLogOperation.Rename, title, slug, fields, date, errors) with
        {
            Payload = string.Join('\n', path, string.Join(',', references)), References = impact.References,
            OtherRepositories = others.ToArray()
        };
    }

    private static VaultOperationChanges.Prepared Delete(VaultOperationRequest request, IReadOnlyList<VaultRevision> vaults,
        DateOnly date, VaultSyncActor actor, string? token)
    {
        var (vault, slug) = (request.Vault, request.Slug!);
        var impact = Page(vaults, vault, slug);
        var commit = new VaultSyncCommit(VaultSyncOperation.Delete, vault, Page: impact is null ? Placeholder : slug,
            Actor: actor, Token: token);
        if (impact is null)
        {
            return Failed(request, commit, [$"slug: no hay una única página '{VaultFiles.SingleLine(slug)}' en el vault."]);
        }

        var fields = new Dictionary<string, string>(StringComparer.Ordinal) { ["path"] = impact.Path };
        AddReferences(fields, "referenced-by", Refs(impact, vault));
        return Finish(request, commit, [new($"{vault}/{impact.Path}", null)], VaultLogOperation.Delete, impact.Title!, slug,
            fields, date, []) with { References = impact.References };
    }

    private static VaultOperationChanges.Prepared Retire(VaultOperationRequest request, IReadOnlyList<VaultRevision> vaults,
        DateOnly date, VaultSyncActor actor, string? token)
    {
        var (vault, path) = (request.Vault, request.Path!);
        var impact = Raw(vaults, vault, path);
        var commit = new VaultSyncCommit(VaultSyncOperation.Retire, vault, Path: impact is null ? Placeholder : path,
            Source: impact?.CiteKey, Actor: actor, Token: token);
        if (impact is null)
        {
            return Failed(request, commit, [$"path: '{VaultFiles.SingleLine(path)}' no es un fichero de raw/ del vault."]);
        }

        var fields = new Dictionary<string, string>(StringComparer.Ordinal);
        if (impact.CiteKey is { } key)
        {
            fields["source"] = key;
        }
        AddReferences(fields, "referenced-by", Refs(impact, vault));
        return Finish(request, commit, [new($"{vault}/{path}", null)], VaultLogOperation.Retire, path, path, fields, date, [])
            with { References = impact.References };
    }

    private static VaultOperationChanges.Prepared Failed(VaultOperationRequest request, VaultSyncCommit commit,
        IReadOnlyList<string> errors) => new(new(new(request.Base, commit, []), errors), Placeholder);

    /// <param name="fallback">Título de la entrada si el de la página no cabe en una línea del log.</param>
    private static VaultOperationChanges.Prepared Finish(VaultOperationRequest request, VaultSyncCommit commit,
        IReadOnlyList<VaultSyncEdit> files, VaultLogOperation operation, string title, string fallback,
        Dictionary<string, string> fields, DateOnly date, List<string> errors)
    {
        if (!VaultLog.IsValidEntry(operation, title, fields))
        {
            title = fallback;
            if (!VaultLog.IsValidEntry(operation, title, fields))
            {
                if (operation == VaultLogOperation.Retire)
                {
                    errors.Add(NotRetirable);
                    return Failed(request, commit, errors);
                }
                errors.Add("log: los datos de la operación no forman una entrada válida de log.md.");
                return Failed(request, commit, errors);
            }
        }

        return new(new(new(request.Base, commit, files, [new(request.Vault, date, operation, title, fields)]), errors), title);
    }

    private static string[] Refs(VaultImpact impact, string vault) => impact.References.Select(item => item.Ref(vault))
        .Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();

    // Una página externa con un nombre que no es un slug se reescribe igual, pero no se puede nombrar en el log.
    private static void AddReferences(Dictionary<string, string> fields, string name, IEnumerable<string> references)
    {
        var valid = references.Where(item => PageNames.TrySplitReference(item, "", out _, out _)).ToArray();
        if (valid.Length > 0)
        {
            fields[name] = string.Join(", ", valid);
        }
    }

    /// <summary>La página como la escribe el sistema (VAULT-003, FM-022); si no es válida, tal como está.</summary>
    private static byte[] Canonical(string path, byte[] content, string vault)
    {
        try
        {
            var document = PageDocument.Parse(path, PageDocument.Utf8.GetString(content), vault);
            return document.Diagnostics.Count == 0 ? document.Serialize() : content;
        }
        catch (DecoderFallbackException)
        {
            return content;
        }
    }

    private static VaultRevision? Single(IReadOnlyList<VaultRevision> vaults, string name) =>
        vaults.Where(item => item.Vault.Name == name).Take(2).ToArray() is [var single] ? single : null;

    private static string[] Named(VaultRevision vault, string slug) =>
        Names(vault, "wiki").Where(path => path.EndsWith($"/{slug}.md", StringComparison.Ordinal)).ToArray();

    private static string[] Names(VaultRevision vault, string folder) => new SourceGit(vault.Vault.RepositoryPath)
        .Text("ls-tree", "-r", "-z", "--name-only", "--full-tree", vault.Commit, "--", $"{vault.Vault.Name}/{folder}")
        .Split('\0', StringSplitOptions.RemoveEmptyEntries).Select(path => path[(vault.Vault.Name.Length + 1)..]).ToArray();

    private static byte[]? Read(VaultRevision vault, string path) =>
        new VaultGitFiles(vault.Vault.RepositoryPath, new SourceGit(vault.Vault.RepositoryPath))
            .Read(vault.Commit, $"{vault.Vault.Name}/{path}");
}
