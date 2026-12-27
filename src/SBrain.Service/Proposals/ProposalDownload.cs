using Microsoft.AspNetCore.StaticFiles;

namespace SBrain.Service;

/// <summary>Un fichero propuesto para <c>raw/</c> (UI-052), con las mismas garantías que <see cref="SourceDownload"/>
/// (SEC-039): solo el propietario, siempre como adjunto y en un entorno aislado. Una imagen se ve dentro de un
/// <c>&lt;img&gt;</c>, donde no ejecuta nada.</summary>
internal static class ProposalDownload
{
    private static readonly FileExtensionContentTypeProvider MimeTypes = new();

    public static string Mime(string path) =>
        MimeTypes.TryGetContentType(path, out var type) ? type : "application/octet-stream";

    public static void Map(IEndpointRouteBuilder app) =>
        app.MapGet("/owner/proposals/{id}/files/{index:int}", (string id, int index, VaultInstallation installation,
                HttpContext context) =>
            {
                if (installation.Proposals.Request(id)?.Changes is not { } changes || index < 0 || index >= changes.Count)
                {
                    return Results.NotFound();
                }
                context.Response.Headers.ContentSecurityPolicy = "sandbox";
                context.Response.Headers.CacheControl = "private, no-store";
                return Results.File(changes[index].Content, Mime(changes[index].Path), Path.GetFileName(changes[index].Path));
            })
            .RequireAuthorization(policy => policy.RequireAuthenticatedUser().AddAuthenticationSchemes("OwnerCookie"));
}
