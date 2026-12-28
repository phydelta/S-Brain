using System.Net;
using System.Net.Http.Headers;
using System.Net.Security;
using System.Reflection;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace SBrain.Mcp;

/// <summary>Respuesta de la API: el cuerpo JSON si tuvo éxito, o un error del catálogo (MCP-016).</summary>
internal sealed record ServiceReply(JsonObject? Body, JsonObject? Error)
{
    internal static ServiceReply Fail(string code, string message, JsonNode? details = null)
    {
        var error = new JsonObject { ["code"] = code, ["message"] = message };
        if (details is not null)
        {
            error["details"] = details;
        }
        return new(null, new JsonObject { ["error"] = error });
    }
}

/// <summary>Cliente HTTP de la API <c>/api/v1/</c>. No guarda estado de dominio entre llamadas (MCP-002, MCP-010).</summary>
internal sealed class ServiceClient(HttpClient http)
{
    /// <summary>Versión mayor de la API HTTP que entiende este proceso (DEP-037).</summary>
    internal const int ApiMajor = 1;

    internal static HttpClient CreateHttp(AdapterOptions options)
    {
        var handler = new SocketsHttpHandler { AllowAutoRedirect = false, PooledConnectionLifetime = TimeSpan.FromMinutes(5) };
        if (options.CaFile is { } caFile)
        {
            var authority = X509CertificateLoader.LoadCertificateFromFile(caFile);
            handler.SslOptions.RemoteCertificateValidationCallback = (_, certificate, _, errors) =>
            {
                if (certificate is null || (errors & ~SslPolicyErrors.RemoteCertificateChainErrors) != 0)
                {
                    return false;
                }
                using var chain = new X509Chain();
                chain.ChainPolicy.TrustMode = X509ChainTrustMode.CustomRootTrust;
                chain.ChainPolicy.CustomTrustStore.Add(authority);
                chain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
                return chain.Build(new X509Certificate2(certificate));
            };
        }
        return Configure(new HttpClient(handler), options);
    }

    internal static HttpClient Configure(HttpClient client, AdapterOptions options)
    {
        var root = options.ServiceUrl.AbsoluteUri.TrimEnd('/') + "/api/v1/";
        client.BaseAddress = new Uri(root);
        client.Timeout = Timeout.InfiniteTimeSpan;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", options.Token);
        client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("sbrain-mcp", AdapterVersion.System));
        return client;
    }

    internal async Task<ServiceReply> StatusAsync(CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "status");
        return await SendAsync(request, cancellationToken);
    }

    internal async Task<ServiceReply> PostAsync(string path, JsonObject body, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, path)
        {
            Content = new StringContent(body.ToJsonString(McpJson.Options), System.Text.Encoding.UTF8, "application/json")
        };
        return await SendAsync(request, cancellationToken);
    }

    internal async Task<ServiceReply> UploadAsync(Stream content, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "uploads") { Content = new StreamContent(content) };
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        if (content.CanSeek)
        {
            request.Content.Headers.ContentLength = content.Length;
        }
        return await SendAsync(request, cancellationToken);
    }

    /// <summary>Abre una descarga ofrecida por la API. El llamante libera la respuesta.</summary>
    internal async Task<(HttpResponseMessage? Response, ServiceReply? Error)> DownloadAsync(string id,
        CancellationToken cancellationToken)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, "files/" + Uri.EscapeDataString(id));
        HttpResponseMessage response;
        try
        {
            response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        }
        catch (Exception error) when (Unavailable(error, cancellationToken))
        {
            return (null, ConnectionFailed());
        }
        if (response.IsSuccessStatusCode)
        {
            return (response, null);
        }
        using (response)
        {
            return (null, await ReadAsync(response, cancellationToken));
        }
    }

    private async Task<ServiceReply> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        try
        {
            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            return await ReadAsync(response, cancellationToken);
        }
        catch (Exception error) when (Unavailable(error, cancellationToken))
        {
            return ConnectionFailed();
        }
    }

    private static bool Unavailable(Exception error, CancellationToken cancellationToken) =>
        error is HttpRequestException or IOException ||
        error is TaskCanceledException && !cancellationToken.IsCancellationRequested;

    private static ServiceReply ConnectionFailed() =>
        ServiceReply.Fail("service-unavailable", "No se pudo conectar con el servicio de S-Brain.");

    private static async Task<ServiceReply> ReadAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        JsonNode? body = null;
        try
        {
            var text = await response.Content.ReadAsStringAsync(cancellationToken);
            body = text.Length > 0 ? JsonNode.Parse(text) : null;
        }
        catch (JsonException)
        {
        }
        if (response.IsSuccessStatusCode)
        {
            return body is JsonObject value
                ? new(value, null)
                : ServiceReply.Fail("service-unavailable", "El servicio devolvió una respuesta no reconocida.");
        }
        if (response.StatusCode == HttpStatusCode.Unauthorized)
        {
            return ServiceReply.Fail("unauthorized", "El servicio rechazó el token del agente.");
        }
        if (body is JsonObject envelope && envelope["error"] is JsonObject error &&
            error["code"] is JsonValue code && code.GetValueKind() == JsonValueKind.String &&
            error["message"] is JsonValue)
        {
            return new(null, new JsonObject { ["error"] = error.DeepClone() });
        }
        return ServiceReply.Fail("service-unavailable",
            $"El servicio respondió HTTP {(int)response.StatusCode} sin un error reconocible.");
    }
}

internal static class AdapterVersion
{
    /// <summary>Versión del sistema (DEP-045), con el sufijo de una versión preliminar y sin el commit de la compilación.</summary>
    internal static string System { get; } =
        typeof(AdapterVersion).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!
            .InformationalVersion.Split('+')[0];
}

internal static class McpJson
{
    internal static JsonSerializerOptions Options { get; } = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = false
    };
}
