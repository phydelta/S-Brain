using System.Net.Security;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;

namespace SBrain.Service;

/// <summary>Certificado y clave TLS leídos de <c>tls.crt</c> y <c>tls.key</c> (DEP-023, DEP-030), o ninguno si se sirve
/// por HTTP.</summary>
internal sealed class ServiceCertificate
{
    internal static readonly ServiceCertificate None = new(null, [], "");

    private const string ServerAuthentication = "1.3.6.1.5.5.7.3.1";

    private ServiceCertificate(X509Certificate2? certificate, X509Certificate2Collection chain, string contentHash)
    {
        (Certificate, Chain, ContentHash) = (certificate, chain, contentHash);
        // Sin conexiones para completar la cadena: solo cuenta la que trae el fichero (SEC-007).
        Context = certificate is null ? null : SslStreamCertificateContext.Create(certificate, chain, offline: true);
    }

    internal X509Certificate2? Certificate { get; }

    /// <summary>Contenido completo de <c>tls.crt</c>, con la cadena intermedia (DEP-023).</summary>
    internal X509Certificate2Collection Chain { get; }

    /// <summary>Lo que presenta Kestrel en cada conexión.</summary>
    internal SslStreamCertificateContext? Context { get; }

    /// <summary>Resumen de los dos ficheros, para saber si han cambiado.</summary>
    internal string ContentHash { get; }

    internal DateTimeOffset? NotAfter => Certificate is null ? null : new DateTimeOffset(Certificate.NotAfter);

    internal static ServiceCertificate Load(string secretsDirectory) => Parse(ReadFiles(secretsDirectory));

    /// <exception cref="InvalidOperationException">Falta alguno de los ficheros o no se puede leer.</exception>
    internal static CertificateFiles ReadFiles(string secretsDirectory)
    {
        var certificateFile = Path.Combine(secretsDirectory, "tls.crt");
        var keyFile = Path.Combine(secretsDirectory, "tls.key");
        if (!File.Exists(certificateFile) || !File.Exists(keyFile))
        {
            throw new InvalidOperationException($"HTTPS requiere {certificateFile} y {keyFile}.");
        }
        try
        {
            return new(File.ReadAllText(certificateFile), File.ReadAllText(keyFile));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            throw new InvalidOperationException($"No se pueden leer {certificateFile} y {keyFile}.", error);
        }
    }

    /// <exception cref="InvalidOperationException">No son un certificado y una clave válidos que se correspondan.</exception>
    internal static ServiceCertificate Parse(CertificateFiles files)
    {
        try
        {
            var chain = new X509Certificate2Collection();
            chain.ImportFromPem(files.Certificate);
            // La importación omite sin error los bloques incompletos: faltaría parte de la cadena.
            if (chain.Count != files.Certificate.Split("-----BEGIN CERTIFICATE-----").Length - 1)
            {
                throw new InvalidOperationException("tls.crt contiene algún certificado incompleto o dañado.");
            }
            using var pem = X509Certificate2.CreateFromPem(files.Certificate, files.Key);
            if (pem.Extensions.OfType<X509EnhancedKeyUsageExtension>().Any(usage =>
                !usage.EnhancedKeyUsages.Cast<Oid>().Any(oid => oid.Value == ServerAuthentication)))
            {
                throw new InvalidOperationException("El certificado de tls.crt no sirve para autenticar un servidor.");
            }
            // Schannel (Windows) no admite la clave efímera de un PEM: se vuelve a importar como PKCS#12.
            return new(X509CertificateLoader.LoadPkcs12(pem.Export(X509ContentType.Pkcs12), null), chain, files.Hash);
        }
        catch (CryptographicException error)
        {
            throw new InvalidOperationException(
                "tls.crt y tls.key no son un certificado y una clave PEM válidos que se correspondan.", error);
        }
    }
}

internal sealed class CertificateFiles(string certificate, string key)
{
    internal string Certificate { get; } = certificate;
    internal string Key { get; } = key;
    internal string Hash { get; } = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(certificate + '\0' + key)));
}
