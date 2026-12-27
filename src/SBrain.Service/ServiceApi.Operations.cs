using SBrain.Vault;

namespace SBrain.Service;

/// <summary>Renombrar, borrar y retirar para los agentes (§8.2.5). Borrar y retirar van en dos pasos (MCP-032).</summary>
internal static partial class ServiceApi
{
    private static void MapOperations(RouteGroupBuilder routes)
    {
        int[] errors =
        [
            StatusCodes.Status400BadRequest, StatusCodes.Status404NotFound, StatusCodes.Status503ServiceUnavailable,
            StatusCodes.Status507InsufficientStorage
        ];
        Describe<OperationResponse>(routes.MapPost("/ops/rename_page", async (RenamePageRequest request, HttpContext context,
                VaultInstallation installation, CancellationToken cancellationToken) =>
            {
                if (request.NewSlug is null && request.NewFolder is null)
                {
                    return ApiErrors.Result("invalid-arguments", "Indica new_slug, new_folder o los dos.");
                }
                var operation = new VaultOperationRequest(VaultWritePolicies.RenamePage, request.Vault, request.Base, Token(context))
                {
                    Slug = request.Slug, NewSlug = request.NewSlug, NewFolder = request.NewFolder, Propose = request.Propose
                };
                if (await FindAsync("rename_page", operation, request.RequestId, installation, cancellationToken) is { Error: { } error })
                {
                    return error;
                }
                return await SubmitAsync("rename_page", operation, null, request.RequestId, context, installation,
                    cancellationToken, (payload, response) => payload?.Split('\n') is [var path, var rewritten]
                        ? response with
                        {
                            Path = path,
                            Rewritten = response.Outcome == "conflict" ? null
                                : rewritten.Split(',', StringSplitOptions.RemoveEmptyEntries)
                        } : response);
            }), "rename_page", errors);

        Describe<OperationResponse>(routes.MapPost("/ops/delete_page", (DeletePageRequest request, HttpContext context,
                VaultInstallation installation, ServiceConfirmations confirmations, CancellationToken cancellationToken) =>
            ConfirmAsync("delete_page", new(VaultWritePolicies.DeletePage, request.Vault, request.Base, Token(context))
                {
                    Slug = request.Slug, Propose = request.Propose
                }, request.ConfirmationToken, request.RequestId, context, installation, confirmations, cancellationToken)),
            "delete_page", [.. errors, StatusCodes.Status409Conflict]);

        Describe<OperationResponse>(routes.MapPost("/ops/retire_source", (RetireSourceRequest request, HttpContext context,
                VaultInstallation installation, ServiceConfirmations confirmations, CancellationToken cancellationToken) =>
            ConfirmAsync("retire_source", new(VaultWritePolicies.RetireSource, request.Vault, request.Base, Token(context))
                {
                    Path = request.Path, Propose = request.Propose
                }, request.ConfirmationToken, request.RequestId, context, installation, confirmations, cancellationToken)),
            "retire_source", [.. errors, StatusCodes.Status409Conflict]);
    }

    /// <summary>Sin token, enseña el impacto y no cambia nada; con él, ejecuta la operación (MCP-032). El escritor vuelve a
    /// comparar las referencias entrantes en su turno, así que no pueden cambiar entre la comprobación y el commit.</summary>
    private static async Task<IResult> ConfirmAsync(string tool, VaultOperationRequest operation, string? confirmation,
        string? requestId, HttpContext context, VaultInstallation installation, ServiceConfirmations confirmations,
        CancellationToken cancellationToken)
    {
        var (error, impact, replay) = await FindAsync(tool, operation, requestId, installation, cancellationToken);
        if (error is not null)
        {
            return error;
        }
        var target = new ConfirmedOperation(operation.Token, tool, operation.Vault, operation.Slug ?? operation.Path!, operation.Base);
        IReadOnlyList<VaultIncomingReference>? references = null;
        if (!replay && confirmation is null)
        {
            var (token, expires) = confirmations.Issue(target, impact!.References);
            return Results.Ok(new OperationResponse(null, null, null, null, null, null, null)
            {
                Impact = new(impact.Path, impact.Title, impact.References.Select(item =>
                    new ImpactReference(item.Ref(operation.Vault), Kind(item.Kind))).Distinct().ToArray()),
                ConfirmationToken = token, ExpiresAt = expires
            });
        }
        if (!replay && (references = confirmations.Take(confirmation!, target)) is null)
        {
            return InvalidConfirmation();
        }
        return await SubmitAsync(tool, operation, null, requestId, context, installation, cancellationToken, expected: references);
    }

