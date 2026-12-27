using System.Text;

namespace SBrain.Vault;

public enum VaultChangeAction { WritePage, AddAsset, RegisterSource }

/// <summary>Cambio de un conjunto, con la ruta relativa al vault (MCP-023).</summary>
public sealed record VaultChange(VaultChangeAction Action, string Path, byte[] Content);

/// <summary>Escritura preparada y errores previos. Con errores, la escritura solo sirve para acumular los demás
/// errores del validador (ING-028): nunca se debe confirmar.</summary>
public sealed record VaultChangeSet(VaultSyncWrite Write, IReadOnlyList<string> Errors, string? Answer = null);

/// <summary>Prepara los conjuntos atómicos de ingest (§7.1) y de archivado de respuestas (§7.2.4).</summary>
public static class VaultOperationChanges
{
    public const int MaxSummary = 200;
    public const int MaxQuestion = 500;
    public const int MaxReason = 500;
    private const string Placeholder = "invalido";

    /// <param name="Payload">Dato propio de la herramienta que se devuelve al agente y se conserva para el reintento.</param>
    /// <param name="Path">Página o fichero de reglas, relativo al vault; <c>null</c> en un conjunto.</param>
    internal sealed record Prepared(VaultChangeSet Set, string Summary, string? Payload = null, string? Path = null)
    {
        /// <summary>Referencias entrantes de lo que se renombra, borra o retira; <c>null</c> en las demás operaciones.</summary>
        internal IReadOnlyList<VaultIncomingReference>? References { get; init; }

        /// <summary>Páginas de otros repositorios que reescribe un renombrado, con la ruta como en
        /// <see cref="VaultProposal.Paths"/>. Se vuelven a calcular al confirmarlo: que cambien no impide aprobarlo.</summary>
        internal IReadOnlyList<VaultProposalFile> OtherRepositories { get; init; } = [];
    }

    /// <summary>Prepara la petición de un agente contra <paramref name="current"/>.</summary>
    internal static Prepared Prepare(VaultOperationRequest request, string repositoryPath, string current, DateOnly date)
    {
        switch (request.Operation)
        {
            case VaultWritePolicies.WritePage:
                var page = WritePage(repositoryPath, request.Vault, current, request.Base, request.Content!, request.Slug,
                    request.Folder, request.Token, out var path, at: request.Path);
                var title = PageDocument.Parse("wiki/pagina.md", request.Content!, request.Vault).Frontmatter.Title;
                return new(page, title ?? page.Write.Commit.Page!,
                    path is null ? null : $"{System.IO.Path.GetFileNameWithoutExtension(path)}\n{path}", path);
            case VaultWritePolicies.Ingest:
                var ingest = Ingest(repositoryPath, request.Vault, current, request.Base, request.Source!, request.Summary,
                    request.Changes, request.Token, date);
                return new(ingest, ingest.Write.Commit.Subject!);
            case VaultWritePolicies.Archive:
                var answer = Query(repositoryPath, request.Vault, current, request.Base, request.Question!, request.Changes,
                    request.Token, date);
                return new(answer, answer.Write.Commit.Subject!, answer.Answer);
            case VaultWritePolicies.RulesChange:
                return new(Rules(request), request.Reason ?? request.Path!, Path: request.Path);
            default:
                throw new ArgumentException($"La operación '{request.Operation}' no es un conjunto de cambios.", nameof(request));
        }
    }

    /// <summary>Cambio de <c>schema/AGENTS.md</c> o de <c>vault.yaml</c> (SCH-016), con el contenido completo.</summary>
    private static VaultChangeSet Rules(VaultOperationRequest request)
    {
        var errors = new List<string>();
        var path = request.Path;
        if (path is not (VaultFiles.Rules or VaultFiles.Marker))
        {
            errors.Add($"file: solo se pueden proponer cambios de {VaultFiles.Rules} o {VaultFiles.Marker}.");
            path = VaultFiles.Rules;
        }
        var reason = request.Reason?.ReplaceLineEndings("\n").Trim();
        if (reason is not null && (reason.Length is 0 or > MaxReason ||
            reason.Any(character => char.IsControl(character) && character is not ('\n' or '\t'))))
        {
            errors.Add($"reason: el motivo debe tener de 1 a {MaxReason} caracteres, sin caracteres de control.");
            reason = null;
        }
        byte[] content;
        try
        {
            content = PageDocument.Utf8.GetBytes(request.Content!);
        }
        catch (EncoderFallbackException)
        {
            errors.Add("content: el contenido debe poder codificarse en UTF-8.");
            content = Encoding.UTF8.GetBytes(request.Content!);
        }
        var commit = new VaultSyncCommit(VaultSyncOperation.EditRules, request.Vault,
            Body: reason ?? "Cambio propuesto por un agente.", Path: path, Actor: VaultSyncActor.Agent, Token: request.Token);
        return new(new(request.Base, commit, [new($"{request.Vault}/{path}", content)], []), errors.AsReadOnly());
    }

