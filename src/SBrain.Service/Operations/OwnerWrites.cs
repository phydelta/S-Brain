using SBrain.Vault;

namespace SBrain.Service;

/// <summary>Resultado de una escritura del propietario desde la web. Los errores ya están listos para mostrarse.</summary>
internal sealed record OwnerWriteResult(VaultSyncWriteOutcome? Outcome, string? Revision, IReadOnlyList<string> Errors)
{
    internal bool Done => Outcome is VaultSyncWriteOutcome.Confirmed or VaultSyncWriteOutcome.Unchanged;
    internal bool Stale => Outcome == VaultSyncWriteOutcome.Stale;

    internal static OwnerWriteResult Failed(params string[] errors) => new(null, null, errors);
}

/// <summary>Escrituras del propietario sobre un vault: busca su repositorio y convierte los fallos en un resultado.</summary>
internal static class OwnerWrites
{
    /// <summary>Repositorio que contiene el vault, o <c>null</c> si no está disponible.</summary>
    internal static RepositoryRuntime? RepositoryOf(this VaultInstallation installation, string vault) =>
        SourceIntake.Candidates(installation, vault) is [var (repository, _)] && repository.Writer is not null ? repository : null;

    /// <param name="build">Escritura a partir de la revisión actual del repositorio.</param>
    internal static async Task<OwnerWriteResult> WriteAsync(this VaultInstallation installation, string vault,
        Func<string, VaultChangeSet> build)
    {
        try
        {
            if (installation.RepositoryOf(vault) is not { Writer: { } writer } repository)
            {
                return OwnerWriteResult.Failed();
            }
            var result = await installation.WriteAsync(repository.Id, build(writer.Revision), CancellationToken.None);
            return new(result.Outcome, result.Revision, result.Errors ?? []);
        }
        catch (Exception error) when (RepositoryRuntime.IsOperational(error) ||
            error is InvalidOperationException or ArgumentException or KeyNotFoundException)
        {
            return OwnerWriteResult.Failed(error.Message);
        }
    }

    /// <summary>Texto de un fichero de un vault en un commit; <c>null</c> si no existe.</summary>
    internal static string? ReadText(DiscoveredVault vault, string commit, string path) =>
        new VaultGitFiles(vault.RepositoryPath, new SourceGit(vault.RepositoryPath)).Read(commit, $"{vault.Name}/{path}") is { } bytes
            ? System.Text.Encoding.UTF8.GetString(bytes) : null;
}
