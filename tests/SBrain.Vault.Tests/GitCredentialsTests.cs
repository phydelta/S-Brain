using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using SBrain.Service;

namespace SBrain.Vault.Tests;

/// <summary>Issue #75: el servicio accede a los remotos privados solo con los ficheros de credencial montados (SEC-006,
/// SEC-023, SEC-024, SEC-028, DEP-023), contra un servidor git y LFS local.</summary>
[TestClass]
public sealed class GitCredentialsTests
{
    private const string Usuario = "sistema";
    private const string Secreto = "s3cr3to+de/prueba=";
    private const string Https = "https://github.com/propietario/kb.git";
    private const string Ssh = "ssh://git@github.com/propietario/kb.git";

    // El espacio y la comilla comprueban que las rutas llegan bien citadas a la shell.
    private readonly DirectoryInfo _raiz = Directory.CreateTempSubdirectory("sbrain credencial'es-");

    private string Secretos => Directory.CreateDirectory(Path.Combine(_raiz.FullName, "secrets")).FullName;
    private string Config => Directory.CreateDirectory(Path.Combine(_raiz.FullName, "config")).FullName;

    [TestCleanup]
    public void Limpiar()
    {
        foreach (var fichero in _raiz.EnumerateFiles("*", SearchOption.AllDirectories))
        {
            fichero.IsReadOnly = false;
        }
        _raiz.Delete(recursive: true);
    }

    private void Fichero(string nombre, string contenido) => File.WriteAllText(Path.Combine(Secretos, nombre), contenido);

    // ---------- Qué credencial se usa y cuándo se rechaza ----------

    [TestMethod]
    [DataRow(Https, "kb", "git-kb.token", null)]
    [DataRow(Ssh, "kb", "git-kb.key", null)]
    [DataRow("git@github.com:propietario/kb.git", "kb", "git-kb.key", null)]
    [DataRow(Https, null, "git-default.token", null)]
    [DataRow(Https, "kb", "git-kb.key", "es una clave SSH y el remoto usa HTTPS")]
    [DataRow(Ssh, "kb", "git-kb.token", "es un token y el remoto usa SSH")]
    [DataRow("git@github.com:propietario/kb.git", "kb", "git-kb.token", "es un token y el remoto usa SSH")]
    [DataRow(Https, null, "git-kb.token", "falta el fichero de la credencial «default»")]
    [DataRow(Https, "kb", "git-default.token", "Credencial «kb»: falta su fichero")]
    [DataRow(Https, "../kb", "git-kb.token", "el nombre no es válido")]
    public void Sec023_LaCredencialDebeExistirYCorresponderAlProtocolo(string remoto, string? credencial, string fichero, string? motivo)
    {
        Fichero(fichero, $"{Usuario}:{Secreto}\n");
        var problema = GitCredentials.Problem(new("kb", remoto, "main", credencial), Secretos);
        if (motivo is null)
        {
            Assert.IsNull(problema);
        }
        else
        {
            Assert.Contains(motivo, problema!);
            Assert.DoesNotContain(Secreto, problema!);
        }
    }

    [TestMethod]
    [DataRow("sin-separador")]
    [DataRow(":solo-token")]
    [DataRow("usuario:")]
    [DataRow("usuario:token\notra línea")]
    public void Dep023_UnTokenConOtroFormatoSeRechazaSinMostrarlo(string contenido)
    {
        Fichero("git-kb.token", contenido);
        var problema = GitCredentials.Problem(new("kb", Https, "main", "kb"), Secretos);
        Assert.AreEqual("Credencial «kb»: su fichero debe tener una línea <usuario>:<token>.", problema);
    }