    /// <summary>Cambio de las reglas por el propietario en la web (UI-049).</summary>
    /// <param name="path"><c>schema/AGENTS.md</c> o <c>vault.yaml</c>.</param>
    public static VaultSyncWrite OwnerRules(string vault, string @base, string path, string content, string? description) =>
        path is VaultFiles.Rules or VaultFiles.Marker
            ? new(@base, new(VaultSyncOperation.EditRules, vault, Body: description, Path: path),
                [new($"{vault}/{path}", PageDocument.Utf8.GetBytes(content.ReplaceLineEndings("\n")))])
            : throw new ArgumentException("Solo se editan las reglas y la configuración del vault.", nameof(path));

    /// <summary>Añade una excepción de lint a <c>vault.yaml</c> (UI-050).</summary>
    /// <returns><c>null</c> si hay que editar <c>vault.yaml</c> a mano.</returns>
    public static VaultSyncWrite? AcceptException(string vault, string @base, string marker, VaultLintException exception) =>
        LintExceptionText.Add(marker, exception) is { } content
            ? new(@base, new(VaultSyncOperation.AcceptLintException, vault, Body: exception.Reason, Path: exception.Path,
                Rule: exception.Rule), [new($"{vault}/{VaultFiles.Marker}", PageDocument.Utf8.GetBytes(content))])
            : null;

    /// <summary>Añade una imagen a <c>raw/assets/</c> en un commit propio (UI-047).</summary>
    public static VaultChangeSet Asset(string vault, string @base, string path, byte[] content) =>
        new(new(@base, new(VaultSyncOperation.AddAsset, vault, Path: path), [new($"{vault}/{path}", content)]),
            IsAssetPath(path) ? [] : [$"{Single(path)}: un recurso debe ir en raw/assets/ con carpetas y nombre en minúsculas, guiones y una extensión."]);

    /// <summary>Marca una página como revisada, en un commit sin cambios (FM-021, SYNC-043).</summary>
    public static VaultSyncWrite Review(string vault, string @base, string slug) =>
        new(@base, new(VaultSyncOperation.Review, vault, Page: slug), []);

    /// <param name="current">Commit con el que se distinguen páginas creadas y modificadas para el log.</param>
    public static VaultChangeSet Ingest(string repositoryPath, string vault, string current, string @base,
        string source, string? summary, IReadOnlyList<VaultChange> changes, string token, DateOnly date)
    {
        var errors = new List<string>();
        if (!PageNames.IsValid(source))
        {
            errors.Add($"source: la cite-key '{Single(source)}' no es válida.");
        }
        if (summary is not null && !IsLine(summary, MaxSummary))
        {
            errors.Add($"summary: el resumen debe ser una línea de 1 a {MaxSummary} caracteres.");
        }

        var files = Collect(repositoryPath, vault, current, changes, allowAssets: true, errors, out var created,
            out var modified, out var assets, out var documents);
        var key = PageNames.IsValid(source) ? source : Placeholder;
        var title = documents.Where(page => page.Document.Frontmatter.Type == PageType.Source &&
                page.Document.Frontmatter.Source is { } value &&
                PageNames.TrySplitReference(value, vault, out var target, out var slug) && target == vault && slug == key)
            .Select(page => page.Document.Frontmatter.Title).FirstOrDefault();
        var fields = new Dictionary<string, string>(StringComparer.Ordinal) { ["source"] = key };
        AddList(fields, "created", created);
        AddList(fields, "modified", modified);
        AddList(fields, "assets", assets);
        if (summary is not null && IsLine(summary, MaxSummary))
        {
            fields["summary"] = summary;
        }

        var commit = new VaultSyncCommit(VaultSyncOperation.Ingest, vault, Subject: title ?? key,
            Body: fields.GetValueOrDefault("summary"), Source: key, Actor: VaultSyncActor.Agent, Token: token);
        return new(Finish(vault, @base, commit, files, VaultLogOperation.Ingest, title ?? key, fields, date, errors),
            errors.AsReadOnly());
    }

