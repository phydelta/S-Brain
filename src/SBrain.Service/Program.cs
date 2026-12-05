using SBrain.Service;
using SBrain.Vault;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.DataProtection;
using System.Security.Claims;

var builder = WebApplication.CreateBuilder(args);
var paths = builder.Configuration.GetSection("SBrain");
var configDirectory = paths["ConfigDirectory"] ?? "/config";
var options = InstallationOptions.Load(Path.Combine(configDirectory, "repos.yaml"),
    Path.Combine(configDirectory, "settings.yaml"), paths["DataDirectory"] ?? "/data");
if (args is ["password", "set"])
{
    var state = new InstallationState(options.DataDirectory);
    var first = Console.ReadLine();
    var second = Console.ReadLine();
    if (string.IsNullOrEmpty(first) || first != second)
    {
        throw new InvalidOperationException("Las dos entradas de contraseña deben coincidir.");
    }
    state.SetOwnerPassword(first, TimeProvider.System.GetUtcNow());
    state.Dispose();
    return;
}
if (paths["Docker"] == "1")
{
    builder.WebHost.ConfigureKestrel(kestrel =>
        kestrel.ListenAnyIP(8443, listen => listen.UseHttps()));
}
else
{
    builder.WebHost.ConfigureKestrel(kestrel =>
        kestrel.ListenLocalhost(8443, listen => listen.UseHttps()));
}
builder.Services.AddSingleton(options);
builder.Services.AddSingleton(_ => new InstallationState(options.DataDirectory));
builder.Services.AddSingleton(TimeProvider.System);
if (paths["MermaidDirectory"] is { Length: > 0 } mermaid)
{
    builder.Services.AddSingleton<IMermaidValidator>(_ => new NodeMermaidValidator(mermaid));
}
builder.Services.AddSingleton<VaultInstallation>();
builder.Services.AddHostedService(provider => provider.GetRequiredService<VaultInstallation>());
builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents();
builder.Services.AddCascadingAuthenticationState();
builder.Services.AddAuthorization();
builder.Services.AddAntiforgery();
builder.Services.AddDataProtection()
    .PersistKeysToFileSystem(new DirectoryInfo(Path.Combine(paths["DataDirectory"] ?? "/data", "dataprotection")))
    .SetApplicationName("sbrain");
builder.Services.AddAuthentication("OwnerCookie")
    .AddCookie("OwnerCookie", options =>
    {
        options.Cookie.Name = "sbrain-owner";
        options.Cookie.HttpOnly = true;
        options.Cookie.SameSite = SameSiteMode.Strict;
        options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
        options.SlidingExpiration = true;
        options.ExpireTimeSpan = TimeSpan.FromDays(7);
        options.LoginPath = "/login";
        options.LogoutPath = "/logout";
        options.Events.OnValidatePrincipal = context =>
        {
            var state = context.HttpContext.RequestServices.GetRequiredService<InstallationState>();
            var epoch = context.Principal?.FindFirstValue("sbrain_epoch");
            if (!long.TryParse(epoch, out var sessionEpoch) || sessionEpoch != state.PasswordEpoch())
            {
                context.RejectPrincipal();
            }
            return Task.CompletedTask;
        };
    });
ServiceApi.Add(builder.Services, ServiceVersion.Api);
var app = builder.Build();
app.Use(async (context, next) =>
{
    context.Response.Headers["Content-Security-Policy"] =
        "default-src 'self'; script-src 'self'; script-src-elem 'self'; style-src 'self'; style-src-attr 'unsafe-inline'; img-src 'self' data:; connect-src 'self'; frame-src 'self'; object-src 'none'; base-uri 'self'; form-action 'self'; frame-ancestors 'none'";
    context.Response.Headers["X-Content-Type-Options"] = "nosniff";
    context.Response.Headers["Referrer-Policy"] = "no-referrer";
    await next();
});
app.UseStaticFiles();
app.UseAuthentication();
app.UseAuthorization();
app.UseAntiforgery();
ServiceApi.Map(app, ServiceVersion.ApiPath, ServiceVersion.Api, ServiceVersion.McpContract);

app.MapGet("/login", (InstallationState state, HttpContext context, IAntiforgery antiforgery) =>
{
    var setup = !state.HasOwnerPassword();
    var note = setup
        ? "La contraseña todavía no está fijada. Ejecute `sbrain password set` dentro del servicio."
        : "";
    var token = antiforgery.GetAndStoreTokens(context).RequestToken;
    return Results.Content(OwnerLoginHtml(note, token), "text/html; charset=utf-8");
}).AllowAnonymous();

app.MapPost("/login", async (HttpContext context, InstallationState state, TimeProvider clock,
    IAntiforgery antiforgery) =>
{
    await antiforgery.ValidateRequestAsync(context);
    var form = await context.Request.ReadFormAsync();
    var address = context.Connection.RemoteIpAddress?.ToString() ?? "desconocida";
    var password = form["password"].ToString();
    if (!state.HasOwnerPassword())
    {
        return Results.Redirect("/login");
    }
    if (!state.AuthenticateOwner(password, address, clock.GetUtcNow()))
    {
        return Results.Redirect("/login?error=credenciales");
    }
    var epoch = state.PasswordEpoch();
    var principal = new ClaimsPrincipal(new ClaimsIdentity([
        new Claim(ClaimTypes.Name, "Propietario"),
        new Claim("sbrain_epoch", epoch.ToString())
    ], "OwnerCookie"));
    await context.SignInAsync("OwnerCookie", principal, new()
    {
        IsPersistent = true,
        IssuedUtc = clock.GetUtcNow(),
        ExpiresUtc = clock.GetUtcNow().AddDays(30),
        AllowRefresh = true
    });
    return Results.Redirect("/");
}).AllowAnonymous();

app.MapPost("/logout", async (HttpContext context) =>
{
    await context.SignOutAsync("OwnerCookie");
    return Results.Redirect("/login");
}).RequireAuthorization(policy => policy.RequireAuthenticatedUser()
    .AddAuthenticationSchemes("OwnerCookie")).DisableAntiforgery();

app.MapRazorComponents<SBrain.Service.Components.App>()
    .AddInteractiveServerRenderMode();
await app.RunAsync();

static string OwnerLoginHtml(string note, string? token)
{
    var escaped = note.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");
    return $$"""
<!doctype html>
<html lang="es">
<head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1"><title>S-Brain — Inicio de sesión</title></head>
<body>
<main>
<h1>S-Brain</h1>
<p>{{escaped}}</p>
<form method="post" action="/login">
<input name="__RequestVerificationToken" type="hidden" value="{{token}}">
<label for="password">Contraseña</label>
<input id="password" name="password" type="password" autocomplete="current-password" minlength="12" required>
<button type="submit">Entrar</button>
</form>
</main>
</body>
</html>
""";
}
