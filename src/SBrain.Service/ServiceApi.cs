using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http.Json;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.OpenApi;
using Microsoft.Extensions.Options;
using SBrain.Vault;

namespace SBrain.Service;

internal static partial class ServiceApi
{
    internal static void Add(IServiceCollection services, string apiVersion)
    {
        services.Configure<JsonOptions>(options =>
        {
            options.SerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower;
            options.SerializerOptions.DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull;
            options.SerializerOptions.UnmappedMemberHandling = System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow;
            options.SerializerOptions.RespectNullableAnnotations = true;
            options.SerializerOptions.RespectRequiredConstructorParameters = true;
            options.SerializerOptions.Converters.Add(new System.Text.Json.Serialization.JsonStringEnumConverter<PageType>(
                JsonNamingPolicy.SnakeCaseLower, allowIntegerValues: false));
        });
        services.AddAuthentication()
            .AddScheme<AuthenticationSchemeOptions, AgentAuthentication>(AgentAuthentication.SchemeName, null);
        services.AddAuthorization();
        services.AddSingleton<ApiCursor>();
        services.AddSingleton<ApiResponses>();
        services.AddSingleton<ServiceTransfers>();
        services.AddSingleton<ServiceConfirmations>();
        services.AddSingleton<ServiceContent>();
        services.Configure<RouteHandlerOptions>(options => options.ThrowOnBadRequest = true);
        services.AddOpenApi(options =>
        {
            options.OpenApiVersion = OpenApiSpecVersion.OpenApi3_1;
            options.AddDocumentTransformer((document, _, _) =>
            {
                document.Info.Title = "API de S-Brain";
                document.Info.Version = apiVersion;
                document.Components ??= new();
                document.Components.SecuritySchemes ??= new Dictionary<string, IOpenApiSecurityScheme>();
                document.Components.SecuritySchemes.Add("bearer", new OpenApiSecurityScheme
                {
                    Type = SecuritySchemeType.Http, Scheme = "bearer"
                });
                foreach (var operation in document.Paths.Values.Where(path => path.Operations is not null)
                             .SelectMany(path => path.Operations!.Values))
                {
                    if (operation.OperationId is "status")
                    {
                        continue;
                    }
                    operation.Security = [new OpenApiSecurityRequirement
                    {
                        [new OpenApiSecuritySchemeReference("bearer", document)] = []
                    }];
                }
                return Task.CompletedTask;
            });
        });
    }

