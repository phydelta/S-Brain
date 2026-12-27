using SBrain.Vault;

namespace SBrain.Service;

/// <summary>Imágenes de <c>raw/assets/</c> para los embeds de una página (LNK-004), con las garantías de
/// <see cref="SourceDownload"/>: solo para el propietario, como adjunto y en un entorno aislado (SEC-039).</summary>
internal static class ImageDownload
{
    internal static void Map(IEndpointRouteBuilder app) =>
        app.MapGet("/owner/images/{vault}/{**path}", (string vault, string path, ServiceContent content,
                InstallationOptions options, HttpContext context) =>
            {
                var snapshot = content.Read();
                if (snapshot.Find(vault) is not { } target || !snapshot.Images(target).Contains(path))
                {
                    return Results.NotFound();
                }
                Stream stream;
                try
                {
                    stream = SourceRepository.OpenForInspection(target.Vault.RepositoryPath, options.RawFileBytes)
                        .OpenRawFile(target.Vault, "raw/assets/" + path, target.Commit);
                }
                catch (IOException)
                {
                    return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
                }
                context.Response.Headers.ContentSecurityPolicy = "sandbox";
                // Un fichero de raw/ no cambia ni se reutiliza su nombre (VAULT-024): la vista previa no lo pide otra vez.
                context.Response.Headers.CacheControl = "private, max-age=3600";
                return Results.Stream(stream, ProposalDownload.Mime(path), Path.GetFileName(path));
            })
            .RequireAuthorization(policy => policy.RequireAuthenticatedUser().AddAuthenticationSchemes("OwnerCookie"));
}
