using SBrain.Service;
using SBrain.Vault;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.AspNetCore.Server.Kestrel.Https;
using System.Net.Security;
using System.Security.Claims;

// Con ella, ASP.NET Core aceptaría X-Forwarded-For de cualquiera antes del filtro de redes (DEP-032).
Environment.SetEnvironmentVariable("ASPNETCORE_FORWARDEDHEADERS_ENABLED", null);

// Los argumentos de la orden no son configuración: leerlos como tal podría fallar y mostrar una contraseña.
var builder = WebApplication.CreateBuilder(PasswordCommand.Matches(args) ? [] : args);
var paths = builder.Configuration.GetSection("SBrain");
if (PasswordCommand.Matches(args))
{
    return PasswordCommand.Run(args, paths["DataDirectory"] ?? "/data");
}
var configDirectory = paths["ConfigDirectory"] ?? "/config";
var options = InstallationOptions.Load(Path.Combine(configDirectory, "repos.yaml"),
    Path.Combine(configDirectory, "settings.yaml"), paths["DataDirectory"] ?? "/data",
    paths["SecretsDirectory"] ?? "/run/secrets");
var certificate = options.AllowHttp ? ServiceCertificate.None : ServiceCertificate.Load(options.SecretsDirectory);
builder.WebHost.ConfigureKestrel(kestrel =>
{
    void Listen(int port, Action<ListenOptions> configure)
    {
        if (paths["Docker"] == "1")
        {
            kestrel.ListenAnyIP(port, configure);
        }
        else
        {
            kestrel.ListenLocalhost(port, configure);
        }
    }

    if (options.AllowHttp)
    {
        Listen(options.HttpPort, _ => { });
    }
    else
    {
        // En cada conexión, el certificado en uso: puede renovarse sin reiniciar (DEP-030).
        var certificates = kestrel.ApplicationServices.GetRequiredService<CertificateReloader>();
        Listen(options.HttpsPort, listen => listen.UseHttps(new TlsHandshakeCallbackOptions
        {
            OnConnection = _ => ValueTask.FromResult(new SslServerAuthenticationOptions
            {
                ServerCertificateContext = certificates.Current.Context
            })
        }));
    }
});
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
builder.Services.AddHttpContextAccessor();
builder.Services.AddLocalization(localization => localization.ResourcesPath = "Resources");
// Ph4Blazor con el tema Bootstrap y el estilo «tinta y marcador» (UI-073, UI-074); la cookie del tema se lee en el servidor
// para que el primer HTML ya salga en claro u oscuro sin parpadeo.
builder.Services.AddPh4Blazor(WebTheme.Configure)
    .AddBootstrapTheme()
    .UseThemeCookie((provider, name) =>
        provider.GetRequiredService<IHttpContextAccessor>().HttpContext?.Request.Cookies[name]);
// Datos del marco común de la web (UI-002, UI-058 a UI-062), tras interfaces para poder simularlos en las pruebas.
builder.Services.AddSingleton<IShellData, ShellData>();
builder.Services.AddSingleton<IVaultNavigation, VaultNavigationData>();
builder.Services.AddSingleton<IShellSearch, ShellSearch>();
builder.Services.AddSingleton(provider => new CertificateReloader(certificate, options.SecretsDirectory,
    provider.GetRequiredService<TimeProvider>(), provider.GetRequiredService<ILogger<CertificateReloader>>()));
builder.Services.AddHostedService(provider => provider.GetRequiredService<CertificateReloader>());
builder.Services.AddSingleton<IVolumeSpace, VolumeSpace>();
builder.Services.AddSingleton<IInstallationSignalSource, ServiceSignalSource>();
builder.Services.AddSingleton<IInstallationNotices, InstallationNotices>();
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
                RecentPages.Forget(context.HttpContext);
            }
            return Task.CompletedTask;
        };
    });