    internal static void Map(WebApplication app, string prefix, string apiVersion, string contractVersion)
    {
        app.UseExceptionHandler(errors => errors.Run(async context =>
        {
            var error = context.Features.Get<Microsoft.AspNetCore.Diagnostics.IExceptionHandlerFeature>()?.Error;
            var result = error switch
            {
                BadHttpRequestException { StatusCode: StatusCodes.Status413PayloadTooLarge } =>
                    ApiErrors.Result("too-large", "La petición supera el tamaño admitido."),
                BadHttpRequestException => ApiErrors.Result("invalid-arguments", "El cuerpo de la petición no cumple el esquema."),
                FileNotFoundException => ApiErrors.Result("not-found", "El contenido solicitado no está disponible."),
                StorageFullException => ApiErrors.Result("storage-full", error.Message),
                IOException => ApiErrors.Result("vault-unavailable", "No se pudo leer el contenido del repositorio."),
                _ => ApiErrors.Result("internal", "No se pudo completar la operación.")
            };
            await result.ExecuteAsync(context);
        }));
        var routes = app.MapGroup(prefix).RequireAuthorization(
            new AuthorizationPolicyBuilder(AgentAuthentication.SchemeName).RequireAuthenticatedUser().Build());
        routes.MapGet("/status", (VaultInstallation installation) =>
                new PublicStatus(ServiceVersion.System, apiVersion, contractVersion, installation.Ready))
            .AllowAnonymous().WithName("status").WithSummary("Versiones y disponibilidad del servicio");
        app.MapOpenApi(prefix + "/openapi.json").RequireAuthorization(
            new AuthorizationPolicyBuilder(AgentAuthentication.SchemeName).RequireAuthenticatedUser().Build());

        Describe<InstructionsResponse>(routes.MapPost("/ops/get_instructions",
                (VaultRequest request, VaultInstallation installation) =>
                {
                    var all = installation.ReadVaults();
                    var selected = all.Where(item => item.Vault.Name == request.Vault).Take(2).ToArray();
                    if (selected.Length != 1)
                    {
                        return MissingVault(selected.Length);
                    }
                    var (vault, commit) = selected[0];
                    var text = new VaultRepository(vault.RepositoryPath)
                        .ReadInstructions(vault, ServiceVersion.System, all.Select(item => item.Vault.Name), commit);
                    return Results.Ok(new InstructionsResponse(vault.Name, commit, text, ServiceVersion.System, commit, contractVersion));
                }), "get_instructions", StatusCodes.Status404NotFound, StatusCodes.Status413PayloadTooLarge,
                StatusCodes.Status503ServiceUnavailable);

        Describe<IndexResponse>(routes.MapPost("/ops/list_index",
                (IndexRequest request, VaultInstallation installation, ApiCursor cursor, ApiResponses responses) =>
                {
                    var selected = installation.ReadVaults().Where(item => item.Vault.Name == request.Vault).Take(2).ToArray();
                    if (selected.Length != 1)
                    {
                        return MissingVault(selected.Length);
                    }
                    var (vault, commit) = selected[0];
                    var root = request.Folder ?? "wiki";
                    var filters = (request with { Cursor = null }, commit);
                    var offset = cursor.Read("list_index", filters, request.Cursor);
                    if (offset is null || request.Limit is < 1 or > 200 || request.Depth < 0 || !VaultPages.IsWikiFolder(root))
                    {
                        return ApiErrors.Result("invalid-arguments", "La carpeta, profundidad o paginación no son válidas.");
                    }
                    var pages = new VaultRepository(vault.RepositoryPath).ReadIndex(vault, commit)
                        .Where(page => page.Path.StartsWith(root + "/", StringComparison.Ordinal))
                        .Where(page => request.Types is not { Count: > 0 } ||
                            page.Type is { } type && request.Types.Contains(type));
                    if (request.FoldersOnly)
                    {
                        var folders = pages.Select(page => page.Path[(root.Length + 1)..].Split('/', 2))
                            .Where(parts => parts.Length == 2).GroupBy(parts => parts[0], StringComparer.Ordinal)
                            .Select(group => new IndexFolder($"{root}/{group.Key}", group.Count()))
                            .Skip(offset.Value).Take(request.Limit + 1).ToArray();
                        return responses.Page(folders.Length, request.Limit,
                            size => new IndexResponse(commit, null, folders.Take(size).ToArray(), Next(size, folders.Length)));
                    }
                    var found = pages.Where(page => request.Depth is null ||
                        page.Path.AsSpan(root.Length + 1).Count('/') <= request.Depth)
                        .Skip(offset.Value).Take(request.Limit + 1).ToArray();
                    return responses.Page(found.Length, request.Limit,
                        size => new IndexResponse(commit, found.Take(size).ToArray(), null, Next(size, found.Length)));

                    string? Next(int size, int count) => count > size
                        ? cursor.Write("list_index", filters, checked(offset.Value + size)) : null;
                }), "list_index", StatusCodes.Status400BadRequest, StatusCodes.Status404NotFound,
                StatusCodes.Status503ServiceUnavailable);

        Describe<SearchResponse>(routes.MapPost("/ops/search",
                (SearchRequest request, VaultInstallation installation, ApiCursor cursor, ApiResponses responses) =>
                {
                    int? offset = null;
                    var filters = request with { Cursor = null };
                    var result = installation.Search(new(request.Query, request.Vaults, request.Types, request.Folder,
                        Limit: request.Limit), version => offset = cursor.Read("search", (filters, version), request.Cursor),
                        out var version);
                    if (result.Error is { } error)
                    {
                        return ApiErrors.Result(error.Code, error.Message,
                            error.Vaults?.OrderBy(pair => pair.Key, StringComparer.Ordinal)
                                .Select(pair => new { Vault = pair.Key, pair.Value.IndexedCommit }));
                    }
                    return responses.Page(result.Results.Count, request.Limit, size =>
                        new SearchResponse(result.Results.Take(size).ToArray(),
                            result.HasMore || size < result.Results.Count
                                ? cursor.Write("search", (filters, version), checked(offset!.Value + size)) : null));
                }), "search", StatusCodes.Status400BadRequest, StatusCodes.Status404NotFound, StatusCodes.Status503ServiceUnavailable);

        Describe<RunLintResponse>(routes.MapPost("/ops/run_lint", async (VaultRequest request,
                VaultInstallation installation, CancellationToken cancellationToken) =>
            {
                var repositories = installation.Repositories;
                var candidates = repositories.SelectMany(repository => repository.ReadRevision()?.Vaults
                        .Where(vault => vault.Vault.Name == request.Vault).Select(_ => repository.Id) ?? [])
                    .Take(2).ToArray();
                if (candidates.Length != 1)
                {
                    return MissingVault(candidates.Length);
                }
                var state = await installation.Lint.RequestAsync(cancellationToken);
                if (state.Error == VaultInstallation.StorageFull)
                {
                    return ApiErrors.Result("storage-full", state.Error);
                }
                if (state.Error is not null || state.Snapshot is null ||
                    !state.Snapshot.Commits.TryGetValue(candidates[0], out var commit))
                {
                    return ApiErrors.Result("vault-unavailable", "No se pudo completar el lint del vault.");
                }
                var findings = state.Snapshot.Findings.Where(finding => finding.Vault == request.Vault).ToArray();
                return Results.Ok(new RunLintResponse(commit,
                    findings.GroupBy(finding => finding.Severity).ToDictionary(group => group.Key, group => group.Count()),
                    findings.Where(finding => finding.Rule == "check-failed")
                        .Select(finding => finding.Details?.GetValueOrDefault("rule")).OfType<string>()
                        .Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray(),
                    state.Snapshot.ComputedAt));
            }), "run_lint", StatusCodes.Status404NotFound, StatusCodes.Status503ServiceUnavailable,
            StatusCodes.Status507InsufficientStorage);

        Describe<LintFindingsResponse>(routes.MapPost("/ops/get_lint_findings",
            (LintFindingsRequest request, VaultInstallation installation, ApiCursor cursor, ApiResponses responses) =>
            {
                if (request.Kind is not (null or "deterministic" or "semantic") ||
                    request.Severities?.Any(severity => severity is not ("error" or "warning" or "info")) == true ||
                    request.States?.Any(state => state is not ("open" or "resolved" or "discarded")) == true ||
                    request.Limit is < 1 or > 200)
                {
                    return ApiErrors.Result("invalid-arguments", "Los filtros o la paginación no son válidos.");
                }
                if (installation.Lint.Status.Snapshot is not { } snapshot)
                {
                    return ApiErrors.Result("vault-unavailable", "Aún no hay resultados de lint disponibles.");
                }
                var all = installation.ReadVaults();
                if (request.Vaults?.Any(name => all.All(target => target.Vault.Name != name)) == true)
                {
                    return ApiErrors.Result("vault-not-found", "No hay un vault disponible con uno de los nombres solicitados.");
                }
                var filters = (request with { Cursor = null }, snapshot.ComputedAt);
                if (cursor.Read("get_lint_findings", filters, request.Cursor) is not { } offset)
                {
                    return ApiErrors.Result("invalid-arguments", "El cursor no es válido para esta lectura de lint.");
                }
                var page = snapshot.Findings.Where(finding =>
                        request.Kind != "semantic" && request.States is not { Count: > 0 } &&
                        Matches(request.Vaults, finding.Vault) && Matches(request.Rules, finding.Rule) &&
                        Matches(request.Severities, finding.Severity) &&
                        (request.Pages is not { Count: > 0 } || finding.Path is { } path &&
                            path.StartsWith("wiki/", StringComparison.Ordinal) &&
                            request.Pages.Any(reference => reference == Path.GetFileNameWithoutExtension(path) ||
                                reference == $"{finding.Vault}:{Path.GetFileNameWithoutExtension(path)}")))
                    .Skip(offset).Take(request.Limit + 1).ToArray();
                return responses.Page(page.Length, request.Limit, size => new LintFindingsResponse(page.Take(size).ToArray(),
                    page.Length > size ? cursor.Write("get_lint_findings", filters, checked(offset + size)) : null));
            }), "get_lint_findings", StatusCodes.Status400BadRequest, StatusCodes.Status404NotFound,
            StatusCodes.Status503ServiceUnavailable);

        Describe<OperationResponse>(routes.MapPost("/ops/submit_ingest", (IngestRequest request,
                HttpContext context, VaultInstallation installation, CancellationToken cancellationToken) =>
            SubmitAsync("submit_ingest", new(VaultWritePolicies.Ingest, request.Vault, request.Base, Token(context))
                {
                    Source = request.Source, Summary = request.Summary, Propose = request.Propose
                }, request.Changes, request.RequestId, context, installation, cancellationToken)),
            "submit_ingest", StatusCodes.Status400BadRequest, StatusCodes.Status404NotFound,
            StatusCodes.Status503ServiceUnavailable, StatusCodes.Status507InsufficientStorage);

        Describe<OperationResponse>(routes.MapPost("/ops/archive_answer", (ArchiveRequest request,
                HttpContext context, VaultInstallation installation, CancellationToken cancellationToken) =>
            SubmitAsync("archive_answer", new(VaultWritePolicies.Archive, request.Vault, request.Base, Token(context))
                {
                    Question = request.Question, Propose = request.Propose
                }, request.Changes, request.RequestId, context, installation, cancellationToken,
                (answer, response) => response.Outcome == "conflict" ? response : response with { Answer = answer })),
            "archive_answer", StatusCodes.Status400BadRequest, StatusCodes.Status404NotFound,
            StatusCodes.Status503ServiceUnavailable, StatusCodes.Status507InsufficientStorage);

        MapContent(routes, contractVersion);
        MapProposals(routes);
        MapOperations(routes);
    }

