using System.Security.Cryptography;

namespace SBrain.Service;

/// <summary>
/// Política de seguridad de contenido de la web (SEC-038). Sin <c>'unsafe-inline'</c> en scripts ni en hojas de
/// estilo: lo en línea que necesita Ph4Blazor (el script del tema, los estilos de CodeMirror) va con un nonce nuevo
/// en cada respuesta.
/// </summary>
internal static class CspPolicy
{
    /// <summary>Clave de <c>HttpContext.Items</c> con el nonce de la respuesta.</summary>
    public const string NonceItem = "sbrain.csp-nonce";

    /// <summary>Genera un nonce aleatorio de 128 bits en base64.</summary>
    public static string NewNonce() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(16));

    /// <summary>Valor de la cabecera <c>Content-Security-Policy</c> para el nonce dado.</summary>
    public static string Build(string nonce) =>
        $"default-src 'self'; script-src 'self' 'nonce-{nonce}'; script-src-elem 'self' 'nonce-{nonce}'; " +
        $"style-src 'self' 'nonce-{nonce}'; style-src-attr 'unsafe-inline'; img-src 'self' data:; " +
        "connect-src 'self'; frame-src 'self'; object-src 'none'; base-uri 'self'; form-action 'self'; " +
        "frame-ancestors 'none'";
}
