using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using SBrain.Service;

namespace SBrain.Vault.Tests;

/// <summary>Cambios de <c>repos.yaml</c> con el servicio en marcha (DEP-028, REPO-011, REPO-012). Los remotos son
/// direcciones válidas de un dominio <c>.invalid</c> que Git traduce a repositorios locales.</summary>
[TestClass]
[DoNotParallelize] // Los procesos Git heredan el entorno de esta clase.
public sealed class RepositoriesReloadTests
{
    private const string A = "  - id: repo-a\n    remote: https://example.invalid/repo-a.git\n    provider: github\n";
    private const string B = "  - id: repo-b\n    remote: https://example.invalid/repo-b.git\n    provider: github\n";
    private const string PorSsh =
        "  - id: repo-a\n    remote: git@example.invalid:repo-a.git\n    provider: github\n    credential: ssh\n";

    private readonly string _raiz = Directory.CreateTempSubdirectory("sbrain-recarga-").FullName;
    private readonly Dictionary<string, string?> _entorno = [];
    private readonly VaultInstallationTests.RelojManual _reloj = new();
    private InstallationState _estado = null!;
    private VaultInstallation _host = null!;

    private string Datos => Path.Combine(_raiz, "data");
    private string Fichero => Path.Combine(_raiz, "repos.yaml");
    private string Remoto(string id) => Path.Combine(_raiz, "remotos", $"{id}.git");

    [TestInitialize]
    public void Preparar()
    {
        var remotos = Directory.CreateDirectory(Path.Combine(_raiz, "remotos")).FullName.Replace('\\', '/');
        var config = Path.Combine(_raiz, "gitconfig");
        File.WriteAllText(config, $"""
            [url "{remotos}/"]
                insteadOf = https://example.invalid/
                insteadOf = git@example.invalid:
            [user]
                name = Pruebas S-Brain
                email = pruebas@example.invalid

            """);
        Variable("GIT_CONFIG_GLOBAL", config);
        Variable("GIT_CONFIG_NOSYSTEM", "1");
        Variable("GIT_ALLOW_PROTOCOL", "file");
        File.WriteAllText(Path.Combine(_raiz, "git-default.token"), "pruebas:sin-uso");
        File.WriteAllText(Path.Combine(_raiz, "git-ssh.key"), "sin uso");
        File.WriteAllText(Path.Combine(_raiz, "known_hosts"), "");
        Sembrar("repo-a", "alfa");
        Sembrar("repo-b", "beta");
    }

    [TestCleanup]
    public async Task Limpiar()
    {
        if (_host is not null)
        {
            await CerrarAsync();
        }
        foreach (var (nombre, valor) in _entorno)
        {
            Environment.SetEnvironmentVariable(nombre, valor);
        }
        foreach (var fichero in Directory.EnumerateFiles(_raiz, "*", SearchOption.AllDirectories))
        {
            File.SetAttributes(fichero, FileAttributes.Normal);
        }
        Directory.Delete(_raiz, recursive: true);
    }

