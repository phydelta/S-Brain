using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using SBrain.Service;
using SBrain.Vault;

namespace SBrain.Vault.Tests;

/// <summary>
/// Issue #44, criterio «subir y pegar registran con el mismo modelo que la API (validaciones y LFS)»: las reglas de entrada
/// compartidas (<see cref="SourceIntake"/>), el registro de la web (<see cref="SourceRegistrar"/>) frente a
/// <c>ops/register_source</c> sobre la misma instalación real, y la regresión de <c>ops/list_sources</c>, que ahora usa el
/// ayudante común <see cref="SourceListing"/>. Cubre ING-001, ING-002, ING-004, ING-018, ING-019, BIN-001, BIN-002,
/// BIN-004, BIN-011, BIN-012, UI-045 y UI-046.
/// </summary>
[TestClass]
[DoNotParallelize]
public sealed class SourceIntakeTests
{
    private const long MiB = 1024 * 1024;

    private static ReadingWorld s_world = null!;
    private static RunningInstallation s_running = null!;
    private static InstallationOptions s_options = null!;
    private static SourceRegistrar s_registrar = null!;
    private static WebApplication s_app = null!;
    private static HttpClient s_client = null!;
    private static string s_repo = "";
    private static int s_contador;

    /// <summary>Nota que llevan por defecto los registros de estas pruebas. El caso sin nota (el más habitual) tiene sus propias
    /// pruebas y lo piden con <c>sinNota</c>: así un defecto en él no tapa la comparación del resto del modelo.</summary>
    private const string NotaPorDefecto = "Nota de prueba";

    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull
    };

    [ClassInitialize]
    public static async Task Prepare(Microsoft.VisualStudio.TestTools.UnitTesting.TestContext _)
    {
        s_world = ReadingWorld.CreateSynthetic();
        s_running = await RunningInstallation.StartAsync(s_world);
        // Límites pequeños para poder superarlos en la prueba: 2 MiB por fichero y 1 MiB de texto pegado o en línea.
        s_options = s_running.Options with { RawFileMib = 2, SourceInlineMib = 1 };
        s_registrar = new SourceRegistrar(s_running.Installation, s_options);
        s_repo = Path.Combine(s_running.Options.DataDirectory, "repos", ReadingInstallation.RepositoryId);

        var builder = WebApplication.CreateBuilder([]);
        builder.WebHost.ConfigureKestrel(kestrel => kestrel.Listen(System.Net.IPAddress.Loopback, 0));
        builder.Services.AddSingleton(s_options);
        builder.Services.AddSingleton(s_running.State);
        builder.Services.AddSingleton(TimeProvider.System);
        builder.Services.AddSingleton(s_running.Installation);
        ServiceApi.Add(builder.Services, ServiceVersion.Api);
        s_app = builder.Build();
        ServiceApi.Map(s_app, ServiceVersion.ApiPath, ServiceVersion.Api, ServiceVersion.McpContract);
        var token = s_running.State.IssueAgent("pruebas-44", null, DateTimeOffset.UtcNow);
        await s_app.StartAsync();
        var direcciones = s_app.Services.GetRequiredService<Microsoft.AspNetCore.Hosting.Server.IServer>().Features
            .Get<Microsoft.AspNetCore.Hosting.Server.Features.IServerAddressesFeature>()!;
        s_client = new HttpClient { BaseAddress = new Uri(direcciones.Addresses.Single()), Timeout = TimeSpan.FromMinutes(2) };
        s_client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
    }

    [ClassCleanup]
    public static async Task Clean()
    {
        s_client.Dispose();
        await s_app.StopAsync();
        await s_app.DisposeAsync();
        await s_running.DisposeAsync();
        s_world.Dispose();
    }

    // ---------- Utilidades ----------

    private static string Nuevo(string prefijo) => $"{prefijo}-{Interlocked.Increment(ref s_contador)}";

    private static string Git(params string[] argumentos) => ReadingInstallation.Git(s_repo, argumentos);

    private static string Head() => Git("rev-parse", "HEAD").Trim();

    private static string Mensaje() => Git("log", "-1", "--format=%B", "HEAD");

    private static string Blob(string ruta) => Git("show", "HEAD:" + ruta);

    private static bool EsPunteroLfs(string ruta) => Blob(ruta).StartsWith("version https://git-lfs.github.com/spec/v1", StringComparison.Ordinal);

    private static async Task<(HttpStatusCode Estado, JsonElement Cuerpo)> ApiTextoAsync(string vault, string nombreOriginal, string texto,
        string? nombre = null, string? carpeta = null, string? nota = null, bool sinNota = false)
    {
        nota ??= sinNota ? null : NotaPorDefecto;
        using var respuesta = await s_client.PostAsJsonAsync("/api/v1/ops/register_source",
            new { vault, original_name = nombreOriginal, content_text = texto, name = nombre, folder = carpeta, note = nota }, Json);
        return (respuesta.StatusCode, await respuesta.Content.ReadFromJsonAsync<JsonElement>());
    }

    private static async Task<string?> SubirAsync(byte[] contenido)
    {
        using var peticion = new ByteArrayContent(contenido);
        peticion.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        using var respuesta = await s_client.PostAsync("/api/v1/uploads", peticion);
        if (respuesta.StatusCode != HttpStatusCode.OK)
        {
            return null;
        }
        return (await respuesta.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("upload_id").GetString();
    }

    private static async Task<(HttpStatusCode Estado, JsonElement Cuerpo)> ApiSubidaAsync(string vault, string nombreOriginal, byte[] contenido,
        string? nombre = null, string? carpeta = null, string? nota = null, bool sinNota = false)
    {
        nota ??= sinNota ? null : NotaPorDefecto;
        var id = await SubirAsync(contenido);
        Assert.IsNotNull(id, "La subida previa debe aceptarse.");
        using var respuesta = await s_client.PostAsJsonAsync("/api/v1/ops/register_source",
            new { vault, original_name = nombreOriginal, upload_id = id, name = nombre, folder = carpeta, note = nota }, Json);
        return (respuesta.StatusCode, await respuesta.Content.ReadFromJsonAsync<JsonElement>());
    }

    private static string[] CodigosApi(JsonElement cuerpo) =>
        [.. cuerpo.GetProperty("error").GetProperty("details").EnumerateArray().Select(detalle => detalle.GetProperty("code").GetString()!).Order()];

    private static string[] Codigos(SourceOutcome resultado) => [.. (resultado.Errors ?? []).Select(error => error.Code).Order()];

    private static Task<SourceOutcome> WebTextoAsync(string vault, string nombreOriginal, string texto, string? nombre = null,
        string? carpeta = null, string? nota = null, bool sinNota = false) =>
        s_registrar.RegisterTextAsync(vault, nombreOriginal, texto, carpeta, nombre, nota ?? (sinNota ? null : NotaPorDefecto), CancellationToken.None);

    private static async Task<SourceOutcome> WebBytesAsync(string vault, string nombreOriginal, byte[] contenido, string? nombre = null,
        string? carpeta = null, string? nota = null, bool sinNota = false)
    {
        await using var flujo = new MemoryStream(contenido);
        return await s_registrar.RegisterAsync(vault, nombreOriginal, flujo, carpeta, nombre, nota ?? (sinNota ? null : NotaPorDefecto), CancellationToken.None);
    }

    // ---------- Reglas compartidas (SourceIntake) ----------

    [TestMethod]
    [Description("Issue #44, ING-004, ING-001: una nota ausente, vacía o de hasta 2000 caracteres es válida; una de 2001 o un nombre original vacío no")]
    public void Ing004_LosArgumentosValidosIncluyenLaNotaAusente()
    {
        // Control positivo y negativo en la misma prueba: el caso por defecto (sin nota) debe ser válido.
        Assert.IsTrue(SourceIntake.ArgumentsValid("nota.md", null), "Sin nota es el caso más habitual y debe ser válido.");
        Assert.IsTrue(SourceIntake.ArgumentsValid("nota.md", ""));
        Assert.IsTrue(SourceIntake.ArgumentsValid("nota.md", new string('n', 2000)));
        Assert.IsFalse(SourceIntake.ArgumentsValid("nota.md", new string('n', 2001)));
        Assert.IsFalse(SourceIntake.ArgumentsValid("", null), "Un nombre original vacío no es válido.");
        Assert.IsFalse(SourceIntake.ArgumentsValid("", "nota"));
    }

    [TestMethod]
    [Description("Issue #44, ING-002: el nombre derivado quita acentos y mayúsculas, la extensión va en minúsculas y sin punto")]
    public void Ing002_ElNombreDerivadoYLaExtensionSiguenElNucleo()
    {
        Assert.AreEqual("mi-nota-nandu", SourceIntake.DeriveName("Mi Nota Ñandú.MD"));
        Assert.AreEqual("md", SourceIntake.ExtensionOf("Mi Nota Ñandú.MD"));
        Assert.AreEqual("informe-2026", SourceIntake.DeriveName("Informe 2026.pdf"));
        Assert.AreEqual("", SourceIntake.ExtensionOf("sin-extension"));
        Assert.IsTrue(SourceIntake.IsTextExtension("md"));
        Assert.IsTrue(SourceIntake.IsTextExtension("svg"));
        Assert.IsFalse(SourceIntake.IsTextExtension("pdf"));
        Assert.IsFalse(SourceIntake.IsTextExtension(""));
        CollectionAssert.AreEqual(new[] { "md", "txt", "csv", "tsv", "json", "yaml", "yml", "xml", "html", "htm", "svg", "bib", "srt", "vtt" },
            SourceIntake.TextExtensions.ToArray(), "Las extensiones de texto de BIN-002.");
    }

    [TestMethod]
    [Description("Issue #44, ING-002: un nombre es válido si es un slug portable de 1 a 80 caracteres")]
    public void Ing002_ElNombreDeLaFuenteDebeSerUnSlugPortable()
    {
        foreach (var valido in new[] { "a", "mi-nota", "informe-2026", new string('a', 80), "x1" })
        {
            Assert.IsTrue(SourceIntake.NameValid(valido), valido);
        }
        foreach (var invalido in new[] { "", "Mayúsculas", "con espacio", "con/barra", "-empieza", "termina-", "doble--guion", new string('a', 81), "ñandú", "con.punto" })
        {
            Assert.IsFalse(SourceIntake.NameValid(invalido), $"«{invalido}» no es un nombre válido.");
        }
    }

    [TestMethod]
    [Description("Issue #44, ING-002: un nombre original con ruta o vacío no es un nombre de fichero")]
    public void Ing002_ElNombreOriginalNoPuedeLlevarRuta()
    {
        Assert.IsTrue(SourceIntake.OriginalNameValid("nota.md"));
        Assert.IsTrue(SourceIntake.OriginalNameValid("Gestión de cambios.TXT"));
        foreach (var invalido in new[] { "", "a/b.md", "a\\b.md", "nota\0.md" })
        {
            Assert.IsFalse(SourceIntake.OriginalNameValid(invalido), invalido);
        }
    }

    [TestMethod]
    [Description("Issue #44, UI-045: la ruta de vista previa es la que calcula el núcleo, con o sin subcarpeta")]
    public void Ui045_LaRutaDeVistaPreviaEsLaDelNucleo()
    {
        Assert.AreEqual("raw/nota.md", SourceIntake.PreviewPath(null, "nota", "md"));
        Assert.AreEqual("raw/nota.md", SourceIntake.PreviewPath("", "nota", "md"));
        Assert.AreEqual("raw/nota.md", SourceIntake.PreviewPath("  ", "nota", "md"));
        Assert.AreEqual("raw/a/b/nota.md", SourceIntake.PreviewPath("a/b", "nota", "md"));
        Assert.AreEqual("raw/a/b/nota.md", SourceIntake.PreviewPath("/a/b/", "nota", "md"));
    }

    [TestMethod]
    [Description("Issue #44, UI-046: el límite del texto pegado es inclusivo y se mide en bytes UTF-8")]
    public void Ui046_ElLimiteDelTextoPegadoEsInclusivoYEnBytes()
    {
        Assert.IsTrue(SourceIntake.InlineFits(new string('a', (int)MiB), s_options));
        Assert.IsFalse(SourceIntake.InlineFits(new string('a', (int)MiB + 1), s_options));
        Assert.IsTrue(SourceIntake.InlineFits(new string('ñ', (int)MiB / 2), s_options), "2 bytes por carácter: justo en el límite.");
        Assert.IsFalse(SourceIntake.InlineFits(new string('ñ', (int)MiB / 2 + 1), s_options));
        Assert.IsTrue(SourceIntake.InlineFits("", s_options));
    }

    [TestMethod]
    [Description("Issue #44, UI-045: el nombre derivado y la extensión que enseña la web coinciden con los que guarda el núcleo")]
    public async Task Ing002_LaWebDerivaElMismoNombreYExtensionQueElNucleo()
    {
        var original = $"Derivado Ñandú {Nuevo("d")}.TXT";
        var esperado = SourceIntake.DeriveName(original);

        var resultado = await WebTextoAsync("vecino", original, "contenido " + original);

        Assert.AreEqual(SourceOutcomeKind.Registered, resultado.Kind, string.Join("|", resultado.Errors?.Select(error => error.Message) ?? []));
        Assert.AreEqual(esperado, resultado.Source!.CiteKey);
        Assert.AreEqual(SourceIntake.ExtensionOf(original), resultado.Source.Extension);
        Assert.AreEqual(SourceIntake.PreviewPath(null, esperado, "txt"), resultado.Source.Path);
    }

    // ---------- Registrado: la web y la API, con y sin nota (ING-001, ING-004, BIN-002) ----------

    [TestMethod]
    [DataRow(false, DisplayName = "sin nota (caso por defecto)")]
    [DataRow(true, DisplayName = "con nota")]
    [Description("Issue #44, ING-001, BIN-002, BIN-004: un texto se registra igual por la API y por la web: en raw/, fuera de LFS y byte a byte")]
    public async Task Ing001_UnTextoSeRegistraIgualPorLaApiYPorLaWeb(bool conNota)
    {
        // Cada variante con su propio contenido: la instalación es compartida y un contenido repetido es un duplicado.
        var contenido = $"# Texto {(conNota ? "con" : "sin")} nota\r\n\r\nCon ñ, 😀 y finales CRLF.\n";
        var nota = conNota ? "Céntrate en el capítulo 3" : null;
        var nombreApi = Nuevo("api-texto");
        var nombreWeb = Nuevo("web-texto");

        var (estado, cuerpo) = await ApiTextoAsync("personal", nombreApi + ".md", contenido + "api", nota: nota, sinNota: !conNota);
        Assert.AreEqual(HttpStatusCode.OK, estado, cuerpo.ToString());
        var web = await WebTextoAsync("personal", nombreWeb + ".md", contenido + "web", nota: nota, sinNota: !conNota);

        Assert.AreEqual(SourceOutcomeKind.Registered, web.Kind, string.Join("|", web.Errors?.Select(error => error.Message) ?? []));
        Assert.AreEqual($"raw/{nombreApi}.md", cuerpo.GetProperty("path").GetString());
        Assert.AreEqual($"raw/{nombreWeb}.md", web.Source!.Path);
        Assert.IsFalse(web.Source.UsesLfs, "Un texto no va a LFS (BIN-002).");
        Assert.IsFalse(EsPunteroLfs($"personal/raw/{nombreApi}.md"));
        Assert.IsFalse(EsPunteroLfs($"personal/raw/{nombreWeb}.md"));
        CollectionAssert.AreEqual(Encoding.UTF8.GetBytes(contenido + "api"), File.ReadAllBytes(Path.Combine(s_repo, "personal", "raw", nombreApi + ".md")));
        CollectionAssert.AreEqual(Encoding.UTF8.GetBytes(contenido + "web"), File.ReadAllBytes(Path.Combine(s_repo, "personal", "raw", nombreWeb + ".md")));
        Assert.AreEqual(Encoding.UTF8.GetByteCount(contenido + "web"), web.Source.Size);
        Assert.AreEqual(nota, web.Source.IngestNote, "La nota queda en el mensaje del commit (ING-004).");
    }

    [TestMethod]
    [Description("Issue #44, ING-001, ING-004: registrar sin nota por la API no es un argumento inválido (regresión de SourceIntake.ArgumentsValid)")]
    public async Task Ing004_LaApiAceptaRegistrarSinNota()
    {
        var antes = Head();

        var (estado, cuerpo) = await ApiTextoAsync("vecino", Nuevo("api-sin-nota") + ".md", "contenido sin nota " + Nuevo("c"), sinNota: true);

        Assert.AreEqual(HttpStatusCode.OK, estado, "register_source sin note debe registrar: " + cuerpo);
        Assert.AreNotEqual(antes, Head());
    }

    [TestMethod]
    [Description("Issue #44, ING-004: una nota de más de 2000 caracteres se rechaza igual por la API (invalid-arguments) y por la web (Rejected) sin escribir; 2000 se admiten")]
    public async Task Ing004_UnaNotaDeMasDe2000CaracteresSeRechazaPorLosDosCaminos()
    {
        var antes = Head();
        var larga = new string('n', 2001);

        var (estado, cuerpo) = await ApiTextoAsync("personal", Nuevo("api-nota") + ".md", "x" + Nuevo("c"), nota: larga);
        var web = await WebTextoAsync("personal", Nuevo("web-nota") + ".md", "x" + Nuevo("c"), nota: larga);

        Assert.AreEqual(HttpStatusCode.BadRequest, estado);
        Assert.AreEqual("invalid-arguments", cuerpo.GetProperty("error").GetProperty("code").GetString());
        Assert.AreEqual(SourceOutcomeKind.Rejected, web.Kind);
        CollectionAssert.AreEqual(new[] { "invalid-arguments" }, Codigos(web));
        Assert.AreEqual(antes, Head(), "Ninguno de los dos escribe.");

        var justa = new string('n', 2000);
        var (estadoJusta, cuerpoJusta) = await ApiTextoAsync("personal", Nuevo("api-justa") + ".md", "justa api " + Nuevo("c"), nota: justa);
        var webJusta = await WebTextoAsync("personal", Nuevo("web-justa") + ".md", "justa web " + Nuevo("c"), nota: justa);
        Assert.AreEqual(HttpStatusCode.OK, estadoJusta, cuerpoJusta.ToString());
        Assert.AreEqual(SourceOutcomeKind.Registered, webJusta.Kind);
    }

    // ---------- LFS (BIN-001, BIN-002) ----------

    [TestMethod]
    [DataRow(false, DisplayName = "sin nota (caso por defecto)")]
    [DataRow(true, DisplayName = "con nota")]
    [Description("Issue #44, BIN-001: un binario se guarda en Git LFS por la API y por la web: el blob de Git es un puntero con el SHA-256 y el tamaño del contenido")]
    public async Task Bin001_UnBinarioVaALfsPorLaApiYPorLaWeb(bool conNota)
    {
        var nota = conNota ? "binario" : null;
        var bytesApi = Enumerable.Range(0, 3000).Select(i => (byte)(i * 7 % 253)).Concat(Encoding.ASCII.GetBytes(Nuevo("api"))).ToArray();
        var bytesWeb = Enumerable.Range(0, 3000).Select(i => (byte)(i * 11 % 251)).Concat(Encoding.ASCII.GetBytes(Nuevo("web"))).ToArray();
        var nombreApi = Nuevo("api-bin");
        var nombreWeb = Nuevo("web-bin");

        var (estado, cuerpo) = await ApiSubidaAsync("personal", nombreApi + ".bin", bytesApi, nota: nota, sinNota: !conNota);
        Assert.AreEqual(HttpStatusCode.OK, estado, cuerpo.ToString());
        var web = await WebBytesAsync("personal", nombreWeb + ".bin", bytesWeb, nota: nota, sinNota: !conNota);

        Assert.AreEqual(SourceOutcomeKind.Registered, web.Kind, string.Join("|", web.Errors?.Select(error => error.Message) ?? []));
        Assert.IsTrue(web.Source!.UsesLfs);
        foreach (var (nombre, bytes) in new[] { (nombreApi, bytesApi), (nombreWeb, bytesWeb) })
        {
            var puntero = Blob($"personal/raw/{nombre}.bin");
            StringAssert.StartsWith(puntero, "version https://git-lfs.github.com/spec/v1", nombre);
            StringAssert.Contains(puntero, "oid sha256:" + Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(bytes)), nombre);
            StringAssert.Contains(puntero, "size " + bytes.Length, nombre);
            CollectionAssert.AreEqual(bytes, File.ReadAllBytes(Path.Combine(s_repo, "personal", "raw", nombre + ".bin")), nombre);
        }
    }

    [TestMethod]
    [Description("Issue #44, BIN-002, UI-046: pegar texto con una extensión que no es de texto no está limitado por el núcleo: la web y la API lo guardan igual (en LFS); la restricción es de la vista")]
    public async Task Bin002_UnTextoConExtensionBinariaSeTrataIgualPorLaApiYPorLaWeb()
    {
        var (estado, cuerpo) = await ApiTextoAsync("vecino", Nuevo("api-pdf") + ".pdf", "no es un pdf api " + Nuevo("c"));
        var web = await WebTextoAsync("vecino", Nuevo("web-pdf") + ".pdf", "no es un pdf web " + Nuevo("c"));

        Assert.AreEqual(HttpStatusCode.OK, estado, cuerpo.ToString());
        Assert.AreEqual(SourceOutcomeKind.Registered, web.Kind);
        Assert.IsTrue(web.Source!.UsesLfs, "La extensión decide el almacenamiento (BIN-002), no el origen del contenido.");
        Assert.IsTrue(EsPunteroLfs(web.Source.Path.Insert(0, "vecino/")));
    }

    // ---------- Duplicados (BIN-012) ----------

    [TestMethod]
    [Description("Issue #44, BIN-012: el duplicado se detecta con el mismo modelo en los dos caminos y entre ellos: la cite-key existente se indica y no se escribe")]
    public async Task Bin012_ElDuplicadoSeDetectaIgualEnLosDosCaminosYEntreEllos()
    {
        var contenido = "contenido duplicable " + Nuevo("c");
        var primeraApi = Nuevo("dup-api");
        var (estado, cuerpo) = await ApiTextoAsync("personal", primeraApi + ".md", contenido);
        Assert.AreEqual(HttpStatusCode.OK, estado, cuerpo.ToString());
        var antes = Head();

        // La web registra el mismo contenido que la API: duplicado de la fuente de la API.
        var web = await WebTextoAsync("personal", Nuevo("dup-web") + ".md", contenido);
        Assert.AreEqual(SourceOutcomeKind.Duplicate, web.Kind);
        Assert.AreEqual(primeraApi, web.ExistingCiteKey);
        Assert.Contains("duplicate-source-content", Codigos(web));

        // La API repite el contenido: validation-failed con la cite-key existente en los detalles.
        var (estadoDuplicado, duplicado) = await ApiTextoAsync("personal", Nuevo("dup-api-2") + ".md", contenido);
        Assert.AreEqual(HttpStatusCode.BadRequest, estadoDuplicado);
        Assert.AreEqual("validation-failed", duplicado.GetProperty("error").GetProperty("code").GetString());
        var detalle = duplicado.GetProperty("error").GetProperty("details").EnumerateArray()
            .Single(item => item.GetProperty("code").GetString() == "duplicate-source-content");
        Assert.AreEqual(primeraApi, detalle.GetProperty("existing_cite_key").GetString());
        Assert.AreEqual(antes, Head(), "Un duplicado no escribe nada.");

        // El mismo contenido en otro vault sí se admite (BIN-012, notas), también por la web.
        var otroVault = await WebTextoAsync("vecino", Nuevo("dup-otro-vault") + ".md", contenido);
        Assert.AreEqual(SourceOutcomeKind.Registered, otroVault.Kind);
    }

    // ---------- Demasiado grande (BIN-011) ----------

    [TestMethod]
    [Description("Issue #44, BIN-011: un fichero por encima del límite no se registra por ningún camino: la API rechaza la subida con 413 too-large y la web lo marca como demasiado grande, y no se escribe nada")]
    public async Task Bin011_UnFicheroPorEncimaDelLimiteNoSeRegistraPorNingunCamino()
    {
        var antes = Head();
        var exacto = new byte[2 * MiB];
        var excedido = new byte[2 * MiB + 1];

        // La API rechaza la subida antes de llegar a register_source.
        using var contenido = new ByteArrayContent(excedido);
        contenido.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        using var respuesta = await s_client.PostAsync("/api/v1/uploads", contenido);
        Assert.AreEqual(HttpStatusCode.RequestEntityTooLarge, respuesta.StatusCode);
        Assert.AreEqual("too-large", (await respuesta.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("error").GetProperty("code").GetString());

        var web = await WebBytesAsync("personal", Nuevo("grande-web") + ".bin", excedido);
        Assert.AreEqual(SourceOutcomeKind.TooLarge, web.Kind);
        Assert.Contains("source-too-large", Codigos(web), "El motivo es el código del núcleo.");
        Assert.AreEqual(antes, Head(), "Ni la API ni la web escriben nada.");

        // Control positivo: el límite es inclusivo (2 MiB justos se aceptan por ambos caminos).
        var nombre = Nuevo("justo");
        var web2 = await WebBytesAsync("personal", nombre + ".bin", exacto);
        Assert.AreEqual(SourceOutcomeKind.Registered, web2.Kind, string.Join("|", web2.Errors?.Select(error => error.Message) ?? []));
    }

    [TestMethod]
    [Description("Issue #44, UI-046, BIN-011: un texto pegado por encima de source_inline_bytes se rechaza con el mismo límite que content_text de la API (413 too-large) y no escribe")]
    public async Task Ui046_UnTextoPorEncimaDeSourceInlineBytesSeRechazaIgualQueContentText()
    {
        var antes = Head();
        var excedido = new string('a', (int)MiB + 1);

        var (estado, cuerpo) = await ApiTextoAsync("personal", Nuevo("api-inline") + ".md", excedido);
        var web = await WebTextoAsync("personal", Nuevo("web-inline") + ".md", excedido);

        Assert.AreEqual(HttpStatusCode.RequestEntityTooLarge, estado);
        Assert.AreEqual("too-large", cuerpo.GetProperty("error").GetProperty("code").GetString());
        Assert.AreEqual(SourceOutcomeKind.TooLarge, web.Kind);
        Assert.AreEqual(antes, Head());

        // Control positivo: el límite es inclusivo en los dos caminos.
        var (estadoJusto, cuerpoJusto) = await ApiTextoAsync("personal", Nuevo("api-inline-justo") + ".md", new string('b', (int)MiB));
        var webJusto = await WebTextoAsync("personal", Nuevo("web-inline-justo") + ".md", new string('c', (int)MiB));
        Assert.AreEqual(HttpStatusCode.OK, estadoJusto, cuerpoJusto.ToString());
        Assert.AreEqual(SourceOutcomeKind.Registered, webJusto.Kind, string.Join("|", webJusto.Errors?.Select(error => error.Message) ?? []));
    }

    // ---------- Rechazos con todos los motivos (ING-002) ----------

    public static IEnumerable<object?[]> Rechazos =>
    [
        ["nombre con mayúsculas y espacios", "Nombre Inválido", null, "invalid-source-name"],
        ["nombre de 81 caracteres", new string('a', 81), null, "invalid-source-name"],
        ["nombre con barra", "con/barra", null, "invalid-source-name"],
        ["carpeta assets", null, "assets/otra", "invalid-source-folder"],
        ["carpeta con carácter no portable", null, "con:dos/otra", "invalid-source-folder"],
        ["carpeta con nombre de dispositivo de Windows", null, "nul/otra", "invalid-source-folder"],
    ];

    [TestMethod]
    [DynamicData(nameof(Rechazos))]
    [Description("Issue #44, ING-002: nombre o carpeta inválidos se rechazan con el mismo código del núcleo por la API (400 validation-failed) y por la web (Rejected), sin escribir")]
    public async Task Ing002_UnNombreOUnaCarpetaInvalidosSeRechazanConElMismoCodigoPorLosDosCaminos(string caso, string? nombre, string? carpeta, string codigo)
    {
        var antes = Head();
        var contenido = "contenido de rechazo " + Nuevo("c");

        var (estado, cuerpo) = await ApiTextoAsync("personal", Nuevo("rechazo") + ".md", contenido, nombre, carpeta);
        var web = await WebTextoAsync("personal", Nuevo("rechazo") + ".md", contenido + "w", nombre, carpeta);

        Assert.AreEqual(HttpStatusCode.BadRequest, estado, caso);
        Assert.AreEqual("validation-failed", cuerpo.GetProperty("error").GetProperty("code").GetString(), caso);
        Assert.Contains(codigo, CodigosApi(cuerpo), caso);
        Assert.AreEqual(SourceOutcomeKind.Rejected, web.Kind, caso);
        Assert.Contains(codigo, Codigos(web), caso);
        CollectionAssert.AreEqual(CodigosApi(cuerpo), Codigos(web), $"{caso}: los dos caminos dan los mismos motivos.");
        Assert.AreEqual(antes, Head(), $"{caso}: no se escribe nada.");
    }

    [TestMethod]
    [Description("Issue #44, ING-002: el rechazo da todos los motivos a la vez (nombre inválido y contenido duplicado) tanto por la API como por la web")]
    public async Task Ing002_ElRechazoDaTodosLosMotivosALaVez()
    {
        var contenido = "contenido con varios motivos " + Nuevo("c");
        var original = Nuevo("varios-original");
        var (estadoOk, cuerpoOk) = await ApiTextoAsync("personal", original + ".md", contenido);
        Assert.AreEqual(HttpStatusCode.OK, estadoOk, cuerpoOk.ToString());

        var (estado, cuerpo) = await ApiTextoAsync("personal", Nuevo("varios") + ".md", contenido, nombre: "Nombre Inválido");
        var web = await WebTextoAsync("personal", Nuevo("varios") + ".md", contenido, nombre: "Nombre Inválido");

        Assert.AreEqual(HttpStatusCode.BadRequest, estado);
        CollectionAssert.AreEquivalent(new[] { "duplicate-source-content", "invalid-source-name" }, CodigosApi(cuerpo));
        Assert.AreEqual(SourceOutcomeKind.Duplicate, web.Kind, "El duplicado manda en el tipo de resultado, pero se conservan todos los motivos.");
        CollectionAssert.AreEquivalent(new[] { "duplicate-source-content", "invalid-source-name" }, Codigos(web));
    }

    [TestMethod]
    [Description("Issue #44, ING-002: un nombre ya usado en el vault se rechaza (duplicate-source-name) por los dos caminos")]
    public async Task Ing002_UnNombreYaUsadoSeRechazaPorLosDosCaminos()
    {
        var nombre = Nuevo("nombre-usado");
        var (estadoOk, cuerpoOk) = await ApiTextoAsync("personal", nombre + ".md", "primero " + Nuevo("c"));
        Assert.AreEqual(HttpStatusCode.OK, estadoOk, cuerpoOk.ToString());
        var antes = Head();

        var (estado, cuerpo) = await ApiTextoAsync("personal", nombre + ".md", "segundo api " + Nuevo("c"));
        var web = await WebTextoAsync("personal", nombre + ".md", "segundo web " + Nuevo("c"));

        Assert.AreEqual(HttpStatusCode.BadRequest, estado);
        Assert.Contains("duplicate-source-name", CodigosApi(cuerpo));
        Assert.AreEqual(SourceOutcomeKind.Rejected, web.Kind);
        Assert.Contains("duplicate-source-name", Codigos(web));
        Assert.AreEqual(antes, Head());
    }

    [TestMethod]
    [Description("Issue #44, ING-002: un nombre original con ruta o vacío se rechaza por la web sin escribir y la API también lo rechaza")]
    public async Task Ing002_UnNombreOriginalConRutaSeRechaza()
    {
        var antes = Head();
        foreach (var original in new[] { "carpeta/nota.md", "carpeta\\nota.md", "" })
        {
            var (estado, _) = await ApiTextoAsync("personal", original, "texto " + Nuevo("c"));
            var web = await WebTextoAsync("personal", original, "texto web " + Nuevo("c"));

            Assert.AreEqual(HttpStatusCode.BadRequest, estado, $"API: «{original}»");
            Assert.AreEqual(SourceOutcomeKind.Rejected, web.Kind, $"Web: «{original}»");
        }
        Assert.AreEqual(antes, Head());
    }

    [TestMethod]
    [Description("Issue #44, UI-045: un vault inexistente da «no disponible» en la web y 404 en la API, sin escribir")]
    public async Task Ui045_UnVaultInexistenteNoSeRegistra()
    {
        var antes = Head();

        var (estado, cuerpo) = await ApiTextoAsync("no-existe", Nuevo("sin-vault") + ".md", "texto");
        var web = await WebTextoAsync("no-existe", Nuevo("sin-vault") + ".md", "texto web");

        Assert.AreEqual(HttpStatusCode.NotFound, estado);
        Assert.AreEqual("vault-not-found", cuerpo.GetProperty("error").GetProperty("code").GetString());
        Assert.AreEqual(SourceOutcomeKind.Unavailable, web.Kind);
        Assert.AreEqual(antes, Head());
    }

    [TestMethod]
    [Description("Issue #44, ING-001: la web y la API registran en el mismo vault con el mismo catálogo: lo que registra una lo ve la otra como duplicado y en list_sources")]
    public async Task Ing001_LoQueRegistraLaWebLoVeLaApiEnListSources()
    {
        var nombre = Nuevo("visible-api");
        var web = await WebTextoAsync("vecino", nombre + ".md", "visible desde la api " + Nuevo("c"), nota: "nota web");
        Assert.AreEqual(SourceOutcomeKind.Registered, web.Kind);
        await EsperarCatalogoAsync("vecino", nombre);

        var fuentes = await ListarAsync(new { vaults = new[] { "vecino" }, pending = true, limit = 200 });

        var item = fuentes.Single(fuente => fuente.GetProperty("cite_key").GetString() == nombre);
        Assert.AreEqual($"raw/{nombre}.md", item.GetProperty("path").GetString());
        Assert.AreEqual("nota web", item.GetProperty("note").GetString());
        Assert.IsTrue(item.GetProperty("has_text").GetBoolean());
        Assert.IsFalse(item.TryGetProperty("source_page", out var pagina) && pagina.ValueKind != JsonValueKind.Null, "Recién registrada está pendiente.");
    }

    // ---------- Regresión de list_sources (ING-018, ING-019) ----------

    private static async Task EsperarCatalogoAsync(string vault, string citeKey)
    {
        var limite = DateTime.UtcNow.AddSeconds(60);
        while (s_running.Content.Read().Catalogs.TryGetValue(vault, out var catalogo) && catalogo.Find(citeKey) is null)
        {
            Assert.IsTrue(DateTime.UtcNow < limite, $"La fuente {vault}/{citeKey} no apareció en el catálogo en 60 s.");
            await Task.Delay(200);
        }
    }

    private static async Task<List<JsonElement>> ListarAsync(object peticion)
    {
        var resultado = new List<JsonElement>();
        using var respuesta = await s_client.PostAsJsonAsync("/api/v1/ops/list_sources", peticion, Json);
        var cuerpo = await respuesta.Content.ReadFromJsonAsync<JsonElement>();
        Assert.AreEqual(HttpStatusCode.OK, respuesta.StatusCode, cuerpo.ToString());
        resultado.AddRange(cuerpo.GetProperty("sources").EnumerateArray().Select(item => item.Clone()));
        return resultado;
    }

    private static async Task<List<JsonElement>> ListarTodasAsync(string[]? vaults, bool pendientes, int tamano)
    {
        var resultado = new List<JsonElement>();
        string? cursor = null;
        for (var paginas = 0; paginas < 1000; paginas++)
        {
            using var respuesta = await s_client.PostAsJsonAsync("/api/v1/ops/list_sources",
                new { vaults, pending = pendientes, limit = tamano, cursor }, Json);
            var cuerpo = await respuesta.Content.ReadFromJsonAsync<JsonElement>();
            Assert.AreEqual(HttpStatusCode.OK, respuesta.StatusCode, cuerpo.ToString());
            var pagina = cuerpo.GetProperty("sources").EnumerateArray().Select(item => item.Clone()).ToList();
            Assert.IsLessThanOrEqualTo(tamano, pagina.Count);
            resultado.AddRange(pagina);
            if (!cuerpo.TryGetProperty("next_cursor", out var siguiente) || siguiente.ValueKind == JsonValueKind.Null)
            {
                return resultado;
            }
            cursor = siguiente.GetString();
        }
        Assert.Fail("La paginación no terminó.");
        return resultado;
    }

    [TestMethod]
    [Description("Issue #44, ING-018: list_sources devuelve todas las fuentes en el orden de registro, vault y cite-key, y la paginación con cursor no repite ni pierde ninguna")]
    public async Task Ing018_ListSourcesConservaElOrdenYLaPaginacion()
    {
        // Hay varias fuentes registradas por las demás pruebas, de varios vaults.
        var una = await ListarTodasAsync(null, pendientes: false, tamano: 200);
        var paginadas = await ListarTodasAsync(null, pendientes: false, tamano: 3);

        Assert.IsGreaterThan(6, una.Count, "Precondición: hay suficientes fuentes para paginar.");
        CollectionAssert.AreEqual(una.Select(Clave).ToArray(), paginadas.Select(Clave).ToArray(), "Paginar no cambia el orden ni pierde elementos.");
        Assert.AreEqual(una.Count, una.Select(Clave).Distinct().Count(), "Sin repetidos.");

        // Orden independiente: fecha de registro, vault y cite-key (como el catálogo de cada vault, sin pasar por el ayudante).
        var esperado = s_running.Content.Read().Catalogs.Values.SelectMany(catalogo => catalogo.Sources)
            .OrderBy(fuente => fuente.RegisteredAt).ThenBy(fuente => fuente.Vault, StringComparer.Ordinal).ThenBy(fuente => fuente.CiteKey, StringComparer.Ordinal)
            .Select(fuente => $"{fuente.Vault}/{fuente.CiteKey}").ToArray();
        CollectionAssert.AreEqual(esperado, una.Select(Clave).ToArray());
    }

    private static string Clave(JsonElement item) => $"{item.GetProperty("vault").GetString()}/{item.GetProperty("cite_key").GetString()}";

    [TestMethod]
    [Description("Issue #44, ING-018, ING-019: pending=true devuelve solo las fuentes sin página source y las resumidas aparecen con su source_page")]
    public async Task Ing019_ListSourcesDistingueLasPendientes()
    {
        var todas = await ListarTodasAsync(null, pendientes: false, tamano: 200);
        var pendientes = await ListarTodasAsync(null, pendientes: true, tamano: 200);

        var resumidas = todas.Where(item => item.TryGetProperty("source_page", out var pagina) && pagina.ValueKind != JsonValueKind.Null).ToList();
        CollectionAssert.AreEquivalent(new[] { "personal/manual", "vecino/guia" }, resumidas.Select(Clave).ToArray(),
            "Solo las dos fuentes sintéticas con página source están resumidas.");
        Assert.AreEqual("manual-resumen", resumidas.Single(item => Clave(item) == "personal/manual").GetProperty("source_page").GetString());
        CollectionAssert.AreEqual(todas.Where(item => !resumidas.Contains(item)).Select(Clave).ToArray(), pendientes.Select(Clave).ToArray(),
            "Las pendientes son las no resumidas, en el mismo orden.");
        CollectionAssert.DoesNotContain(pendientes.Select(Clave).ToArray(), "personal/manual");
    }

    [TestMethod]
    [Description("Issue #44, ING-018: el filtro de vaults, un vault inexistente y una paginación inválida responden como antes")]
    public async Task Ing018_ListSourcesFiltraPorVaultYValidaLosArgumentos()
    {
        var delVecino = await ListarTodasAsync(["vecino"], pendientes: false, tamano: 200);
        Assert.IsNotEmpty(delVecino);
        Assert.IsTrue(delVecino.All(item => item.GetProperty("vault").GetString() == "vecino"));

        using var inexistente = await s_client.PostAsJsonAsync("/api/v1/ops/list_sources", new { vaults = new[] { "no-existe" } }, Json);
        Assert.AreEqual(HttpStatusCode.NotFound, inexistente.StatusCode);
        Assert.AreEqual("vault-not-found", (await inexistente.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("error").GetProperty("code").GetString());

        foreach (var limite in new[] { 0, 201, -1 })
        {
            using var invalida = await s_client.PostAsJsonAsync("/api/v1/ops/list_sources", new { limit = limite }, Json);
            Assert.AreEqual(HttpStatusCode.BadRequest, invalida.StatusCode, $"limit={limite}");
            Assert.AreEqual("invalid-arguments", (await invalida.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("error").GetProperty("code").GetString());
        }
        using var cursorMalo = await s_client.PostAsJsonAsync("/api/v1/ops/list_sources", new { cursor = "no-es-un-cursor" }, Json);
        Assert.AreEqual(HttpStatusCode.BadRequest, cursorMalo.StatusCode);
    }

    [TestMethod]
    [Description("Issue #44, UI-029: la lista de la web (SourceRows) y list_sources dan las mismas fuentes por vault, en el mismo orden y con el mismo estado de pendiente")]
    public async Task Ui029_LaListaDeLaWebCoincideConListSources()
    {
        var api = await ListarTodasAsync(null, pendientes: false, tamano: 200);
        var snapshot = s_running.Content.Read();

        foreach (var vault in snapshot.Vaults.Select(revision => revision.Vault.Name).Distinct())
        {
            var filas = SourceRows.Of(s_running.Content, snapshot, vault);
            var delApi = api.Where(item => item.GetProperty("vault").GetString() == vault).ToList();
            CollectionAssert.AreEqual(delApi.Select(Clave).ToArray(), filas.Select(fila => $"{vault}/{fila.Source.CiteKey}").ToArray(), vault);
            CollectionAssert.AreEqual(
                delApi.Select(item => item.TryGetProperty("source_page", out var pagina) && pagina.ValueKind != JsonValueKind.Null).ToArray(),
                filas.Select(fila => !fila.Pending).ToArray(), vault + ": pendiente");
        }
    }
}
