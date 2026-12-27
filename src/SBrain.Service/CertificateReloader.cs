namespace SBrain.Service;

/// <summary>Certificado TLS en uso. Vuelve a leer sus ficheros cuando cambian, sin reiniciar; si los nuevos no son
/// válidos, sigue con el anterior (DEP-030).</summary>
internal sealed class CertificateReloader(ServiceCertificate initial, string secretsDirectory, TimeProvider clock,
    ILogger<CertificateReloader> logger) : BackgroundService
{
    // Se compara el contenido y no se vigila el directorio: los avisos de cambios no llegan en todos los montajes de Docker.
    internal static readonly TimeSpan Interval = TimeSpan.FromSeconds(20);

    private volatile ServiceCertificate _current = initial;
    private volatile string? _error;
    private string? _rejected;

    internal ServiceCertificate Current => _current;

    /// <summary>Por qué no se usan los ficheros actuales, o <c>null</c> si son los del certificado en uso.</summary>
    internal string? Error => _error;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (_current.Certificate is null)
        {
            return;
        }
        using var timer = new PeriodicTimer(Interval, clock);
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            Refresh();
        }
    }

    internal void Refresh()
    {
        string? hash = null;
        try
        {
            var files = ServiceCertificate.ReadFiles(secretsDirectory);
            hash = files.Hash;
            if (hash == _rejected)
            {
                return;
            }
            if (hash != _current.ContentHash)
            {
                _current = ServiceCertificate.Parse(files);
                logger.LogInformation("Certificado TLS renovado; caduca el {NotAfter:u}.", _current.NotAfter);
            }
            (_error, _rejected) = (null, null);
        }
        // Un fallo imprevisto no debe parar el servicio ni dejar de atender una renovación posterior.
        catch (Exception error)
        {
            var message = error is InvalidOperationException ? error.Message : "No se pudieron cargar tls.crt y tls.key.";
            if (_error != message)
            {
                logger.LogWarning(error, "No se usan los ficheros actuales del certificado TLS; sigue el anterior.");
            }
            (_error, _rejected) = (message, hash);
        }
    }
}
