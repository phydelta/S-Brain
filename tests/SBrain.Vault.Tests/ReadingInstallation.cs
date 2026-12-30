using System.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using SBrain.Service;
using SBrain.Service.Components.Lint;

namespace SBrain.Vault.Tests;

/// <summary>
/// Instalación real (sin red) sobre un repositorio local de <see cref="ReadingWorld"/>: el contenido se clona en
/// <c>data/repos/{id}</c> con el remoto configurado apuntando a un dominio <c>.invalid</c>, así que el servicio arranca
/// con los vaults ya derivados y su sincronización solo falla al resolver el nombre (nunca sale a internet).
/// </summary>
internal static class ReadingInstallation
{
    /// <summary>Servicios de los que dependen las vistas de un vault, sobre una instalación en proceso.</summary>
    internal static IServiceCollection AddVaultViews(this IServiceCollection services, RunningInstallation running) => services
        .AddSingleton(running.Content).AddSingleton(running.Installation)
        .AddSingleton(new LintDesk(running.Content, running.Installation))
        .AddSingleton(new PageReview(running.Content, running.Installation))
        .AddSingleton(new VaultRulesEditing(running.Content, running.Installation))
        .AddSingleton(new ImageIntake(running.Content, running.Installation, running.Options))
        .AddScoped<LintLauncher>()
        // bUnit no simula la lectura de document.cookie.
        .AddSingleton<WebShellTests.CookieDelNavegador>()
        .AddScoped(services => new RecentPages(services.GetRequiredService<WebShellTests.CookieDelNavegador>()));

    internal const string RepositoryId = "demo";
    internal const string RemoteUrl = "https://example.invalid/demo-vault.git";

    /// <summary>Clona <paramref name="source"/> en <c>{dataDirectory}/repos/{RepositoryId}</c> como lo dejaría el servicio.</summary>
    internal static void Seed(string source, string dataDirectory)
    {
        var target = Path.Combine(dataDirectory, "repos", RepositoryId);
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        var branch = Git(source, "rev-parse", "--abbrev-ref", "HEAD").Trim();
        Git(Path.GetDirectoryName(target)!, "clone", "--quiet", "--no-tags", "--single-branch", "--config", "core.autocrlf=false",
            "--branch", branch, "--origin", "origin", "--", source, target);
        Git(target, "checkout", "--quiet", "-B", "main");
        Git(target, "config", "remote.origin.fetch", "+refs/heads/main:refs/remotes/origin/main");
        Git(target, "update-ref", "refs/remotes/origin/main", "HEAD");
        Git(target, "branch", "--set-upstream-to=origin/main", "main");
        Git(target, "remote", "set-url", "origin", RemoteUrl);
        Git(target, "config", "user.name", "Pruebas S-Brain");
        Git(target, "config", "user.email", "pruebas@example.invalid");
        Git(target, "lfs", "install", "--local", "--skip-repo");
    }

    internal static string Git(string directory, params string[] arguments)
    {
        var start = new ProcessStartInfo("git")
        {
            WorkingDirectory = directory,
            RedirectStandardError = true,
            RedirectStandardOutput = true,
            StandardOutputEncoding = System.Text.Encoding.UTF8,
            StandardErrorEncoding = System.Text.Encoding.UTF8,
            UseShellExecute = false
        };
        start.Environment["GIT_TERMINAL_PROMPT"] = "0";
        start.Environment["GIT_LFS_SKIP_SMUDGE"] = "1";
        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }
        using var process = Process.Start(start) ?? throw new InvalidOperationException("No se inició git.");
        var stderr = process.StandardError.ReadToEndAsync();
        var output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        Assert.AreEqual(0, process.ExitCode, stderr.GetAwaiter().GetResult());
        return output;
    }
}

/// <summary>Instalación en proceso para las pruebas de componentes: <see cref="VaultInstallation"/> y
/// <see cref="ServiceContent"/> reales sobre la copia sembrada.</summary>
internal sealed class RunningInstallation : IAsyncDisposable
{
    private readonly DirectoryInfo _directory;

    private RunningInstallation(DirectoryInfo directory, VaultInstallation installation, ServiceContent content,
        InstallationOptions options, InstallationState state)
    {
        (_directory, Installation, Content, Options, State) = (directory, installation, content, options, state);
    }

    internal VaultInstallation Installation { get; }
    internal ServiceContent Content { get; }
    internal InstallationOptions Options { get; }

    /// <summary>Estado SQLite de la instalación (tokens de agente, contraseña): lo necesita una API alojada en proceso.</summary>
    internal InstallationState State { get; }

    /// <param name="mermaid">Validador Mermaid de la instalación (el de los candidatos de escritura); sin él, un bloque Mermaid
    /// no se puede guardar (<c>validator-unavailable</c>).</param>
    internal static async Task<RunningInstallation> StartAsync(ReadingWorld world, IMermaidValidator? mermaid = null)
    {
        var directory = Directory.CreateTempSubdirectory("sbrain-lectura-");
        var data = Directory.CreateDirectory(Path.Combine(directory.FullName, "data")).FullName;
        ReadingInstallation.Seed(world.Repo, data);
        var options = new InstallationOptions(data,
            [new RepositoryOptions(ReadingInstallation.RepositoryId, ReadingInstallation.RemoteUrl, "main")], SecretsDirectory: directory.FullName);
        File.WriteAllText(Path.Combine(directory.FullName, "git-default.token"), "pruebas:sin-uso");
        var state = new InstallationState(data);
        var installation = new VaultInstallation(options, state, TimeProvider.System,
            NullLogger<VaultInstallation>.Instance, mermaid);
        var running = new RunningInstallation(directory, installation, new ServiceContent(installation, options), options, state);
        await installation.StartAsync(CancellationToken.None);
        var limit = DateTime.UtcNow.AddSeconds(90);
        while (installation.ReadVaults().Length == 0)
        {
            if (DateTime.UtcNow > limit)
            {
                await running.DisposeAsync();
                Assert.Fail("La instalación de pruebas no derivó ningún vault en 90 s.");
            }
            await Task.Delay(100);
        }
        return running;
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            await Installation.StopAsync(CancellationToken.None);
        }
        catch (OperationCanceledException)
        {
        }
        Installation.Dispose();
        State.Dispose();
        try
        {
            foreach (var file in _directory.EnumerateFiles("*", SearchOption.AllDirectories))
            {
                file.IsReadOnly = false;
            }
            _directory.Delete(recursive: true);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}
