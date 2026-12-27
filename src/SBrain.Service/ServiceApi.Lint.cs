using System.Security.Cryptography;
using System.Text;
using SBrain.Vault;

namespace SBrain.Service;

/// <summary>Consulta de hallazgos y lint semántico (§8.2.6).</summary>
internal static partial class ServiceApi
{
    private const int MaxReportedFindings = 200;

    private static void MapLint(RouteGroupBuilder routes)
    {
        Describe<LintFindingsResponse>(routes.MapPost("/ops/get_lint_findings",
            (LintFindingsRequest request, VaultInstallation installation, ApiCursor cursor, ApiResponses responses) =>
            {
                if (request.Kind is not (null or LintFinding.Deterministic or LintFinding.Semantic) ||
                    request.Severities?.Any(severity => severity is not ("error" or "warning" or "info")) == true ||
                    request.States?.Any(state => state is not (SemanticLintState.Open or SemanticLintState.Resolved or
                        SemanticLintState.Discarded)) == true ||
                    request.Limit is < 1 or > 200)
                {
                    return ApiErrors.Result("invalid-arguments", "Los filtros o la paginación no son válidos.");
                }
                var snapshot = installation.Lint.Status.Snapshot;
                if (snapshot is null && request.Kind != LintFinding.Semantic)
                {
                    return ApiErrors.Result("vault-unavailable", "Aún no hay resultados de lint disponibles.");
                }
                var vaults = installation.ReadVaults();
                if (request.Vaults?.Any(name => vaults.All(target => target.Vault.Name != name)) == true)
                {
                    return ApiErrors.Result("vault-not-found", "No hay un vault disponible con uno de los nombres solicitados.");
                }
                var selected = LintListing.Filter([.. snapshot?.Findings ?? [], .. installation.Semantic.List(vaults)],
                    new(request.Vaults, request.Rules, request.Kind, request.Severities, request.Pages, request.States,
                        request.IncludeAccepted, request.IncludeOutdated)).ToArray();
                // La lista cambia con el lint, con los estados y con el contenido: el cursor vale mientras sea la misma.
                var version = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(
                    string.Join('\n', selected.Select(finding => $"{finding.Id} {finding.State} {finding.Outdated}")))));
                var filters = (request with { Cursor = null }, version, snapshot?.ComputedAt);
                if (cursor.Read("get_lint_findings", filters, request.Cursor) is not { } offset)
                {
                    return ApiErrors.Result("invalid-arguments", "El cursor no es válido para esta lectura de lint.");
                }
                var page = selected.Skip(offset).Take(request.Limit + 1).ToArray();
                return responses.Page(page.Length, request.Limit, size => new LintFindingsResponse(page.Take(size).ToArray(),
                    page.Length > size ? cursor.Write("get_lint_findings", filters, checked(offset + size)) : null));
            }), "get_lint_findings", StatusCodes.Status400BadRequest, StatusCodes.Status404NotFound,
            StatusCodes.Status503ServiceUnavailable);

        Describe<LintScopeResponse>(routes.MapPost("/ops/get_semantic_lint_scope",
            (LintScopeRequest request, VaultInstallation installation, ServiceContent content, ApiCursor cursor,
                ApiResponses responses) =>
            {
                var snapshot = content.Read();
                if (Select(snapshot, request.Vault) is not { } target)
                {
                    return MissingVault(snapshot.Count(request.Vault));
                }
                var scope = installation.Semantic.Scope(target, snapshot.Graph!);
                var filters = (request with { Cursor = null }, snapshot.Key, scope.SinceCommit);
                if (request.Limit is < 1 or > 200 || cursor.Read("get_semantic_lint_scope", filters, request.Cursor) is not { } offset)
                {
                    return ApiErrors.Result("invalid-arguments", "La paginación no es válida para este alcance.");
                }
                var page = scope.Pages.Skip(offset).Take(request.Limit + 1).ToArray();
                return responses.Page(page.Length, request.Limit, size => new LintScopeResponse(scope.Commit, scope.SinceCommit,
                    scope.FullVault, page.Take(size).ToArray(),
                    page.Length > size ? cursor.Write("get_semantic_lint_scope", filters, checked(offset + size)) : null));
            }), "get_semantic_lint_scope", StatusCodes.Status400BadRequest, StatusCodes.Status404NotFound,
            StatusCodes.Status503ServiceUnavailable);

        Describe<SemanticReportResult>(routes.MapPost("/ops/report_lint_findings",
            (ReportLintRequest request, VaultInstallation installation, ServiceContent content) =>
            {
                if (request.Findings.Count is < 1 or > MaxReportedFindings)
                {
                    return ApiErrors.Result("invalid-arguments", $"Envíe de 1 a {MaxReportedFindings} hallazgos por llamada.");
                }
                // Las anotaciones de nulabilidad no alcanzan a los elementos de una lista.
                if (request.Findings.Any(item => item is null || item.Pages.Contains(null!) || item.Evidence.Contains(null!) ||
                    item.Sources?.Contains(null!) == true))
                {
                    return ApiErrors.Result("invalid-arguments", "Las listas de findings no admiten elementos nulos.");
                }
                var snapshot = content.Read();
                if (Select(snapshot, request.Vault) is not { } target)
                {
                    return MissingVault(snapshot.Count(request.Vault));
                }
                if (installation.StorageProblem() is { } problem)
                {
                    return ApiErrors.Result("storage-full", problem);
                }
                var repository = installation.Repositories.First(item => item.Root == target.Vault.RepositoryPath);
                return installation.Semantic.Report(repository.Id, target, request.Commit,
                    request.Findings.Select(item => new SemanticFindingReport(item.Rule, item.Pages, item.Message,
                        item.Evidence.Select(evidence => new LintEvidence(evidence.Ref, evidence.Text, evidence.Locator)).ToArray(),
                        item.Sources, item.Suggestion, item.Severity)).ToArray(), snapshot.Vaults) is { } result
                    ? Results.Ok(result) : UnknownCommit();
            }), "report_lint_findings", StatusCodes.Status400BadRequest, StatusCodes.Status404NotFound,
            StatusCodes.Status503ServiceUnavailable, StatusCodes.Status507InsufficientStorage);

        Describe<CloseLintResponse>(routes.MapPost("/ops/close_semantic_lint",
            (CloseLintRequest request, VaultInstallation installation, ServiceContent content) =>
            {
                if (request.Scope is not (SemanticLintScopes.Default or SemanticLintScopes.Vault or SemanticLintScopes.Custom))
                {
                    return ApiErrors.Result("invalid-arguments", "scope debe ser default, vault o custom.");
                }
                var snapshot = content.Read();
                if (Select(snapshot, request.Vault) is not { } target)
                {
                    return MissingVault(snapshot.Count(request.Vault));
                }
                if (installation.StorageProblem() is { } problem)
                {
                    return ApiErrors.Result("storage-full", problem);
                }
                return installation.Semantic.Close(target.Vault, request.Commit, request.Scope) is { } updated
                    ? Results.Ok(new CloseLintResponse(updated)) : UnknownCommit();
            }), "close_semantic_lint", StatusCodes.Status400BadRequest, StatusCodes.Status404NotFound,
            StatusCodes.Status503ServiceUnavailable, StatusCodes.Status507InsufficientStorage);

        Describe<LintFinding>(routes.MapPost("/ops/resolve_lint_finding",
            (ResolveLintRequest request, VaultInstallation installation) =>
            {
                if (installation.Lint.Status.Snapshot?.Findings.Any(finding => finding.Id == request.Id) == true)
                {
                    return ApiErrors.Result("not-allowed",
                        "Un hallazgo determinista se cierra al corregirlo; aceptarlo como excepción le corresponde al propietario.");
                }
                var vaults = installation.ReadVaults();
                if (installation.Semantic.Find(request.Id, vaults) is not { } finding)
                {
                    return ApiErrors.Result("not-found", "No existe un hallazgo con ese identificador.");
                }
                // Repetir la llamada no es otro cambio de estado (la herramienta es idempotente).
                if (finding.State == SemanticLintState.Resolved)
                {
                    return Results.Ok(finding);
                }
                if (installation.StorageProblem() is { } problem)
                {
                    return ApiErrors.Result("storage-full", problem);
                }
                return installation.Semantic.SetState(request.Id, SemanticLintState.Resolved, vaults, SemanticLintState.Open) is { } resolved
                    ? Results.Ok(resolved)
                    : ApiErrors.Result("not-allowed", "Solo se puede resolver un hallazgo abierto.");
            }), "resolve_lint_finding", StatusCodes.Status403Forbidden, StatusCodes.Status404NotFound,
            StatusCodes.Status507InsufficientStorage);

        Describe<PromptResponse>(routes.MapPost("/prompts/lint", (LintPromptRequest request, ServiceContent content) =>
            {
                var snapshot = content.Read();
                if (Select(snapshot, request.Vault) is not { } target)
                {
                    return MissingVault(snapshot.Count(request.Vault));
                }
                var spanish = target.Vault.Config.Language == "es";
                var vault = target.Vault.Name;
                var requested = request.Scope?.Trim();
                var scope = requested switch
                {
                    null or "" or SemanticLintScopes.Default => spanish
                        ? "el alcance por defecto (`get_semantic_lint_scope`)" : "the default scope (`get_semantic_lint_scope`)",
                    SemanticLintScopes.Vault => spanish ? "el vault entero" : "the whole vault",
                    _ => spanish ? $"solo estas páginas o carpetas: {requested}" : $"only these pages or folders: {requested}"
                };
                var close = requested switch
                {
                    null or "" or SemanticLintScopes.Default => SemanticLintScopes.Default,
                    SemanticLintScopes.Vault => SemanticLintScopes.Vault,
                    _ => SemanticLintScopes.Custom
                };
                var text = spanish
                    ? $"Antes de nada, obtén las instrucciones del vault `{vault}` con `get_instructions` y síguelas. Después, " +
                      $"ejecuta el lint semántico de esas instrucciones en el vault `{vault}` con {scope} y, al terminar, ciérralo " +
                      $"con `close_semantic_lint` (`scope: \"{close}\"`)."
                    : $"First, get the instructions of vault `{vault}` with `get_instructions` and follow them. Then run the " +
                      $"semantic lint in those instructions on vault `{vault}` with {scope} and, when you finish, close it with " +
                      $"`close_semantic_lint` (`scope: \"{close}\"`).";
                return Results.Ok(new PromptResponse(spanish ? "Lint semántico" : "Semantic lint", text));
            }), "prompt_lint", StatusCodes.Status404NotFound);

        static IResult UnknownCommit() =>
            ApiErrors.Result("invalid-arguments", "commit no identifica una versión conocida del vault.");
    }

    /// <summary>Hallazgos deterministas que ha traído una escritura en sus ficheros (MCP-021). El lint va aparte del commit: se
    /// le da un momento y, si no llega a evaluarlo, la respuesta va sin ellos.</summary>
    /// <param name="before">Resultado del lint anterior a la escritura; sin él no se sabe cuáles son nuevos.</param>
    private static async Task<IReadOnlyList<LintFinding>?> NewFindingsAsync(VaultInstallation installation,
        RepositoryRuntime repository, LintRunResult before, string commit)
    {
        if (before is not { Snapshot: { } prior, Error: null })
        {
            return null;
        }
        if (await installation.Lint.EvaluatedAsync(repository.Id, commit) is not { } current)
        {
            return null;
        }
        var known = prior.Findings.Select(finding => finding.Id).ToHashSet(StringComparer.Ordinal);
        var written = new SourceGit(repository.Root).Text("diff-tree", "-r", "--no-commit-id", "--name-only", "-z", commit)
            .Split('\0', StringSplitOptions.RemoveEmptyEntries).ToHashSet(StringComparer.Ordinal);
        return current.Findings.Where(finding => finding.IsCurrent && !known.Contains(finding.Id) &&
                written.Contains($"{finding.Vault}/{finding.Path}"))
            .Take(MaxWriteFindings).ToArray();
    }

    /// <summary>Tope de hallazgos en la respuesta de una escritura; el resto se consulta con <c>get_lint_findings</c>.</summary>
    private const int MaxWriteFindings = 20;

    private sealed record LintScopeRequest(string Vault, int Limit = 50, string? Cursor = null);
    private sealed record LintScopeResponse(string Commit, string? SinceCommit, bool FullVault,
        IReadOnlyList<SemanticScopePage> Pages, string? NextCursor);
    private sealed record EvidenceRequest(string Ref, string Text, string? Locator = null);
    // severity no está en el contrato MCP: se admite para poder rechazar solo el hallazgo que la contradice (LINT-002).
    private sealed record ReportedFinding(string Rule, IReadOnlyList<string> Pages, string Message,
        IReadOnlyList<EvidenceRequest> Evidence, IReadOnlyList<string>? Sources = null, string? Suggestion = null,
        string? Severity = null);
    private sealed record ReportLintRequest(string Vault, string Commit, IReadOnlyList<ReportedFinding> Findings);
    private sealed record CloseLintRequest(string Vault, string Commit, string Scope);
    private sealed record CloseLintResponse(bool ReferenceUpdated);
    private sealed record ResolveLintRequest(string Id);
    private sealed record LintPromptRequest(string Vault, string? Scope = null);
}
