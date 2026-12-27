using Phydelta.Ph4Blazor.Integrations.CodeEditor;
using SBrain.Vault;

namespace SBrain.Service;

/// <summary>Página que abre el editor: una existente, una nueva (modo creación) o un vault que no está disponible.</summary>
public enum PageOpenStatus { VaultMissing, Existing, New }

/// <param name="Base">Versión del vault con la que se abre el editor (UI-039): cada guardado la lleva.</param>
/// <param name="Markdown">Texto completo de la página existente; vacío si es nueva.</param>
/// <param name="Folder">Carpeta de <c>wiki/</c> de la página existente (o la propuesta si es nueva).</param>
internal sealed record PageOpen(PageOpenStatus Status, string Base, string Markdown, string Folder);

/// <param name="Creating">Si la página no existe y se crea al guardar, en <paramref name="Folder"/>.</param>
/// <param name="Base">Versión con la que se abrió el editor (UI-039).</param>
/// <param name="Description">Descripción opcional del cambio, de hasta 500 caracteres (UI-042).</param>
internal sealed record EditorRequest(string Vault, string Slug, bool Creating, string Folder, string Text, string Base,
    string? Description = null);

/// <summary>Resultado de validar sin guardar (UI-037).</summary>
/// <param name="Issues">Todos los errores y avisos, cada uno en su línea.</param>
/// <param name="Canonical">Texto canónico (FM-022) que se guardaría; <c>null</c> si hay errores.</param>
internal sealed record EditorValidation(IReadOnlyList<EditorIssue> Issues, string? Canonical)
{
    public bool Valid => Canonical is not null && Issues.All(issue => issue.Severity != EditorIssueSeverity.Error);
}

internal enum EditorSaveOutcome { Saved, Unchanged, Invalid, Stale, Failed }

/// <summary>Resultado de guardar. En <see cref="EditorSaveOutcome.Stale"/> lleva la versión actual para el choque
/// (UI-040): <paramref name="CurrentText"/> es <c>null</c> si la página se borró o se renombró.</summary>
internal sealed record EditorSaveResult(EditorSaveOutcome Outcome, IReadOnlyList<EditorIssue> Issues, string? Revision = null,
    string? CurrentText = null, string? CurrentBase = null, IReadOnlyList<string>? Errors = null, string? SavedText = null);

/// <summary>
/// Lo que el editor de la web necesita del núcleo (ALC-007, ALC-026, UI-032 a UI-042): validar, previsualizar y guardar
/// con las mismas rutas que MCP y la API (<see cref="VaultPages"/> y <see cref="VaultOperationChanges"/>), de modo que la
/// web no repite ninguna regla. No depende de componentes.
/// </summary>
internal sealed class PageEditing(ServiceContent content, VaultInstallation installation, IMermaidValidator? mermaid = null)
{
    /// <summary>Longitud máxima de la descripción del cambio (UI-042).</summary>
    public const int MaxDescription = 500;

    public PageOpen Open(string vault, string slug)
    {
        var snapshot = content.Read();
        if (snapshot.Find(vault) is not { } target)
        {
            return new(PageOpenStatus.VaultMissing, "", "", "wiki");
        }
        return snapshot.Catalog(target).Find(slug) is { } page
            ? new(PageOpenStatus.Existing, target.Commit, page.Markdown, page.Path[..page.Path.LastIndexOf('/')])
            : new(PageOpenStatus.New, target.Commit, "", "wiki");
    }

    /// <summary>Texto de la página en una versión de su historial (UI-025); <c>null</c> si no es una de ellas.</summary>
    public (string Text, DateTimeOffset Date)? OpenVersion(string vault, string slug, string commit)
    {
        var snapshot = content.Read();
        if (snapshot.Find(vault) is not { } target || snapshot.Catalog(target).Find(slug) is not { } page ||
            VaultPageHistory.List(target.Vault, page.Path, target.Commit).FirstOrDefault(item => item.Commit == commit) is not { } version ||
            VaultPageHistory.ReadText(target.Vault, version) is not { } text)
        {
            return null;
        }
        return (text, DateTimeOffset.Parse(version.Date, System.Globalization.CultureInfo.InvariantCulture));
    }

