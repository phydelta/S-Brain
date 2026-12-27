using System.Collections;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using SBrain.Service;

namespace SBrain.Vault.Tests;

[TestClass]
[DoNotParallelize] // Los procesos Git del host heredan el entorno temporal de esta clase.
public sealed partial class VaultInstallationTests
{
    private const string RepoA = "repo-a";
    private const string RepoB = "repo-b";
    private const string PathA = "alfa/wiki/muestra.md";
    private const string PathB = "beta/wiki/muestra.md";
    private const string Antes = "albaricoque";
    private const string Despues = "mandarina";
    private const string OtroVault = "berenjena";
    private const string Comun = "granadilla";
    private const string MarcadorAnterior = "version-de-prueba";
    private const string DiagramaA = "nodoAlfa --> destinoAlfa";
    private const string DiagramaB = "nodoBeta --> destinoBeta";
    // El sincronizador real rechaza intervalos inferiores a 15 segundos.
    private static readonly TimeSpan Intervalo = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan Limite = TimeSpan.FromSeconds(45);

    [TestMethod]
    public async Task StartAsync_RepositorioAusente_NoBloqueaOtroYReintentaAlVencerLaEspera()
    {
        await using var montaje = new Montaje();
        await montaje.SembrarAsync(publicarA: false);
        await montaje.AbrirAsync();
        await montaje.EsperarEstadoAsync(estados => montaje.Host.Ready &&
            Estado(estados, RepoA).Error is not null && Estado(estados, RepoA).Revision is null &&
            Actual(Estado(estados, RepoB), "beta", montaje.ShaB) &&
            Estado(estados, RepoB).Sync?.LastSuccess is not null,
            "B operativo y A con error de arranque");

        Hit(Buscar(montaje, OtroVault, "beta"), "beta");
        var global = Buscar(montaje, OtroVault);
        Assert.AreEqual("vault-unavailable", global.Error?.Code);
        Assert.IsEmpty(global.Results);

        // La petición completa una vuelta del lint. Los tres temporizadores de un solo
        // disparo son el reintento de A, el sondeo sano de B y el reintento del lint.
        var lint = await montaje.Host.Lint.RequestAsync(montaje.Token);
        Assert.IsNotNull(lint.Error);
        await montaje.Reloj.EsperarTemporizadoresAsync(Intervalo, Timeout.InfiniteTimeSpan, 3, montaje.Token);
        await montaje.PublicarAAsync();
        var antesDelVencimiento = Intervalo - TimeSpan.FromTicks(1);
        montaje.Reloj.Avanzar(antesDelVencimiento);
        var pendiente = Estado(await montaje.Host.StatusAsync(montaje.Token), RepoA);
        Assert.IsNull(pendiente.Revision);
        Assert.IsNotNull(pendiente.Error);
        Assert.AreEqual("vault-not-found", Buscar(montaje, Antes, "alfa").Error?.Code);

        montaje.Reloj.Avanzar(TimeSpan.FromTicks(1));
        await montaje.EsperarSanosAsync(montaje.ShaA);
        Hit(Buscar(montaje, Antes, "alfa"), "alfa");
        Hit(Buscar(montaje, OtroVault, "beta"), "beta");
    }