ServiceApi.Add(builder.Services, ServiceVersion.Api);
// Edición de páginas en la web (UI-032 a UI-042): valida, previsualiza y guarda con las rutas del núcleo.
builder.Services.AddSingleton<PageEditing>();
builder.Services.AddSingleton<SourceRegistrar>();
builder.Services.AddSingleton<ConflictDesk>();
builder.Services.AddSingleton<ProposalDesk>();
builder.Services.AddSingleton<RepositoryDesk>();
builder.Services.AddSingleton<OperationDesk>();
builder.Services.AddSingleton<LintDesk>();
builder.Services.AddSingleton<AgentDesk>();
builder.Services.AddSingleton(_ => new McpDownloads(paths["McpDirectory"]));
builder.Services.AddSingleton<PageReview>();
builder.Services.AddSingleton<VaultRulesEditing>();
builder.Services.AddSingleton<ImageIntake>();
builder.Services.AddScoped<RecentPages>();
builder.Services.AddScoped<LintLauncher>();
builder.Services.AddScoped<NewPageLauncher>();
builder.Services.AddScoped<OperationLauncher>();
var app = builder.Build();
// Lo primero: una petición de una red no permitida no llega a nada más, tampoco a los ficheros estáticos ni a Blazor.
var network = options.Network;
app.Use((HttpContext context, RequestDelegate next) => network.InvokeAsync(context, next, app.Logger));
app.Use(async (context, next) =>
{
    var nonce = CspPolicy.NewNonce();
    context.Items[CspPolicy.NonceItem] = nonce;
    context.Response.Headers["Content-Security-Policy"] = CspPolicy.Build(nonce);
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
// Páginas 404 y 500 solo para peticiones de navegación de la web (GET/HEAD). La API, los endpoints
// del propietario, el cierre de sesión y los recursos de Blazor conservan su respuesta original.
app.UseWhen(context =>
    (HttpMethods.IsGet(context.Request.Method) || HttpMethods.IsHead(context.Request.Method))
    && !new[] { "/api", "/owner", "/logout", "/_blazor", "/_framework", "/_content" }
        .Any(prefijo => context.Request.Path.StartsWithSegments(prefijo)), web =>
{
    web.UseExceptionHandler("/error", createScopeForErrors: true);
    web.UseStatusCodePagesWithReExecute("/not-found");
});
app.UseRequestLocalization(new RequestLocalizationOptions()
    .SetDefaultCulture("es")
    .AddSupportedCultures(InterfaceLanguage.Supported)
    .AddSupportedUICultures(InterfaceLanguage.Supported));
// El enrutamiento va aquí, y no al principio, para que la reejecución de las páginas de error (/error, /not-found)
// vuelva a elegir endpoint.
app.UseRouting();
app.MapStaticAssets();
app.UseAuthentication();
app.UseAuthorization();
app.UseAntiforgery();
ServiceApi.Map(app, ServiceVersion.ApiPath, ServiceVersion.Api, ServiceVersion.McpContract);

// Sin exigir sesión: si ya ha caducado, también hay que borrar lo que guarda el navegador (UI-076).
app.MapPost("/logout", async (HttpContext context) =>
{
    await context.SignOutAsync("OwnerCookie");
    RecentPages.Forget(context);
    return Results.Redirect("/login");
}).AllowAnonymous();

app.MapGet("/owner/agents", (InstallationState state) =>
    Results.Ok(state.ListAgents())).RequireAuthorization(policy => policy.RequireAuthenticatedUser()
    .AddAuthenticationSchemes("OwnerCookie"));

app.MapPost("/owner/agents", async (HttpContext context, AgentDesk desk) =>
{
    var form = await context.Request.ReadFormAsync();
    var expiry = form["expiry"].ToString() switch
    {
        "30" => (int?)30,
        "90" => 90,
        "365" => 365,
        "" => null,
        _ => -1
    };
    var issue = desk.Issue(form["name"].ToString(), expiry);
    return issue.Problem switch
    {
        null => Results.Ok(new { token = issue.Token }),
        AgentIssueProblem.NameTaken => Results.Conflict(new { error = "name-taken" }),
        AgentIssueProblem.StorageFull => StorageFull(),
        _ => Results.BadRequest(new { error = "invalid-arguments" })
    };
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
        RecentPages.Forget(context);
        return Results.Redirect("/login");
    }
    catch (ArgumentException)
    {
        return Results.BadRequest(new { error = "invalid-arguments" });
    }
}).RequireAuthorization(policy => policy.RequireAuthenticatedUser()
    .AddAuthenticationSchemes("OwnerCookie"));

SourceDownload.Map(app);
ImageDownload.Map(app);
InterfaceLanguage.Map(app);
ProposalDownload.Map(app);
McpDownloads.Map(app);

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
    catch (StorageFullException)
    {
        return StorageFull();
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
    catch (StorageFullException)
    {
        return StorageFull();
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
return 0;

static IResult StorageFull() =>
    Results.Json(new { error = "storage-full" }, statusCode: StatusCodes.Status507InsufficientStorage);
