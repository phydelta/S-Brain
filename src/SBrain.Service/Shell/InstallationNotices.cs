namespace SBrain.Service;

/// <summary>Convierte las señales de la instalación en los avisos de UI-003. Cada aviso de un repositorio enlaza a
/// su estado (UI-055) y los demás, a la página de estado (NFR-040).</summary>
internal sealed class InstallationNotices(IInstallationSignalSource source, TimeProvider clock) : IInstallationNotices
{
    /// <summary>Antigüedad de la última copia a partir de la cual se avisa (NFR-032).</summary>
    internal static readonly TimeSpan BackupMaxAge = TimeSpan.FromHours(48);

    /// <summary>Margen con el que se avisa de que el certificado caduca pronto (DEP-031).</summary>
    internal static readonly TimeSpan CertificateWarning = TimeSpan.FromDays(14);

    public async Task<IReadOnlyList<InstallationNotice>> ReadAsync(CancellationToken cancellationToken) =>
        From(await source.ReadAsync(cancellationToken), clock.GetUtcNow());

    internal static IReadOnlyList<InstallationNotice> From(InstallationSignals signals, DateTimeOffset now)
    {
        var notices = new List<InstallationNotice>();
        if (signals.InsecureTransport)
        {
            notices.Add(new(NoticeKind.InsecureTransport, ShellRoutes.Status));
        }
        foreach (var repository in signals.Repositories)
        {
            var href = ShellRoutes.Repository(repository.Id);
            if (repository.CredentialFailed)
            {
                notices.Add(new(NoticeKind.CredentialFailed, href, repository.Id, repository.Error));
            }
            else if (!repository.Available)
            {
                notices.Add(new(NoticeKind.RepositoryUnavailable, href, repository.Id, repository.Error));
            }
            if (repository.UnpublishedWarning)
            {
                notices.Add(new(NoticeKind.UnpublishedChanges, href, repository.Id, repository.UnpublishedCommits?.ToString()));
            }
        }
        if (signals.Disk is { } disk && disk.FreeBytes < disk.ReserveBytes)
        {
            notices.Add(new(NoticeKind.LowDiskSpace, ShellRoutes.Status));
        }
        if (signals.Backup is { } backup)
        {
            if (backup.LastSucceeded == false)
            {
                notices.Add(new(NoticeKind.BackupFailed, ShellRoutes.Status));
            }
            else if (backup.LastRun is { } ran && now - ran > BackupMaxAge)
            {
                notices.Add(new(NoticeKind.BackupStale, ShellRoutes.Status));
            }
        }
        if (signals.InvalidRepositoriesConfiguration)
        {
            notices.Add(new(NoticeKind.InvalidRepositoriesConfiguration, ShellRoutes.Status));
        }
        if (signals.Certificate is { } certificate)
        {
            if (certificate.NotAfter <= now)
            {
                notices.Add(new(NoticeKind.CertificateExpired, ShellRoutes.Status));
            }
            else if (certificate.NotAfter - now <= CertificateWarning)
            {
                notices.Add(new(NoticeKind.CertificateExpiring, ShellRoutes.Status,
                    Detail: Math.Max(1, (int)Math.Ceiling((certificate.NotAfter - now).TotalDays)).ToString()));
            }
        }
        return notices;
    }
}

/// <summary>Señales reales del servicio. Las que todavía no se miden (espacio libre, <c>repos.yaml</c> inválido
/// con la configuración anterior en uso, certificado TLS y fallo de credencial distinguido) quedan sin valor: no
/// generan aviso hasta que su requisito las produzca.</summary>
internal sealed class ServiceSignalSource(VaultInstallation installation, InstallationOptions options,
    InstallationState state) : IInstallationSignalSource
{
    public async Task<InstallationSignals> ReadAsync(CancellationToken cancellationToken)
    {
        var statuses = await installation.StatusAsync(cancellationToken);
        var backup = state.LastBackup();
        return new InstallationSignals
        {
            InsecureTransport = options.AllowHttp,
            Repositories = [.. statuses.Select(status => new RepositorySignal(status.Repository,
                Available: status.Phase != "unavailable",
                Error: status.Error,
                UnpublishedCommits: status.Sync?.Unpublished.Count,
                UnpublishedWarning: status.Sync is { } sync && (sync.WarnUnpublished || sync.Phase == SBrain.Vault.VaultSyncPhase.Stopped)))],
            Backup = backup.RanAt is { } ran
                ? new(DateTimeOffset.FromUnixTimeSeconds(ran), backup.Success)
                : null
        };
    }
}