    [TestMethod]
    public async Task WriteAsync_Confirmada_SeBuscaDeInmediatoYAtraviesaElReinicioSinAfectarOtroVault()
    {
        await using var montaje = new Montaje();
        await montaje.SembrarAsync();
        await montaje.AbrirAsync();
        await montaje.EsperarSanosAsync(montaje.ShaA);
        Hit(Buscar(montaje, Antes, "alfa"), "alfa");

        var pagina = Pagina(Despues);
        var escrita = await montaje.Host.WriteAsync(RepoA, Escritura(montaje.ShaA, pagina), montaje.Token);
        var inmediata = Buscar(montaje, Despues, "alfa");
        Confirmada(escrita);
        Hit(inmediata, "alfa");
        Assert.AreNotEqual(montaje.ShaA, escrita.Revision);
        AssertAislamientoTrasEscritura(montaje);
        Assert.AreEqual(montaje.ShaA, await montaje.GitClonAsync(RepoA, "rev-parse", $"{escrita.Revision}^"));
        Assert.AreEqual(pagina, await montaje.BlobAsync(RepoA, escrita.Revision, PathA));
        var estados = await montaje.Host.StatusAsync(montaje.Token);
        AssertActual(Estado(estados, RepoA), "alfa", escrita.Revision);
        AssertActual(Estado(estados, RepoB), "beta", montaje.ShaB);

        await montaje.CerrarAsync();
        await montaje.AbrirAsync();
        await montaje.EsperarSanosAsync(escrita.Revision);
        Hit(Buscar(montaje, Despues, "alfa"), "alfa");
        AssertAislamientoTrasEscritura(montaje);
        Assert.AreEqual(pagina, await montaje.BlobAsync(RepoA, escrita.Revision, PathA));
        Assert.AreEqual(Pagina(OtroVault), await montaje.BlobAsync(RepoB, montaje.ShaB, PathB));
    }

    [TestMethod]
    public async Task WriteAsync_IndiceBloqueado_ConfirmaSinHitsParcialesYReparaLaMismaRevision()
    {
        await using var montaje = new Montaje();
        using var barrera = new BarreraIndice(montaje.Token);
        await montaje.SembrarAsync(comun: true);
        await montaje.AbrirAsync(barrera);
        await montaje.EsperarSanosAsync(montaje.ShaA);
        await montaje.Reloj.EsperarTemporizadoresAsync(Intervalo, Intervalo, 1, montaje.Token);
        Assert.AreEqual(2, Buscar(montaje, Comun).Results.Count);
        var indice = Path.Combine(montaje.Clon(RepoA), "alfa", ".kb", "search.db");
        Assert.IsTrue(File.Exists(indice));
        File.Delete(indice);
        Directory.CreateDirectory(indice);

        var pendiente = Task.Run(() => montaje.Host.WriteAsync(RepoA,
            Escritura(montaje.ShaA, Pagina($"{Despues} {Comun}")), montaje.Token), montaje.Token);
        string revision;
        VaultSearchResult inmediata;
        VaultSyncWriteResult escrita;
        try
        {
            var primera = await Task.WhenAny(barrera.Aviso, pendiente).WaitAsync(montaje.Token);
            Assert.AreSame(barrera.Aviso, primera, "La escritura terminó antes del aviso de preparación del índice.");
            revision = await barrera.Aviso;
            Assert.AreEqual("commit", await montaje.GitClonAsync(RepoA, "cat-file", "-t", revision));
            Assert.AreEqual(montaje.ShaA, await montaje.GitClonAsync(RepoA, "rev-parse", "refs/heads/main"));
            Assert.IsFalse(pendiente.IsCompleted);

            barrera.Liberar();
            escrita = await pendiente.WaitAsync(montaje.Token);
            inmediata = Buscar(montaje, Comun);
        }
        finally
        {
            barrera.Liberar();
            if (!pendiente.IsCompleted)
            {
                await montaje.CancelarAsync();
                try
                {
                    await pendiente.WaitAsync(Limite);
                }
                catch (OperationCanceledException) when (montaje.Token.IsCancellationRequested)
                {
                }
            }
        }

        Confirmada(escrita);
        Assert.AreEqual(revision, escrita.Revision);
        Assert.AreNotEqual(montaje.ShaA, escrita.Revision);
        Assert.AreEqual(escrita.Revision, await montaje.GitClonAsync(RepoA, "rev-parse", "refs/heads/main"));
        Assert.AreEqual("index-unavailable", inmediata.Error?.Code);
        Assert.IsEmpty(inmediata.Results);
        Assert.IsFalse(inmediata.HasMore);
        Assert.IsNotNull(inmediata.Error!.Vaults);
        CollectionAssert.AreEquivalent(new[] { "alfa" }, inmediata.Error.Vaults.Keys.ToArray());
        Assert.AreNotEqual(SearchIndexAvailability.Current, inmediata.Error.Vaults["alfa"].Availability);
        Hit(Buscar(montaje, Comun, "beta"), "beta");

        Directory.Delete(indice);
        montaje.Reloj.Avanzar(Intervalo);
        await montaje.EsperarSanosAsync(escrita.Revision);
        Hit(Buscar(montaje, Despues, "alfa"), "alfa");
        Hit(Buscar(montaje, Comun, "beta"), "beta");
        Assert.AreEqual(escrita.Revision, await montaje.GitClonAsync(RepoA, "rev-parse", "refs/heads/main"));
    }

