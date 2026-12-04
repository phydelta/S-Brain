namespace SBrain.Vault;

public sealed record VaultValidationError(
    string Field,
    string Path,
    string Message,
    string Code);
