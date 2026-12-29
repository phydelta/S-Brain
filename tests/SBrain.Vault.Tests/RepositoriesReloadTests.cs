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
    private readonly Volumen _volumen = new();

    private sealed class Volumen : IVolumeSpace
    {
        internal volatile bool Bajo;
        public (long Free, long Total) Read(string path) => (Bajo ? 0 : 1L << 40, 1L << 40);
    }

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
        Configurar(B.Replace("github", "otro"));
        await AvanzarAsync(4);
        CollectionAssert.AreEqual(new[] { "alfa", "beta" }, Vaults());
        Configurar(A + B);
        await AvanzarAsync(1);

        // Un commit que no se puede publicar.
        await MoverAsync(Remoto("repo-a"), Remoto("repo-a") + ".caido");
        var escritor = _host.Repositories[0].Writer!;
        var escrita = await _host.WriteAsync("repo-a", Escritura(escritor.Revision, "Pendiente"), CancellationToken.None);
        Assert.AreEqual(VaultSyncWriteOutcome.Confirmed, escrita.Outcome, string.Join("; ", escrita.Errors ?? []));

        // El bundle se crea aunque el disco esté bajo la reserva: es lo que evita perder los commits (NFR-026).
        _volumen.Bajo = true;
        Configurar(B);
        await EsperarAsync(() => _host.Retired() is [{ Bundle: not null }], "bundle de repo-a");
        _volumen.Bajo = false;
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
        await MoverAsync(Remoto("repo-a") + ".caido", Remoto("repo-a"));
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
        await MoverAsync(Remoto("repo-a"), Remoto("repo-a") + ".caido");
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

    [TestMethod]
    [Timeout(180_000, CooperativeCancellation = true)]
    public async Task Dep028_SeAplicaTrasDosLecturasIgualesYEnMenosDeUnMinuto()
    {
        await AbrirAsync(A);
        await EsperarAsync(() => Vaults() is ["alfa"], "alfa servido");
        Configurar(A + B);
        await AvanzarAsync(1);
        Assert.HasCount(1, _host.Repositories, "Una sola lectura puede ser de un fichero a medio escribir.");
        await AvanzarAsync(3);
        Assert.HasCount(2, _host.Repositories);
    }

    [TestMethod]
    [Timeout(180_000, CooperativeCancellation = true)]
    public async Task Repo012_AvisaDeLosConflictosAbiertosDelRetirado()
    {
        await AbrirAsync(A + B);
        await EsperarAsync(() => Vaults() is ["alfa", "beta"], "los dos servidos");
        var inicial = _host.Repositories[0].Writer!.Revision;
        await _host.WriteAsync("repo-a", Escritura(inicial, "Primera"), CancellationToken.None);
        await EsperarAsync(() => Publicado() != inicial, "primera escritura publicada");
        // Un agente que partía de la versión anterior: su cambio solo queda en el conflicto.
        var superada = Escritura(inicial, "Segunda");
        var choque = await _host.Repositories[0].Writer!.WriteAsync(
            superada with { Commit = superada.Commit with { Actor = VaultSyncActor.Agent, Token = "agente" } }, (_, _, _) => []);
        Assert.AreEqual(VaultSyncWriteOutcome.Conflict, choque.Outcome, string.Join("; ", choque.Errors ?? []));

        Configurar(B);
        await EsperarAsync(() => _host.Retired().Count == 1, "aviso de los conflictos");
        Assert.AreEqual(new RetiredSignal("repo-a", null, Conflicts: 1), _host.Retired()[0]);

        Configurar(A + B);
        await EsperarAsync(() => _host.Retired().Count == 0 && _host.Repositories[0].Writer?.ListConflicts().Count == 1, "conflicto recuperado");
    }

    [TestMethod]
    [Timeout(180_000, CooperativeCancellation = true)]
    public async Task Repo013_UnClonadoInterrumpidoNoDejaRestosYUnClonDanadoNoSeTomaPorRetirado()
    {
        // El hook falla con los ficheros ya escritos, como un clonado que se corta a medias.
        var hooks = Directory.CreateDirectory(Path.Combine(_raiz, "hooks")).FullName;
        var hook = Path.Combine(hooks, "post-checkout");
        File.WriteAllText(hook, "#!/bin/sh\nexit 1\n");
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(hook, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
        var config = Path.Combine(_raiz, "gitconfig");
        var original = File.ReadAllText(config);
        File.WriteAllText(config, original + $"[core]\n    hooksPath = \"{hooks.Replace('\\', '/')}\"\n");
        await AbrirAsync(A);
        await EsperarAsync(() => _host.Repositories[0].Failure is not null, "clonado fallido");
        Assert.IsFalse(Directory.Exists(Path.Combine(Datos, "repos", "repo-a")));
        File.WriteAllText(config, original);
        await EsperarAsync(() => Vaults() is ["alfa"], "alfa servido");
        await CerrarAsync();

        File.WriteAllText(Path.Combine(Datos, "repos", "repo-a", ".git", "HEAD"), "dañado");
        await AbrirAsync(A);
        await EsperarAsync(() => _host.Repositories[0].Failure is not null, "repo-a no disponible");
        await AvanzarAsync(2);
        Assert.IsEmpty(_host.Retired());
    }

    [TestMethod]
    [Timeout(180_000, CooperativeCancellation = true)]
    public async Task Dep043_RestaurarUnaCopiaAntiguaEnUnVolumenVacioDejaElServicioListo()
    {
        await AbrirAsync(A + B);
        await EsperarAsync(() => Vaults() is ["alfa", "beta"], "los dos servidos");
        var token = _estado.IssueAgent("agente", null, _reloj.GetUtcNow())!;
        var inicial = _host.Repositories[0].Writer!.Revision;
        await _host.WriteAsync("repo-a", Escritura(inicial, "Primera"), CancellationToken.None);
        await EsperarAsync(() => Publicado() != inicial, "primera escritura publicada");
        var superada = Escritura(inicial, "Segunda");
        var choque = await _host.Repositories[0].Writer!.WriteAsync(
            superada with { Commit = superada.Commit with { Actor = VaultSyncActor.Agent, Token = "agente" } }, (_, _, _) => []);
        Assert.AreEqual(VaultSyncWriteOutcome.Conflict, choque.Outcome, string.Join("; ", choque.Errors ?? []));

        // La copia se hace con repo-a retirado y con su aviso; después, el remoto sigue avanzando.
        Configurar(B);
        await EsperarAsync(() => _host.Retired().Count == 1, "aviso de los conflictos");
        var copia = _estado.CreateBackup(Path.Combine(_raiz, "copias"), _reloj.GetUtcNow(), 1);
        Configurar(A + B);
        await EsperarAsync(() => Vaults() is ["alfa", "beta"], "alfa recuperado");
        var antes = Publicado();
        await _host.WriteAsync("repo-a", Escritura(antes, "Posterior a la copia"), CancellationToken.None);
        await EsperarAsync(() => Publicado() != antes, "segunda escritura publicada");
        await CerrarAsync();
        await MoverAsync(Datos, Path.Combine(_raiz, "perdido"));
        Directory.CreateDirectory(Datos);
        File.Copy(copia, Path.Combine(Datos, "state.db"));

        await AbrirAsync(A + B);
        await EsperarAsync(() => Vaults() is ["alfa", "beta"], "los dos servidos tras restaurar");
        await EsperarAsync(() => _host.Retired().Count == 0, "aviso retirado");

        var escritor = _host.Repositories[0].Writer!;
        Assert.AreEqual(Publicado(), escritor.Revision);
        Assert.AreEqual(choque.ConflictId, Assert.ContainsSingle(escritor.ListConflicts()));
        Assert.AreEqual("agente", _estado.AuthenticateAgent(token, _reloj.GetUtcNow()));
        var estado = await _host.SynchronizeAsync("repo-a", CancellationToken.None);
        Assert.AreEqual(VaultSyncPhase.Ok, estado.Phase, estado.LastError);
        var escrita = await _host.WriteAsync("repo-a", Escritura(escritor.Revision, "Tras restaurar"), CancellationToken.None);
        Assert.AreEqual(VaultSyncWriteOutcome.Confirmed, escrita.Outcome, string.Join("; ", escrita.Errors ?? []));
        await EsperarAsync(() => Publicado() == escrita.Revision, "escritura publicada tras restaurar");
    }

    [TestMethod]
    [DataRow("github", "https://github.com/owner/notas.git", null)]
    [DataRow("gitea", "https://gitea.invalid:3000/owner/notas.git", null)]
    [DataRow("gitea", "ssh://git@gitea.invalid:2222/owner/notas.git", null)]
    [DataRow("gitea", "git@gitea.invalid:owner/notas.git", null)]
    [DataRow("gitlab", "https://gitlab.invalid/owner/notas.git", "repos[0].provider: se requiere github o gitea.")]
    [DataRow("Gitea", "https://gitea.invalid/owner/notas.git", "repos[0].provider: se requiere github o gitea.")]
    [DataRow("gitea", "http://gitea.invalid:3000/owner/notas.git", "repos[0].remote: no se admite http://")]
    public void Repo006_SeAdmitenGitHubYGiteaPorSshOHttps(string proveedor, string remoto, string? error)
    {
        var fichero = Path.Combine(_raiz, "proveedores.yaml");
        File.WriteAllText(fichero, $"version: 1\nrepos:\n  - id: notas\n    remote: {remoto}\n    provider: {proveedor}\n");
        if (error is null)
        {
            Assert.AreEqual(remoto, InstallationOptions.LoadRepositories(fichero).Single().Remote);
        }
        else
        {
            Assert.StartsWith(error, Assert.ThrowsExactly<InvalidDataException>(() => InstallationOptions.LoadRepositories(fichero)).Message);
        }
    }

    [TestMethod]
    [DataRow("https://github.com/owner/notas.git", "git@github.com:owner/notas.git", true)]
    [DataRow("https://github.com/owner/notas.git", "ssh://git@github.com/Owner/notas", true)]
    [DataRow("https://github.com/owner/notas.git", "https://github.com/owner/otras.git", false)]
    [DataRow("https://github.com/owner/notas.git", "https://example.invalid/owner/notas.git", false)]
    public void Repo011_CambiarElProtocoloNoCambiaDeRepositorio(string anterior, string nuevo, bool mismo) =>
        Assert.AreEqual(mismo, RepositoryRuntime.Matches((anterior, "main"), new("notas", nuevo, "main")));

    /// <summary>En Windows no se puede mover mientras un proceso Git lo tenga abierto.</summary>
    private static async Task MoverAsync(string origen, string destino)
    {
        for (var intento = 1; ; intento++)
        {
            try
            {
                Directory.Move(origen, destino);
                return;
            }
            catch (IOException) when (intento < 50)
            {
                await Task.Delay(200);
            }
        }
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
        _host = new(opciones, _estado, _reloj, NullLogger<VaultInstallation>.Instance, volume: _volumen);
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