    [TestMethod]
    public async Task Lint_MermaidInspeccionaAmbosVaults_YConservaElMarcadorTrasReiniciar()
    {
        await using var montaje = new Montaje();
        var validador = new MermaidRegistrador();
        await montaje.SembrarAsync(mermaid: true);
        await montaje.AbrirAsync(mermaid: validador, antesDeArrancar: estado =>
            estado.WriteVersion("mermaid", MarcadorAnterior));
        await montaje.EsperarSanosAsync(montaje.ShaA);
        var inspeccion = await montaje.Host.Lint.RequestAsync(montaje.Token);
        Snapshot(inspeccion, montaje);
        Snapshot(montaje.Host.Lint.Status, montaje);
        Assert.IsTrue(validador.Vio(DiagramaA, MermaidValidationStatus.Valid));
        Assert.IsTrue(validador.Vio(DiagramaB, MermaidValidationStatus.Unavailable));
        Assert.AreEqual(MarcadorAnterior, montaje.Estado.ReadVersion("mermaid"));
        // Dos sondeos sanos más el reintento de lint, todos al mismo instante simulado.
        await montaje.Reloj.EsperarTemporizadoresAsync(Intervalo, Timeout.InfiniteTimeSpan, 3, montaje.Token);
        validador.HabilitarBeta();
        montaje.Reloj.Avanzar(Intervalo);
        // El lint programa su intervalo completo tras terminar la inspección y persistir.
        await montaje.Reloj.EsperarTemporizadoresAsync(TimeSpan.FromHours(1), Timeout.InfiniteTimeSpan, 1, montaje.Token);
        Assert.IsTrue(validador.Vio(DiagramaB, MermaidValidationStatus.Valid));
        Assert.AreEqual(MermaidEngine.Version, montaje.Estado.ReadVersion("mermaid"));
        var reintento = montaje.Host.Lint.Status;
        Snapshot(reintento, montaje);
        Assert.AreEqual(montaje.Reloj.GetUtcNow(), reintento.Snapshot!.ComputedAt);
        await montaje.EsperarSanosAsync(montaje.ShaA);
        Assert.AreEqual(Pagina(Antes, DiagramaA), await montaje.BlobAsync(RepoA, montaje.ShaA, PathA));
        Assert.AreEqual(Pagina(OtroVault, DiagramaB), await montaje.BlobAsync(RepoB, montaje.ShaB, PathB));

        await montaje.CerrarAsync();
        await montaje.AbrirAsync(mermaid: new MermaidRegistrador());
        Assert.AreEqual(MermaidEngine.Version, montaje.Estado.ReadVersion("mermaid"));
        await montaje.EsperarSanosAsync(montaje.ShaA);
        // El primer intento del lint puede llegar antes que los clones; se repite cuando el repositorio queda listo.
        await montaje.EsperarLintSinErrorAsync();
        Snapshot(montaje.Host.Lint.Status, montaje);
    }