    [TestMethod]
    public void Sec028_LaConfiguracionDeGitLlevaRutasYNoSecretosYElTokenSoloSirveParaSuServidor()
    {
        Fichero("git-default.token", $"{Usuario}:{Secreto}");
        var acceso = GitCredentials.Access(new("kb", Https, "main"), Opciones(Https))!;
        Assert.DoesNotContain(Secreto, string.Join('\n', acceso.Configuration));
        var helpers = acceso.Configuration.Where(item => item.Key.EndsWith(".helper", StringComparison.Ordinal)).ToArray();
        Assert.AreEqual(new("credential.helper", ""), helpers[0], "Antes se descartan los helpers heredados.");
        Assert.AreEqual("credential.https://github.com.helper", helpers[1].Key);

        // git mismo decide a qué servidor se entrega.
        Assert.Contains($"password={Secreto}\n", Rellenar(acceso, "github.com"));
        Assert.DoesNotContain(Secreto, Rellenar(acceso, "otro.invalid"));
    }

    private string Rellenar(VaultRemoteAccess acceso, string servidor)
    {
        var inicio = Proceso("git", _raiz.FullName, "credential", "fill");
        inicio.Environment["GIT_TERMINAL_PROMPT"] = "0";
        inicio.Environment["GIT_ASKPASS"] = "echo";
        acceso.Apply(inicio.Environment);
        using var proceso = Process.Start(inicio)!;
        proceso.StandardInput.Write($"protocol=https\nhost={servidor}\n\n");
        proceso.StandardInput.Close();
        var error = proceso.StandardError.ReadToEndAsync();
        var salida = proceso.StandardOutput.ReadToEnd();
        proceso.WaitForExit();
        error.GetAwaiter().GetResult();
        return salida.ReplaceLineEndings("\n");
    }

    [TestMethod]
    [DataRow(Https, "git-default.token")]
    [DataRow(Ssh, "git-default.key")]
    public void Sec005_LaAutoridadPropiaSeUsaConLosDosProtocolosYSeValida(string remoto, string credencial)
    {
        Fichero(credencial, $"{Usuario}:{Secreto}");
        IEnumerable<string> Claves() => GitCredentials.Access(new("kb", remoto, "main"), Opciones(remoto))!.Configuration.Select(item => item.Key);
        Assert.DoesNotContain("http.sslCAInfo", Claves());

        Fichero("git-default.crt", "no es PEM");
        Assert.Contains("http.sslCAInfo", Claves());
        Assert.AreEqual("Credencial «default»: su fichero .crt no contiene ningún certificado PEM.",
            GitCredentials.Problem(new("kb", remoto, "main"), Secretos));
        Fichero("git-default.crt", "-----BEGIN CERTIFICATE-----\nAAAA\n-----END CERTIFICATE-----\n");
        Assert.AreEqual("Credencial «default»: su fichero .crt no es un certificado PEM válido.",
            GitCredentials.Problem(new("kb", remoto, "main"), Secretos));
        Fichero("git-default.crt", Certificados().Autoridad);
        Assert.IsNull(GitCredentials.Problem(new("kb", remoto, "main"), Secretos));

        // El entorno del servicio no puede anular la verificación.
        var entorno = new Dictionary<string, string?> { ["GIT_SSL_NO_VERIFY"] = "1", ["GIT_SSL_CAINFO"] = "/otra.crt" };
        GitCredentials.Access(new("kb", remoto, "main"), Opciones(remoto))!.Apply(entorno);
        Assert.IsFalse(entorno.ContainsKey("GIT_SSL_NO_VERIFY") || entorno.ContainsKey("GIT_SSL_CAINFO"));
    }

    [TestMethod]
    [DataRow("fatal: unable to access 'https://x.invalid/': SSL certificate problem: unable to get local issuer certificate", true)]
    [DataRow("SSL certificate verification failed: certificate signer not trusted. (CAfile: /x CRLfile: none)", true)]
    [DataRow("batch response: Post \"https://x.invalid/\": tls: failed to verify certificate: x509: certificate signed by unknown authority", true)]
    [DataRow("fatal: unable to access 'https://x.invalid/': Could not resolve host: x.invalid", false)]
    [DataRow(null, false)]
    public void Sec005_UnCertificadoSinVerificarSeExplica(string? error, bool esperado) =>
        Assert.AreEqual(esperado, GitCredentials.CertificateProblem(error) is not null);

