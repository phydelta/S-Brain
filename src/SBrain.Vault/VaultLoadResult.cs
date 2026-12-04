namespace SBrain.Vault;

public sealed record VaultLoadResult
{
    public VaultConfig? Config { get; init; }
    public IReadOnlyList<VaultValidationError> Errors { get; init; } = [];

    public bool IsValid => Config is not null && Errors.Count == 0;

    public static VaultLoadResult Success(VaultConfig config) =>
        new() { Config = config };

    public static VaultLoadResult Failure(params VaultValidationError[] errors) =>
        new() { Errors = errors };
}