    /// <summary>Etiquetas, fuentes y páginas existentes para los selectores del formulario (UI-034). La página que se
    /// edita no se ofrece como <c>based_on</c> de sí misma.</summary>
    public EditorOptions Options(string vault, string slug)
    {
        var snapshot = content.Read();
        if (snapshot.Find(vault) is not { } target)
        {
            return EditorOptions.Empty;
        }
        string Value(string name, string key) => name == vault ? key : name + ":" + key;
        var tags = snapshot.Catalog(target).Pages.SelectMany(page => page.Frontmatter.Tags ?? [])
            .Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
        var sources = snapshot.Catalogs.OrderBy(pair => pair.Key == vault ? "" : pair.Key, StringComparer.Ordinal)
            .SelectMany(pair => pair.Value.Sources.OrderBy(source => source.CiteKey, StringComparer.Ordinal)
                .Select(source => Value(pair.Key, source.CiteKey)))
            .Select(value => new RefOption(value, value)).ToArray();
        var pages = snapshot.Vaults.OrderBy(item => item.Vault.Name == vault ? "" : item.Vault.Name, StringComparer.Ordinal)
            .SelectMany(item => snapshot.Catalog(item).Pages
                .Where(page => item.Vault.Name != vault || page.Slug != slug)
                .OrderBy(page => page.Slug, StringComparer.Ordinal)
                .Select(page => new RefOption(Value(item.Vault.Name, page.Slug),
                    (page.Frontmatter.Title ?? page.Slug) + " · " + Value(item.Vault.Name, page.Slug))))
            .ToArray();
        return new(tags, sources, pages);
    }

    /// <summary>Sugerencias de enlaces, imágenes y citas para lo que se está escribiendo (UI-035, UI-036).</summary>
    public IReadOnlyList<CodeCompletionItem> Suggest(string vault, string slug, string text, CodeCompletionContext context)
    {
        try
        {
            return ReferenceCompletion.Suggest(content.Read(), vault, slug, text, context);
        }
        catch (IOException)
        {
            // Si el repositorio no se puede leer se sigue escribiendo sin sugerencias; validar y guardar dan el motivo.
            return [];
        }
    }

    /// <summary>Valida el texto con la misma preparación que el guardado (ALC-026) y devuelve todos los problemas.</summary>
    public EditorValidation Validate(EditorRequest request)
    {
        var snapshot = content.Read();
        if (snapshot.Find(request.Vault) is not { } target)
        {
            return new([new(1, 1, "El vault no está disponible.", "vault_unavailable", EditorIssueSeverity.Error)], null);
        }
        var pages = snapshot.Pages(target, mermaid);
        PageWriteResult result;
        try
        {
            result = request.Creating
                ? pages.PrepareCreate(NewPagePlan.NormalizeFolder(request.Folder), request.Text, PageAuthor.Owner, request.Slug)
                : pages.PrepareUpdate(ExistingPath(snapshot, target, request.Slug), request.Text, PageAuthor.Owner);
        }
        catch (Exception error) when (error is IOException or InvalidOperationException)
        {
            return new([new(1, 1, error.Message, "validation_failed", EditorIssueSeverity.Error)], null);
        }
        var issues = EditorIssues.Map(request.Text, result.Diagnostics).ToList();
        if (DescriptionIssue(request.Description) is { } description)
        {
            issues.Add(description);
        }
        var canonical = result.Write is { } write && issues.All(issue => issue.Severity != EditorIssueSeverity.Error)
            ? PageDocument.Utf8.GetString(write.Utf8.Span) : null;
        return new(issues, canonical);
    }

    /// <summary>Vista previa del borrador (UI-033, DIAG-020) con el mismo render y contexto que la lectura.</summary>
    public RenderedPage Preview(EditorRequest request, IReadOnlySet<string> unavailable, Func<string, string> text)
    {
        var snapshot = content.Read();
        if (snapshot.Find(request.Vault) is not { } target)
        {
            return new([], []);
        }
        var path = request.Creating ? NewPagePlan.NormalizeFolder(request.Folder) + "/" + request.Slug + ".md"
            : ExistingPath(snapshot, target, request.Slug);
        var draft = snapshot.Pages(target).PreviewDraft(path, request.Text);
        return PageReading.RenderBody(snapshot, draft.Page, draft.References, unavailable, text);
    }

