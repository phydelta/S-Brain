using System.Diagnostics;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Microsoft.Extensions.Logging.Abstractions;
using SBrain.Service;

namespace SBrain.Vault.Tests;

/// <summary>Fuentes reales de los avisos de la instalación (#58; UI-003): credencial (SEC-030), disco (NFR-026),
/// <c>repos.yaml</c> (DEP-028), certificado (DEP-031) y copia del estado (NFR-032).</summary>
[TestClass]
public sealed class InstallationSignalsTests
{
    private const string ReposValido =
        "version: 1\nrepos:\n  - id: demo\n    remote: https://example.invalid/demo.git\n    provider: github\n";
    private const long Gib = 1024L * 1024 * 1024;

    private readonly DirectoryInfo _directorio = Directory.CreateTempSubdirectory("sbrain-avisos-");

    /// <summary>Los repositorios de estas pruebas no declaran credencial: sin la predeterminada, avisarían siempre.</summary>
    [TestInitialize]
    public void SembrarCredencial() => File.WriteAllText(Ruta("git-default.token"), "usuario:x");

    [TestCleanup]
    public void Limpiar()
    {
        foreach (var fichero in _directorio.EnumerateFiles("*", SearchOption.AllDirectories))
        {
            fichero.IsReadOnly = false;
        }
        _directorio.Delete(recursive: true);
    }

    private string Ruta(string nombre) => Path.Combine(_directorio.FullName, nombre);

    private sealed class Volumen(Func<(long, long)> leer) : IVolumeSpace
    {
        public (long Free, long Total) Read(string path) => leer();
    }

    private CertificateReloader Recarga(ServiceCertificate? inicial = null) =>
        new(inicial ?? ServiceCertificate.None, _directorio.FullName, TimeProvider.System, NullLogger<CertificateReloader>.Instance);

    private static readonly Volumen Amplio = new(() => (90 * Gib, 100 * Gib));

    /// <summary>Lee señales y avisos de una instalación sin arrancar, salvo que se pida esperar a un fallo.</summary>
    private async Task<(InstallationSignals Senales, IReadOnlyList<InstallationNotice> Avisos)> LeerAsync(
        InstallationOptions? opciones = null, IVolumeSpace? volumen = null, ServiceCertificate? certificado = null,
        Action<InstallationState>? preparar = null, bool esperarFallo = false)
    {
        opciones ??= Opciones();
        using var estado = new InstallationState(opciones.DataDirectory);
        preparar?.Invoke(estado);
        using var instalacion = new VaultInstallation(opciones, estado, TimeProvider.System, NullLogger<VaultInstallation>.Instance);
        if (esperarFallo)
        {
            await instalacion.StartAsync(CancellationToken.None);
            var limite = DateTime.UtcNow.AddSeconds(60);
            while (instalacion.Repositories[0].Failure is null)
            {
                Assert.IsLessThan(limite, DateTime.UtcNow, "El repositorio no llegó a fallar.");
                await Task.Delay(50);
            }
        }
        try
        {
            var fuente = new ServiceSignalSource(instalacion, opciones, estado, Recarga(certificado),
                volumen ?? Amplio, NullLogger<ServiceSignalSource>.Instance);
            var senales = await fuente.ReadAsync(CancellationToken.None);
            return (senales, InstallationNotices.From(senales, DateTimeOffset.UtcNow));
        }
        finally
        {
            if (esperarFallo)
            {
                await instalacion.StopAsync(CancellationToken.None);
            }
        }
    }

    private InstallationOptions Opciones(string? credencial = null, string remoto = "https://example.invalid/demo.git") =>
        new(Ruta("data"), [new RepositoryOptions("demo", remoto, "main", credencial)], SecretsDirectory: _directorio.FullName);

    private static void CopiaCorrecta(InstallationState estado) => estado.RecordBackup(DateTimeOffset.UtcNow, "copia.db", true);

    // ---------- SEC-030 ----------

