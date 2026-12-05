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
    public string Kind => "deterministic";
}

public sealed record LintRepository(string Id, string Root, IReadOnlyCollection<string>? KnownVaults = null);

public sealed record LintSnapshot(DateTimeOffset ComputedAt, IReadOnlyDictionary<string, string> Commits,
    IReadOnlyList<LintFinding> Findings);

public sealed record LintRunResult(LintSnapshot? Snapshot, string? Error = null, DateTimeOffset? FailedAt = null);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.SnakeCaseLower,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(LintRunResult))]
internal sealed partial class LintJsonContext : JsonSerializerContext;
