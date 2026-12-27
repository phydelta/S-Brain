using SBrain.Vault;

namespace SBrain.Service;

/// <summary>Filtros de los hallazgos, los mismos por MCP (LINT-033) y en la web (LINT-034). Sin valores, no filtran.</summary>
/// <param name="Pages">Páginas como <c>ref</c>. Sin prefijo valen para cualquier vault.</param>
/// <param name="States">Sin valores, los deterministas y los semánticos abiertos. Con valores, solo los semánticos en ellos.</param>
internal sealed record LintFilter(IReadOnlyCollection<string>? Vaults = null, IReadOnlyCollection<string>? Rules = null,
    string? Kind = null, IReadOnlyCollection<string>? Severities = null, IReadOnlyCollection<string>? Pages = null,
    IReadOnlyCollection<string>? States = null, bool IncludeAccepted = false, bool IncludeOutdated = true);

internal static class LintListing
{
    internal static IEnumerable<LintFinding> Filter(IEnumerable<LintFinding> findings, LintFilter filter) => findings.Where(finding =>
        (filter.Kind is null || finding.Kind == filter.Kind) &&
        Matches(filter.Vaults, finding.Vault) && Matches(filter.Rules, finding.Rule) &&
        Matches(filter.Severities, finding.Severity) &&
        (filter.IncludeAccepted || finding.Accepted is null) &&
        (filter.IncludeOutdated || finding.Outdated != true) &&
        (filter.States is { Count: > 0 } states ? finding.State is { } state && states.Contains(state)
            : finding.State is null or SemanticLintState.Open) &&
        (filter.Pages is not { Count: > 0 } pages || PagesOf(finding).Any(page =>
            pages.Contains(page) || pages.Contains(page[(page.IndexOf(':') + 1)..]))));

    /// <summary>Páginas de un hallazgo, siempre con el prefijo de su vault.</summary>
    internal static IEnumerable<string> PagesOf(LintFinding finding) => finding.Pages is { } pages
        ? pages.Select(page => page.Contains(':') ? page : $"{finding.Vault}:{page}")
        : finding.Path is { } path && path.StartsWith("wiki/", StringComparison.Ordinal)
            ? [$"{finding.Vault}:{Path.GetFileNameWithoutExtension(path)}"] : [];

    /// <summary>Recuento por severidad de los hallazgos vigentes de un vault (LINT-035).</summary>
    internal static IReadOnlyDictionary<string, int> Counts(IEnumerable<LintFinding> findings, string vault) => findings
        .Where(finding => finding.Vault == vault && finding.IsCurrent).CountBy(finding => finding.Severity)
        .ToDictionary(StringComparer.Ordinal);

    private static bool Matches(IReadOnlyCollection<string>? values, string? value) =>
        values is not { Count: > 0 } || value is not null && values.Contains(value);
}
