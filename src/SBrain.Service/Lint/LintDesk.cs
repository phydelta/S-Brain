using System.Globalization;
using SBrain.Vault;

namespace SBrain.Service;

/// <summary>Marcador de los recursos de texto del lint (<c>Resources/LintTexts*.resx</c>, UI-008).</summary>
public sealed class LintTexts;

/// <summary>Resumen del lint de un vault (LINT-035).</summary>
/// <param name="Counts">Hallazgos vigentes por severidad.</param>
/// <param name="LastClose">Fecha del último lint semántico cerrado; <c>null</c> si no se ha cerrado ninguno.</param>
internal sealed record LintSummary(string Vault, string Title, IReadOnlyDictionary<string, int> Counts, DateTimeOffset? LastClose);

/// <summary>El lint desde la web (LINT-012, LINT-028, LINT-034, UI-050), como propietario.</summary>
internal sealed class LintDesk(ServiceContent content, VaultInstallation installation)
{
    internal const int MaxReason = 500;

    /// <summary>Fecha y error del último lint determinista.</summary>
    internal LintRunResult Status => installation.Lint.Status;

    /// <summary>Todos los hallazgos, deterministas y semánticos, sin filtrar.</summary>
    internal IReadOnlyList<LintFinding> All() =>
        [.. Status.Snapshot?.Findings ?? [], .. installation.Semantic.List(installation.ReadVaults())];

    internal IReadOnlyList<LintSummary> Summaries(IReadOnlyList<LintFinding> findings) => content.Read().Vaults
        .Select(target => new LintSummary(target.Vault.Name, target.Vault.Config.Title ?? target.Vault.Name,
            LintListing.Counts(findings, target.Vault.Name), installation.Semantic.LastClose(target.Vault.Name)?.ClosedAt)).ToArray();

    /// <summary>Hallazgos vigentes de una página (LINT-034).</summary>
    internal IReadOnlyList<LintFinding> OfPage(string vault, string slug) =>
        LintListing.Filter(All(), new(Pages: [$"{vault}:{slug}"])).ToArray();

    internal Task<LintRunResult> RunAsync(CancellationToken cancellationToken) => installation.Lint.RequestAsync(cancellationToken);

    /// <summary>Si el hallazgo se puede aceptar como excepción (LINT-018).</summary>
    internal static bool CanAccept(LintFinding finding) => finding is
        { Kind: LintFinding.Deterministic, Accepted: null, Vault: not null, Path: not null } && LintCatalog.AllowsException(finding.Rule);

    /// <summary>Acepta un hallazgo como excepción en <c>vault.yaml</c>, en un commit (UI-050).</summary>
    /// <param name="onlyItem">Solo el elemento del hallazgo; si no, todos los de su regla en su fichero.</param>
    /// <returns><c>null</c> si hay que añadir la excepción a mano.</returns>
    internal async Task<OwnerWriteResult?> AcceptAsync(LintFinding finding, bool onlyItem, string reason)
    {
        if (!CanAccept(finding))
        {
            throw new ArgumentException("El hallazgo no admite excepciones.", nameof(finding));
        }
        var exception = new VaultLintException(finding.Rule, finding.Path!, onlyItem ? finding.Item : null, reason.Trim());
        var manual = false;
        var result = await installation.WriteAsync(finding.Vault!, revision =>
        {
            var vault = SourceIntake.Candidates(installation, finding.Vault!)[0].Vault;
            var marker = OwnerWrites.ReadText(vault, revision, VaultFiles.Marker) ?? "";
            if (VaultOperationChanges.AcceptException(finding.Vault!, revision, marker, exception) is { } write)
            {
                return new(write, []);
            }
            manual = true;
            throw new InvalidOperationException();
        });
        if (manual)
        {
            return null;
        }
        if (result is { Outcome: VaultSyncWriteOutcome.Confirmed, Revision: { } commit } &&
            installation.RepositoryOf(finding.Vault!) is { } repository)
        {
            await installation.Lint.EvaluatedAsync(repository.Id, commit); // Para que el panel ya no lo ofrezca.
        }
        return result;
    }

    /// <summary>Cambia el estado de un hallazgo semántico (LINT-028).</summary>
    /// <returns>Falso si ya no existe.</returns>
    internal bool SetState(string id, string state) =>
        installation.StorageProblem() is { } problem ? throw new StorageFullException(problem)
            : installation.Semantic.SetState(id, state, installation.ReadVaults()) is not null;

    /// <summary>Texto de una regla en el idioma de la interfaz: los mensajes deterministas se traducen por su código (UI-008).
    /// El de un hallazgo semántico lo escribe el agente y se muestra tal cual.</summary>
    internal static string Message(LintFinding finding) => finding.Kind == LintFinding.Semantic ? finding.Message : Describe(finding.Rule);

    internal static string Describe(string rule) =>
        LintCatalog.Rules.Concat(LintCatalog.SemanticRules).FirstOrDefault(item => item.Id == rule) is not { } definition ? rule
            : CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "en" ? definition.English : definition.Spanish;
}