    [TestMethod]
    public void Configuracion_ListaYamlSinCerrar_LanzaInvalidDataExceptionYElYamlCorregidoSeAcepta()
    {
        var carpeta = Directory.CreateTempSubdirectory("sbrain-config-");
        try
        {
            var repos = Path.Combine(carpeta.FullName, "repos.yaml");
            var ajustes = Path.Combine(carpeta.FullName, "settings.yaml");
            const string Corregido = "version: 1\nrepos:\n  - id: alfa\n    remote: https://github.com/owner/alfa.git\n    provider: github\n";

            // Control positivo: el YAML corregido se acepta.
            File.WriteAllText(repos, Corregido);
            Assert.AreEqual("alfa", InstallationOptions.Load(repos, ajustes, carpeta.FullName).Repositories.Single().Id);

            // Lista sin cerrar seguida de otra clave: YamlDotNet lanza InvalidOperationException (sin ella, YamlException), que se traduce a InvalidDataException.
            File.WriteAllText(repos, "version: 1\nrepos: [a\nbackup: 1\n");
            var error = Assert.Throws<InvalidDataException>(() => InstallationOptions.Load(repos, ajustes, carpeta.FullName));
            Assert.AreEqual("repos.yaml: YAML no válido.", error.Message);
            Assert.IsInstanceOfType<InvalidOperationException>(error.InnerException);

            // Lo mismo en settings.yaml.
            File.WriteAllText(repos, Corregido);
            File.WriteAllText(ajustes, "server: [a\nbackup: 1\n");
            error = Assert.Throws<InvalidDataException>(() => InstallationOptions.Load(repos, ajustes, carpeta.FullName));
            Assert.AreEqual("settings.yaml: YAML no válido.", error.Message);
            File.WriteAllText(ajustes, "server:\n  allow_http: true\n");
            Assert.IsTrue(InstallationOptions.Load(repos, ajustes, carpeta.FullName).AllowHttp);
        }
        finally
        {
            carpeta.Delete(recursive: true);
        }
    }

    private static string Pagina(string texto, string? diagrama = null) =>
        DerivedFixture.Note("Muestra", diagrama is null ? texto : $"{texto}\n\n```mermaid\nflowchart TD\n{diagrama}\n```");

    private static VaultSyncWrite Escritura(string revision, string pagina) =>
        new(revision, new(VaultSyncOperation.WritePage, "alfa", Page: "muestra"),
            [new(PathA, Encoding.UTF8.GetBytes(pagina))]);

    private static void Confirmada(VaultSyncWriteResult escrita) =>
        Assert.AreEqual(VaultSyncWriteOutcome.Confirmed, escrita.Outcome, string.Join("; ", escrita.Errors ?? []));

    private static RepositoryStatus Estado(IReadOnlyList<RepositoryStatus> estados, string id) =>
        estados.Single(estado => estado.Repository == id);

    private static bool Actual(RepositoryStatus estado, string vault, string sha) =>
        estado.Error is null && estado.Revision == sha &&
        estado.Indexes?.GetValueOrDefault(vault) is { Availability: SearchIndexAvailability.Current } indice &&
        indice.IndexedCommit == sha;

    private static void AssertActual(RepositoryStatus estado, string vault, string sha)
    {
        Assert.IsNull(estado.Error);
        Assert.AreEqual(sha, estado.Revision);
        var indice = estado.Indexes?.GetValueOrDefault(vault);
        Assert.IsNotNull(indice);
        Assert.AreEqual(SearchIndexAvailability.Current, indice.Availability);
        Assert.AreEqual(sha, indice.IndexedCommit);
    }

    private static void Snapshot(LintRunResult resultado, Montaje montaje)
    {
        Assert.IsNull(resultado.Error);
        Assert.IsNotNull(resultado.Snapshot);
        var commits = resultado.Snapshot.Commits;
        Assert.HasCount(2, commits);
        Assert.AreEqual(montaje.ShaA, commits[RepoA]);
        Assert.AreEqual(montaje.ShaB, commits[RepoB]);
    }

    private static VaultSearchResult Buscar(Montaje montaje, string consulta, string? vault = null) =>
        montaje.Host.Search(new(consulta, Vaults: vault is null ? null : [vault]));

    private static void Hit(VaultSearchResult resultado, string vault)
    {
        Assert.IsNull(resultado.Error, resultado.Error?.Code);
        Assert.HasCount(1, resultado.Results);
        var hit = resultado.Results[0];
        Assert.AreEqual(vault, hit.Vault);
        Assert.AreEqual("wiki/muestra.md", hit.Path);
        Assert.AreEqual("muestra", hit.Slug);
    }

