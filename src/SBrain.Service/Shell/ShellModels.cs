using SBrain.Vault;

namespace SBrain.Service;

/// <summary>Vault de la instalación tal como lo muestra el selector del marco común (UI-002).</summary>
/// <param name="Name">Nombre del vault; si no está disponible y no se conoce, el identificador de su repositorio.</param>
/// <param name="Title">Título legible.</param>
/// <param name="Available">Falso si su repositorio no se puede obtener o actualizar (REPO-013).</param>
/// <param name="Reason">Motivo de la indisponibilidad; <c>null</c> si no se conoce uno concreto.</param>
public sealed record ShellVault(string Name, string Title, bool Available = true, string? Reason = null);

/// <summary>Contadores del marco común (UI-002): propuestas pendientes y conflictos abiertos de la instalación.</summary>
public sealed record ShellCounters(int PendingProposals, int OpenConflicts);

/// <summary>Lo que espera al propietario en un vault: la entrada Revisión del menú muestra la suma (UI-060).</summary>
/// <param name="Findings">Hallazgos de lint de severidad error o aviso no aceptados.</param>
public sealed record VaultPending(int Unreviewed, int Proposals, int Conflicts, int Findings)
{
    public int Total => Unreviewed + Proposals + Conflicts + Findings;
}

/// <summary>Resultado de la búsqueda global: los resultados y, si la búsqueda falló, el código del error.</summary>
public sealed record ShellSearchOutcome(IReadOnlyList<VaultSearchHit> Hits, string? ErrorCode = null);

/// <summary>Datos de la instalación que necesita el marco común. Interfaz para poder simularlos en las pruebas.</summary>
internal interface IShellData
{
    /// <summary>Todos los vaults de la instalación, los no disponibles incluidos (REPO-013).</summary>
    IReadOnlyList<ShellVault> Vaults();

    ShellCounters Counters();
}

/// <summary>Datos de un vault que necesita la navegación (UI-060 a UI-062).</summary>
internal interface IVaultNavigation
{
    /// <summary><c>null</c> si el vault no está disponible.</summary>
    VaultPending? Pending(string vault);

    /// <summary>Árbol de páginas del vault; el mismo objeto mientras no cambie el contenido. Vacío si no está disponible.</summary>
    IReadOnlyList<CatalogNode> Tree(string vault);
}

/// <summary>Búsqueda de la caja global (UI-026); la vista de resultados completa es la de la búsqueda.</summary>
internal interface IShellSearch
{
    ShellSearchOutcome Search(string query, string? vault, int limit);
}

/// <summary>Clase de aviso de la instalación (UI-058). Cada una tiene su texto <c>Notice_{Kind}</c> en los recursos.</summary>
public enum NoticeKind
{
    InsecureTransport,
    RepositoryUnavailable,
    CredentialFailed,
    UnpublishedChanges,
    RetiredUnpublished,
    RetiredConflicts,
    RetiredUnsaved,
    LowDiskSpace,
    BackupFailed,
    BackupStale,
    BackupMissing,
    InvalidRepositoriesConfiguration,
    InvalidCertificate,
    CertificateExpiring,
    CertificateExpired
}

/// <summary>Aviso de la instalación listo para mostrarse.</summary>
/// <param name="Kind">Clase de aviso.</param>
/// <param name="Href">Su estado: el del repositorio (UI-055) o la página de estado (NFR-040).</param>
/// <param name="Repository">Repositorio al que se refiere, o <c>null</c> si es de la instalación.</param>
/// <param name="Detail">Dato que completa el texto (el error, los días, el espacio…), o <c>null</c>.</param>
public sealed record InstallationNotice(NoticeKind Kind, string Href, string? Repository = null, string? Detail = null)
{
    /// <summary>Los avisos de seguridad y de pérdida de servicio son de peligro; el resto, de advertencia.</summary>
    public bool IsDanger => Kind is NoticeKind.RepositoryUnavailable or NoticeKind.CredentialFailed
        or NoticeKind.CertificateExpired or NoticeKind.BackupFailed or NoticeKind.LowDiskSpace;