    internal static (string Autoridad, X509Certificate2 Servidor) Certificados()
    {
        var (desde, hasta) = (DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(7));
        using var claveAutoridad = RSA.Create(2048);
        var raiz = new CertificateRequest("CN=Autoridad de prueba", claveAutoridad, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        raiz.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
        raiz.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.KeyCertSign, true));
        using var autoridad = raiz.CreateSelfSigned(desde, hasta);
        using var claveServidor = RSA.Create(2048);
        var solicitud = new CertificateRequest("CN=127.0.0.1", claveServidor, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        var nombres = new SubjectAlternativeNameBuilder();
        nombres.AddIpAddress(IPAddress.Loopback);
        solicitud.CertificateExtensions.Add(nombres.Build());
        using var firmado = solicitud.Create(autoridad, desde, hasta, [1, 2, 3, 4]);
        using var conClave = firmado.CopyWithPrivateKey(claveServidor);
        return (autoridad.ExportCertificatePem(), X509CertificateLoader.LoadPkcs12(conClave.Export(X509ContentType.Pkcs12), null));
    }

    // ---------- HTTP(S) ----------

    [TestMethod]
    [Timeout(180_000, CooperativeCancellation = true)]
    // Git para Windows usa el almacén del sistema (schannel) y no lee http.sslCAInfo; el servicio se despliega en Linux.
    [OSCondition(ConditionMode.Exclude, OperatingSystems.Windows)]
    public async Task Sec005_ConUnaAutoridadPropiaClonaPublicaYDescargaLfsPorHttps()
    {
        var (autoridad, certificado) = Certificados();
        using (certificado)
        {
            await using var servidor = await ServidorGit.IniciarAsync(_raiz.FullName, certificado);
            Fichero("git-default.token", $"{Usuario}:{Secreto}");
            var sinAutoridad = Assert.Throws<IOException>(() => Abrir("x", servidor.Url));
            Assert.IsNotNull(GitCredentials.CertificateProblem(sinAutoridad.Message), sinAutoridad.Message);
            Assert.AreEqual(0, servidor.Peticiones, "La credencial no se envía sin verificar el certificado.");

            Fichero("git-default.crt", autoridad);
            await ComprobarIdaYVueltaAsync(servidor, servidor.Url);
        }
    }

    [TestMethod]
    [Timeout(180_000, CooperativeCancellation = true)]
    public async Task Sec023_ConElTokenMontadoClonaPublicaYDescargaObjetosLfs()
    {
        await using var servidor = await ServidorGit.IniciarAsync(_raiz.FullName);
        Fichero("git-default.token", $"{Usuario}:{Secreto}\r\n");
        await ComprobarIdaYVueltaAsync(servidor, servidor.Url);

        // SEC-028: ni en el clon, ni en el estado.
        foreach (var fichero in Directory.EnumerateFiles(Path.Combine(_raiz.FullName, "data-a"), "*", SearchOption.AllDirectories))
        {
            Assert.DoesNotContain(Secreto, Encoding.Latin1.GetString(File.ReadAllBytes(fichero)), fichero);
        }
    }

