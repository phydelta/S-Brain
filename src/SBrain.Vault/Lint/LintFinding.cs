using System.Text.Json.Serialization;

namespace SBrain.Vault;

public sealed record LintRule(string Id, string Severity, string Object, string Origin, string Spanish, string English);

public sealed record LintFinding(
    string Id,
    string Rule,
    string Severity,
    string Message,
    string Commit,
    string? Repo = null,
    string? Vault = null,
    string? Path = null,
    int? Line = null,
    IReadOnlyDictionary<string, string>? Details = null)
{
    public const string Deterministic = "deterministic";
    public const string Semantic = "semantic";

    public string Kind { get; init; } = Deterministic;

    /// <summary>Páginas implicadas, como <c>ref</c> desde el vault del hallazgo.</summary>
    public IReadOnlyList<string>? Pages { get; init; }

    public IReadOnlyList<string>? Sources { get; init; }
    public IReadOnlyList<LintEvidence>? Evidence { get; init; }
    public string? Suggestion { get; init; }
    public DateTimeOffset? DetectedAt { get; init; }

    /// <summary>La excepción de <c>vault.yaml</c> que lo cubre (LINT-019). Solo en los deterministas.</summary>
    public LintAcceptance? Accepted { get; init; }

    /// <summary><c>open</c>, <c>resolved</c> o <c>discarded</c> (LINT-028). Solo en los semánticos.</summary>
    public string? State { get; init; }

    /// <summary>Si alguna página o fuente cambió después de su commit (LINT-029). Solo en los semánticos.</summary>
    public bool? Outdated { get; init; }

    /// <summary>Elemento al que se refiere dentro del fichero, en la forma de <c>item</c> de una excepción (LINT-017): sin el
    /// prefijo del propio vault.</summary>
    [JsonIgnore]
    public string? Item => Details?.GetValueOrDefault("element") is not { } element ? null :
        Vault is not null && element.StartsWith(Vault + ":", StringComparison.Ordinal) ? element[(Vault.Length + 1)..] : element;

    /// <summary>Si cuenta en los listados y resúmenes por defecto (LINT-019, LINT-035).</summary>
    [JsonIgnore]
    public bool IsCurrent => Accepted is null && State is null or SemanticLintState.Open;
}

/// <summary>Fragmento de una página o de una fuente que justifica un hallazgo semántico.</summary>
public sealed record LintEvidence(string Ref, string Text, string? Locator = null);

public sealed record LintAcceptance(string Reason);

public sealed record LintRepository(string Id, string Root, IReadOnlyCollection<string>? KnownVaults = null);

public sealed record LintSnapshot(DateTimeOffset ComputedAt, IReadOnlyDictionary<string, string> Commits,
    IReadOnlyList<LintFinding> Findings);

public sealed record LintRunResult(LintSnapshot? Snapshot, string? Error = null, DateTimeOffset? FailedAt = null);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.SnakeCaseLower,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(LintRunResult))]
[JsonSerializable(typeof(LintFinding))]
[JsonSerializable(typeof(Dictionary<string, string>))]
internal sealed partial class LintJsonContext : JsonSerializerContext;