    /// <summary>Envía un conjunto atómico por el escritor único del repositorio del vault (MCP-020, MCP-021). Con
    /// <c>request_id</c>, el servicio guarda el resultado en SQLite junto a la activación del commit y lo repite sin
    /// volver a escribir (MCP-018). Que la política exija propuesta no es un error (MCP-022).</summary>
    /// <param name="complete">Añade a la respuesta el dato propio de la herramienta.</param>
    /// <param name="expected">Referencias entrantes que se confirmaron, en un borrado o una retirada.</param>
    private static async Task<IResult> SubmitAsync(string tool, VaultOperationRequest operation,
        IReadOnlyList<ChangeRequest>? requested, string? requestId, HttpContext context, VaultInstallation installation,
        CancellationToken cancellationToken, Func<string?, OperationResponse, OperationResponse>? complete = null,
        IReadOnlyList<VaultIncomingReference>? expected = null)
    {
        var (vault, @base) = (operation.Vault, operation.Base);
        var candidates = installation.Repositories.SelectMany(repository => repository.ReadRevision()?.Vaults
                .Where(item => item.Vault.Name == vault).Select(_ => repository) ?? [])
            .Take(2).ToArray();
        if (candidates.Length != 1)
        {
            return MissingVault(candidates.Length);
        }
        if (!ValidRequestId(requestId))
        {
            return ApiErrors.Result("invalid-arguments", "request_id debe tener de 1 a 64 caracteres.");
        }
        var token = operation.Token;
        var transfers = context.RequestServices.GetRequiredService<ServiceTransfers>();
        var changes = new List<VaultChange>(requested?.Count ?? 0);
        foreach (var change in requested ?? [])
        {
            if (Decode(change, token, transfers) is not { } decoded)
            {
                return ApiErrors.Result("invalid-arguments",
                    $"El cambio de '{change.Path}' no tiene una acción conocida o exactamente un contenido válido.");
            }
            changes.Add(decoded);
        }
        if (requested is not null && changes.Count == 0 || @base is not { Length: 40 or 64 } ||
            !@base.All(char.IsAsciiHexDigitLower))
        {
            return ApiErrors.Result("invalid-arguments", "La operación necesita una versión base y al menos un cambio.");
        }
        var repository = candidates[0];
        if (repository.Writer is not { } writer)
        {
            return ApiErrors.Result("vault-unavailable", "El repositorio del vault todavía no está disponible.");
        }
        var result = await installation.SubmitAsync(repository.Id, operation with { Changes = changes },
            requestId is null ? null : new(RequestKey(tool, token, requestId)), cancellationToken, expected);
        var payload = result.Payload;
        complete ??= (_, response) => response;
        switch (result.Outcome)
        {
            case VaultSyncWriteOutcome.Confirmed:
                var committed = complete(payload, new OperationResponse("committed", result.Revision, result.Revision,
                    await PublishedAsync(writer, result.Revision, cancellationToken), null, null, null));
                // Lo que no se pudo reescribir en otro repositorio no se da por hecho.
                return Results.Ok(result.Incomplete is not { } incomplete ? committed : committed with
                {
                    Rewritten = committed.Rewritten?.Where(item => !incomplete.Contains(item.Split(':')[0]) || !item.Contains(':')).ToArray(),
                    Incomplete = incomplete
                });
            case VaultSyncWriteOutcome.Stale when expected is not null:
                return InvalidConfirmation();
            case VaultSyncWriteOutcome.Proposed:
                return Results.Ok(complete(payload, OperationResponse.Proposed(result.ProposalId!)));
            case VaultSyncWriteOutcome.Conflict:
                return Results.Ok(complete(payload, new OperationResponse("conflict", result.Revision, result.Revision,
                    false, result.ConflictId, result.Files?.Select(file => file.Path).ToArray(), null)));
            case VaultSyncWriteOutcome.Invalid:
                return ApiErrors.Result("validation-failed", "El conjunto no supera la validación; no se ha escrito nada.",
                    result.Errors);
            default:
                return ApiErrors.Result("validation-failed", "El conjunto no cambia el contenido del vault.");
        }
    }

