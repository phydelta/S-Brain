using System.Net;
using System.Net.Sockets;

namespace SBrain.Service;

/// <summary>Redes desde las que se admite una petición (SEC-001) y su dirección de origen tras un proxy (DEP-032).</summary>
internal sealed class NetworkAccess(IReadOnlyList<IPNetwork> allowed, IReadOnlyList<IPNetwork> trustedProxies)
{
    private const string ForwardedFor = "X-Forwarded-For";

    /// <summary>Loopback, privadas, de enlace local y la de algunas VPN (SEC-001).</summary>
    internal static IReadOnlyList<IPNetwork> DefaultAllowed { get; } =
    [
        .. new[]
        {
            "127.0.0.0/8", "::1/128", "10.0.0.0/8", "172.16.0.0/12", "192.168.0.0/16", "fc00::/7",
            "169.254.0.0/16", "fe80::/10", "100.64.0.0/10"
        }.Select(IPNetwork.Parse)
    ];

    /// <summary>Rechaza la petición sin procesarla si su origen no está permitido. Si lo está, <c>RemoteIpAddress</c> pasa
    /// a ser ese origen, que es también el que cuenta para los intentos de inicio de sesión (SEC-014).</summary>
    internal async Task InvokeAsync(HttpContext context, RequestDelegate next, ILogger logger)
    {
        var source = Source(context.Connection.RemoteIpAddress, context.Request.Headers[ForwardedFor]);
        if ((source is null || !Contains(allowed, source)) && !IsHealthCheck(context))
        {
            logger.LogWarning("Petición rechazada: {Address} no está en network.allowed.",
                source?.ToString() ?? "origen desconocido");
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            return;
        }
        context.Connection.RemoteIpAddress = source;
        await next(context);
    }

    /// <summary>Dirección de origen, o <c>null</c> si no se conoce. La cabecera solo cuenta si la pone un proxy de confianza:
    /// cada uno añade al final la dirección de la que recibe, así que vale la última que no es de otro proxy.</summary>
    internal IPAddress? Source(IPAddress? connection, IEnumerable<string?> forwardedFor)
    {
        var source = connection is null ? null : Normalize(connection);
        foreach (var hop in forwardedFor.SelectMany(line => (line ?? "").Split(',')).Reverse())
        {
            if (source is null || !Contains(trustedProxies, source))
            {
                break;
            }
            source = IPEndPoint.TryParse(hop.Trim(), out var address) ? Normalize(address.Address) : null;
        }
        return source;
    }

    /// <summary>Lee una red (<c>10.0.0.0/8</c>) o una dirección suelta.</summary>
    internal static bool TryParse(string text, out IPNetwork network)
    {
        network = default;
        var parts = text.Split('/');
        // La forma canónica descarta abreviaturas como «10» o «010.0.0.0», que .NET lee como otra dirección.
        if (parts.Length > 2 || !IPAddress.TryParse(parts[0], out var address) || parts[0].Contains('%') ||
            address.AddressFamily == AddressFamily.InterNetwork && address.ToString() != parts[0] ||
            address.IsIPv4MappedToIPv6)
        {
            return false;
        }
        return IPNetwork.TryParse(parts.Length == 2 ? text
            : $"{text}/{(address.AddressFamily == AddressFamily.InterNetwork ? 32 : 128)}", out network);
    }

    // La comprobación de salud de la imagen llega por loopback, que network.allowed puede no incluir. El estado
    // solo informa de disponibilidad y versiones.
    private static bool IsHealthCheck(HttpContext context) =>
        HttpMethods.IsGet(context.Request.Method) &&
        context.Request.Path.Equals(ServiceVersion.ApiPath + "/status", StringComparison.Ordinal) &&
        context.Connection.RemoteIpAddress is { } address && IPAddress.IsLoopback(Normalize(address)) &&
        !context.Request.Headers.ContainsKey(ForwardedFor);

    private static bool Contains(IReadOnlyList<IPNetwork> networks, IPAddress address) =>
        networks.Any(network => network.Contains(address));

    /// <summary>Sin representar IPv4 como IPv6 y sin el identificador de interfaz de las direcciones de enlace local.</summary>
    private static IPAddress Normalize(IPAddress address) =>
        address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : new IPAddress(address.GetAddressBytes());
}