    [TestMethod]
    [Timeout(180_000, CooperativeCancellation = true)]
    public async Task Sec030_SinCredencialUtilizableNoSeConectaPeroElClonSigueSirviendo()
    {
        await using var servidor = await ServidorGit.IniciarAsync(_raiz.FullName);
        Fichero("git-default.token", $"{Usuario}:{Secreto}");
        var clon = Abrir("a", servidor.Url);
        var revision = clon.Revision;

        // Rotar a un token que el remoto rechaza, repitiéndolo en su respuesta.
        Fichero("git-default.token", $"{Usuario}:otro-secreto");
        var rechazo = await clon.SyncNowAsync();
        Assert.AreEqual(VaultSyncPhase.Retrying, rechazo.Phase);
        Assert.IsTrue(GitCredentials.IsRejection(rechazo.LastError), rechazo.LastError);
        Assert.Contains("***", rechazo.LastError!, "El servidor devuelve el token en su mensaje.");
        Assert.DoesNotContain("otro-secreto", rechazo.LastError!);

        File.Delete(Path.Combine(Secretos, "git-default.token"));
        var peticiones = servidor.Peticiones;
        var ausente = await clon.SyncNowAsync();
        Assert.Contains("falta el fichero de la credencial «default»", ausente.LastError!);
        Assert.AreEqual(peticiones, servidor.Peticiones, "Sin credencial no se conecta.");
        Assert.AreEqual(revision, clon.Revision);
        Assert.IsNotNull(clon.ReadFile(revision, "personal/vault.yaml"));

        Fichero("git-default.token", $"{Usuario}:{Secreto}");
        Assert.AreEqual(VaultSyncPhase.Ok, (await clon.SyncNowAsync()).Phase);
    }

    [TestMethod]
    [Timeout(180_000, CooperativeCancellation = true)]
    public async Task Sec023_UnaCredencialEquivocadaSoloDejaInaccesibleSuRepositorio()
    {
        await using var servidor = await ServidorGit.IniciarAsync(_raiz.FullName);
        Fichero("git-buena.token", $"{Usuario}:{Secreto}");
        Fichero("git-mala.key", "clave");
        var opciones = new InstallationOptions(Path.Combine(_raiz.FullName, "data"),
            [new("mala", servidor.Url, "main", "mala"), new("sin", servidor.Url, "main"), new("buena", servidor.Url, "main", "buena")],
            SecretsDirectory: Secretos);
        using var estado = new InstallationState(opciones.DataDirectory);
        using var instalacion = new VaultInstallation(opciones, estado, TimeProvider.System, NullLogger<VaultInstallation>.Instance);
        await instalacion.StartAsync(CancellationToken.None);
        try
        {
            while (instalacion.Repositories[2].Writer is null || instalacion.Repositories.Take(2).Any(repo => repo.Failure is null))
            {
                Assert.IsNull(instalacion.Repositories[2].Failure);
                await Task.Delay(50, TestContext.CancellationToken);
            }
            Assert.Contains("es una clave SSH y el remoto usa HTTPS", instalacion.Repositories[0].Failure!.Error);
            Assert.Contains("«default»", instalacion.Repositories[1].Failure!.Error);
        }
        finally
        {
            await instalacion.StopAsync(CancellationToken.None);
        }
    }

    [TestMethod]
    [Timeout(180_000, CooperativeCancellation = true)]
    public async Task Dep023_ConLaCredencialMalConfiguradaNoSeDescarganObjetosLfsPeroSeLeenLosLocales()
    {
        await using var servidor = await ServidorGit.IniciarAsync(_raiz.FullName);
        Fichero("git-default.token", $"{Usuario}:{Secreto}");
        await ComprobarIdaYVueltaAsync(servidor, servidor.Url);
        Abrir("c", servidor.Url);
        Fichero("git-default.key", "clave");
        var peticiones = servidor.Peticiones;

        Assert.HasCount(6, Leer("b"), "El objeto ya estaba en el clon.");
        var error = Assert.Throws<IOException>(() => Leer("c"));
        Assert.Contains("mal configurada", error.InnerException!.Message);
        Assert.AreEqual(peticiones, servidor.Peticiones, "No se conecta con una credencial mal configurada.");
    }

    // ---------- SSH ----------

