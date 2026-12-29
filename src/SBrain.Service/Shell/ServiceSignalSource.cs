using SBrain.Vault;

namespace SBrain.Service;

/// <summary>Señales reales del servicio (UI-058). Cada una se lee por separado: si una falla, se registra y queda sin
/// valor, sin afectar a las demás ni al marco de la web.</summary>
internal sealed class ServiceSignalSource(VaultInstallation installation, InstallationOptions options,
    InstallationState state, CertificateReloader certificate, IVolumeSpace volume,
    ILogger<ServiceSignalSource> logger) : IInstallationSignalSource
{
    public async Task<InstallationSignals> ReadAsync(CancellationToken cancellationToken)
    {
        var configurationError = Read("repos.yaml", RepositoriesError);
        return new InstallationSignals
        {
            InsecureTransport = options.AllowHttp,
            Repositories = await Task.WhenAll(installation.Repositories.Select(repository =>
                ReadRepositoryAsync(repository, cancellationToken))),
            Retired = Read("repositorios retirados", installation.Retired) ?? [],
            Disk = Read("espacio libre", ReadDisk),
            Backup = Read("copia del estado", ReadBackup),
            InvalidRepositoriesConfiguration = configurationError is not null,
            RepositoriesConfigurationError = configurationError,
            Certificate = certificate.Current.NotAfter is { } notAfter ? new(notAfter, certificate.Error) : null
        };
    }

    private async Task<RepositorySignal> ReadRepositoryAsync(RepositoryRuntime repository, CancellationToken cancellationToken)
    {
        var credentialError = Read($"credencial de {repository.Id}",
            () => GitCredentials.Problem(repository.Options, options.SecretsDirectory));
        try
        {
            var status = await installation.StatusAsync(repository, cancellationToken);
            credentialError ??= repository.Failure is { CredentialRejected: true } rejection ? rejection.Error
                : GitCredentials.IsRejection(status.Sync?.LastError)
                    ? GitCredentials.Rejected(repository.Options.Credential, status.Sync!.LastError)
                    : null;
            var serverError = GitCredentials.HostKeyProblem(status.Sync?.LastError) ??
                GitCredentials.CertificateProblem(status.Sync?.LastError);
            return new(repository.Id,
                Available: status.Phase != "unavailable" && serverError is null,
                Error: credentialError ?? serverError ?? status.Error,
                CredentialFailed: credentialError is not null,
                UnpublishedCommits: status.Sync?.Unpublished.Count,
                UnpublishedWarning: status.Sync is { } sync && (sync.WarnUnpublished || sync.Phase == VaultSyncPhase.Stopped));
        }
        catch (Exception error) when (!cancellationToken.IsCancellationRequested)
        {
            Unreadable($"estado de {repository.Id}", error);
            return new(repository.Id, Available: false, Error: credentialError ?? "No se pudo leer el estado del repositorio.",
                CredentialFailed: credentialError is not null);
        }
    }

    private DiskSignal ReadDisk()
    {
        var (free, total) = volume.Read(options.DataDirectory);
        return new(free, options.StorageReserveBytes(total));
    }

    private BackupSignal ReadBackup()
    {
        var backup = state.LastBackup();
        return new(backup.RanAt is { } ran ? DateTimeOffset.FromUnixTimeSeconds(ran) : null, backup.Success);
    }

    /// <summary>Errores del <c>repos.yaml</c> actual, o <c>null</c> si es válido. La configuración en uso no cambia
    /// (DEP-028).</summary>
    private string? RepositoriesError()
    {
        if (options.RepositoriesFile is not { } file)
        {
            return null;
        }
        try
        {
            InstallationOptions.LoadRepositories(file);
            return null;
        }
        catch (InvalidDataException error)
        {
            return error.Message;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return "No se puede leer el fichero.";
        }
    }

    private T? Read<T>(string signal, Func<T?> read) where T : class
    {
        try
        {
            return read();
        }
        catch (Exception error)
        {
            Unreadable(signal, error);
            return null;
        }
    }

    private void Unreadable(string signal, Exception error) =>
        logger.LogWarning("No se pudo leer la señal «{Signal}» de la instalación ({ErrorType}).", signal, error.GetType().Name);
}

/// <summary>Espacio del volumen que contiene una ruta. Interfaz para poder simular un disco lleno en las pruebas.</summary>
internal interface IVolumeSpace
{
    (long Free, long Total) Read(string path);
}

internal sealed class VolumeSpace : IVolumeSpace
{
    public (long Free, long Total) Read(string path)
    {
        var drive = new DriveInfo(path);
        return (drive.AvailableFreeSpace, drive.TotalSize);
    }
}