    [TestMethod]
    [Timeout(180_000, CooperativeCancellation = true)]
    public async Task Repo012_AnadirRetirarYVolverAAnadirSinReiniciarNoPierdeCommits()
    {
        await AbrirAsync(A);
        await EsperarAsync(() => Vaults() is ["alfa"], "alfa servido");

        Configurar(A + B);
        await EsperarAsync(() => Vaults() is ["alfa", "beta"], "beta añadido");
        var estable = _host.Repositories.Single(repositorio => repositorio.Id == "repo-b");

        // Una configuración no válida no sustituye a la anterior.
        Configurar(A + B.Replace("github", "otro"));
        await AvanzarAsync(4);
        CollectionAssert.AreEqual(new[] { "alfa", "beta" }, Vaults());

        // Un commit que no se puede publicar.
        Directory.Move(Remoto("repo-a"), Remoto("repo-a") + ".caido");
        var escritor = _host.Repositories[0].Writer!;
        var escrita = await _host.WriteAsync("repo-a", Escritura(escritor.Revision, "Pendiente"), CancellationToken.None);
        Assert.AreEqual(VaultSyncWriteOutcome.Confirmed, escrita.Outcome, string.Join("; ", escrita.Errors ?? []));

        Configurar(B);
        await EsperarAsync(() => _host.Retired() is [{ Bundle: not null }], "bundle de repo-a");
        CollectionAssert.AreEqual(new[] { "beta" }, Vaults());
        Assert.AreSame(estable, _host.Repositories.Single(), "El que no cambia no se reinicia.");
        await Assert.ThrowsExactlyAsync<KeyNotFoundException>(() =>
            _host.WriteAsync("repo-a", Escritura(escrita.Revision, "Tarde"), CancellationToken.None));
        await Assert.ThrowsExactlyAsync<IOException>(() => escritor.WriteAsync(Escritura(escrita.Revision, "Tarde"), (_, _, _) => []));
        var retirado = _host.Retired().Single();
        Assert.AreEqual("repo-a", retirado.Id);
        Assert.AreEqual(Path.Combine(Datos, "bundles"), Path.GetDirectoryName(retirado.Bundle));
        Assert.Contains(escrita.Revision, ReadingInstallation.Git(_raiz, "bundle", "list-heads", retirado.Bundle!));
        var lint = await _host.Lint.RequestAsync(CancellationToken.None);
        Assert.IsNull(lint.Error);
        CollectionAssert.AreEqual(new[] { "repo-b" }, lint.Snapshot!.Commits.Keys.ToArray());

        // Tras reiniciar se sigue avisando, sin otro bundle.
        await CerrarAsync();
        await AbrirAsync(B);
        await AvanzarAsync(2);
        Assert.AreEqual(retirado, _host.Retired().Single());
        Assert.HasCount(1, Directory.GetFiles(Path.Combine(Datos, "bundles")));

        // Al volver, por otro protocolo, recupera el clon y publica lo pendiente.
        Directory.Move(Remoto("repo-a") + ".caido", Remoto("repo-a"));
        Configurar(PorSsh + B);
        await EsperarAsync(() => Vaults() is ["alfa", "beta"] && Publicado() == escrita.Revision, "commit pendiente publicado");
        await EsperarAsync(() => _host.Retired().Count == 0, "aviso retirado");
        Assert.IsTrue(File.Exists(retirado.Bundle), "Los bundles no se borran.");
    }

    [TestMethod]
    [Timeout(180_000, CooperativeCancellation = true)]
    public async Task Dep028_OtraRamaConElMismoIdSeRechazaSinPararLosDemasYSePuedeDeshacer()
    {
        await AbrirAsync(A + B);
        await EsperarAsync(() => Vaults() is ["alfa", "beta"], "los dos servidos");

        Configurar(A + "    branch: otra\n" + B);
        await EsperarAsync(() => _host.Repositories[0].Failure is not null, "repo-a no disponible");
        Assert.Contains("ya tiene un clon", _host.Repositories[0].Failure!.Error);
        CollectionAssert.AreEqual(new[] { "beta" }, Vaults());
        Assert.IsEmpty(_host.Retired(), "No tenía commits sin publicar.");

        Configurar(A + B);
        await EsperarAsync(() => Vaults() is ["alfa", "beta"], "alfa recuperado");
    }