    [TestMethod]
    [DataRow("", "falta su fichero")]
    [DataRow("key,token", "mal configurada")]
    public async Task Sec030_LaCredencialAusenteODuplicadaAvisaConSuNombreYMotivo(string ficheros, string motivo)
    {
        foreach (var tipo in ficheros.Split(',', StringSplitOptions.RemoveEmptyEntries))
        {
            File.WriteAllText(Ruta($"git-lector.{tipo}"), "contenido-secreto");
        }
        var aviso = (await LeerAsync(Opciones("lector"), preparar: CopiaCorrecta)).Avisos.Single();
        Assert.AreEqual(NoticeKind.CredentialFailed, aviso.Kind);
        Assert.AreEqual("demo", aviso.Repository);
        Assert.Contains("«lector»", aviso.Detail!);
        Assert.Contains(motivo, aviso.Detail!);
        Assert.DoesNotContain("contenido-secreto", aviso.Detail!);
    }

    [TestMethod]
    public void Sec030_LaCredencialIlegibleSeDistingueDeLaAusente()
    {
        using var bloqueado = new FileStream(Ruta("git-lector.token"), FileMode.Create, FileAccess.ReadWrite, FileShare.None);
        Assert.Contains("no se puede leer", GitCredentials.Problem(Opciones("lector").Repositories[0], _directorio.FullName)!);
    }

    [TestMethod]
    public async Task Sec030_ConLaCredencialDeclaradaOLaPredeterminadaNoAvisaYSinNingunaSi()
    {
        File.WriteAllText(Ruta("git-lector.token"), "usuario:x");
        Assert.IsEmpty((await LeerAsync(Opciones("lector"), preparar: CopiaCorrecta)).Avisos);
        Assert.IsEmpty((await LeerAsync(Opciones(), preparar: CopiaCorrecta)).Avisos);
        File.Delete(Ruta("git-default.token"));
        var aviso = (await LeerAsync(Opciones(), preparar: CopiaCorrecta)).Avisos.Single();
        Assert.AreEqual(NoticeKind.CredentialFailed, aviso.Kind);
        Assert.Contains("«default»", aviso.Detail!);
    }

    [TestMethod]
    public async Task Sec030_UnRemotoQueRechazaLaCredencialAvisaDeLaCredencialYNoDeOtroFallo()
    {
        using var remoto = new TcpListener(IPAddress.Loopback, 0);
        remoto.Start();
        var atender = ResponderSiempre401Async(remoto);
        var url = $"http://127.0.0.1:{((IPEndPoint)remoto.LocalEndpoint).Port}/demo.git";
        File.WriteAllText(Ruta("git-lector.token"), "usuario:x");

        var aviso = (await LeerAsync(Opciones("lector", url), preparar: CopiaCorrecta, esperarFallo: true)).Avisos.Single();
        remoto.Stop();
        await atender;

        Assert.AreEqual(NoticeKind.CredentialFailed, aviso.Kind);
        Assert.AreEqual("Credencial «lector»: el remoto la rechaza.", aviso.Detail);
    }

