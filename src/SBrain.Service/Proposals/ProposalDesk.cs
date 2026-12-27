using Microsoft.Extensions.Localization;
using SBrain.Vault;

namespace SBrain.Service;

/// <summary>Marcador de los recursos de texto de las propuestas (<c>Resources/ProposalsTexts*.resx</c>, UI-008).</summary>
public sealed class ProposalsTexts;

/// <summary>Propuestas de la instalación para el propietario (UI-051, UI-052): verlas, aprobarlas y rechazarlas. No hay
/// forma de editarlas (PERM-020).</summary>
internal sealed class ProposalDesk(VaultInstallation installation, PageEditing editing, TimeProvider clock)
{
    /// <summary>Todas las propuestas, de la más antigua a la más reciente, con su antigüedad y si sus ficheros han
    /// cambiado (PERM-018).</summary>
    public async Task<IReadOnlyList<ProposalRow>> ListAsync(CancellationToken cancellationToken)
    {
        var proposals = installation.Proposals.List();
        var changed = await installation.ChangedAsync(proposals, cancellationToken);
        var now = clock.GetUtcNow();
        return proposals.Select(proposal => new ProposalRow(proposal, now - proposal.CreatedAt,
            changed.TryGetValue(proposal.Id, out var value) ? value : null))
            .ToArray();
    }

    /// <summary>Una propuesta con sus ficheros frente al contenido actual y los motivos por los que no se podría aprobar
    /// (PERM-019); <c>null</c> si no existe.</summary>
    public async Task<OpenedProposal?> OpenAsync(string id, CancellationToken cancellationToken)
    {
        if (installation.Proposals.Find(id) is not { } proposal || installation.Proposals.Request(id) is not { } request)
        {
            return null;
        }
        VaultProposalReview? review = null;
        if (proposal.IsOpen && installation.Writer(proposal.Repository) is not null)
        {
            try
            {
                review = await installation.ReviewAsync(proposal, cancellationToken);
            }
            catch (Exception error) when (error is IOException or KeyNotFoundException or InvalidOperationException
                                              or UnauthorizedAccessException)
            {
                // El repositorio ha dejado de estar disponible: se enseña lo propuesto sin comparar (PERM-025).
            }
        }
        // Decidida o sin repositorio: solo lo propuesto. El contenido actual ya no dice nada de lo que se decidió.
        var files = review?.Files ?? Proposed(proposal, request);
        return new(proposal, request, files, review);
    }

    public Task<VaultSyncWriteResult> ApproveAsync(VaultProposal proposal, CancellationToken cancellationToken) =>
        installation.ApproveAsync(proposal, cancellationToken);

    public Task<bool> RejectAsync(VaultProposal proposal, string? reason, CancellationToken cancellationToken) =>
        installation.RejectAsync(proposal, reason, cancellationToken);

    /// <summary>La página propuesta, renderizada como en la lectura (UI-052).</summary>
    public RenderedPage Preview(VaultProposal proposal, VaultProposalFile file, Func<string, string> text)
    {
        var (vault, path) = VaultPaths.Split(proposal.Vault, file.Path);
        var slash = path.LastIndexOf('/');
        return editing.Preview(new(vault, path[(slash + 1)..^3], Creating: true, path[..slash],
            ProposalTexts.Text(file.Proposed) ?? "", proposal.Base), new HashSet<string>(), text);
    }

    private static VaultProposalFile[] Proposed(VaultProposal proposal, VaultOperationRequest request) =>
        // Renombrar, borrar y retirar no llevan contenido: solo se sabe qué ficheros afectaban.
        request.Operation is VaultWritePolicies.RenamePage or VaultWritePolicies.DeletePage or VaultWritePolicies.RetireSource
        ? proposal.Paths.Select(path => new VaultProposalFile(path, null, null, false)).ToArray()
        : request.Content is { } text ? [new(request.Path!, null, System.Text.Encoding.UTF8.GetBytes(text), false)]
        : request.Changes.Select(change => new VaultProposalFile(change.Path, null, change.Content, false)).ToArray();
}

/// <param name="Changed">Si sus ficheros han cambiado desde la versión base; <c>null</c> si ya está decidida o su
/// repositorio no está disponible.</param>
internal sealed record ProposalRow(VaultProposal Proposal, TimeSpan Age, bool? Changed);

/// <param name="Review">Comparación con la versión actual; <c>null</c> si ya está decidida o no se puede comparar.</param>
internal sealed record OpenedProposal(VaultProposal Proposal, VaultOperationRequest Request,
    IReadOnlyList<VaultProposalFile> Files, VaultProposalReview? Review)
{
    /// <summary>Si se puede aprobar ahora. Con ficheros cambiados también: pasa a conflicto (PERM-022).</summary>
    public bool CanApprove => Proposal.State == VaultProposalState.Pending && Review is { Errors.Count: 0 };
}

internal static class ProposalTexts
{
    public static string? Text(byte[]? content) => ConflictDesk.Text(new("100644", "", content));

    public static bool IsPage(string path) => VaultPaths.Split("", path).Path.StartsWith("wiki/", StringComparison.Ordinal);

    public static bool IsImage(string path) => ProposalDownload.Mime(path).StartsWith("image/", StringComparison.Ordinal);

    public static string Operation(IStringLocalizer<ProposalsTexts> text, string operation) =>
        text["Operation_" + operation].Value;

    /// <summary>Antigüedad en la unidad mayor que la representa.</summary>
    public static string Age(IStringLocalizer<ProposalsTexts> text, TimeSpan age) => age switch
    {
        { TotalDays: >= 1 } => string.Format(text["Age_Days"].Value, (int)age.TotalDays),
        { TotalHours: >= 1 } => string.Format(text["Age_Hours"].Value, (int)age.TotalHours),
        _ => string.Format(text["Age_Minutes"].Value, Math.Max(0, (int)age.TotalMinutes))
    };
}