    /// <summary>Busca lo que cambia la operación. Un reintento con un resultado guardado no lo necesita: puede que ya no
    /// exista precisamente porque la primera llamada se confirmó.</summary>
    private static async Task<(IResult? Error, VaultImpact? Impact, bool Replay)> FindAsync(string tool,
        VaultOperationRequest operation, string? requestId, VaultInstallation installation, CancellationToken cancellationToken)
    {
        if (!ValidRequestId(requestId) || operation.Base is not { Length: 40 or 64 } || !operation.Base.All(char.IsAsciiHexDigitLower))
        {
            return (ApiErrors.Result("invalid-arguments",
                "La operación necesita una versión base y un request_id, si lo lleva, de 1 a 64 caracteres."), null, false);
        }
        var vaults = installation.ReadVaults();
        if (vaults.Count(item => item.Vault.Name == operation.Vault) is not 1 and var count)
        {
            return (MissingVault(count), null, false);
        }
        var root = vaults.Single(item => item.Vault.Name == operation.Vault).Vault.RepositoryPath;
        if (requestId is not null && installation.Repositories.FirstOrDefault(item => item.Root == root) is { } repository &&
            await installation.HasResultAsync(repository.Id, new(RequestKey(tool, operation.Token, requestId)), cancellationToken))
        {
            return (null, null, true);
        }
        if (installation.UnreadableRepositories() is { Count: > 0 } unreadable)
        {
            return (ApiErrors.Result("vault-unavailable",
                $"No se conocen todas las referencias entrantes: faltan los repositorios {string.Join(", ", unreadable)}. Repite la llamada más tarde."),
                null, false);
        }
        var raw = operation.Operation == VaultWritePolicies.RetireSource;
        var impact = raw ? VaultContentOperations.Raw(vaults, operation.Vault, operation.Path!)
            : VaultContentOperations.Page(vaults, operation.Vault, operation.Slug!);
        if (raw && impact is not null && VaultContentOperations.RetireProblem(impact) is { } problem)
        {
            return (ApiErrors.Result("validation-failed", "Este fichero no se puede retirar.", new[] { problem }), null, false);
        }
        return impact is not null ? (null, impact, false) : (ApiErrors.Result("not-found", raw
            ? "No existe ese fichero de raw/ en el vault." : "No existe una única página con ese slug en el vault."), null, false);
    }

    private static IResult InvalidConfirmation() => ApiErrors.Result("confirmation-invalid",
        "El token ha caducado, ya se ha usado, es de otra operación o las referencias entrantes han cambiado. Repite el primer paso.");

    private sealed record RenamePageRequest(string Vault, string Slug, string Base, string? NewSlug = null,
        string? NewFolder = null, string? RequestId = null, bool Propose = false);
    private sealed record DeletePageRequest(string Vault, string Base, string Slug, string? ConfirmationToken = null,
        string? RequestId = null, bool Propose = false);
    private sealed record RetireSourceRequest(string Vault, string Base, string Path, string? ConfirmationToken = null,
        string? RequestId = null, bool Propose = false);
    private sealed record OperationImpact(string Path, string? Title, IReadOnlyList<ImpactReference> ReferencedBy);
    private sealed record ImpactReference(string Ref, string Kind);
}
