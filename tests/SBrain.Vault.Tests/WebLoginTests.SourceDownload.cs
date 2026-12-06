using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;

namespace SBrain.Vault.Tests;

/// <summary>
/// Issue #44: descarga del original de una fuente desde la web (UI-030, SEC-039) contra el servicio real en un proceso hijo
/// (<see cref="ServicioWeb"/>), con la cookie del propietario real y un token de agente real. Es otra parte de
/// <see cref="WebLoginTests"/> para reutilizar su servicio de pruebas y su inicio de sesión.
/// </summary>
public sealed partial class WebLoginTests
{
    private const string FuenteHtml = "<!doctype html><html><body><script>document.title='ejecutado'</script><h1>Activo</h1></body></html>\n";
    private const string FuenteSvg = "<svg xmlns=\"http://www.w3.org/2000/svg\"><script>alert(1)</script><rect width=\"1\" height=\"1\"/></svg>\n";

    private static ReadingWorld MundoConFuentesActivas()
    {
        var mundo = ReadingWorld.CreateSynthetic();
        mundo.Fixture.Write("personal/raw/web/activo.html", FuenteHtml);
        mundo.Fixture.Write("personal/raw/web/grafico.svg", FuenteSvg);
        mundo.Fixture.Write("personal/raw/web/crlf-acentos.md", "# Con acentos\r\nTexto con ñ y CRLF.\r\n");
        mundo.Commit();
        return mundo;
    }

