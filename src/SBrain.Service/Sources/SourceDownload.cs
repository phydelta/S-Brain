using Microsoft.AspNetCore.StaticFiles;
using SBrain.Vault;

namespace SBrain.Service;

/// <summary>Descarga del original de una fuente desde la web (UI-030, SEC-039): autenticada con la cookie del
/// propietario (nunca con el token de un agente), siempre como adjunto y con <c>Content-Security-Policy: sandbox</c>,
/// de modo que un HTML o un SVG descargado no ejecuta nada en nuestro origen. Lee el mismo commit derivado y el mismo
/// camino (con Git LFS) que <c>get_source_file</c>.</summary>
internal static class SourceDownload
{
    private static readonly FileExtensionContentTypeProvider MimeTypes = new();

    public static void Map(IEndpointRouteBuilder app) =>
        app.MapGet("/owner/sources/{vault}/{citeKey}/original", (string vault, string citeKey, ServiceContent content,
                InstallationOptions options, HttpContext context) =>
            {
                var snapshot = content.Read();
                if (snapshot.Find(vault) is not { } target || snapshot.Catalogs[vault].Find(citeKey) is not { } source)
                {
                    return Results.NotFound();
                }
                Stream stream;
                try
                {
                    stream = SourceRepository.OpenForInspection(target.Vault.RepositoryPath, options.RawFileBytes)
                        .OpenOriginal(target.Vault, citeKey, target.Commit);
                }
                catch (IOException)
                {
                    return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
                }
                context.Response.Headers.ContentSecurityPolicy = "sandbox";
                context.Response.Headers.CacheControl = "private, no-store";
                var mime = MimeTypes.TryGetContentType(source.Path, out var type) ? type : "application/octet-stream";
                // Con nombre de fichero, Results.Stream responde con Content-Disposition: attachment.
                return Results.Stream(stream, mime, Path.GetFileName(source.Path));
            })
            .RequireAuthorization(policy => policy.RequireAuthenticatedUser().AddAuthenticationSchemes("OwnerCookie"));
}