    /// <summary>Los avisos que van también en la barra (UI-059); los demás, solo en la campana.</summary>
    public bool InBar => Kind is NoticeKind.RepositoryUnavailable or NoticeKind.CredentialFailed or NoticeKind.UnpublishedChanges
        or NoticeKind.LowDiskSpace or NoticeKind.CertificateExpired or NoticeKind.InsecureTransport;

    internal string Message(Microsoft.Extensions.Localization.IStringLocalizer<ShellTexts> text) =>
        string.Format(text["Notice_" + Kind].Value, Repository ?? Detail, Detail).Trim();
}

/// <summary>Estado de un repositorio relevante para los avisos.</summary>
/// <param name="Available">Falso si el repositorio no está disponible (REPO-013).</param>
/// <param name="CredentialFailed">Falla su credencial (SEC-030); <c>Error</c> dice cuál y por qué, sin su
/// contenido.</param>
/// <param name="UnpublishedCommits">Commits sin publicar; <c>null</c> si no se conoce.</param>
/// <param name="UnpublishedWarning">Hay un commit con más de 10 minutos sin publicar o la sincronización está
/// detenida (SYNC-023, UI-059).</param>
public sealed record RepositorySignal(string Id, bool Available = true, string? Error = null,
    bool CredentialFailed = false, int? UnpublishedCommits = null, bool UnpublishedWarning = false);

/// <summary>Repositorio retirado (REPO-012).</summary>
/// <param name="Bundle">Fichero que conserva sus commits sin publicar, o <c>null</c> si no hay de qué avisar.</param>
/// <param name="Conflicts">Conflictos que tenía abiertos: sus cambios no están en la rama ni en el bundle.</param>
/// <param name="Unsaved">Aún no se ha podido revisar.</param>
public sealed record RetiredSignal(string Id, string? Bundle, int Conflicts = 0, bool Unsaved = false);

/// <summary>Espacio libre del volumen de datos y reserva configurada (NFR-026).</summary>
public sealed record DiskSignal(long FreeBytes, long ReserveBytes);

/// <summary>Última copia del estado (NFR-032): cuándo se intentó y si terminó bien. Sin fecha, no se ha hecho
/// ninguna.</summary>
public sealed record BackupSignal(DateTimeOffset? LastRun, bool? LastSucceeded);

/// <summary>Certificado TLS del servicio (DEP-031): la caducidad del que está en uso y, si no se pueden usar los ficheros
/// actuales, por qué (DEP-030).</summary>
public sealed record CertificateSignal(DateTimeOffset NotAfter, string? Error = null);

/// <summary>Todas las señales de las que salen los avisos (UI-058). Una señal <c>null</c> es una señal que no
/// se mide o no se pudo leer: no genera aviso.</summary>
public sealed record InstallationSignals
{
    /// <summary>Se sirve por HTTP sin cifrar (SEC-003).</summary>
    public bool InsecureTransport { get; init; }
    public IReadOnlyList<RepositorySignal> Repositories { get; init; } = [];
    public IReadOnlyList<RetiredSignal> Retired { get; init; } = [];
    public DiskSignal? Disk { get; init; }
    public BackupSignal? Backup { get; init; }

    /// <summary><c>repos.yaml</c> no es válido y se sigue con la configuración anterior (DEP-028).</summary>
    public bool InvalidRepositoriesConfiguration { get; init; }

    /// <summary>Errores de <c>repos.yaml</c>, con el campo afectado (REPO-003).</summary>
    public string? RepositoriesConfigurationError { get; init; }
    public CertificateSignal? Certificate { get; init; }
}

/// <summary>Fuente de las señales de la instalación. Las pruebas la sustituyen por una con valores fijos.</summary>
internal interface IInstallationSignalSource
{
    Task<InstallationSignals> ReadAsync(CancellationToken cancellationToken);
}

/// <summary>Agregador de los avisos de la instalación (UI-058).</summary>
internal interface IInstallationNotices
{
    Task<IReadOnlyList<InstallationNotice>> ReadAsync(CancellationToken cancellationToken);
}
