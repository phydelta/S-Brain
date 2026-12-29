using System.Security.Cryptography;

namespace SBrain.Service;

/// <summary>Una plataforma del proceso MCP (NFR-044) con el nombre de su ejecutable.</summary>
internal sealed record McpPlatform(string Rid, string Name)
{
    public bool Windows => Rid.StartsWith("win-", StringComparison.Ordinal);
    public bool MacOS => Rid.StartsWith("osx-", StringComparison.Ordinal);
    public string FileName => Windows ? "sbrain-mcp.exe" : "sbrain-mcp";
}

internal sealed record McpExecutable(McpPlatform Platform, long Size, string Sha256);

/// <summary>
/// Ejecutables del proceso MCP que lleva la imagen (DEP-014, DEP-033), en <c>{carpeta}/{rid}/</c>, y su descarga con la
/// sesión del propietario. El SHA-256 se calcula del mismo fichero que se sirve, una vez: la imagen no cambia.
/// </summary>
internal sealed class McpDownloads(string? directory)
{
    internal static readonly IReadOnlyList<McpPlatform> Platforms =
    [
        new("win-x64", "Windows (x64)"), new("win-arm64", "Windows (arm64)"),
        new("osx-arm64", "macOS (Apple Silicon)"), new("osx-x64", "macOS (Intel)"),
        new("linux-x64", "Linux (x64)"), new("linux-arm64", "Linux (arm64)")
    ];

    private readonly Lazy<Task<IReadOnlyList<McpExecutable>>> _executables = new(() => Task.Run(() => Read(directory)));

    /// <summary>Los ejecutables que hay; ninguno si el servicio no se ejecuta desde la imagen.</summary>
    public Task<IReadOnlyList<McpExecutable>> ListAsync() => _executables.Value;

    public static void Map(IEndpointRouteBuilder app) =>
        app.MapGet("/owner/mcp/{rid}", (string rid, McpDownloads downloads, HttpContext context) =>
            {
                if (Platforms.FirstOrDefault(item => item.Rid == rid) is not { } platform ||
                    downloads.Find(platform) is not { } path)
                {
                    return Results.NotFound();
                }
                context.Response.Headers.ContentSecurityPolicy = "sandbox";
                context.Response.Headers.CacheControl = "private, no-store";
                return Results.File(path, "application/octet-stream", platform.FileName);
            })
            .RequireAuthorization(policy => policy.RequireAuthenticatedUser().AddAuthenticationSchemes("OwnerCookie"));

    private string? Find(McpPlatform platform) => Find(directory, platform);

    private static string? Find(string? directory, McpPlatform platform) =>
        directory is { Length: > 0 } && Path.GetFullPath(Path.Combine(directory, platform.Rid, platform.FileName)) is var path &&
        File.Exists(path) ? path : null;

    private static IReadOnlyList<McpExecutable> Read(string? directory) =>
        Platforms.AsParallel().AsOrdered().Select(platform =>
        {
            if (Find(directory, platform) is not { } path)
            {
                return null;
            }
            using var file = File.OpenRead(path);
            return new McpExecutable(platform, file.Length, Convert.ToHexStringLower(SHA256.HashData(file)));
        }).OfType<McpExecutable>().ToArray();
}
