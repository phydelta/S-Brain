using Microsoft.AspNetCore.Localization;

namespace SBrain.Service;

/// <summary>Cambio del idioma de la interfaz (UI-007). Sin elegir, manda el del navegador; la elección se recuerda en una cookie.</summary>
internal static class InterfaceLanguage
{
    internal static readonly string[] Supported = ["es", "en"];

    internal static void Map(IEndpointRouteBuilder app) => app.MapPost("/idioma", async (HttpContext context) =>
    {
        var form = await context.Request.ReadFormAsync();
        var (language, back) = (form["idioma"].ToString(), form["volver"].ToString());
        if (!Supported.Contains(language))
        {
            return Results.BadRequest();
        }
        context.Response.Cookies.Append(CookieRequestCultureProvider.DefaultCookieName,
            CookieRequestCultureProvider.MakeCookieValue(new RequestCulture(language)), new()
            {
                MaxAge = TimeSpan.FromDays(400), IsEssential = true, HttpOnly = true, SameSite = SameSiteMode.Lax,
                Secure = context.Request.IsHttps
            });
        return Results.LocalRedirect(IsLocal(back) ? back : "/");
    }).AllowAnonymous();

    private static bool IsLocal(string url) => url.StartsWith('/') && !url.StartsWith("//", StringComparison.Ordinal) &&
        !url.Contains('\\') && !url.Any(char.IsControl);
}
