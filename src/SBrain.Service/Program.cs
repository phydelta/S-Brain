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
    {
        if (options.AllowHttp)
        {
            kestrel.ListenAnyIP(options.HttpPort);
        }
        else
        {
            var certificate = "/run/secrets/tls.crt";
            var key = "/run/secrets/tls.key";
            if (!File.Exists(certificate) || !File.Exists(key))
            {
                throw new InvalidOperationException("HTTPS requiere /run/secrets/tls.crt y /run/secrets/tls.key.");
            }
            kestrel.ListenAnyIP(options.HttpsPort, listen => listen.UseHttps(certificate, key));
        }
    });
}
else
{
    builder.WebHost.ConfigureKestrel(kestrel =>
    {
        if (options.AllowHttp)
        {
            kestrel.ListenLocalhost(options.HttpPort);
        }
        else
        {
            var certificate = "/run/secrets/tls.crt";
            var key = "/run/secrets/tls.key";
            if (!File.Exists(certificate) || !File.Exists(key))
            {
                throw new InvalidOperationException("HTTPS requiere /run/secrets/tls.crt y /run/secrets/tls.key.");
            }
            kestrel.ListenLocalhost(options.HttpsPort, listen => listen.UseHttps(certificate, key));
        }
    });
}
builder.Services.Configure<HostOptions>(host => host.ShutdownTimeout = TimeSpan.FromSeconds(30));
builder.Services.AddSingleton(options);
builder.Services.AddSingleton(_ => new InstallationState(options.DataDirectory));
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<InstallationBackup>();
builder.Services.AddHostedService(provider => provider.GetRequiredService<InstallationBackup>());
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
    context.Response.Headers["Referrer-Policy"] = "same-origin";
    if (options.AllowHttp)
    {
        context.Response.Headers["X-SBrain-Insecure-Transport"] = "authorized";
    }
    if (!HttpMethods.IsGet(context.Request.Method) &&
        !HttpMethods.IsHead(context.Request.Method) &&
        !HttpMethods.IsOptions(context.Request.Method) &&
        !context.Request.Path.StartsWithSegments("/api"))
    {
        if (context.Request.Headers.Origin.Count > 0)
        {
            var origin = context.Request.Headers.Origin.ToString();
            var expected = $"{context.Request.Scheme}://{context.Request.Host}";
            if (!Uri.TryCreate(origin, UriKind.Absolute, out var originUri) ||
                !string.Equals(originUri.GetLeftPart(UriPartial.Authority), expected, StringComparison.OrdinalIgnoreCase))
            {
                context.Response.StatusCode = StatusCodes.Status403Forbidden;
                await context.Response.WriteAsync("Origen no autorizado.");
                return;
            }
        }
    }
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
    if (!await antiforgery.IsRequestValidAsync(context))
    {
        // Token antifalsificación ausente o inválido: 400 sin detalles.
        return Results.Text("Solicitud no válida.", "text/plain; charset=utf-8",
            statusCode: StatusCodes.Status400BadRequest);
    }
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
    .AddAuthenticationSchemes("OwnerCookie"));

app.MapGet("/owner/agents", (InstallationState state) =>
    Results.Ok(state.ListAgents())).RequireAuthorization(policy => policy.RequireAuthenticatedUser()
    .AddAuthenticationSchemes("OwnerCookie"));

app.MapPost("/owner/agents", async (HttpContext context, InstallationState state, TimeProvider clock) =>
{
    var form = await context.Request.ReadFormAsync();
    var name = form["name"].ToString();
    var expiry = form["expiry"].ToString() switch
    {
        "30" => (int?)30,
        "90" => 90,
        "365" => 365,
        "" => null,
        _ => -1
    };
    if (name.Length is < 1 or > 64 || expiry == -1)
    {
        return Results.BadRequest(new { error = "invalid-arguments" });
    }
    try
    {
        var token = state.IssueAgent(name, expiry, clock.GetUtcNow());
        return Results.Ok(new { token });
    }
    catch (ArgumentException)
    {
        return Results.BadRequest(new { error = "invalid-arguments" });
    }
}).RequireAuthorization(policy => policy.RequireAuthenticatedUser()
    .AddAuthenticationSchemes("OwnerCookie"));

app.MapPost("/owner/agents/{name}/revoke", (string name, InstallationState state) =>
    state.RevokeAgent(name) ? Results.NoContent() : Results.NotFound())
    .RequireAuthorization(policy => policy.RequireAuthenticatedUser()
    .AddAuthenticationSchemes("OwnerCookie"));

app.MapPost("/owner/password", async (HttpContext context, InstallationState state,
    TimeProvider clock) =>
{
    var form = await context.Request.ReadFormAsync();
    var current = form["current"].ToString();
    var replacement = form["replacement"].ToString();
    var address = context.Connection.RemoteIpAddress?.ToString() ?? "desconocida";
    if (!state.AuthenticateOwner(current, address, clock.GetUtcNow()))
    {
        return Results.StatusCode(StatusCodes.Status403Forbidden);
    }
    try
    {
        state.SetOwnerPassword(replacement, clock.GetUtcNow());
        await context.SignOutAsync("OwnerCookie");
        return Results.Redirect("/login");
    }
    catch (ArgumentException)
    {
        return Results.BadRequest(new { error = "invalid-arguments" });
    }
}).RequireAuthorization(policy => policy.RequireAuthenticatedUser()
    .AddAuthenticationSchemes("OwnerCookie"));

app.MapPost("/owner/backups", (InstallationBackup backup) =>
{
    try
    {
        return Results.Ok(new { path = backup.CreateNow() });
    }
    catch (IOException)
    {
        return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
    }
}).RequireAuthorization(policy => policy.RequireAuthenticatedUser()
    .AddAuthenticationSchemes("OwnerCookie"));

app.MapPost("/owner/repositories/{id}/bundle", async (string id, VaultInstallation installation,
    CancellationToken cancellationToken) =>
{
    try
    {
        var path = await installation.BundlePendingAsync(id, cancellationToken);
        return path is null ? Results.Ok(new { bundle = (string?)null }) : Results.Ok(new { bundle = path });
    }
    catch (Exception error) when (error is IOException or KeyNotFoundException)
    {
        return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
    }
}).RequireAuthorization(policy => policy.RequireAuthenticatedUser()
    .AddAuthenticationSchemes("OwnerCookie"));

app.MapPost("/owner/repositories/{id}/adopt", async (string id, HttpContext context,
    VaultInstallation installation, CancellationToken cancellationToken) =>
{
    var form = await context.Request.ReadFormAsync();
    if (form["confirm"].ToString() != "true")
    {
        return Results.BadRequest(new { error = "invalid-arguments" });
    }
    try
    {
        var bundle = await installation.AdoptRemoteAsync(id, true, cancellationToken);
        return Results.Ok(new { bundle });
    }
    catch (InvalidOperationException)
    {
        return Results.Conflict(new { error = "adoption-requires-stopped-sync" });
    }
}).RequireAuthorization(policy => policy.RequireAuthenticatedUser()
    .AddAuthenticationSchemes("OwnerCookie"));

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