    [TestMethod]
    [Timeout(180_000, CooperativeCancellation = true)]
    public async Task Sec006_ConLaClaveMontadaClonaPublicaYDescargaLfsSoloSiConoceElServidor()
    {
        await using var servidor = await ServidorGit.IniciarAsync(_raiz.FullName);
        using var sshd = await ServidorSsh.IniciarAsync(servidor);
        File.Copy(sshd.ClaveCliente, Path.Combine(Secretos, "git-default.key"));
        SoloPropietario(Path.Combine(Secretos, "git-default.key"));

        // Sin known_hosts y con otra clave de servidor no se conecta.
        var conocidos = Path.Combine(Config, "known_hosts");
        var desconocido = Assert.Throws<IOException>(() => Abrir("x", sshd.Url));
        Assert.IsNotNull(GitCredentials.HostKeyProblem(desconocido.Message), desconocido.Message);
        File.WriteAllText(conocidos, sshd.LineaConocidos(sshd.ClaveCliente + ".pub"));
        var distinto = Assert.Throws<IOException>(() => Abrir("x", sshd.Url));
        Assert.IsNotNull(GitCredentials.HostKeyProblem(distinto.Message), distinto.Message);

        File.WriteAllText(conocidos, sshd.LineaConocidos(sshd.ClaveServidor + ".pub"));
        await ComprobarIdaYVueltaAsync(servidor, sshd.Url);
    }

    // ---------- Apoyo ----------

    public TestContext TestContext { get; set; } = null!;

    private InstallationOptions Opciones(string remoto, string datos = "data-a") =>
        new(Path.Combine(_raiz.FullName, datos), [new("kb", remoto, "main")], SecretsDirectory: Secretos,
            RepositoriesFile: Path.Combine(Config, "repos.yaml"));

    private VaultSynchronization Abrir(string nombre, string remoto)
    {
        var opciones = Opciones(remoto, $"data-{nombre}");
        return VaultSynchronization.Clone(remoto, Path.Combine(opciones.DataDirectory, "repos", "kb"),
            Path.Combine(opciones.DataDirectory, "state.db"), opciones.Synchronization(opciones.Repositories[0]));
    }

    private async Task ComprobarIdaYVueltaAsync(ServidorGit servidor, string remoto)
    {
        byte[] bytes = [0, 1, 2, 13, 10, 255];
        var escritor = Abrir("a", remoto);
        var vault = new VaultDiscoverer().DiscoverRepository(Path.Combine(_raiz.FullName, "data-a", "repos", "kb")).Vaults.Single();
        using var contenido = new MemoryStream(bytes);
        var registro = await escritor.RegisterSourceAsync(vault, new("binario.zip", contenido));
        Assert.IsNotNull(registro.Source);
        var publicado = await escritor.SyncNowAsync();
        Assert.AreEqual(VaultSyncPhase.Ok, publicado.Phase, publicado.LastError);
        Assert.AreEqual(registro.Commit, servidor.Cabeza());
        CollectionAssert.AreEqual(bytes, servidor.Objeto(registro.Source.Sha256));

        // Otro clon descarga el objeto al leerlo, desde un lector que solo conoce la ruta del clon.
        Abrir("b", remoto);
        CollectionAssert.AreEqual(bytes, Leer("b"));
    }

    private byte[] Leer(string nombre)
    {
        var clon = Path.Combine(_raiz.FullName, $"data-{nombre}", "repos", "kb");
        using var original = new SourceRepository(clon).OpenOriginal(new VaultDiscoverer().DiscoverRepository(clon).Vaults.Single(), "binario");
        using var recibido = new MemoryStream();
        original.CopyTo(recibido);
        return recibido.ToArray();
    }

