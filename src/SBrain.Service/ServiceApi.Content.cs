using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.StaticFiles;
using SBrain.Vault;

namespace SBrain.Service;

/// <summary>Rutas de lectura de contenido, registro de fuentes, escritura de páginas, ficheros y prompts (§8.1).
/// Todas las lecturas se anclan al commit derivado de cada repositorio, nunca al árbol de trabajo.</summary>
internal static partial class ServiceApi
{
    private static readonly FileExtensionContentTypeProvider MimeTypes = new();

    private static void MapContent(RouteGroupBuilder routes, string contractVersion)
    {
        Describe<VaultsResponse>(routes.MapPost("/ops/list_vaults",
            (ServiceContent content) =>
            {
                // Solo se conocen los vaults de repositorios con un commit derivado válido; un nombre duplicado
                // (DEP-002) se lista como no disponible para no elegir uno de ellos en silencio.
                var snapshot = content.Read();
                var vaults = snapshot.Vaults.Select(target =>
                {
                    if (snapshot.Find(target.Vault.Name) is null)
                    {
                        return new VaultSummary(target.Vault.Name, target.Vault.Config.Title, target.Vault.Config.Language,
                            false, "El nombre del vault está duplicado en la instalación.", target.Commit, null, null);
                    }
                    var catalog = snapshot.Catalogs[target.Vault.Name];
                    return new VaultSummary(target.Vault.Name, target.Vault.Config.Title, target.Vault.Config.Language, true,
                        null, target.Commit, snapshot.Catalog(target).Pages.Count,
                        catalog.Sources.Count(source => catalog.Find(source.CiteKey) is not null &&
                            snapshot.SummaryOf(target.Vault.Name, source.CiteKey) is null));
                }).ToArray();
                return Results.Ok(new VaultsResponse(contractVersion, vaults));
            }), "list_vaults");

        Describe<PageResponse>(routes.MapPost("/ops/read_page",
            (PageRequest request, ServiceContent content, InstallationOptions options, ApiResponses responses) =>
            {
                if (request.Offset < 0 || request.MaxChars is < 1 || request.MaxChars > options.ResponseChars)
                {
                    return ApiErrors.Result("invalid-arguments", "offset o max_chars no son válidos.");
                }
                var snapshot = content.Read();
                if (Select(snapshot, request.Vault) is not { } target)
                {
                    return MissingVault(snapshot.Count(request.Vault));
                }
                if (snapshot.Catalog(target).Find(request.Slug) is not { } page)
                {
                    return ApiErrors.Result("not-found", "No existe una página con ese slug en el vault.");
                }
                var document = PageDocument.Parse(page.Path, page.Markdown, target.Vault.Name);
                var valid = document.Diagnostics.Count == 0;
                var text = valid ? page.Body : page.Markdown;
                var history = VaultPageHistory.Read(target.Vault, page.Path, target.Commit);
                var dates = history.Dates;
                var frontmatter = valid ? Frontmatter(page.Frontmatter) : null;
                var errors = valid ? null : document.Diagnostics
                    .Select(item => new FrontmatterError(item.Field, item.Code, item.Message, item.Line)).ToArray();
                return Fit(responses, request.MaxChars ?? options.ResponseChars, size =>
                {
                    var (part, total, next) = Slice(text, request.Offset, size);
                    return new PageResponse(target.Vault.Name, page.Slug, page.Path, target.Commit, frontmatter, errors,
                        part, request.Offset, total, next, dates.Created, dates.Updated,
                        history.Attribution.IsReviewed);
                });
            }), "read_page", StatusCodes.Status400BadRequest, StatusCodes.Status404NotFound,
            StatusCodes.Status503ServiceUnavailable);

        Describe<LinksResponse>(routes.MapPost("/ops/get_links", (PageRequest request, ServiceContent content) =>
            {
                var snapshot = content.Read();
                if (Select(snapshot, request.Vault) is not { } target)
                {
                    return MissingVault(snapshot.Count(request.Vault));
                }
                if (snapshot.Catalog(target).Find(request.Slug) is not { } page || snapshot.Graph is not { } graph)
                {
                    return ApiErrors.Result("not-found", "No existe una página con ese slug en el vault.");
                }
                var outgoing = graph.References.Where(item => item.From.Vault == target.Vault.Name && item.From.Path == page.Path)
                    .Select(item => new OutgoingLink(Kind(item.Kind), Target(item, target.Vault.Name), item.Section,
                        item.State == ReferenceState.Resolved)).ToArray();
                var incoming = graph.References.Where(item => item.TargetVault == target.Vault.Name &&
                        item.TargetPath == page.Path && item.State == ReferenceState.Resolved &&
                        item.Kind is ReferenceKind.Wikilink or ReferenceKind.BasedOn)
                    .Select(item => new IncomingLink(item.From.Vault, item.From.Slug, Kind(item.Kind))).Distinct()
                    .OrderBy(item => item.Vault, StringComparer.Ordinal).ThenBy(item => item.Slug, StringComparer.Ordinal)
                    .ThenBy(item => item.Kind, StringComparer.Ordinal).ToArray();
                return Results.Ok(new LinksResponse(outgoing, incoming, target.Commit));
            }), "get_links", StatusCodes.Status404NotFound, StatusCodes.Status503ServiceUnavailable);

        Describe<LogResponse>(routes.MapPost("/ops/get_log",
            (LogRequest request, ServiceContent content, ApiCursor cursor, ApiResponses responses) =>
            {
                var snapshot = content.Read();
                if (Select(snapshot, request.Vault) is not { } target)
                {
                    return MissingVault(snapshot.Count(request.Vault));
                }
                var filters = (request with { Cursor = null }, target.Commit);
                if (cursor.Read("get_log", filters, request.Cursor) is not { } offset || request.Limit is < 1 or > 200 ||
                    request.Since > request.Until || request.Operations?.Any(operation =>
                        operation is not ("ingest" or "query" or "register" or "retire" or "rename" or "delete")) == true)
                {
                    return ApiErrors.Result("invalid-arguments", "Los filtros o la paginación no son válidos.");
                }
                var repository = new VaultRepository(target.Vault.RepositoryPath);
                var log = repository.ReadLog(target.Vault, target.Commit);
                var valid = log.Log.Entries.Where(VaultLog.IsValidEntry).ToArray();
                var found = valid.Where(entry => (request.Since is null || entry.Date >= request.Since) &&
                        (request.Until is null || entry.Date <= request.Until) &&
                        Matches(request.Operations, entry.Operation))
                    .OrderByDescending(entry => entry.LineNumber).Skip(offset).Take(request.Limit + 1).ToArray();
                var entries = found.Select(entry => new LogEntry(entry.Date.ToString("yyyy-MM-dd"), entry.Operation,
                    entry.Title, entry.Fields.ToDictionary(pair => pair.Key, pair => VaultLog.IsListField(pair.Key)
                        ? (object)pair.Value.Split(", ") : pair.Value, StringComparer.Ordinal),
                    repository.FindLogEntryCommit(target.Vault, log, entry))).ToArray();
                return responses.Page(entries.Length, request.Limit, size => new LogResponse(entries.Take(size).ToArray(),
                    log.Log.Entries.Count - valid.Length,
                    entries.Length > size ? cursor.Write("get_log", filters, checked(offset + size)) : null));
            }), "get_log", StatusCodes.Status400BadRequest, StatusCodes.Status404NotFound,
            StatusCodes.Status503ServiceUnavailable);

        Describe<SourcesResponse>(routes.MapPost("/ops/list_sources",
            (SourcesRequest request, ServiceContent content, ApiCursor cursor, ApiResponses responses) =>
            {
                var snapshot = content.Read();
                var names = request.Vaults is { Count: > 0 } ? request.Vaults.Distinct(StringComparer.Ordinal).ToArray()
                    : snapshot.Vaults.Select(item => item.Vault.Name).Distinct(StringComparer.Ordinal).ToArray();
                foreach (var name in names)
                {
                    if (Select(snapshot, name) is null)
                    {
                        return MissingVault(snapshot.Count(name));
                    }
                }
                var filters = (request with { Cursor = null }, snapshot.Key);
                if (cursor.Read("list_sources", filters, request.Cursor) is not { } offset || request.Limit is < 1 or > 200)
                {
                    return ApiErrors.Result("invalid-arguments", "Los filtros o la paginación no son válidos.");
                }
                var found = SourceListing.Ordered(snapshot, names, request.Pending)
                    .Skip(offset).Take(request.Limit + 1).ToArray();
                var sources = found.Select(item =>
                {
                    var text = content.TextInfo(snapshot.Find(item.Source.Vault)!, item.Source);
                    return new SourceItem(item.Source.Vault, item.Source.CiteKey, item.Source.Path, item.Source.Extension,
                        item.Source.Size, item.Source.RegisteredAt, item.Source.IngestNote, text.HasText, text.NoTextReason,
                        text.Pages, item.Page);
                }).ToArray();
                return responses.Page(sources.Length, request.Limit, size => new SourcesResponse(sources.Take(size).ToArray(),
                    sources.Length > size ? cursor.Write("list_sources", filters, checked(offset + size)) : null));
            }), "list_sources", StatusCodes.Status400BadRequest, StatusCodes.Status404NotFound,
            StatusCodes.Status503ServiceUnavailable);

        Describe<SourceTextResponse>(routes.MapPost("/ops/read_source_text",
            (SourceTextRequest request, ServiceContent content, InstallationOptions options, ApiResponses responses) =>
            {
                var pages = request.FromPage is not null || request.ToPage is not null;
                if (pages && (request.Offset is not null || request.MaxChars is not null) || request.FromPage is < 1 ||
                    request.ToPage < (request.FromPage ?? 1) || request.Offset is < 0 || request.MaxChars is < 1 ||
                    request.MaxChars > options.ResponseChars)
                {
                    return ApiErrors.Result("invalid-arguments", "Use un rango de páginas o de caracteres válido, no ambos.");
                }
                var snapshot = content.Read();
                if (Select(snapshot, request.Vault) is not { } target)
                {
                    return MissingVault(snapshot.Count(request.Vault));
                }
                if (snapshot.Catalogs[target.Vault.Name].Find(request.CiteKey) is null)
                {
                    return ApiErrors.Result("not-found", "No existe una fuente con esa clave de cita en el vault.");
                }
                SourceTextResult text;
                try
                {
                    text = SourceRepository.OpenForInspection(target.Vault.RepositoryPath, options.RawFileBytes)
                        .ReadText(target.Vault, request.CiteKey, target.Commit);
                }
                catch (IOException error)
                {
                    return SourceError(error);
                }
                if (!text.HasText)
                {
                    return ApiErrors.Result("no-text", "La fuente no tiene texto.", new { reason = text.NoTextReason });
                }
                if (pages)
                {
                    if (text.TotalPages is not { } total)
                    {
                        return ApiErrors.Result("invalid-arguments", "La fuente no tiene páginas; use offset y max_chars.");
                    }
                    var from = request.FromPage ?? 1;
                    if (from > total)
                    {
                        return ApiErrors.Result("invalid-arguments", "La página inicial no existe en la fuente.");
                    }
                    for (var to = Math.Min(request.ToPage ?? total, total); to >= from; to--)
                    {
                        var part = text.ByPages(from, to);
                        var response = new SourceTextResponse(part.Parts, text.TotalCharacters, text.TotalPages, null,
                            part.NextPage);
                        if (responses.Fits(response))
                        {
                            return Results.Ok(response);
                        }
                    }
                    return ApiResponses.TooLarge();
                }
                return Fit(responses, request.MaxChars ?? options.ResponseChars, size =>
                {
                    var part = text.ByCharacters(request.Offset ?? 0, size);
                    return new SourceTextResponse(part.Parts, text.TotalCharacters, text.TotalPages, part.NextOffset, null);
                });
            }), "read_source_text", StatusCodes.Status400BadRequest, StatusCodes.Status404NotFound,
            StatusCodes.Status422UnprocessableEntity, StatusCodes.Status503ServiceUnavailable);

        Describe<SourceFileResponse>(routes.MapPost("/ops/get_source_file", (SourceFileRequest request,
                HttpContext context, ServiceContent content, VaultInstallation installation, InstallationOptions options,
                ServiceTransfers transfers) =>
            {
                if ((request.CiteKey is null) == (request.Path is null))
                {
                    return ApiErrors.Result("invalid-arguments", "Indique cite_key o path, pero no ambos.");
                }
                var snapshot = content.Read();
                if (Select(snapshot, request.Vault) is not { } target)
                {
                    return MissingVault(snapshot.Count(request.Vault));
                }
                var repository = SourceRepository.OpenForInspection(target.Vault.RepositoryPath, options.RawFileBytes);
                string path;
                long size;
                string sha256;
                Func<Stream> open;
                if (request.CiteKey is { } key)
                {
                    if (snapshot.Catalogs[target.Vault.Name].Find(key) is not { } source)
                    {
                        return ApiErrors.Result("not-found", "No existe una fuente con esa clave de cita en el vault.");
                    }
                    (path, size, sha256) = (source.Path, source.Size, source.Sha256);
                    open = () => repository.OpenOriginal(target.Vault, key, target.Commit);
                }
                else
                {
                    path = request.Path!;
                    open = () => repository.OpenRawFile(target.Vault, path, target.Commit);
                    try
                    {
                        using var stream = open();
                        size = stream.Length;
                        sha256 = Convert.ToHexStringLower(SHA256.HashData(stream));
                    }
                    catch (ArgumentException)
                    {
                        return ApiErrors.Result("invalid-arguments", "path debe identificar un fichero de raw/.");
                    }
                    catch (IOException error)
                    {
                        return SourceError(error);
                    }
                }
                var mime = MimeTypes.TryGetContentType(path, out var type) ? type : "application/octet-stream";
                var id = transfers.Offer(Token(context), Path.GetFileName(path), mime,
                    // La descarga dura una hora y el clon de un repositorio retirado no se borra (REPO-012).
                    () => installation.Repositories.Any(item => item.Root == target.Vault.RepositoryPath) ? open()
                        : throw new IOException("El repositorio de la fuente ya no está en la instalación."));
                return Results.Ok(new SourceFileResponse(target.Vault.Name, request.CiteKey, path, size, mime, sha256, id,
                    target.Commit, options.SourceInlineBytes));
            }), "get_source_file", StatusCodes.Status400BadRequest, StatusCodes.Status404NotFound,
            StatusCodes.Status422UnprocessableEntity, StatusCodes.Status503ServiceUnavailable);

        routes.MapPost("/uploads", async (HttpContext context, ServiceTransfers transfers, InstallationOptions options,
                CancellationToken cancellationToken) =>
            {
                // Se admite bajo la reserva: es temporal, y repetir un request_id ya confirmado la necesita (MCP-018).
                if (context.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } limit)
                {
                    limit.MaxRequestBodySize = options.RawFileBytes + 1;
                }
                if (context.Request.ContentLength > options.RawFileBytes)
                {
                    return ApiResponses.TooLarge();
                }
                return await transfers.UploadAsync(Token(context), context.Request.Body, options.RawFileBytes,
                        cancellationToken) is { } receipt
                    ? Results.Ok(receipt)
                    : ApiErrors.Result("too-large", "El fichero supera el límite de la instalación.");
            }).WithName("upload").Accepts<Stream>("application/octet-stream").Produces<UploadReceipt>()
            .Produces<ApiErrorResponse>(StatusCodes.Status401Unauthorized)
            .Produces<ApiErrorResponse>(StatusCodes.Status413PayloadTooLarge);