    /// <summary>Se recalcula en cada respuesta, también al repetir un <c>request_id</c>: la publicación no espera al
    /// remoto (MCP-021).</summary>
    private static async Task<bool> PublishedAsync(VaultSynchronization writer, string revision,
        CancellationToken cancellationToken)
    {
        var status = await writer.GetStatusAsync(cancellationToken);
        return !status.Unpublished.Contains(revision, StringComparer.Ordinal);
    }

    private static bool ValidRequestId(string? requestId) => requestId is null or { Length: >= 1 and <= 64 };

    /// <summary>Clave de idempotencia por herramienta, token y <c>request_id</c> (MCP-018).</summary>
    internal static string RequestKey(string tool, string token, string requestId) =>
        Convert.ToHexStringLower(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes($"{tool}\n{token}\n{requestId}")));

    private static string Token(HttpContext context) =>
        context.User.FindFirst(System.Security.Claims.ClaimTypes.Name)?.Value ?? "agente";

    private static VaultChange? Decode(ChangeRequest change, string token, ServiceTransfers transfers)
    {
        var action = change.Action switch
        {
            "write_page" => VaultChangeAction.WritePage,
            "add_asset" => VaultChangeAction.AddAsset,
            _ => (VaultChangeAction?)null
        };
        var contents = (change.Content is null ? 0 : 1) + (change.ContentBase64 is null ? 0 : 1) +
            (change.UploadId is null ? 0 : 1);
        if (action is null || contents != 1 || change.UploadId is not null && action != VaultChangeAction.AddAsset)
        {
            return null;
        }
        if (change.Content is { } text)
        {
            return new(action.Value, change.Path, System.Text.Encoding.UTF8.GetBytes(text));
        }
        if (change.UploadId is { } id)
        {
            using var upload = transfers.Take(id, token);
            if (upload is null)
            {
                return null;
            }
            using var stream = upload.Open();
            var bytes = new byte[upload.Size];
            stream.ReadExactly(bytes);
            return new(action.Value, change.Path, bytes);
        }
        var buffer = new byte[(change.ContentBase64!.Length + 3) / 4 * 3];
        return Convert.TryFromBase64String(change.ContentBase64, buffer, out var written)
            ? new(action.Value, change.Path, buffer[..written]) : null;
    }

    private static bool Matches(IReadOnlyCollection<string>? values, string? value) =>
        values is not { Count: > 0 } || value is not null && values.Contains(value, StringComparer.Ordinal);

    private static void Describe<T>(RouteHandlerBuilder endpoint, string name, params int[] errors)
    {
        endpoint.WithName(name).Produces<T>().AddEndpointFilter(async (context, next) =>
        {
            var result = await next(context);
            return result is IValueHttpResult { Value: T value } &&
                result is IStatusCodeHttpResult { StatusCode: StatusCodes.Status200OK } &&
                !context.HttpContext.RequestServices.GetRequiredService<ApiResponses>().Fits(value)
                ? ApiResponses.TooLarge()
                : result;
        });
        foreach (var error in errors.Concat([StatusCodes.Status401Unauthorized, StatusCodes.Status413PayloadTooLarge]).Distinct())
        {
            endpoint.Produces<ApiErrorResponse>(error);
        }
    }

    private static IResult MissingVault(int count) => count == 0
        ? ApiErrors.Result("vault-not-found", "No hay un vault disponible con ese nombre.")
        : ApiErrors.Result("vault-unavailable", "Hay varios vaults con ese nombre.");

    private sealed record PublicStatus(string SystemVersion, string ApiVersion, string ContractVersion, bool Ready);
    private sealed record VaultRequest(string Vault);
    private sealed record InstructionsResponse(string Vault, string Version, string Text, string SystemVersion,
        string AgentsMdCommit, string ContractVersion);
    private sealed record IndexRequest(string Vault, string? Folder = null, int? Depth = null, bool FoldersOnly = false,
        IReadOnlyCollection<PageType>? Types = null, int Limit = 50, string? Cursor = null);
    private sealed record IndexFolder(string Path, int Pages);
    private sealed record IndexResponse(string Version, IReadOnlyList<VaultIndexPage>? Pages,
        IReadOnlyList<IndexFolder>? Folders, string? NextCursor);
    private sealed record SearchRequest(string Query, IReadOnlyCollection<string>? Vaults = null,
        IReadOnlyCollection<PageType>? Types = null, string? Folder = null, int Limit = 50, string? Cursor = null);
    private sealed record SearchResponse(IReadOnlyList<VaultSearchHit> Results, string? NextCursor);
    private sealed record RunLintResponse(string Commit, IReadOnlyDictionary<string, int> Counts,
        IReadOnlyList<string> Unchecked, DateTimeOffset CompletedAt);
    private sealed record LintFindingsRequest(IReadOnlyCollection<string>? Vaults = null,
        IReadOnlyCollection<string>? Rules = null, string? Kind = null, IReadOnlyCollection<string>? Severities = null,
        IReadOnlyCollection<string>? Pages = null, IReadOnlyCollection<string>? States = null,
        bool IncludeAccepted = false, bool IncludeOutdated = true, int Limit = 50, string? Cursor = null);
    private sealed record LintFindingsResponse(IReadOnlyList<LintFinding> Findings, string? NextCursor);
    private sealed record ChangeRequest(string Action, string Path, string? Content = null, string? ContentBase64 = null,
        string? UploadId = null);
    private sealed record IngestRequest(string Vault, string Base, string Source, IReadOnlyList<ChangeRequest> Changes,
        string? Summary = null, string? RequestId = null, bool Propose = false);
    private sealed record ArchiveRequest(string Vault, string Base, string Question, IReadOnlyList<ChangeRequest> Changes,
        string? RequestId = null, bool Propose = false);
    private sealed record OperationResponse(string? Outcome, string? Commit, string? Version, bool? Published,
        string? Conflict, IReadOnlyList<string>? ConflictFiles, string? Answer)
    {
        /// <summary>Guardada como propuesta: todavía no hay commit (MCP-021).</summary>
        internal static OperationResponse Proposed(string id) => new("proposed", null, null, null, null, null, null)
        {
            Proposal = id
        };

        public string? Proposal { get; init; }
        public string? Slug { get; init; }
        public string? Path { get; init; }
        public string? CiteKey { get; init; }
        public long? Size { get; init; }
        public string? Sha256 { get; init; }

        /// <summary>Páginas cuyos enlaces reescribió <c>rename_page</c>.</summary>
        public IReadOnlyList<string>? Rewritten { get; init; }

        /// <summary>Vaults de otros repositorios (o el repositorio, si no se conocen) donde no se pudo reescribir.</summary>
        public IReadOnlyList<string>? Incomplete { get; init; }

        /// <summary>Primer paso de <c>delete_page</c> o <c>retire_source</c> (MCP-032): sin <c>outcome</c>, porque no se ha
        /// hecho nada.</summary>
        public OperationImpact? Impact { get; init; }
        public string? ConfirmationToken { get; init; }
        public DateTimeOffset? ExpiresAt { get; init; }
    }
}