    /// <summary>
    /// Valida y guarda sobre la versión base (UI-037, UI-039). Si la validación falla no se guarda nada; si la página
    /// cambió desde la versión base no se sobrescribe y se devuelve la versión actual (UI-040).
    /// </summary>
    public async Task<EditorSaveResult> SaveAsync(EditorRequest request, CancellationToken cancellationToken)
    {
        var validation = Validate(request);
        if (!validation.Valid)
        {
            return new(EditorSaveOutcome.Invalid, validation.Issues);
        }
        try
        {
            var snapshot = content.Read();
            var target = snapshot.Find(request.Vault)!;
            var repository = installation.Repositories.FirstOrDefault(item =>
                item.ReadRevision()?.Vaults.Any(vault => vault.Vault.Name == target.Vault.Name) == true);
            if (repository?.Writer is not { } writer)
            {
                return new(EditorSaveOutcome.Failed, validation.Issues, Errors: ["El repositorio no está disponible."]);
            }
            var set = VaultOperationChanges.WritePage(repository.Root, target.Vault.Name, writer.Revision,
                CurrentBase(repository.Root, target.Vault.Name, request, writer.Revision),
                validation.Canonical!, request.Slug, request.Creating ? NewPagePlan.NormalizeFolder(request.Folder) : null,
                "owner", out _, owner: true);
            if (Description(request.Description) is { } description)
            {
                set = set with { Write = set.Write with { Commit = set.Write.Commit with { Body = description } } };
            }
            var result = await installation.WriteAsync(repository.Id, set, cancellationToken);
            switch (result.Outcome)
            {
                case VaultSyncWriteOutcome.Confirmed:
                    return new(EditorSaveOutcome.Saved, validation.Issues, result.Revision, SavedText: validation.Canonical);
                case VaultSyncWriteOutcome.Unchanged:
                    return new(EditorSaveOutcome.Unchanged, validation.Issues, result.Revision, SavedText: validation.Canonical);
                case VaultSyncWriteOutcome.Stale:
                    var refreshed = content.Read();
                    var current = refreshed.Find(target.Vault.Name);
                    return new(EditorSaveOutcome.Stale, validation.Issues,
                        CurrentText: current is null ? null : refreshed.Catalog(current).Find(request.Slug)?.Markdown,
                        CurrentBase: current?.Commit ?? result.Revision);
                case VaultSyncWriteOutcome.Invalid:
                    return new(EditorSaveOutcome.Failed, validation.Issues,
                        Errors: result.Errors ?? ["La escritura no fue válida."]);
                default:
                    return new(EditorSaveOutcome.Failed, validation.Issues,
                        Errors: ["La escritura del propietario no puede quedar en conflicto; revise el borrador."]);
            }
        }
        catch (Exception error) when (error is IOException or KeyNotFoundException or InvalidOperationException
            or ArgumentException)
        {
            return new(EditorSaveOutcome.Failed, validation.Issues, Errors: [error.Message]);
        }
    }

    /// <summary>Descripción normalizada para el cuerpo del mensaje del commit (SYNC-037, SYNC-038), o <c>null</c> si
    /// está vacía.</summary>
    internal static string? Description(string? description) =>
        string.IsNullOrWhiteSpace(description) ? null : description.ReplaceLineEndings("\n").Trim();

    private static EditorIssue? DescriptionIssue(string? description)
    {
        if (Description(description) is not { } text)
        {
            return null;
        }
        if (text.Length > MaxDescription)
        {
            return new(null, null, $"La descripción del cambio admite hasta {MaxDescription} caracteres.",
                "description_too_long", EditorIssueSeverity.Error, "description");
        }
        return text.Any(character => char.IsControl(character) && character is not ('\n' or '\t'))
            ? new(null, null, "La descripción del cambio contiene caracteres de control.", "description_invalid",
                EditorIssueSeverity.Error, "description")
            : null;
    }

    /// <summary>La revisión actual, si la página sigue igual que en la base: no hay choque que detectar, y así vale lo que el vault ha
    /// ganado después, como una imagen recién añadida (UI-047) o una fuente. Si ha cambiado, la base con la que se abrió.</summary>
    private static string CurrentBase(string root, string vault, EditorRequest request, string revision)
    {
        var git = new SourceGit(root);
        string Pages(string commit) => string.Join('\0', git.Text("ls-tree", "-r", "-z", commit, "--", $"{vault}/wiki").Split('\0')
            .Where(entry => entry.EndsWith($"/{request.Slug}.md", StringComparison.Ordinal)));
        try
        {
            return SearchRevision.IsCommit(request.Base) && request.Base != revision && Pages(request.Base) == Pages(revision) ? revision : request.Base;
        }
        catch (IOException)
        {
            return request.Base; // Una base que ya no está en el clon la resuelve la escritura.
        }
    }

    private static string ExistingPath(ContentSnapshot snapshot, VaultRevision target, string slug) =>
        snapshot.Catalog(target).Find(slug)?.Path ?? "wiki/" + slug + ".md";
}

/// <summary>Opción elegible de una referencia: el valor que se escribe en el frontmatter y su texto.</summary>
public sealed record RefOption(string Value, string Text);

/// <summary>Valores existentes entre los que el formulario deja elegir (UI-034): etiquetas ya usadas en el vault,
/// fuentes registradas y páginas, con el prefijo <c>vault:</c> las de otros vaults.</summary>
public sealed record EditorOptions(IReadOnlyList<string> Tags, IReadOnlyList<RefOption> Sources, IReadOnlyList<RefOption> Pages)
{
    public static readonly EditorOptions Empty = new([], [], []);
}