    public static VaultChangeSet Query(string repositoryPath, string vault, string current, string @base,
        string question, IReadOnlyList<VaultChange> changes, string token, DateOnly date)
    {
        var errors = new List<string>();
        var validQuestion = IsLine(question, MaxQuestion);
        if (!validQuestion)
        {
            errors.Add($"question: la pregunta debe ser una línea de 1 a {MaxQuestion} caracteres.");
        }

        var files = Collect(repositoryPath, vault, current, changes, allowAssets: false, errors, out var created,
            out var modified, out _, out var documents);
        var answers = documents.Where(page => page.Document.Frontmatter.Type == PageType.Synthesis).ToArray();
        // El validador del candidato informa si no hay exactamente una respuesta (QRY-011).
        var answer = answers.Length == 1 ? answers[0] : default;
        var slug = answer.Slug ?? Placeholder;
        var title = answer.Document?.Frontmatter.Title;
        var fields = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["question"] = validQuestion ? question : Placeholder,
            ["answer"] = slug
        };
        AddList(fields, "created", created);
        AddList(fields, "modified", modified);

        var commit = new VaultSyncCommit(VaultSyncOperation.Query, vault, Subject: title ?? slug,
            Body: fields["question"], Page: slug, Actor: VaultSyncActor.Agent, Token: token);
        return new(Finish(vault, @base, commit, files, VaultLogOperation.Query, title ?? slug, fields, date, errors),
            errors.AsReadOnly(), answer.Slug);
    }

    /// <summary>Prepara <c>write_page</c> (§8.2.5): modifica la página con ese slug si existe en
    /// <paramref name="current"/> o la crea en <paramref name="folder"/>. No escribe entrada de log (IDX-017).</summary>
    /// <param name="at">Ruta ya decidida, al aprobar una propuesta: no se vuelve a calcular.</param>
    public static VaultChangeSet WritePage(string repositoryPath, string vault, string current, string @base,
        string content, string? slug, string? folder, string token, out string? path, bool owner = false,
        string? at = null)
    {
        var errors = new List<string>();
        path = at;
        var title = PageDocument.Parse("wiki/pagina.md", content, vault).Frontmatter.Title;
        if (slug is not null && !PageNames.IsValid(slug))
        {
            errors.Add($"slug: '{Single(slug)}' no es un slug válido.");
            slug = null;
        }
        var existing = slug is null || at is not null ? [] : new SourceGit(repositoryPath)
            .Text("ls-tree", "-r", "-z", "--name-only", current, "--", $"{vault}/wiki")
            .Split('\0', StringSplitOptions.RemoveEmptyEntries)
            .Where(file => file.EndsWith($"/{slug}.md", StringComparison.Ordinal))
            .Select(file => file[(vault.Length + 1)..]).ToArray();
        if (existing.Length > 1)
        {
            errors.Add($"slug: el slug '{slug}' es ambiguo en el vault.");
        }
        else if (existing.Length == 1)
        {
            if (folder is not null)
            {
                errors.Add("folder: solo se admite al crear una página; mover una página es rename_page.");
            }
            path = existing[0];
        }
        else if (at is null)
        {
            folder ??= "wiki";
            slug ??= title is null ? null : PageNames.DeriveSlug(title);
            if (!VaultPages.IsWikiFolder(folder))
            {
                errors.Add($"folder: '{Single(folder)}' no es una carpeta válida de wiki/.");
            }
            else if (slug is null || !PageNames.IsValid(slug))
            {
                errors.Add("slug: no se puede derivar un slug válido del título de la página.");
            }
            else
            {
                path = $"{folder}/{slug}.md";
            }
        }

        var target = path ?? $"wiki/{Placeholder}.md";
        var commit = new VaultSyncCommit(VaultSyncOperation.WritePage, vault,
            Page: path is null ? Placeholder : path[(path.LastIndexOf('/') + 1)..^3],
            Actor: owner ? VaultSyncActor.Owner : VaultSyncActor.Agent,
            Token: owner ? null : token);
        return new(new(@base, commit, [new($"{vault}/{target}", Canonical(target, content, vault, errors))], []),
            errors.AsReadOnly());
    }

    /// <summary>Bytes de la página con el frontmatter canónico (FM-022), en UTF-8 sin BOM y con LF (VAULT-003), igual
    /// que el editor web. Si el frontmatter no es válido, deja el texto sin tocar para que el validador del candidato
    /// informe de sus errores. Un texto que no se puede codificar en UTF-8 es un error, como en la web.</summary>
    private static byte[] Canonical(string path, string content, string vault, List<string> errors)
    {
        try
        {
            var bytes = PageDocument.Utf8.GetBytes(content);
            var document = PageDocument.Parse(path, content, vault);
            return document.Diagnostics.Count == 0 ? document.Serialize() : bytes;
        }
        catch (EncoderFallbackException)
        {
            errors.Add("content: el contenido debe poder codificarse en UTF-8.");
            return Encoding.UTF8.GetBytes(content);
        }
    }

    private static List<VaultSyncEdit> Collect(string repositoryPath, string vault, string current,
        IReadOnlyList<VaultChange> changes, bool allowAssets, List<string> errors, out List<string> created,
        out List<string> modified, out List<string> assets, out List<(string Slug, PageDocument Document)> documents)
    {
        created = [];
        modified = [];
        assets = [];
        documents = [];
        var edits = new List<VaultSyncEdit>();
        if (changes.Count == 0)
        {
            errors.Add("changes: el conjunto de cambios no puede estar vacío.");
            return edits;
        }

        var files = new VaultGitFiles(repositoryPath, new SourceGit(repositoryPath));
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var slugs = new HashSet<string>(StringComparer.Ordinal);
        foreach (var change in changes)
        {
            var path = change.Path ?? "";
            if (!seen.Add(path))
            {
                errors.Add($"{Single(path)}: la ruta está repetida en el conjunto.");
                continue;
            }

            var full = $"{vault}/{path}";
            var content = change.Content;
            if (change.Action == VaultChangeAction.WritePage)
            {
                var separator = path.LastIndexOf('/');
                var slug = separator < 0 || !path.EndsWith(".md", StringComparison.Ordinal) ? null : path[(separator + 1)..^3];
                if (slug is null || !VaultPages.IsWikiFolder(path[..separator]) || !PageNames.IsValid(slug))
                {
                    errors.Add($"{Single(path)}: una página debe estar en wiki/ con la forma wiki/…/<slug>.md.");
                    continue;
                }
                if (!slugs.Add(slug))
                {
                    errors.Add($"{path}: el slug '{slug}' está repetido en el conjunto.");
                    continue;
                }

                (files.Read(current, full) is null ? created : modified).Add(slug);
                try
                {
                    var document = PageDocument.Parse(path, PageDocument.Utf8.GetString(change.Content), vault);
                    documents.Add((slug, document));
                    if (document.Diagnostics.Count == 0)
                    {
                        content = document.Serialize();
                    }
                }
                catch (DecoderFallbackException)
                {
                    // El validador del candidato informa de la codificación con su ruta.
                }
            }
            else if (!allowAssets)
            {
                errors.Add($"{Single(path)}: archive_answer solo admite cambios write_page.");
                continue;
            }
            else if (!IsAssetPath(path))
            {
                errors.Add($"{Single(path)}: un recurso debe ir en raw/assets/ con carpetas y nombre en minúsculas, guiones y una extensión.");
                continue;
            }
            else if (files.Read(current, full) is not null)
            {
                errors.Add($"{path}: el recurso ya existe; un ingest solo añade ficheros nuevos a raw/assets/.");
                continue;
            }
            else
            {
                assets.Add(path["raw/assets/".Length..]);
            }

            edits.Add(new(full, content));
        }

        return edits;
    }

    private static VaultSyncWrite Finish(string vault, string @base, VaultSyncCommit commit, List<VaultSyncEdit> files,
        VaultLogOperation operation, string title, Dictionary<string, string> fields, DateOnly date, List<string> errors)
    {
        if (!IsLine(title, int.MaxValue))
        {
            errors.Add("title: el título de la página no cabe en una línea del log.");
            title = Placeholder;
            commit = commit with { Subject = Placeholder };
        }
        if (!VaultLog.IsValidEntry(operation, title, fields))
        {
            errors.Add("log: los datos de la operación no forman una entrada válida de log.md.");
            title = Placeholder;
            fields = operation == VaultLogOperation.Ingest
                ? new(StringComparer.Ordinal) { ["source"] = Placeholder }
                : new(StringComparer.Ordinal) { ["question"] = Placeholder, ["answer"] = Placeholder };
            commit = commit with { Subject = Placeholder };
        }

        return new(@base, commit, files, [new(vault, date, operation, title, fields)]);
    }

    private static bool IsAssetPath(string path)
    {
        if (!path.StartsWith("raw/assets/", StringComparison.Ordinal))
        {
            return false;
        }
        var parts = path["raw/assets/".Length..].Split('/');
        var name = parts[^1];
        var dot = name.LastIndexOf('.');
        return dot > 0 && parts.Take(parts.Length - 1).All(part => PageNames.IsValid(part)) &&
            PageNames.IsValid(name[..dot]) && PageNames.IsValid(name[(dot + 1)..]);
    }

    private static void AddList(Dictionary<string, string> fields, string name, List<string> values)
    {
        if (values.Count > 0)
        {
            fields[name] = string.Join(", ", values);
        }
    }

    private static bool IsLine(string? value, int max) => !string.IsNullOrWhiteSpace(value) && value.Length <= max &&
        !value.Any(character => char.IsControl(character));

    private static string Single(string? value) => VaultFiles.SingleLine(value ?? "");
}
