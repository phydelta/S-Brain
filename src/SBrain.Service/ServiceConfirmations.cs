using System.Collections.Concurrent;
using System.Security.Cryptography;
using Microsoft.AspNetCore.WebUtilities;
using SBrain.Vault;

namespace SBrain.Service;

/// <summary>Tokens de confirmación del primer paso de <c>delete_page</c> y <c>retire_source</c> (MCP-033). Solo están en
/// memoria: un reinicio los descarta y el agente repite el primer paso.</summary>
internal sealed class ServiceConfirmations(TimeProvider clock)
{
    internal static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(10);
    private readonly ConcurrentDictionary<string, Issued> _issued = new(StringComparer.Ordinal);

    internal (string Token, DateTimeOffset ExpiresAt) Issue(ConfirmedOperation operation,
        IReadOnlyList<VaultIncomingReference> references)
    {
        var now = clock.GetUtcNow();
        foreach (var expired in _issued.Where(item => item.Value.ExpiresAt <= now))
        {
            _issued.TryRemove(expired);
        }
        var token = WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(24));
        var issued = _issued[token] = new(operation, references, now + Lifetime);
        return (token, issued.ExpiresAt);
    }

    /// <summary>Consume el token, aunque no corresponda a la operación: es de un solo uso.</summary>
    /// <returns>Las referencias entrantes del primer paso, o <c>null</c> si no vale para esta operación.</returns>
    internal IReadOnlyList<VaultIncomingReference>? Take(string token, ConfirmedOperation operation) =>
        _issued.TryRemove(token, out var issued) && issued.ExpiresAt > clock.GetUtcNow() && issued.Operation == operation
            ? issued.References : null;

    private sealed record Issued(ConfirmedOperation Operation, IReadOnlyList<VaultIncomingReference> References,
        DateTimeOffset ExpiresAt);
}

/// <summary>A qué está ligado un token de confirmación.</summary>
/// <param name="Agent">Nombre del token de acceso que hizo la petición.</param>
/// <param name="Target">Slug de la página o ruta del fichero.</param>
/// <param name="Base">Versión del vault que leyó el agente.</param>
internal sealed record ConfirmedOperation(string Agent, string Tool, string Vault, string Target, string Base);
