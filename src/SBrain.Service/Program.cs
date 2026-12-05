using SBrain.Service;
using SBrain.Vault;

var builder = WebApplication.CreateBuilder(args);
var paths = builder.Configuration.GetSection("SBrain");
var configDirectory = paths["ConfigDirectory"] ?? "/config";
var options = InstallationOptions.Load(Path.Combine(configDirectory, "repos.yaml"),
    Path.Combine(configDirectory, "settings.yaml"), paths["DataDirectory"] ?? "/data");
builder.WebHost.ConfigureKestrel(kestrel => kestrel.ListenLocalhost(8443, listen => listen.UseHttps()));
builder.Services.AddSingleton(options);
builder.Services.AddSingleton(_ => new InstallationState(options.DataDirectory));
builder.Services.AddSingleton(TimeProvider.System);
if (paths["MermaidDirectory"] is { Length: > 0 } mermaid)
{
    builder.Services.AddSingleton<IMermaidValidator>(_ => new NodeMermaidValidator(mermaid));
}
builder.Services.AddSingleton<VaultInstallation>();
builder.Services.AddHostedService(provider => provider.GetRequiredService<VaultInstallation>());
ServiceApi.Add(builder.Services, ServiceVersion.Api);
var app = builder.Build();
ServiceApi.Map(app, ServiceVersion.ApiPath, ServiceVersion.Api, ServiceVersion.McpContract);
await app.RunAsync();