    private static async Task<HttpResponseMessage> DescargarAsync(ServicioWeb servicio, string vault, string citeKey,
        string? cookie = null, string? bearer = null)
    {
        using var solicitud = new HttpRequestMessage(HttpMethod.Get, $"/owner/sources/{vault}/{citeKey}/original");
        if (cookie is not null)
        {
            solicitud.Headers.TryAddWithoutValidation("Cookie", cookie);
        }
        if (bearer is not null)
        {
            solicitud.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearer);
        }
        return await servicio.Cliente.SendAsync(solicitud);
    }

    private static async Task EsperarFuenteAsync(ServicioWeb servicio, string sesion, string vault, string citeKey)
    {
        var limite = DateTime.UtcNow.AddSeconds(90);
        while (true)
        {
            using var respuesta = await DescargarAsync(servicio, vault, citeKey, sesion);
            if (respuesta.StatusCode == HttpStatusCode.OK)
            {
                return;
            }
            Assert.IsTrue(DateTime.UtcNow < limite, $"La fuente {vault}/{citeKey} no estuvo disponible en 90 s (último: {(int)respuesta.StatusCode}).");
            await Task.Delay(500);
        }
    }

    private static void AfirmarDescargaSegura(HttpResponseMessage respuesta, string nombreFichero, string contexto)
    {
        Assert.AreEqual(HttpStatusCode.OK, respuesta.StatusCode, contexto);
        var disposicion = respuesta.Content.Headers.ContentDisposition;
        Assert.IsNotNull(disposicion, $"{contexto}: falta Content-Disposition.");
        Assert.AreEqual("attachment", disposicion.DispositionType, $"{contexto}: debe ser una descarga (SEC-039).");
        Assert.AreEqual(nombreFichero, disposicion.FileNameStar ?? disposicion.FileName?.Trim('"'), contexto);
        Assert.IsTrue(respuesta.Headers.TryGetValues("Content-Security-Policy", out var csp), $"{contexto}: falta Content-Security-Policy.");
        CollectionAssert.AreEqual(new[] { "sandbox" }, csp!.ToArray(), $"{contexto}: la política debe ser exactamente «sandbox».");
        Assert.IsTrue(respuesta.Headers.TryGetValues("X-Content-Type-Options", out var nosniff), contexto);
        CollectionAssert.AreEqual(new[] { "nosniff" }, nosniff!.ToArray(), contexto);
        Assert.IsTrue(respuesta.Headers.CacheControl?.NoStore == true && respuesta.Headers.CacheControl.Private, $"{contexto}: la descarga no se guarda en cachés compartidas.");
    }

    [TestMethod]
    [Description("Issue #44, UI-030, SEC-039: el original se descarga con la cookie del propietario como adjunto, con CSP sandbox y byte a byte; un HTML o un SVG con script no se sirve como documento activo")]
    public async Task Sec039_LaDescargaDelOriginalEsUnAdjuntoConSandboxYIdenticoAlOriginal()
    {
        using var mundo = MundoConFuentesActivas();
        await using var servicio = await ServicioWeb.IniciarAsync(mundo: mundo);
        var sesion = await CookieDeSesionAsync(servicio);
        await EsperarFuenteAsync(servicio, sesion, "personal", "manual");

        var casos = new (string CiteKey, string Fichero, byte[] Contenido, string Mime)[]
        {
            ("manual", "manual.md", "# Manual\n\nTexto de la fuente.\n"u8.ToArray(), "text/markdown"),
            ("activo", "activo.html", Encoding.UTF8.GetBytes(FuenteHtml), "text/html"),
            ("grafico", "grafico.svg", Encoding.UTF8.GetBytes(FuenteSvg), "image/svg+xml"),
            ("crlf-acentos", "crlf-acentos.md", Encoding.UTF8.GetBytes("# Con acentos\r\nTexto con ñ y CRLF.\r\n"), "text/markdown")
        };
        foreach (var (citeKey, fichero, contenido, mime) in casos)
        {
            using var respuesta = await DescargarAsync(servicio, "personal", citeKey, sesion);
            AfirmarDescargaSegura(respuesta, fichero, citeKey);
            Assert.AreEqual(mime, respuesta.Content.Headers.ContentType?.MediaType, citeKey);
            CollectionAssert.AreEqual(contenido, await respuesta.Content.ReadAsByteArrayAsync(), $"{citeKey}: el contenido descargado debe ser idéntico al original (BIN-004).");
        }
    }

    [TestMethod]
    [Description("Issue #44, SEC-039: sin sesión, con una cookie falsa o con otro vault u otra cite-key la descarga no entrega el original")]
    public async Task Sec039_LaDescargaExigeLaSesionDelPropietarioYNoFiltraFuentesAjenas()
    {
        using var mundo = MundoConFuentesActivas();
        await using var servicio = await ServicioWeb.IniciarAsync(mundo: mundo);
        var sesion = await CookieDeSesionAsync(servicio);
        await EsperarFuenteAsync(servicio, sesion, "personal", "manual");

        // Control positivo: con sesión se sirve. Sin ella, no.
        using (var conSesion = await DescargarAsync(servicio, "personal", "manual", sesion))
        {
            Assert.AreEqual(HttpStatusCode.OK, conSesion.StatusCode);
        }
        foreach (var cookie in new string?[] { null, "sbrain-owner=falsa", "otra=cookie", sesion + "x" })
        {
            using var respuesta = await DescargarAsync(servicio, "personal", "manual", cookie);
            var cuerpo = await respuesta.Content.ReadAsStringAsync();
            Assert.IsTrue(respuesta.StatusCode is HttpStatusCode.Redirect or HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden,
                $"Cookie «{cookie}»: código inesperado {(int)respuesta.StatusCode}.");
            Assert.DoesNotContain("Texto de la fuente", cuerpo, $"Cookie «{cookie}»: no debe entregar el original.");
            Assert.IsFalse(respuesta.Content.Headers.ContentDisposition?.DispositionType == "attachment", $"Cookie «{cookie}».");
        }

        // Con sesión: lo que no existe es 404, sin cuerpo con datos y sin página HTML del marco (/owner conserva su respuesta).
        foreach (var (vault, citeKey) in new[] { ("no-existe", "manual"), ("personal", "no-existe"), ("vecino", "manual"), ("personal", "guia"),
                     ("personal", "%2e%2e%2fmanual"), ("personal", "manual%2f..%2fmanual"), ("personal", "..") })
        {
            using var respuesta = await DescargarAsync(servicio, vault, citeKey, sesion);
            Assert.AreEqual(HttpStatusCode.NotFound, respuesta.StatusCode, $"{vault}/{citeKey}");
            Assert.AreNotEqual("text/html", respuesta.Content.Headers.ContentType?.MediaType, $"{vault}/{citeKey}");
            Assert.DoesNotContain("Texto de la fuente", await respuesta.Content.ReadAsStringAsync(), $"{vault}/{citeKey}");
        }
    }

    [TestMethod]
    [Description("Issue #44, SEC-039, UI-030: un token de agente no sirve para descargar por la web (solo la cookie del propietario) y un original en Git LFS se descarga idéntico")]
    public async Task Sec039_UnTokenDeAgenteNoDescargaYUnOriginalEnLfsSeDescargaIdentico()
    {
        using var mundo = MundoConFuentesActivas();
        await using var servicio = await ServicioWeb.IniciarAsync(mundo: mundo);
        var sesion = await CookieDeSesionAsync(servicio);
        await EsperarFuenteAsync(servicio, sesion, "personal", "manual");

        // Token de agente real, emitido por el propietario.
        var (emision, cuerpoEmision) = await servicio.PostAsync("/owner/agents", sesion, new("name", "agente-descargas-44"), new("expiry", ""));
        using var _ = emision;
        Assert.AreEqual(HttpStatusCode.OK, emision.StatusCode, cuerpoEmision);
        var token = JsonDocument.Parse(cuerpoEmision).RootElement.GetProperty("token").GetString()!;
        StringAssert.StartsWith(token, "sbk_");

        // Control positivo: el token es válido en la API.
        using var listado = await ApiAsync(servicio, token, HttpMethod.Post, "/api/v1/ops/list_sources", JsonContent.Create(new { vaults = new[] { "personal" } }));
        Assert.AreEqual(HttpStatusCode.OK, listado.StatusCode, await listado.Content.ReadAsStringAsync());

        // El mismo token en la ruta de descarga de la web no sirve el original.
        using (var conToken = await DescargarAsync(servicio, "personal", "manual", bearer: token))
        {
            Assert.IsTrue(conToken.StatusCode is HttpStatusCode.Redirect or HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden,
                $"Código inesperado con token de agente: {(int)conToken.StatusCode}.");
            Assert.DoesNotContain("Texto de la fuente", await conToken.Content.ReadAsStringAsync());
        }

        // Un binario se registra por la API (va a Git LFS) y se descarga por la web idéntico.
        var binario = Enumerable.Range(0, 4096).Select(i => (byte)(i * 13 % 251)).ToArray();
        using var subida = await ApiAsync(servicio, token, HttpMethod.Post, "/api/v1/uploads", new ByteArrayContent(binario) { Headers = { ContentType = new("application/octet-stream") } });
        Assert.AreEqual(HttpStatusCode.OK, subida.StatusCode, await subida.Content.ReadAsStringAsync());
        var idSubida = (await subida.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("upload_id").GetString();
        using var registro = await ApiAsync(servicio, token, HttpMethod.Post, "/api/v1/ops/register_source", JsonContent.Create(new
        {
            vault = "personal", original_name = "Datos Descarga.bin", upload_id = idSubida, note = "binario para la descarga"
        }));
        Assert.AreEqual(HttpStatusCode.OK, registro.StatusCode, await registro.Content.ReadAsStringAsync());
        var citeKey = (await registro.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("cite_key").GetString()!;
        Assert.AreEqual("datos-descarga", citeKey);

        await EsperarFuenteAsync(servicio, sesion, "personal", citeKey);
        using var descarga = await DescargarAsync(servicio, "personal", citeKey, sesion);
        AfirmarDescargaSegura(descarga, "datos-descarga.bin", "LFS");
        Assert.AreEqual("application/octet-stream", descarga.Content.Headers.ContentType?.MediaType);
        CollectionAssert.AreEqual(binario, await descarga.Content.ReadAsByteArrayAsync(), "El original de LFS se descarga idéntico, no el puntero.");
    }

    private static async Task<HttpResponseMessage> ApiAsync(ServicioWeb servicio, string token, HttpMethod metodo, string ruta, HttpContent contenido)
    {
        using var solicitud = new HttpRequestMessage(metodo, ruta) { Content = contenido };
        solicitud.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return await servicio.Cliente.SendAsync(solicitud);
    }
}