internal sealed class ApiResponses(InstallationOptions limits, IOptions<JsonOptions> json)
{
    internal bool Fits<T>(T value) => JsonSerializer.Serialize(value, json.Value.SerializerOptions).Length <= limits.ResponseChars;

    internal IResult Page<T>(int count, int limit, Func<int, T> build)
    {
        for (var size = Math.Min(count, limit); size >= Math.Min(count, 1); size--)
        {
            var response = build(size);
            if (Fits(response))
            {
                return Results.Ok(response);
            }
        }
        return TooLarge();
    }

    internal static IResult TooLarge() =>
        ApiErrors.Result("too-large", "La respuesta supera el límite configurado.");
}

internal sealed class ApiCursor(TimeProvider clock)
{
    private readonly byte[] _key = RandomNumberGenerator.GetBytes(32);

    internal int? Read<T>(string operation, T filters, string? cursor)
    {
        if (cursor is null)
        {
            return 0;
        }
        if (cursor.Length > 256)
        {
            return null;
        }
        try
        {
            var bytes = WebEncoders.Base64UrlDecode(cursor);
            if (bytes.Length != 44)
            {
                return null;
            }
            var offset = System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(bytes);
            var expires = System.Buffers.Binary.BinaryPrimitives.ReadInt64BigEndian(bytes.AsSpan(4));
            return offset >= 0 && expires > clock.GetUtcNow().ToUnixTimeSeconds() &&
                CryptographicOperations.FixedTimeEquals(bytes.AsSpan(12), Signature(operation, filters, offset, expires))
                ? offset : null;
        }
        catch (FormatException)
        {
            return null;
        }
    }

    internal string Write<T>(string operation, T filters, int offset)
    {
        Span<byte> bytes = stackalloc byte[44];
        var expires = clock.GetUtcNow().AddHours(1).ToUnixTimeSeconds();
        System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(bytes, offset);
        System.Buffers.Binary.BinaryPrimitives.WriteInt64BigEndian(bytes[4..], expires);
        Signature(operation, filters, offset, expires).CopyTo(bytes[12..]);
        return WebEncoders.Base64UrlEncode(bytes);
    }

    private byte[] Signature<T>(string operation, T filters, int offset, long expires) =>
        HMACSHA256.HashData(_key, JsonSerializer.SerializeToUtf8Bytes(new { operation, filters, offset, expires },
            new JsonSerializerOptions { IncludeFields = true }));
}