    private static void SoloPropietario(string ruta)
    {
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(ruta, UnixFileMode.UserRead);
        }
    }

    private static ProcessStartInfo Proceso(string programa, string directorio, params string[] argumentos)
    {
        var inicio = new ProcessStartInfo(programa)
        {
            WorkingDirectory = directorio,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        };
        foreach (var argumento in argumentos)
        {
            inicio.ArgumentList.Add(argumento);
        }
        return inicio;
    }

    private static int PuertoLibre()
    {
        using var escucha = new TcpListener(IPAddress.Loopback, 0);
        escucha.Start();
        return ((IPEndPoint)escucha.LocalEndpoint).Port;
    }

    /// <summary>Repositorio privado con <c>git http-backend</c> y la API por lotes de Git LFS, tras autenticación básica.</summary>
    private sealed class ServidorGit : IAsyncDisposable
    {
        internal static readonly string Autorizacion =
            "Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes($"{Usuario}:{Secreto}"));
        private readonly string _raiz;
        private readonly WebApplication _app;
        private int _peticiones;

        internal string Origen { get; }
        internal string Url => $"{Origen}/privado.git";
        internal string Repositorio => Path.Combine(_raiz, "privado.git");
        internal int Peticiones => Volatile.Read(ref _peticiones);
        internal string Cabeza() => ReadingInstallation.Git(Repositorio, "rev-parse", "refs/heads/main").Trim();
        internal byte[] Objeto(string oid) => File.ReadAllBytes(Path.Combine(_raiz, "lfs", oid));

        private ServidorGit(string raiz, X509Certificate2? certificado)
        {
            _raiz = Directory.CreateDirectory(Path.Combine(raiz, "servidor")).FullName;
            Directory.CreateDirectory(Path.Combine(_raiz, "lfs"));
            var semilla = Directory.CreateDirectory(Path.Combine(_raiz, "semilla")).FullName;
            ReadingInstallation.Git(_raiz, "init", "--quiet", "--bare", "--initial-branch=main", Repositorio);
            ReadingInstallation.Git(semilla, "init", "--quiet", "--initial-branch=main");
            ReadingInstallation.Git(semilla, "config", "core.autocrlf", "false");
            ReadingInstallation.Git(semilla, "lfs", "install", "--local");
            new VaultRepository(semilla).Create("personal", "es");
            ReadingInstallation.Git(semilla, "push", "--quiet", Repositorio, "HEAD:refs/heads/main");

            var puerto = PuertoLibre();
            Origen = $"{(certificado is null ? "http" : "https")}://127.0.0.1:{puerto}";
            var builder = WebApplication.CreateSlimBuilder();
            builder.Logging.ClearProviders();
            builder.WebHost.UseKestrelHttpsConfiguration().ConfigureKestrel(kestrel => kestrel.Listen(IPAddress.Loopback, puerto, escucha =>
            {
                if (certificado is not null)
                {
                    escucha.UseHttps(certificado);
                }
            }));
            _app = builder.Build();
            _app.Run(AtenderAsync);
        }

        internal static async Task<ServidorGit> IniciarAsync(string raiz, X509Certificate2? certificado = null)
        {
            var servidor = new ServidorGit(raiz, certificado);
            await servidor._app.StartAsync();
            return servidor;
        }

        private async Task AtenderAsync(HttpContext contexto)
        {
            Interlocked.Increment(ref _peticiones);
            var (peticion, respuesta) = (contexto.Request, contexto.Response);
            var autorizacion = peticion.Headers.Authorization.ToString();
            if (autorizacion.Length == 0)
            {
                respuesta.StatusCode = 401;
                respuesta.Headers.WWWAuthenticate = "Basic realm=\"pruebas\"";
                return;
            }
            if (autorizacion != Autorizacion)
            {
                respuesta.StatusCode = 403;
                respuesta.ContentType = "text/plain";
                await respuesta.WriteAsync("No se admite " + Encoding.UTF8.GetString(Convert.FromBase64String(autorizacion["Basic ".Length..])));
                return;
            }
            var ruta = peticion.Path.Value!;
            if (ruta.StartsWith("/lfs/", StringComparison.Ordinal))
            {
                var fichero = Path.Combine(_raiz, "lfs", Path.GetFileName(ruta));
                if (HttpMethods.IsPut(peticion.Method))
                {
                    await using var destino = File.Create(fichero);
                    await peticion.Body.CopyToAsync(destino);
                }
                else
                {
                    await respuesta.Body.WriteAsync(await File.ReadAllBytesAsync(fichero));
                }
            }
            else if (ruta.EndsWith("/info/lfs/objects/batch", StringComparison.Ordinal))
            {
                await LoteAsync(peticion, respuesta);
            }
            else if (ruta.Contains("/info/lfs/", StringComparison.Ordinal))
            {
                respuesta.StatusCode = 404;
            }
            else
            {
                await GitAsync(peticion, respuesta);
            }
        }

        private async Task LoteAsync(HttpRequest peticion, HttpResponse respuesta)
        {
            using var lote = await JsonDocument.ParseAsync(peticion.Body);
            var operacion = lote.RootElement.GetProperty("operation").GetString()!;
            var objetos = lote.RootElement.GetProperty("objects").EnumerateArray().Select(objeto => new
            {
                oid = objeto.GetProperty("oid").GetString(),
                size = objeto.GetProperty("size").GetInt64(),
                actions = new Dictionary<string, object> { [operacion] = new { href = $"{Origen}/lfs/{objeto.GetProperty("oid").GetString()}", header = new { Authorization = Autorizacion } } }
            }).ToArray();
            respuesta.ContentType = "application/vnd.git-lfs+json";
            await respuesta.WriteAsync(JsonSerializer.Serialize(new { transfer = "basic", objects = objetos }));
        }

        private async Task GitAsync(HttpRequest peticion, HttpResponse respuesta)
        {
            var inicio = Proceso("git", _raiz, "http-backend");
            inicio.Environment["GIT_PROJECT_ROOT"] = _raiz;
            inicio.Environment["GIT_HTTP_EXPORT_ALL"] = "1";
            inicio.Environment["PATH_INFO"] = peticion.Path.Value;
            inicio.Environment["QUERY_STRING"] = peticion.QueryString.Value!.TrimStart('?');
            inicio.Environment["REQUEST_METHOD"] = peticion.Method;
            inicio.Environment["CONTENT_TYPE"] = peticion.ContentType ?? "";
            inicio.Environment["HTTP_CONTENT_ENCODING"] = peticion.Headers.ContentEncoding.ToString();
            inicio.Environment["GIT_PROTOCOL"] = peticion.Headers["Git-Protocol"].ToString();
            inicio.Environment["REMOTE_USER"] = Usuario;
            using var cuerpo = new MemoryStream();
            await peticion.Body.CopyToAsync(cuerpo);
            inicio.Environment["CONTENT_LENGTH"] = cuerpo.Length.ToString(CultureInfo.InvariantCulture);
            using var proceso = Process.Start(inicio)!;
            var error = proceso.StandardError.ReadToEndAsync();
            using var salida = new MemoryStream();
            var lectura = proceso.StandardOutput.BaseStream.CopyToAsync(salida);
            await proceso.StandardInput.BaseStream.WriteAsync(cuerpo.ToArray());
            proceso.StandardInput.Close();
            await lectura;
            await error;
            await proceso.WaitForExitAsync();
            var bytes = salida.ToArray();
            var fin = bytes.AsSpan().IndexOf("\r\n\r\n"u8);
            foreach (var linea in Encoding.ASCII.GetString(bytes, 0, fin).Split("\r\n"))
            {
                var (nombre, valor) = (linea[..linea.IndexOf(':')], linea[(linea.IndexOf(':') + 1)..].Trim());
                if (nombre == "Status")
                {
                    respuesta.StatusCode = int.Parse(valor[..3], CultureInfo.InvariantCulture);
                }
                else
                {
                    respuesta.Headers[nombre] = valor;
                }
            }
            await respuesta.Body.WriteAsync(bytes.AsMemory(fin + 4));
        }

        public async ValueTask DisposeAsync() => await _app.DisposeAsync();
    }

    /// <summary>Un <c>sshd</c> del propio usuario que solo ejecuta las órdenes de git y <c>git-lfs-authenticate</c>, como GitHub.</summary>
    private sealed class ServidorSsh : IDisposable
    {
        private const string Programa = "/usr/sbin/sshd";
        private readonly Process _proceso;
        private readonly int _puerto;

        internal string ClaveCliente { get; }
        internal string ClaveServidor { get; }
        internal string Url { get; }
        internal string LineaConocidos(string publica) => $"[127.0.0.1]:{_puerto} {File.ReadAllText(publica)}";

        private ServidorSsh(Process proceso, int puerto, string cliente, string servidor, string url) =>
            (_proceso, _puerto, ClaveCliente, ClaveServidor, Url) = (proceso, puerto, cliente, servidor, url);

        internal static async Task<ServidorSsh> IniciarAsync(ServidorGit git)
        {
            if (!File.Exists(Programa))
            {
                // En CI tiene que estar: si faltara, SSH quedaría sin probar y sin que nadie lo notara.
                Assert.IsNull(Environment.GetEnvironmentVariable("CI"), $"Falta {Programa}.");
                Assert.Inconclusive($"Sin {Programa} no se puede probar un remoto SSH.");
            }
            // sshd no admite espacios ni comillas en algunas de sus opciones.
            var raiz = Directory.CreateTempSubdirectory("sbrain-sshd-").FullName;
            string Clave(string nombre)
            {
                var ruta = Path.Combine(raiz, nombre);
                using var generar = Process.Start(Proceso("ssh-keygen", raiz, "-q", "-t", "ed25519", "-N", "", "-f", ruta))!;
                generar.WaitForExit();
                Assert.AreEqual(0, generar.ExitCode);
                return ruta;
            }
            var (cliente, servidor) = (Clave("cliente"), Clave("servidor"));
            var orden = Path.Combine(raiz, "orden.sh");
            await File.WriteAllTextAsync(orden, $$$"""
                #!/bin/sh
                case "$SSH_ORIGINAL_COMMAND" in
                  git-lfs-authenticate*)
                    printf '%s' '{"href":"{{{git.Url}}}/info/lfs","header":{"Authorization":"{{{ServidorGit.Autorizacion}}}"}}' ;;
                  git-upload-pack*|git-receive-pack*) eval "exec $SSH_ORIGINAL_COMMAND" ;;
                  *) echo "orden no admitida" >&2; exit 127 ;;
                esac
                """.ReplaceLineEndings("\n") + "\n");
            // La ruta real lleva espacio y comilla: el remoto usa un enlace.
            var enlace = Path.Combine(raiz, "privado.git");
            Directory.CreateSymbolicLink(enlace, git.Repositorio);
            await File.WriteAllTextAsync(Path.Combine(raiz, "autorizadas"),
                $"restrict,command=\"sh {orden}\" {await File.ReadAllTextAsync(cliente + ".pub")}");
            var puerto = PuertoLibre();
            var config = Path.Combine(raiz, "sshd_config");
            await File.WriteAllTextAsync(config, $"""
                ListenAddress 127.0.0.1
                Port {puerto}
                HostKey {servidor}
                AuthorizedKeysFile {raiz}/autorizadas
                PidFile none
                StrictModes no
                UsePAM no
                PasswordAuthentication no
                KbdInteractiveAuthentication no

                """);
            var inicio = Proceso(Programa, raiz, "-D", "-e", "-f", config);
            var proceso = Process.Start(inicio)!;
            var registro = new StringBuilder();
            proceso.ErrorDataReceived += (_, linea) => { lock (registro) { registro.AppendLine(linea.Data); } };
            proceso.BeginErrorReadLine();
            for (var intento = 0; ; intento++)
            {
                try
                {
                    using var prueba = new TcpClient();
                    await prueba.ConnectAsync(IPAddress.Loopback, puerto);
                    break;
                }
                catch (SocketException)
                {
                    lock (registro)
                    {
                        Assert.IsLessThan(100, intento, $"sshd no arrancó: {registro}");
                    }
                    await Task.Delay(100);
                }
            }
            return new(proceso, puerto, cliente, servidor, $"ssh://{Environment.UserName}@127.0.0.1:{puerto}{enlace}");
        }

        public void Dispose()
        {
            _proceso.Kill(entireProcessTree: true);
            _proceso.Dispose();
            Directory.Delete(Path.GetDirectoryName(ClaveCliente)!, recursive: true);
        }
    }
}
