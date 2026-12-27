using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace SBrain.Service;

/// <summary>Certificado TLS que sirve Kestrel (DEP-030), o ninguno si se sirve por HTTP. De él sale el aviso de
/// caducidad (DEP-031), así que siempre se refiere al certificado en uso y no al fichero.</summary>
internal sealed class ServiceCertificate
{
    internal static readonly ServiceCertificate None = new(null, []);

    private ServiceCertificate(X509Certificate2? certificate, X509Certificate2Collection chain) =>
        (Certificate, Chain) = (certificate, chain);

    internal X509Certificate2? Certificate { get; }

    /// <summary>Contenido completo de <c>tls.crt</c>, con la cadena intermedia (DEP-023).</summary>
    internal X509Certificate2Collection Chain { get; }

    internal DateTimeOffset? NotAfter => Certificate is null ? null : new DateTimeOffset(Certificate.NotAfter);

    internal static ServiceCertificate Load(string secretsDirectory)
    {
        var certificateFile = Path.Combine(secretsDirectory, "tls.crt");
        var keyFile = Path.Combine(secretsDirectory, "tls.key");
        if (!File.Exists(certificateFile) || !File.Exists(keyFile))
        {
            throw new InvalidOperationException($"HTTPS requiere {certificateFile} y {keyFile}.");
        }
        try
        {
            var chain = new X509Certificate2Collection();
            chain.ImportFromPemFile(certificateFile);
            using var pem = X509Certificate2.CreateFromPemFile(certificateFile, keyFile);
            // Schannel (Windows) no admite la clave efímera de un PEM: se vuelve a importar como PKCS#12.
            return new(X509CertificateLoader.LoadPkcs12(pem.Export(X509ContentType.Pkcs12), null), chain);
        }
        catch (CryptographicException error)
        {
            throw new InvalidOperationException(
                $"{certificateFile} y {keyFile} no son un certificado y una clave PEM válidos que se correspondan.", error);
        }
    }
}
