using System.Text.Json;
using SBrain.Vault;

namespace SBrain.Service;

/// <summary>Propuestas para los agentes (MCP-031): consultarlas y proponer cambios de las reglas del vault. Aprobar y
/// rechazar son funciones del propietario y solo están en la web (MCP-037).</summary>
internal static partial class ServiceApi
{
    private static void MapProposals(RouteGroupBuilder routes)
    {
        Describe<ProposalsResponse>(routes.MapPost("/ops/list_proposals", (ProposalsRequest request,
                VaultInstallation installation, ApiCursor cursor, ApiResponses responses) =>
            {
                if (request.State is not (null or "pending" or "conflict" or "approved" or "rejected"))
                {
                    return ApiErrors.Result("invalid-arguments", "state no es un estado de propuesta.");
                }
                var all = installation.Proposals.List();
                // Un vault retirado conserva sus propuestas (PERM-025): se puede pedir aunque ya no exista.
                if (request.Vaults is { Count: > 0 } names)
                {
                    var known = installation.ReadVaults().Select(item => item.Vault.Name).Concat(all.Select(item => item.Vault))
                        .ToHashSet(StringComparer.Ordinal);
                    if (!names.All(known.Contains))
                    {
                        return MissingVault(0);
                    }
                }
                var filters = request with { Cursor = null };
                if (cursor.Read("list_proposals", filters, request.Cursor) is not { } offset || request.Limit is < 1 or > 200)
                {
                    return ApiErrors.Result("invalid-arguments", "Los filtros o la paginación no son válidos.");
                }
                var found = all.Where(item => Matches(request.Vaults, item.Vault) &&
                        (request.State is null || Name(item.State) == request.State))
                    .Skip(offset).Take(request.Limit + 1).Select(View).ToArray();
                return responses.Page(found.Length, request.Limit, size => new ProposalsResponse(found.Take(size).ToArray(),
                    found.Length > size ? cursor.Write("list_proposals", filters, checked(offset + size)) : null));
            }), "list_proposals", StatusCodes.Status400BadRequest, StatusCodes.Status404NotFound);

        Describe<ProposalView>(routes.MapPost("/ops/get_proposal", (ProposalRequest request,
                VaultInstallation installation, ApiResponses responses) =>
            {
                if (installation.Proposals.Find(request.Id) is not { } proposal ||
                    installation.Proposals.Request(request.Id) is not { } operation)
                {
                    return ApiErrors.Result("not-found", "No existe esa propuesta.");
                }
                var response = View(proposal) with
                {
                    Source = operation.Source, Question = operation.Question,
                    Note = operation.Reason ?? operation.Summary ?? operation.Note, Changes = Changes(operation, proposal)
                };
                // El contenido más largo se omite, con su tamaño, hasta que la respuesta cabe (MCP-014).
                while (!responses.Fits(response) && response.Changes!.Any(change => change.Content is not null))
                {
                    var longest = response.Changes.Where(change => change.Content is not null).MaxBy(change => change.Content!.Length)!;
                    response = response with
                    {
                        Changes = response.Changes.Select(change => ReferenceEquals(change, longest)
                            ? change with { Content = null, ContentOmitted = true } : change).ToArray()
                    };
                }
                return Results.Ok(response);
            }), "get_proposal", StatusCodes.Status400BadRequest, StatusCodes.Status404NotFound);

        Describe<OperationResponse>(routes.MapPost("/ops/propose_rules_change", (RulesChangeRequest request,
                HttpContext context, VaultInstallation installation, CancellationToken cancellationToken) =>
            SubmitAsync("propose_rules_change",
                new(VaultWritePolicies.RulesChange, request.Vault, request.Base, Token(context))
                {
                    Path = request.File, Content = request.Content, Reason = request.Reason
                }, null, request.RequestId, context, installation, cancellationToken)),
            "propose_rules_change", StatusCodes.Status400BadRequest, StatusCodes.Status404NotFound,
            StatusCodes.Status503ServiceUnavailable, StatusCodes.Status507InsufficientStorage);
    }

    private static ProposalView View(VaultProposal proposal) => new(proposal.Id, proposal.Vault, proposal.Operation,
        Name(proposal.State), proposal.CreatedAt, proposal.Summary, proposal.Paths, Name(proposal.Reason), proposal.Base,
        proposal.DecidedAt, proposal.RejectionReason, proposal.Commit, proposal.Conflict);

    private static ProposalChange[] Changes(VaultOperationRequest operation, VaultProposal proposal) =>
        operation.Operation is VaultWritePolicies.RenamePage or VaultWritePolicies.DeletePage or VaultWritePolicies.RetireSource
        ? proposal.Paths.Select(path => new ProposalChange(operation.Operation, path, 0, null)).ToArray()
        : operation.Content is { } text
        ? [new(operation.Operation == VaultWritePolicies.RulesChange ? "edit_rules" : "write_page", operation.Path!,
            System.Text.Encoding.UTF8.GetByteCount(text), text)]
        : operation.Changes.Select(change => new ProposalChange(Name(change.Action), change.Path, change.Content.LongLength,
            ConflictDesk.Text(new("100644", "", change.Content)))).ToArray();

    private static string Name<T>(T value) where T : struct, Enum =>
        JsonNamingPolicy.SnakeCaseLower.ConvertName(value.ToString());

    private sealed record ProposalsRequest(IReadOnlyCollection<string>? Vaults = null, string? State = null, int Limit = 50,
        string? Cursor = null);
    private sealed record ProposalRequest(string Id);
    private sealed record RulesChangeRequest(string Vault, string Base, string File, string Content, string? Reason = null,
        string? RequestId = null);

    /// <summary>Una propuesta (PERM-013). Los cambios y los datos de la petición solo los lleva <c>get_proposal</c>.</summary>
    /// <param name="Reason">Por qué es una propuesta: <c>requested</c>, <c>operation</c>, <c>page_type</c> o <c>rules</c>.</param>
    private sealed record ProposalView(string Id, string Vault, string Operation, string State, DateTimeOffset CreatedAt,
        string Summary, IReadOnlyList<string> Paths, string Reason, string Base, DateTimeOffset? DecidedAt,
        string? RejectionReason, string? Commit, string? Conflict)
    {
        public string? Source { get; init; }
        public string? Question { get; init; }

        /// <summary>Resumen del ingest, nota de la fuente o motivo del cambio de reglas, según la operación.</summary>
        public string? Note { get; init; }
        public IReadOnlyList<ProposalChange>? Changes { get; init; }
    }

    /// <param name="Content">Contenido propuesto si es texto y cabe en la respuesta.</param>
    /// <param name="ContentOmitted">Si es texto pero se ha omitido por su tamaño.</param>
    private sealed record ProposalChange(string Action, string Path, long Size, string? Content, bool? ContentOmitted = null);
    private sealed record ProposalsResponse(IReadOnlyList<ProposalView> Proposals, string? NextCursor);
}