    private static void SinHits(VaultSearchResult resultado)
    {
        Assert.IsNull(resultado.Error, resultado.Error?.Code);
        Assert.IsEmpty(resultado.Results);
    }

    private static void AssertAislamientoTrasEscritura(Montaje montaje)
    {
        SinHits(Buscar(montaje, Antes, "alfa"));
        SinHits(Buscar(montaje, Despues, "beta"));
        Hit(Buscar(montaje, OtroVault, "beta"), "beta");
    }

    private sealed class MermaidNoUsado : IMermaidValidator
    {
        public MermaidValidation Validate(string source) =>
            throw new AssertFailedException("No se sembraron diagramas en esta prueba.");
    }

    private sealed class MermaidRegistrador : IMermaidValidator
    {
        private readonly ConcurrentQueue<(string Source, MermaidValidationStatus Status)> _llamadas = new();
        private volatile bool _disponibleBeta;

        public MermaidValidation Validate(string source)
        {
            var estado = source.Contains(DiagramaB, StringComparison.Ordinal) && !_disponibleBeta
                ? MermaidValidationStatus.Unavailable : MermaidValidationStatus.Valid;
            _llamadas.Enqueue((source, estado));
            return new(estado);
        }

        internal bool Vio(string texto, MermaidValidationStatus estado) =>
            _llamadas.Any(llamada => llamada.Status == estado && llamada.Source.Contains(texto, StringComparison.Ordinal));

        internal void HabilitarBeta() => _disponibleBeta = true;
    }

    private sealed class BarreraIndice(CancellationToken token) : ILogger<VaultInstallation>, IDisposable
    {
        private readonly TaskCompletionSource<string> _aviso = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly ManualResetEventSlim _continuar = new();