        routes.MapGet("/files/{id}", (string id, HttpContext context, ServiceTransfers transfers) =>
            {
                if (transfers.Find(id, Token(context)) is not { } download)
                {
                    return ApiErrors.Result("not-found", "La descarga no existe o ha caducado.");
                }
                try
                {
                    return Results.Stream(download.Open(), download.MimeType, download.Name);
                }
                catch (IOException error)
                {
                    return SourceError(error);
                }
            }).WithName("download").Produces<Stream>(StatusCodes.Status200OK, "application/octet-stream")
            .Produces<ApiErrorResponse>(StatusCodes.Status401Unauthorized)
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound);

        Describe<OperationResponse>(routes.MapPost("/ops/register_source", async (RegisterRequest request,
                HttpContext context, VaultInstallation installation, InstallationOptions options,
                ServiceTransfers transfers, CancellationToken cancellationToken) =>
            {
                if ((request.UploadId is null) == (request.ContentText is null) || !ValidRequestId(request.RequestId) ||
                    !SourceIntake.ArgumentsValid(request.OriginalName, request.Note))
                {
                    return ApiErrors.Result("invalid-arguments",
                        "Indique upload_id o content_text, original_name, una nota de hasta 2000 caracteres y un request_id válido.");
                }
                if (request.ContentText is { } inline && !SourceIntake.InlineFits(inline, options))
                {
                    return ApiErrors.Result("too-large", "content_text supera el límite de la instalación.");
                }
                var candidates = SourceIntake.Candidates(installation, request.Vault);
                if (candidates.Length != 1)
                {
                    return MissingVault(candidates.Length);
                }
                var (repository, vault) = candidates[0];
                if (repository.Writer is not { } writer)
                {
                    return ApiErrors.Result("vault-unavailable", "El repositorio del vault todavía no está disponible.");
                }
                var token = Token(context);
                using var upload = request.UploadId is { } uploadId ? transfers.Take(uploadId, token) : null;
                if (request.UploadId is not null && upload is null)
                {
                    return ApiErrors.Result("invalid-arguments", "La subida no existe, ya se usó o ha caducado.");
                }
                await using var stream = upload?.Open() ?? new MemoryStream(Encoding.UTF8.GetBytes(request.ContentText!));
                var key = request.RequestId is null ? null
                    : new VaultSyncRequest(RequestKey("register_source", token, request.RequestId));
                var lint = installation.Lint.Status;
                SourceRegistrationResult result;
                try
                {
                    result = await installation.RegisterSourceAsync(repository.Id, vault,
                        new SourceRegistration(request.OriginalName, stream, request.Folder, request.Name, request.Note, token),
                        key, options.RawFileBytes, cancellationToken);
                }
                catch (ArgumentException error)
                {
                    return ApiErrors.Result("invalid-arguments", error.Message);
                }
                if (result is { ProposalId: { } proposal, Source: { } proposed })
                {
                    return Results.Ok(OperationResponse.Proposed(proposal) with
                    {
                        CiteKey = proposed.CiteKey, Path = proposed.Path, Size = proposed.Size, Sha256 = proposed.Sha256
                    });
                }
                if (result.Commit is not { } commit || result.Source is not { } source)
                {
                    return result.Errors.Any(error => error.Code == "too-large")
                        ? ApiErrors.Result("too-large", "El fichero supera el límite de la instalación.", result.Errors)
                        : ApiErrors.Result("validation-failed", "La fuente no se ha registrado; no se ha escrito nada.",
                            result.Errors.Select(error => new { error.Path, error.Code, error.Message, error.ExistingCiteKey }));
                }
                return Results.Ok(new OperationResponse("committed", commit, commit,
                    await PublishedAsync(writer, commit, cancellationToken), null, null, null)
                {
                    Findings = await NewFindingsAsync(installation, repository, lint, commit),
                    CiteKey = source.CiteKey, Path = source.Path, Size = source.Size, Sha256 = source.Sha256
                });
            }), "register_source", StatusCodes.Status400BadRequest, StatusCodes.Status404NotFound,
            StatusCodes.Status503ServiceUnavailable, StatusCodes.Status507InsufficientStorage);

        Describe<OperationResponse>(routes.MapPost("/ops/write_page", (WritePageRequest request, HttpContext context,
                VaultInstallation installation, CancellationToken cancellationToken) =>
            SubmitAsync("write_page", new(VaultWritePolicies.WritePage, request.Vault, request.Base, Token(context))
                {
                    Content = request.Content, Slug = request.Slug, Folder = request.Folder, Propose = request.Propose
                }, null, request.RequestId, context, installation, cancellationToken, (payload, response) => payload?.Split('\n') is [var slug, var path]
                    ? response with { Slug = slug, Path = path } : response)),
            "write_page", StatusCodes.Status400BadRequest, StatusCodes.Status404NotFound,
            StatusCodes.Status503ServiceUnavailable, StatusCodes.Status507InsufficientStorage);

        Describe<PromptResponse>(routes.MapPost("/prompts/ingest", (IngestPromptRequest request, ServiceContent content) =>
            {
                var snapshot = content.Read();
                if (Select(snapshot, request.Vault) is not { } target)
                {
                    return MissingVault(snapshot.Count(request.Vault));
                }
                var spanish = target.Vault.Config.Language == "es";
                var vault = target.Vault.Name;
                var text = spanish
                    ? $"Antes de nada, obtén las instrucciones del vault `{vault}` con `get_instructions` y síguelas. " +
                      (request.Source is { } source
                          ? $"Después, ingiere la fuente `{source}` del vault `{vault}` siguiendo el flujo de ingest de esas instrucciones."
                          : $"Después, consulta las fuentes pendientes con `list_sources` (`vaults: [\"{vault}\"]`, `pending: true`), " +
                            "elige con el propietario cuál ingerir y sigue el flujo de ingest de esas instrucciones.")
                    : $"First, get the instructions of vault `{vault}` with `get_instructions` and follow them. " +
                      (request.Source is { } source2
                          ? $"Then ingest source `{source2}` of vault `{vault}` following the ingest workflow in those instructions."
                          : $"Then list the pending sources with `list_sources` (`vaults: [\"{vault}\"]`, `pending: true`), " +
                            "choose one with the owner and follow the ingest workflow in those instructions.");
                return Results.Ok(new PromptResponse(spanish ? "Ingerir una fuente" : "Ingest a source", text));
            }), "prompt_ingest", StatusCodes.Status404NotFound);

        Describe<PromptResponse>(routes.MapPost("/prompts/query", (QueryPromptRequest request, ServiceContent content) =>
            {
                if (request.Question.Trim().Length == 0)
                {
                    return ApiErrors.Result("invalid-arguments", "La pregunta no puede estar vacía.");
                }
                var snapshot = content.Read();
                VaultRevision? target = null;
                if (request.Vault is { } name && (target = Select(snapshot, name)) is null)
                {
                    return MissingVault(snapshot.Count(name));
                }
                var question = request.Question.Trim();
                string Spanish(string scope) =>
                    $"Antes de nada, obtén con `get_instructions` las instrucciones de {scope} y síguelas. Después, " +
                    $"responde a esta pregunta siguiendo el flujo de query de esas instrucciones, con citas, y no archives " +
                    $"la respuesta salvo que el propietario lo pida:\n\n{question}";
                string English(string scope) =>
                    $"First, get the instructions of {scope} with `get_instructions` and follow them. Then answer this " +
                    $"question following the query workflow in those instructions, with citations, and do not archive the " +
                    $"answer unless the owner asks for it:\n\n{question}";
                var text = target is null
                    ? Spanish("cada vault que consultes (`list_vaults`)") + "\n\n---\n\n" +
                      English("each vault you consult (`list_vaults`)")
                    : target.Vault.Config.Language == "es"
                        ? Spanish($"el vault `{target.Vault.Name}`")
                        : English($"vault `{target.Vault.Name}`");
                return Results.Ok(new PromptResponse(target?.Vault.Config.Language == "es" ? "Consultar la wiki"
                    : target is null ? "Consultar la wiki / Query the wiki" : "Query the wiki", text));
            }), "prompt_query", StatusCodes.Status400BadRequest, StatusCodes.Status404NotFound);
    }

    private static VaultRevision? Select(ContentSnapshot snapshot, string name) => snapshot.Find(name);

    /// <summary>Reduce el fragmento hasta que la respuesta completa cabe en el límite de MCP-014.</summary>
    private static IResult Fit<T>(ApiResponses responses, int size, Func<int, T> build)
    {
        for (var attempt = 0; size >= 1 && attempt < 64; attempt++, size = size * 9 / 10)
        {
            var response = build(size);
            if (responses.Fits(response))
            {
                return Results.Ok(response);
            }
        }
        return ApiResponses.TooLarge();
    }

    /// <summary>Corta por caracteres Unicode completos, como el texto de las fuentes (ING-016).</summary>
    private static (string Text, int Total, int? Next) Slice(string text, int offset, int max)
    {
        var builder = new StringBuilder();
        var index = 0;
        foreach (var rune in text.EnumerateRunes())
        {
            if (index >= offset && index < offset + max)
            {
                builder.Append(rune);
            }
            index++;
        }
        return (builder.ToString(), index, offset + max < index ? offset + max : null);
    }

    private static FrontmatterView Frontmatter(PageFrontmatter value) => new(value.Type, value.Title, value.Summary,
        value.Language, value.Source, value.Engine, value.Sources, value.BasedOn, value.Tags, value.ExtraYaml);

    private static string Kind(ReferenceKind kind) => kind switch
    {
        ReferenceKind.Wikilink => "link",
        ReferenceKind.Embed => "embed",
        ReferenceKind.Citation => "citation",
        ReferenceKind.BasedOn => "based_on",
        _ => "source"
    };

    private static string Target(VaultReference reference, string vault) => reference.Kind == ReferenceKind.Embed
        ? "raw/assets/" + reference.Target
        : reference.TargetVault == vault ? reference.Target : $"{reference.TargetVault}:{reference.Target}";

    private static IResult SourceError(IOException error) => error.Message.Contains("LFS", StringComparison.Ordinal)
        ? ApiErrors.Result("lfs-object-unavailable", "No se puede obtener el objeto Git LFS del fichero.")
        : error.Message.Contains("no existe", StringComparison.Ordinal)
            ? ApiErrors.Result("not-found", "El fichero no existe en la versión leída.")
            : ApiErrors.Result("vault-unavailable", "No se pudo leer el fichero del repositorio.");

    private sealed record VaultSummary(string Name, string? Title, string? Language, bool Available, string? Error,
        string? Version, int? Pages, int? PendingSources);
    private sealed record VaultsResponse(string ContractVersion, IReadOnlyList<VaultSummary> Vaults);
    private sealed record PageRequest(string Vault, string Slug, int Offset = 0, int? MaxChars = null);
    private sealed record FrontmatterView(PageType? Type, string? Title, string? Summary, string? Lang, string? Source,
        string? Engine, IReadOnlyList<string>? Sources, IReadOnlyList<string>? BasedOn, IReadOnlyList<string>? Tags,
        string? Extra);
    private sealed record FrontmatterError(string Field, string Code, string Message, int? Line);
    private sealed record PageResponse(string Vault, string Slug, string Path, string Version, FrontmatterView? Frontmatter,
        IReadOnlyList<FrontmatterError>? FrontmatterErrors, string Body, int Offset, int TotalChars, int? NextOffset,
        string Created, string Updated, bool Reviewed);
    private sealed record OutgoingLink(string Kind, string Target, string? Section, bool Resolved);
    private sealed record IncomingLink(string Vault, string Slug, string Kind);
    private sealed record LinksResponse(IReadOnlyList<OutgoingLink> Outgoing, IReadOnlyList<IncomingLink> Incoming,
        string Version);
    private sealed record LogRequest(string Vault, DateOnly? Since = null, DateOnly? Until = null,
        IReadOnlyCollection<string>? Operations = null, int Limit = 20, string? Cursor = null);
    private sealed record LogEntry(string Date, string Operation, string Title, IReadOnlyDictionary<string, object> Fields,
        string Commit);
    private sealed record LogResponse(IReadOnlyList<LogEntry> Entries, int Invalid, string? NextCursor);
    private sealed record SourcesRequest(IReadOnlyCollection<string>? Vaults = null, bool Pending = false, int Limit = 50,
        string? Cursor = null);
    private sealed record SourceItem(string Vault, string CiteKey, string Path, string Extension, long Size,
        DateTimeOffset RegisteredAt, string? Note, bool HasText, string? NoTextReason, int? Pages, string? SourcePage);
    private sealed record SourcesResponse(IReadOnlyList<SourceItem> Sources, string? NextCursor);
    private sealed record SourceTextRequest(string Vault, string CiteKey, int? FromPage = null, int? ToPage = null,
        int? Offset = null, int? MaxChars = null);
    private sealed record SourceTextResponse(IReadOnlyList<SourceTextPart> Parts, int TotalChars, int? TotalPages,
        int? NextOffset, int? NextPage);
    private sealed record SourceFileRequest(string Vault, string? CiteKey = null, string? Path = null);
    private sealed record SourceFileResponse(string Vault, string? CiteKey, string Path, long Size, string MimeType,
        string Sha256, string DownloadId, string Version, long InlineLimit);
    private sealed record RegisterRequest(string Vault, string OriginalName, string? UploadId = null,
        string? ContentText = null, string? Folder = null, string? Name = null, string? Note = null,
        string? RequestId = null);
    private sealed record WritePageRequest(string Vault, string Base, string Content, string? Slug = null,
        string? Folder = null, string? RequestId = null, bool Propose = false);
    private sealed record IngestPromptRequest(string Vault, string? Source = null);
    private sealed record QueryPromptRequest(string Question, string? Vault = null);
    private sealed record PromptResponse(string Description, string Text);
}