    [TestMethod]
    public async Task Sec030_ConElClonHechoElRechazoAvisaYUnEstadoIlegibleNoOcultaLaCredencialAusente()
    {
        using var remoto = new TcpListener(IPAddress.Loopback, 0);
        remoto.Start();
        var atender = ResponderSiempre401Async(remoto);
        var url = $"http://127.0.0.1:{((IPEndPoint)remoto.LocalEndpoint).Port}/demo.git";
        var opciones = Opciones("lector", url);
        File.WriteAllText(Ruta("git-lector.token"), "usuario:x");
        using (var mundo = ReadingWorld.CreateSynthetic())
        {
            ReadingInstallation.Seed(mundo.Repo, opciones.DataDirectory);
        }
        var clon = Path.Combine(opciones.DataDirectory, "repos", "demo");
        ReadingInstallation.Git(clon, "remote", "set-url", "origin", url);
        using var estado = new InstallationState(opciones.DataDirectory);
        CopiaCorrecta(estado);
        using var instalacion = new VaultInstallation(opciones, estado, TimeProvider.System, NullLogger<VaultInstallation>.Instance);
        var fuente = new ServiceSignalSource(instalacion, opciones, estado, Recarga(), Amplio,
            NullLogger<ServiceSignalSource>.Instance);
        async Task<RepositorySignal> Senal() => (await fuente.ReadAsync(CancellationToken.None)).Repositories.Single();
        await instalacion.StartAsync(CancellationToken.None);
        try
        {
            var limite = DateTime.UtcNow.AddSeconds(60);
            var senal = await Senal();
            while (!senal.CredentialFailed)
            {
                Assert.IsLessThan(limite, DateTime.UtcNow, "No se reconoció el rechazo.");
                await Task.Delay(100);
                senal = await Senal();
            }
            Assert.IsNull(instalacion.Repositories[0].Failure, "El rechazo debe llegar por el estado de la sincronización.");
            Assert.IsTrue(senal.Available, "El clon sigue sirviendo lecturas.");
            Assert.AreEqual("Credencial «lector»: el remoto la rechaza.", senal.Error);

            // Clon dañado: su estado no se puede leer.
            File.Move(Path.Combine(clon, ".git", "HEAD"), Path.Combine(clon, ".git", "HEAD.roto"));
            senal = await Senal();
            Assert.IsFalse(senal.Available);
            Assert.AreEqual("No se pudo leer el estado del repositorio.", senal.Error);
            File.Delete(Ruta("git-lector.token"));
            senal = await Senal();
            Assert.IsTrue(senal.CredentialFailed);
            Assert.Contains("falta su fichero", senal.Error!);
        }
        finally
        {
            await instalacion.StopAsync(CancellationToken.None);
            remoto.Stop();
            await atender;
        }
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    // Git para Windows da otro mensaje (schannel); el servicio se despliega en Linux.
    [OSCondition(ConditionMode.Exclude, OperatingSystems.Windows)]
    public async Task Sec005_UnCertificadoSinVerificarDejaElRepositorioNoDisponibleConSuMotivo(bool conClon)
    {
        using var certificado = GitCredentialsTests.Certificados().Servidor;
        using var remoto = new TcpListener(IPAddress.Loopback, 0);
        remoto.Start();
        var atender = SaludarConTlsAsync(remoto, certificado);
        var url = $"https://127.0.0.1:{((IPEndPoint)remoto.LocalEndpoint).Port}/demo.git";
        var opciones = Opciones(remoto: url);
        if (conClon)
        {
            using var mundo = ReadingWorld.CreateSynthetic();
            ReadingInstallation.Seed(mundo.Repo, opciones.DataDirectory);
            ReadingInstallation.Git(Path.Combine(opciones.DataDirectory, "repos", "demo"), "remote", "set-url", "origin", url);
        }
        using var estado = new InstallationState(opciones.DataDirectory);
        using var instalacion = new VaultInstallation(opciones, estado, TimeProvider.System, NullLogger<VaultInstallation>.Instance);
        var fuente = new ServiceSignalSource(instalacion, opciones, estado, Recarga(), Amplio, NullLogger<ServiceSignalSource>.Instance);
        await instalacion.StartAsync(CancellationToken.None);
        try
        {
            var limite = DateTime.UtcNow.AddSeconds(60);
            RepositorySignal senal;
            while ((senal = (await fuente.ReadAsync(CancellationToken.None)).Repositories.Single()).Error?.Contains("certificado HTTPS") != true)
            {
                Assert.IsLessThan(limite, DateTime.UtcNow, $"No se explicó el fallo: {senal.Error}");
                await Task.Delay(100);
            }
            Assert.IsFalse(senal.Available);
            Assert.IsFalse(senal.CredentialFailed);
            Assert.AreEqual(conClon, instalacion.Repositories[0].Failure is null, "Con clon, el fallo llega por la sincronización.");
        }
        finally
        {
            await instalacion.StopAsync(CancellationToken.None);
            remoto.Stop();
            await atender;
        }
    }

    private static async Task SaludarConTlsAsync(TcpListener remoto, X509Certificate2 certificado)
    {
        while (true)
        {
            try
            {
                using var cliente = await remoto.AcceptTcpClientAsync();
                await using var tls = new SslStream(cliente.GetStream());
                await tls.AuthenticateAsServerAsync(certificado);
                await tls.ReadAsync(new byte[1]);
            }
            catch (Exception error) when (error is IOException or AuthenticationException)
            {
                // Git corta al no poder verificar el certificado.
            }
            catch (Exception error) when (error is SocketException or ObjectDisposedException)
            {
                return;
            }
        }
    }

    [TestMethod]
    public async Task Sec030_UnRemotoInaccesibleAvisaDeNoDisponibleYNoDeLaCredencial()
    {
        var aviso = (await LeerAsync(Opciones(remoto: "http://127.0.0.1:1/demo.git"), preparar: CopiaCorrecta, esperarFallo: true))
            .Avisos.Single();
        Assert.AreEqual(NoticeKind.RepositoryUnavailable, aviso.Kind);
    }

    [TestMethod]
    [DataRow("fatal: Authentication failed for 'https://github.com/o/r.git/'", true)]
    [DataRow("fatal: could not read Username for 'https://github.com': terminal prompts disabled", true)]
    [DataRow("git@github.com: Permission denied (publickey).", true)]
    [DataRow("fatal: unable to access 'https://github.com/o/r.git/': The requested URL returned error: 403", true)]
    [DataRow("ERROR: The key you are authenticating with has been marked as read only.", true)]
    [DataRow("ERROR: Permission to o/r.git denied to deploy key", true)]
    [DataRow("fatal: unable to access 'https://x.invalid/': Could not resolve host: x.invalid", false)]
    [DataRow("fatal: unable to access 'https://github.com/': The requested URL returned error: 500", false)]
    [DataRow("remote: Repository not found.", false)]
    [DataRow("Host key verification failed.", false)]
    // Gitea 29: token o clave de solo lectura, clave de otro repositorio y repositorio que no existe.
    [DataRow("remote: error: User permission denied for writing.", true)]
    [DataRow("error: User key 1:(DeployKey) has no \"write\" permission for sistema/kb", true)]
    [DataRow("error: Deploy-key 2:(DeployKey) has no \"read\" permission for sistema/kb", true)]
    [DataRow("remote: Failed to authenticate user\nfatal: Authentication failed for 'https://gitea.invalid/o/r.git/'", true)]
    [DataRow("error: Cannot find repository sistema/kb", false)]
    [DataRow(null, false)]
    public void Sec030_SoloLosRechazosDeCredencialSeReconocenComoTales(string? error, bool esperado) =>
        Assert.AreEqual(esperado, GitCredentials.IsRejection(error));

    private static async Task ResponderSiempre401Async(TcpListener remoto)
    {
        try
        {
            while (true)
            {
                using var cliente = await remoto.AcceptTcpClientAsync();
                await using var flujo = cliente.GetStream();
                using var lector = new StreamReader(flujo, leaveOpen: true);
                while (!string.IsNullOrEmpty(await lector.ReadLineAsync()))
                {
                }
                await flujo.WriteAsync("HTTP/1.1 401 Unauthorized\r\nWWW-Authenticate: Basic realm=\"x\"\r\nContent-Length: 0\r\nConnection: close\r\n\r\n"u8.ToArray());
            }
        }
        catch (Exception error) when (error is SocketException or ObjectDisposedException)
        {
            // El listener se ha detenido al terminar la prueba.
        }
    }

    // ---------- NFR-026 ----------

    [TestMethod]
    [DataRow(10L, 2L)]    // 5 % = 0,5 GiB: rige el mínimo de 2 GiB
    [DataRow(1000L, 50L)] // 5 % = 50 GiB: rige el porcentaje
    public async Task Nfr026_LaReservaEsElMayorDeLosDosValoresYPorDebajoAvisa(long totalGib, long reservaGib)
    {
        var justo = await LeerAsync(volumen: new Volumen(() => (reservaGib * Gib, totalGib * Gib)), preparar: CopiaCorrecta);
        Assert.AreEqual(reservaGib * Gib, justo.Senales.Disk!.ReserveBytes);
        Assert.IsEmpty(justo.Avisos);
        var lleno = await LeerAsync(volumen: new Volumen(() => (reservaGib * Gib - 1, totalGib * Gib)), preparar: CopiaCorrecta);
        Assert.AreEqual(NoticeKind.LowDiskSpace, lleno.Avisos.Single().Kind);
    }

    [TestMethod]
    public void Nfr026_LaReservaSeLeeDeSettingsYSeValida()
    {
        File.WriteAllText(Ruta("repos.yaml"), ReposValido);
        var ajustes = Ruta("settings.yaml");
        InstallationOptions Cargar() => InstallationOptions.Load(Ruta("repos.yaml"), ajustes, Ruta("data"));

        Assert.AreEqual((2, 5), (Cargar().StorageReserveGib, Cargar().StorageReservePercent));
        File.WriteAllText(ajustes, "storage:\n  reserve_gib: 7\n  reserve_percent: 12\n");
        Assert.AreEqual((7, 12), (Cargar().StorageReserveGib, Cargar().StorageReservePercent));
        File.WriteAllText(ajustes, "storage:\n  reserve_percent: 100\n  otra: 1\n");
        var error = Assert.ThrowsExactly<InvalidDataException>(Cargar);
        Assert.Contains("storage.reserve_percent", error.Message);
        Assert.Contains("otra", error.Message);
    }

    [TestMethod]
    public void Nfr026_ElVolumenRealSeMide()
    {
        var (libre, total) = new VolumeSpace().Read(_directorio.FullName);
        Assert.IsGreaterThan(0L, total);
        Assert.IsInRange(0L, total, libre);
    }

    // ---------- DEP-028 ----------

    [TestMethod]
    public async Task Dep028_ReposYamlInvalidoAvisaConSusErroresHastaQueSeCorrige()
    {
        var fichero = Ruta("repos.yaml");
        File.WriteAllText(fichero, ReposValido);
        var opciones = InstallationOptions.Load(fichero, Ruta("settings.yaml"), Ruta("data"), _directorio.FullName);
        async Task<IReadOnlyList<InstallationNotice>> Avisos() => (await LeerAsync(opciones, preparar: CopiaCorrecta)).Avisos
            .Where(aviso => aviso.Kind == NoticeKind.InvalidRepositoriesConfiguration).ToArray();

        Assert.IsEmpty(await Avisos());
        File.WriteAllText(fichero, ReposValido.Replace("provider: github", "provider: otro"));
        Assert.Contains("repos[0].provider", (await Avisos()).Single().Detail!);
        Assert.AreEqual("demo", opciones.Repositories.Single().Id, "Se sigue con la configuración anterior.");
        File.Delete(fichero);
        Assert.HasCount(1, await Avisos());
        File.WriteAllText(fichero, ReposValido);
        Assert.IsEmpty(await Avisos());
    }

    // ---------- DEP-031 ----------

    private void EscribirCertificado(DateTimeOffset caduca, DateTimeOffset? desde = null, string? uso = null)
    {
        using var clave = RSA.Create(2048);
        var solicitud = new CertificateRequest("CN=localhost", clave, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        if (uso is not null)
        {
            solicitud.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension([new Oid(uso)], critical: false));
        }
        using var certificado = solicitud.CreateSelfSigned(desde ?? caduca.AddYears(-1), caduca);
        File.WriteAllText(Ruta("tls.crt"), certificado.ExportCertificatePem());
        File.WriteAllText(Ruta("tls.key"), clave.ExportPkcs8PrivateKeyPem());
    }

    [TestMethod]
    [DataRow(-1, NoticeKind.CertificateExpired)]
    [DataRow(29, NoticeKind.CertificateExpiring)]
    [DataRow(60, null)]
    public async Task Dep031_LaCaducidadSaleDelCertificadoCargado(int dias, NoticeKind? esperado)
    {
        EscribirCertificado(DateTimeOffset.UtcNow.AddDays(dias));
        var avisos = (await LeerAsync(certificado: ServiceCertificate.Load(_directorio.FullName), preparar: CopiaCorrecta)).Avisos;
        Assert.AreEqual(esperado, avisos.SingleOrDefault()?.Kind);
    }

    [TestMethod]
    public void Dep023_SeCargaTambienLaCadenaIntermediaDelFichero()
    {
        EscribirCertificado(DateTimeOffset.UtcNow.AddDays(60));
        var hoja = File.ReadAllText(Ruta("tls.crt"));
        var clave = File.ReadAllText(Ruta("tls.key"));
        EscribirCertificado(DateTimeOffset.UtcNow.AddDays(90));
        using var intermedio = X509CertificateLoader.LoadCertificateFromFile(Ruta("tls.crt"));
        File.WriteAllText(Ruta("tls.crt"), hoja + "\n" + intermedio.ExportCertificatePem());
        File.WriteAllText(Ruta("tls.key"), clave);

        var cargado = ServiceCertificate.Load(_directorio.FullName);
        Assert.IsTrue(cargado.Certificate!.HasPrivateKey);
        Assert.HasCount(2, cargado.Chain);
        Assert.Contains(intermedio.Thumbprint, cargado.Chain.Select(certificado => certificado.Thumbprint));
    }

    [TestMethod]
    public void Dep038_SinCertificadoOConUnaClaveQueNoCorrespondeNoSeCarga()
    {
        Assert.ThrowsExactly<InvalidOperationException>(() => ServiceCertificate.Load(_directorio.FullName));
        EscribirCertificado(DateTimeOffset.UtcNow.AddDays(60));
        using var otra = RSA.Create(2048);
        File.WriteAllText(Ruta("tls.key"), otra.ExportPkcs8PrivateKeyPem());
        Assert.ThrowsExactly<InvalidOperationException>(() => ServiceCertificate.Load(_directorio.FullName));
    }

    [TestMethod]
    public void Dep030_UnCertificadoRenovadoSustituyeAlAnteriorYUnoNoValidoNo()
    {
        EscribirCertificado(DateTimeOffset.UtcNow.AddDays(10));
        var (certificadoInicial, claveInicial) = (File.ReadAllText(Ruta("tls.crt")), File.ReadAllText(Ruta("tls.key")));
        var inicial = ServiceCertificate.Load(_directorio.FullName);
        using var recarga = Recarga(inicial);
        recarga.Refresh();
        Assert.AreSame(inicial, recarga.Current, "Sin cambios no se recarga.");

        // Renovación a medias: el certificado nuevo con la clave anterior.
        EscribirCertificado(DateTimeOffset.UtcNow.AddDays(90));
        var claveNueva = File.ReadAllText(Ruta("tls.key"));
        File.WriteAllText(Ruta("tls.key"), claveInicial);
        for (var vez = 0; vez < 2; vez++)
        {
            recarga.Refresh();
            Assert.AreSame(inicial, recarga.Current);
            Assert.Contains("que se correspondan", recarga.Error!);
            Assert.DoesNotContain("PRIVATE KEY", recarga.Error!);
        }

        File.WriteAllText(Ruta("tls.key"), claveNueva);
        recarga.Refresh();
        Assert.IsNull(recarga.Error);
        using var esperado = X509CertificateLoader.LoadCertificateFromFile(Ruta("tls.crt"));
        Assert.AreEqual(esperado.Thumbprint, recarga.Current.Certificate!.Thumbprint);
        Assert.AreEqual(esperado.Thumbprint, recarga.Current.Context!.TargetCertificate.Thumbprint);

        // Con los ficheros ausentes o vacíos sigue el que está en uso, y el aviso se retira al reponerlos.
        var renovado = recarga.Current;
        var certificadoNuevo = File.ReadAllText(Ruta("tls.crt"));
        File.Delete(Ruta("tls.crt"));
        recarga.Refresh();
        Assert.IsNotNull(recarga.Error);
        File.WriteAllText(Ruta("tls.crt"), "");
        recarga.Refresh();
        Assert.IsNotNull(recarga.Error);
        Assert.AreSame(renovado, recarga.Current);
        File.WriteAllText(Ruta("tls.crt"), certificadoNuevo);
        recarga.Refresh();
        Assert.IsNull(recarga.Error);
        Assert.AreSame(renovado, recarga.Current);

        // Se puede volver a un certificado anterior.
        File.WriteAllText(Ruta("tls.crt"), certificadoInicial);
        File.WriteAllText(Ruta("tls.key"), claveInicial);
        recarga.Refresh();
        Assert.AreEqual(inicial.Certificate!.Thumbprint, recarga.Current.Certificate!.Thumbprint);
    }

    [TestMethod]
    public void Dep030_NoSustituyeAlAnteriorUnCertificadoCaducadoFuturoDeOtroUsoODanado()
    {
        var hoy = DateTimeOffset.UtcNow;
        EscribirCertificado(hoy.AddDays(10));
        var inicial = ServiceCertificate.Load(_directorio.FullName);
        using var recarga = Recarga(inicial);
        void Rechaza(string motivo)
        {
            recarga.Refresh();
            Assert.AreSame(inicial, recarga.Current);
            Assert.Contains(motivo, recarga.Error!);
        }

        EscribirCertificado(hoy.AddDays(-1));
        Rechaza("caducado");
        EscribirCertificado(hoy.AddDays(90), desde: hoy.AddDays(1));
        Rechaza("todavía no está vigente");
        EscribirCertificado(hoy.AddDays(90), uso: "1.3.6.1.5.5.7.3.2");
        Rechaza("autenticar un servidor");
        Assert.ThrowsExactly<InvalidOperationException>(() => ServiceCertificate.Load(_directorio.FullName));
        EscribirCertificado(hoy.AddDays(90), uso: "1.3.6.1.5.5.7.3.1");
        var hoja = File.ReadAllText(Ruta("tls.crt"));
        File.WriteAllText(Ruta("tls.crt"), hoja + "\n" + hoja[..(hoja.Length / 2)]);
        Rechaza("incompleto");

        File.WriteAllText(Ruta("tls.crt"), hoja);
        recarga.Refresh();
        Assert.IsNull(recarga.Error);
        Assert.AreNotSame(inicial, recarga.Current);
    }

    // En Windows, .NET guarda los intermedios en el almacén de certificados del usuario: la prueba lo modificaría.
    [TestMethod]
    [OSCondition(OperatingSystems.Linux)]
    public void Dep023_LaCadenaIntermediaSePresentaAlCliente()
    {
        var (desde, hasta) = (DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(60));
        static CertificateRequest Solicitud(string nombre, RSA clave, bool autoridad)
        {
            var solicitud = new CertificateRequest($"CN={nombre}", clave, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            solicitud.CertificateExtensions.Add(new X509BasicConstraintsExtension(autoridad, false, 0, true));
            return solicitud;
        }

        using var claveRaiz = RSA.Create(2048);
        using var claveIntermedia = RSA.Create(2048);
        using var claveHoja = RSA.Create(2048);
        using var raiz = Solicitud("raiz de prueba", claveRaiz, true).CreateSelfSigned(desde, hasta);
        using var intermedioPublico = Solicitud("intermedio de prueba", claveIntermedia, true).Create(raiz, desde, hasta, [1]);
        using var intermedio = intermedioPublico.CopyWithPrivateKey(claveIntermedia);
        using var hoja = Solicitud("localhost", claveHoja, false).Create(intermedio, desde, hasta, [2]);
        File.WriteAllText(Ruta("tls.crt"), hoja.ExportCertificatePem() + "\n" + intermedio.ExportCertificatePem());
        File.WriteAllText(Ruta("tls.key"), claveHoja.ExportPkcs8PrivateKeyPem());

        var contexto = ServiceCertificate.Load(_directorio.FullName).Context!;
        Assert.AreEqual(hoja.Thumbprint, contexto.TargetCertificate.Thumbprint);
        Assert.Contains(intermedio.Thumbprint, contexto.IntermediateCertificates.Select(certificado => certificado.Thumbprint));
    }

    [TestMethod]
    public async Task Dep030_UnCertificadoNuevoNoValidoAvisaEnLaWeb()
    {
        EscribirCertificado(DateTimeOffset.UtcNow.AddDays(60));
        using var recarga = Recarga(ServiceCertificate.Load(_directorio.FullName));
        File.WriteAllText(Ruta("tls.key"), "no es una clave");
        recarga.Refresh();
        var opciones = Opciones();
        using var estado = new InstallationState(opciones.DataDirectory);
        CopiaCorrecta(estado);
        using var instalacion = new VaultInstallation(opciones, estado, TimeProvider.System, NullLogger<VaultInstallation>.Instance);
        var fuente = new ServiceSignalSource(instalacion, opciones, estado, recarga, Amplio, NullLogger<ServiceSignalSource>.Instance);
        var aviso = InstallationNotices.From(await fuente.ReadAsync(CancellationToken.None), DateTimeOffset.UtcNow).Single();
        Assert.AreEqual(NoticeKind.InvalidCertificate, aviso.Kind);
        Assert.AreEqual(recarga.Error, aviso.Detail);
    }

    [TestMethod]
    public async Task Dep030_ElServicioSirvePorHttpsConElCertificadoPemYLoRenuevaSinReiniciar()
    {
        EscribirCertificado(DateTimeOffset.UtcNow.AddDays(10));
        int puerto;
        using (var libre = new TcpListener(IPAddress.Loopback, 0))
        {
            libre.Start();
            puerto = ((IPEndPoint)libre.LocalEndpoint).Port;
        }
        File.WriteAllText(Ruta("repos.yaml"), ReposValido);
        File.WriteAllText(Ruta("settings.yaml"), $"server:\n  https_port: {puerto}\n");
        var inicio = new ProcessStartInfo("dotnet", [Path.Combine(AppContext.BaseDirectory, "SBrain.Service.dll")])
        {
            UseShellExecute = false,
            WorkingDirectory = AppContext.BaseDirectory
        };
        inicio.Environment["SBrain__ConfigDirectory"] = _directorio.FullName;
        inicio.Environment["SBrain__SecretsDirectory"] = _directorio.FullName;
        inicio.Environment["SBrain__DataDirectory"] = Ruta("data");
        inicio.Environment.Remove("ASPNETCORE_URLS");
        using var proceso = Process.Start(inicio)!;
        try
        {
            string? huella = null;
            // Una conexión nueva por petición, para ver siempre el certificado que se presenta.
            async Task<Version> PedirAsync()
            {
                using var cliente = new HttpClient(new HttpClientHandler
                {
                    ServerCertificateCustomValidationCallback = (_, certificado, _, _) =>
                    {
                        huella = certificado?.Thumbprint;
                        return true;
                    }
                }) { DefaultRequestVersion = HttpVersion.Version20 };
                using var respuesta = await cliente.GetAsync($"https://localhost:{puerto}/api/v1/status");
                return respuesta.Version;
            }
            var limite = DateTime.UtcNow.AddSeconds(60);
            while (true)
            {
                Assert.IsFalse(proceso.HasExited, "El servicio terminó al arrancar.");
                try
                {
                    Assert.AreEqual(HttpVersion.Version20, await PedirAsync(), "HTTPS negocia HTTP/2.");
                    break;
                }
                catch (HttpRequestException) when (DateTime.UtcNow < limite)
                {
                    await Task.Delay(200);
                }
            }
            using var esperado = X509CertificateLoader.LoadCertificateFromFile(Ruta("tls.crt"));
            Assert.AreEqual(esperado.Thumbprint, huella);

            EscribirCertificado(DateTimeOffset.UtcNow.AddDays(90));
            using var renovado = X509CertificateLoader.LoadCertificateFromFile(Ruta("tls.crt"));
            limite = DateTime.UtcNow.AddMinutes(1);
            while (huella != renovado.Thumbprint)
            {
                Assert.IsLessThan(limite, DateTime.UtcNow, "El certificado renovado no se sirve en un minuto.");
                await Task.Delay(500);
                await PedirAsync();
            }
        }
        finally
        {
            proceso.Kill(entireProcessTree: true);
            await proceso.WaitForExitAsync();
        }
    }

    // ---------- NFR-032 y aislamiento ----------

    [TestMethod]
    public async Task Nfr032_SinNingunaCopiaAvisaYTrasUnaCorrectaNo()
    {
        Assert.AreEqual(NoticeKind.BackupMissing, (await LeerAsync()).Avisos.Single().Kind);
        Assert.IsEmpty((await LeerAsync(preparar: CopiaCorrecta)).Avisos);
    }

    [TestMethod]
    public async Task Ui003_UnaSenalQueFallaNoImpideLasDemas()
    {
        var (senales, avisos) = await LeerAsync(Opciones("lector"),
            new Volumen(() => throw new IOException("volumen ilegible")));
        Assert.IsNull(senales.Disk);
        CollectionAssert.AreEquivalent(new[] { NoticeKind.CredentialFailed, NoticeKind.BackupMissing },
            avisos.Select(aviso => aviso.Kind).ToArray());
    }
}