    [TestMethod]
    [Timeout(180_000, CooperativeCancellation = true)]
    public async Task Repo012_RetiradoConElServicioParadoTambienConservaLosCommits()
    {
        await AbrirAsync(A + B);
        await EsperarAsync(() => Vaults() is ["alfa", "beta"], "los dos servidos");
        Directory.Delete(Path.Combine(Remoto("repo-a"), "refs"), recursive: true);
        var escrita = await _host.WriteAsync("repo-a", Escritura(_host.Repositories[0].Writer!.Revision, "Pendiente"), CancellationToken.None);
        await CerrarAsync();

        await AbrirAsync(B);
        await EsperarAsync(() => _host.Retired() is [{ Bundle: not null }], "bundle de repo-a");
        Assert.Contains(escrita.Revision, ReadingInstallation.Git(_raiz, "bundle", "list-heads", _host.Retired()[0].Bundle!));

        // El propietario da por atendido el aviso al llevarse el bundle.
        File.Move(_host.Retired()[0].Bundle!, Path.Combine(_raiz, "recuperado.bundle"));
        await AvanzarAsync(2);
        Assert.IsEmpty(_host.Retired());
    }

    private string[] Vaults() => _host.ReadVaults().Select(vault => vault.Vault.Name).ToArray();

    private string Publicado() => ReadingInstallation.Git(Remoto("repo-a"), "rev-parse", "main").Trim();

    private void Configurar(string repositorios) => File.WriteAllText(Fichero, "version: 1\nrepos:\n" + repositorios);

    private static VaultSyncWrite Escritura(string revision, string texto) =>
        new(revision, new(VaultSyncOperation.WritePage, "alfa", Page: "muestra"),
            [new("alfa/wiki/muestra.md", Encoding.UTF8.GetBytes(DerivedFixture.Note("Muestra", texto)))]);

    private async Task AbrirAsync(string repositorios)
    {
        Configurar(repositorios);
        var opciones = InstallationOptions.Load(Fichero, Path.Combine(_raiz, "settings.yaml"), Datos, _raiz);
        _estado = new(Datos);
        _host = new(opciones, _estado, _reloj, NullLogger<VaultInstallation>.Instance);
        await _host.StartAsync(CancellationToken.None);
    }

    private async Task CerrarAsync()
    {
        await _host.StopAsync(CancellationToken.None);
        _host.Dispose();
        _estado.Dispose();
    }

    private async Task AvanzarAsync(int veces)
    {
        for (var vez = 0; vez < veces; vez++)
        {
            _reloj.Avanzar(VaultInstallation.ReloadInterval);
            await Task.Delay(200);
        }
    }

    private async Task EsperarAsync(Func<bool> condicion, string descripcion)
    {
        var limite = DateTime.UtcNow.AddSeconds(60);
        while (!condicion())
        {
            if (_host.ExecuteTask is { IsCompleted: true } ejecucion)
            {
                await ejecucion;
            }
            Assert.IsLessThan(limite, DateTime.UtcNow, $"Venció el límite esperando: {descripcion}.");
            await AvanzarAsync(1);
        }
    }

    private void Sembrar(string id, string vault)
    {
        var semilla = Path.Combine(_raiz, "semillas", id);
        Directory.CreateDirectory(Path.Combine(semilla, vault, "wiki"));
        File.Copy(Path.Combine(AppContext.BaseDirectory, "Fixtures", "minimum-valid.yaml"), Path.Combine(semilla, vault, "vault.yaml"));
        File.WriteAllText(Path.Combine(semilla, vault, "wiki", "muestra.md"), DerivedFixture.Note("Muestra", vault));
        File.WriteAllText(Path.Combine(semilla, ".gitignore"), ".kb/\n");
        ReadingInstallation.Git(semilla, "init", "--quiet", "--initial-branch=main");
        ReadingInstallation.Git(semilla, "config", "core.autocrlf", "false");
        ReadingInstallation.Git(semilla, "add", ".");
        ReadingInstallation.Git(semilla, "commit", "--quiet", "-m", "Semilla de prueba");
        ReadingInstallation.Git(_raiz, "clone", "--bare", "--quiet", "--", semilla, Remoto(id));
    }

    private void Variable(string nombre, string valor)
    {
        _entorno[nombre] = Environment.GetEnvironmentVariable(nombre);
        Environment.SetEnvironmentVariable(nombre, valor);
    }
}