        internal Task<string> Aviso => _aviso.Task;
        internal void Liberar() => _continuar.Set();
        public void Dispose() => _continuar.Dispose();
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => logLevel == LogLevel.Warning;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (logLevel != LogLevel.Warning || state is not IReadOnlyList<KeyValuePair<string, object?>> valores)
            {
                return;
            }
            var datos = valores.ToDictionary(item => item.Key, item => item.Value);
            if (Equals(datos.GetValueOrDefault("{OriginalFormat}"), "Índice no disponible en {Repository}/{Vault} para {Revision}.") &&
                Equals(datos.GetValueOrDefault("Repository"), RepoA) && Equals(datos.GetValueOrDefault("Vault"), "alfa") &&
                datos.GetValueOrDefault("Revision") is string revision && _aviso.TrySetResult(revision))
            {
                _continuar.Wait(token);
            }
        }
    }

    private sealed class VolumenSimulado : IVolumeSpace
    {
        private const long Gib = 1024L * 1024 * 1024;
        internal volatile bool Bajo;

        // Reserva: el 5 % de 100 GiB.
        public (long Free, long Total) Read(string path) => (Bajo ? 5 * Gib - 1 : 5 * Gib, 100 * Gib);
    }

    private sealed class Montaje : IAsyncDisposable
    {
        private readonly string _raiz = Directory.CreateTempSubdirectory("sbrain-host-").FullName;
        private readonly CancellationTokenSource _limite = new(Limite);
        private readonly Dictionary<string, string?> _entorno = new(StringComparer.OrdinalIgnoreCase);
        private VaultInstallation? _host;
        private InstallationState? _estado;

        internal Montaje()
        {
            var config = Path.Combine(_raiz, "gitconfig");
            File.WriteAllText(config, "");
            var plantilla = Directory.CreateDirectory(Path.Combine(_raiz, "plantilla")).FullName;
            foreach (DictionaryEntry entrada in Environment.GetEnvironmentVariables())
            {
                var nombre = (string)entrada.Key;
                if (nombre.StartsWith("GIT_", StringComparison.OrdinalIgnoreCase))
                {
                    Variable(nombre, null);
                }
            }
            Variable("GIT_CONFIG_NOSYSTEM", "1");
            Variable("GIT_CONFIG_GLOBAL", config);
            Variable("GIT_ALLOW_PROTOCOL", "file");
            Variable("GIT_TERMINAL_PROMPT", "0");
            Variable("GIT_TEMPLATE_DIR", plantilla);
            Variable("GIT_LFS_SKIP_SMUDGE", "1");
        }

        internal CancellationToken Token => _limite.Token;
        internal RelojManual Reloj { get; } = new();
        internal VaultInstallation Host => _host!;
        internal InstallationState Estado => _estado!;
        internal InstallationOptions Opciones { get; private set; } = null!;

        /// <summary>Con <c>true</c>, el volumen de datos está un byte por debajo de la reserva.</summary>
        internal bool DiscoBajo { get => _volumen.Bajo; set => _volumen.Bajo = value; }
        private readonly VolumenSimulado _volumen = new();
        internal string ShaA { get; private set; } = "";
        internal string ShaB { get; private set; } = "";
        private string Datos => Path.Combine(_raiz, "data");
        private string Semilla(string id) => Path.Combine(_raiz, $"semilla-{id}");
        internal string Remoto(string id) => Path.Combine(_raiz, $"{id}.git");
        internal string Clon(string id) => Path.Combine(Datos, "repos", id);

        internal async Task SembrarAsync(bool publicarA = true, bool comun = false, bool mermaid = false, bool fuentes = false)
        {
            ShaA = await CrearSemillaAsync(RepoA, "alfa", Pagina(comun ? $"{Antes} {Comun}" : Antes, mermaid ? DiagramaA : null), fuentes);
            ShaB = await CrearSemillaAsync(RepoB, "beta", Pagina(comun ? $"{OtroVault} {Comun}" : OtroVault, mermaid ? DiagramaB : null));
            if (publicarA)
            {
                await PublicarAAsync();
            }
            await PublicarAsync(RepoB);
        }

        internal Task PublicarAAsync() => PublicarAsync(RepoA);

        private async Task PublicarAsync(string id) =>
            await GitAsync(_raiz, "clone", "--bare", "--quiet", "--", Semilla(id), Remoto(id));

        private async Task<string> CrearSemillaAsync(string id, string vault, string pagina, bool fuentes = false)
        {
            var semilla = Directory.CreateDirectory(Semilla(id)).FullName;
            var directorioVault = Path.Combine(semilla, vault);
            Directory.CreateDirectory(Path.Combine(directorioVault, "wiki"));
            File.Copy(Path.Combine(AppContext.BaseDirectory, "Fixtures", "minimum-valid.yaml"),
                Path.Combine(directorioVault, "vault.yaml"));
            await File.WriteAllTextAsync(Path.Combine(directorioVault, "wiki", "muestra.md"), pagina, Token);
            await File.WriteAllTextAsync(Path.Combine(semilla, ".gitignore"), ".kb/\n", Token);
            await GitAsync(semilla, "init", "--quiet", "--initial-branch=main");
            await GitAsync(semilla, "config", "core.autocrlf", "false");
            if (fuentes)
            {
                await GitAsync(semilla, "lfs", "install", "--local");
                Assert.IsTrue(new SBrain.Vault.SourceRepository(semilla).EnsureAttributes());
            }
            await GitAsync(semilla, "add", "--", ".");
            await GitAsync(semilla, "-c", "user.name=Pruebas S-Brain", "-c", "user.email=pruebas@example.invalid",
                "commit", "--quiet", "-m", "Semilla de prueba");
            return (await GitAsync(semilla, "rev-parse", "HEAD")).TrimEnd();
        }

        internal async Task AbrirAsync(ILogger<VaultInstallation>? logger = null, IMermaidValidator? mermaid = null,
            Action<InstallationState>? antesDeArrancar = null)
        {
            var opciones = new InstallationOptions(Datos,
                [new(RepoA, Remoto(RepoA), "main"), new(RepoB, Remoto(RepoB), "main")],
                SyncIntervalSeconds: (int)Intervalo.TotalSeconds, SyncRetryMaxSeconds: 40, LintFullIntervalHours: 1);
            Opciones = opciones;
            _estado = new(Datos);
            antesDeArrancar?.Invoke(_estado);
            _host = new(opciones, _estado, Reloj, logger ?? NullLogger<VaultInstallation>.Instance, mermaid ?? new MermaidNoUsado(), _volumen);
            await _host.StartAsync(Token);
        }

        internal Task EsperarSanosAsync(string shaA) => EsperarEstadoAsync(estados =>
            Actual(VaultInstallationTests.Estado(estados, RepoA), "alfa", shaA) &&
            Actual(VaultInstallationTests.Estado(estados, RepoB), "beta", ShaB) &&
            estados.All(estado => estado.Sync?.LastSuccess is not null), $"alfa actual en {shaA} y beta actual en {ShaB}");

        internal Task EsperarLintSinErrorAsync() =>
            EsperarAsync(() => Task.FromResult(Host.Lint.Status.Error is null), "lint de la instalación sin error");

        internal Task EsperarEstadoAsync(Func<IReadOnlyList<RepositoryStatus>, bool> condicion, string descripcion) =>
            EsperarAsync(async () => condicion(await Host.StatusAsync(Token)), descripcion);

        private async Task EsperarAsync(Func<Task<bool>> condicion, string descripcion)
        {
            try
            {
                while (!await condicion())
                {
                    Token.ThrowIfCancellationRequested();
                    if (Host.ExecuteTask is { IsCompleted: true } ejecucion)
                    {
                        await ejecucion;
                        Assert.Fail($"El host terminó mientras se esperaba: {descripcion}.");
                    }
                    await Task.Yield();
                }
            }
            catch (OperationCanceledException) when (Token.IsCancellationRequested)
            {
                Assert.Fail($"Venció el límite esperando: {descripcion}.");
            }
        }

        internal async Task<string> GitClonAsync(string id, params string[] argumentos) =>
            (await GitAsync(Clon(id), argumentos)).TrimEnd();

        internal async Task<string> GitRemotoAsync(string id, params string[] argumentos) =>
            (await GitAsync(Remoto(id), argumentos)).TrimEnd();

        internal Task<string> BlobAsync(string id, string sha, string ruta) =>
            GitAsync(Clon(id), "show", $"{sha}:{ruta}");

        private async Task<string> GitAsync(string directorio, params string[] argumentos)
        {
            Token.ThrowIfCancellationRequested();
            var inicio = new ProcessStartInfo("git")
            {
                WorkingDirectory = directorio,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8
            };
            inicio.ArgumentList.Add("--no-pager");
            foreach (var argumento in argumentos)
            {
                inicio.ArgumentList.Add(argumento);
            }
            using var proceso = Process.Start(inicio) ?? throw new InvalidOperationException("No se inició Git.");
            var salida = proceso.StandardOutput.ReadToEndAsync();
            var errores = proceso.StandardError.ReadToEndAsync();
            try
            {
                await proceso.WaitForExitAsync(Token);
            }
            catch (OperationCanceledException)
            {
                if (!proceso.HasExited)
                {
                    proceso.Kill(entireProcessTree: true);
                }
                await proceso.WaitForExitAsync().WaitAsync(Limite);
                throw;
            }
            Assert.AreEqual(0, proceso.ExitCode, await errores);
            return await salida;
        }

        private void Variable(string clave, string? valor)
        {
            _entorno.TryAdd(clave, Environment.GetEnvironmentVariable(clave));
            Environment.SetEnvironmentVariable(clave, valor);
        }

        internal Task CancelarAsync() => _limite.CancelAsync();

        internal async Task CerrarAsync()
        {
            try
            {
                if (_host is { } host)
                {
                    using var parada = new CancellationTokenSource(Limite);
                    await host.StopAsync(parada.Token);
                    if (host.ExecuteTask is { } ejecucion)
                    {
                        try
                        {
                            await ejecucion.WaitAsync(parada.Token);
                        }
                        catch (OperationCanceledException) when (ejecucion.IsCanceled)
                        {
                        }
                    }
                }
            }
            finally
            {
                _host?.Dispose();
                _host = null;
                _estado?.Dispose();
                _estado = null;
            }
        }

        public async ValueTask DisposeAsync()
        {
            try
            {
                await CancelarAsync();
                await CerrarAsync();
            }
            finally
            {
                _limite.Dispose();
                foreach (var (clave, valor) in _entorno)
                {
                    Environment.SetEnvironmentVariable(clave, valor);
                }
                var directorio = new DirectoryInfo(_raiz);
                if (OperatingSystem.IsWindows())
                {
                    foreach (var fichero in directorio.EnumerateFiles("*", SearchOption.AllDirectories))
                    {
                        fichero.IsReadOnly = false;
                    }
                }
                directorio.Delete(recursive: true);
            }
        }
    }

    internal sealed class RelojManual : TimeProvider
    {
        private readonly Lock _gate = new();
        private readonly HashSet<Temporizador> _temporizadores = [];
        private DateTimeOffset _ahora = new(2025, 1, 1, 0, 0, 0, TimeSpan.Zero);
        private TaskCompletionSource _cambio = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public override DateTimeOffset GetUtcNow()
        {
            lock (_gate)
            {
                return _ahora;
            }
        }

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            var temporizador = new Temporizador(this, callback, state);
            temporizador.Change(dueTime, period);
            return temporizador;
        }

        internal async Task EsperarTemporizadoresAsync(TimeSpan plazo, TimeSpan periodo, int cantidad, CancellationToken token)
        {
            while (true)
            {
                Task cambio;
                lock (_gate)
                {
                    if (_temporizadores.Count(t => t.Vence == _ahora + plazo && t.Periodo == periodo) >= cantidad)
                    {
                        return;
                    }
                    cambio = _cambio.Task;
                }
                await cambio.WaitAsync(token);
            }
        }

        internal void Avanzar(TimeSpan paso)
        {
            Temporizador[] vencidos;
            lock (_gate)
            {
                _ahora += paso;
                vencidos = _temporizadores.Where(t => t.Vence <= _ahora).ToArray();
                foreach (var temporizador in vencidos)
                {
                    if (temporizador.Periodo <= TimeSpan.Zero)
                    {
                        temporizador.Vence = null;
                        _temporizadores.Remove(temporizador);
                    }
                    else
                    {
                        do
                        {
                            temporizador.Vence += temporizador.Periodo;
                        }
                        while (temporizador.Vence <= _ahora);
                    }
                }
            }
            foreach (var temporizador in vencidos)
            {
                temporizador.Disparar();
            }
        }

        private sealed class Temporizador(RelojManual reloj, TimerCallback callback, object? estado) : ITimer
        {
            private bool _dispuesto;
            internal DateTimeOffset? Vence { get; set; }
            internal TimeSpan Periodo { get; private set; }

            public bool Change(TimeSpan dueTime, TimeSpan period)
            {
                lock (reloj._gate)
                {
                    if (_dispuesto)
                    {
                        return false;
                    }
                    Vence = dueTime == Timeout.InfiniteTimeSpan ? null : reloj._ahora + dueTime;
                    Periodo = period;
                    if (Vence is null)
                    {
                        reloj._temporizadores.Remove(this);
                    }
                    else
                    {
                        reloj._temporizadores.Add(this);
                        reloj._cambio.TrySetResult();
                        reloj._cambio = new(TaskCreationOptions.RunContinuationsAsynchronously);
                    }
                    return true;
                }
            }

            internal void Disparar() => callback(estado);

            public void Dispose()
            {
                lock (reloj._gate)
                {
                    _dispuesto = true;
                    reloj._temporizadores.Remove(this);
                }
            }

            public ValueTask DisposeAsync()
            {
                Dispose();
                return ValueTask.CompletedTask;
            }
        }
    }
}
