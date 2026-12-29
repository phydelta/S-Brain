using System.Net;

namespace SBrain.Vault.Tests;

/// <summary>Issue #24: idioma de la interfaz (UI-007), imágenes de los embeds (UI-047, SEC-039) y carga de las vistas nuevas en
/// los dos idiomas, contra el servicio real (<see cref="ServicioWeb"/>).</summary>
public sealed partial class WebLoginTests
{
    private static async Task<HttpResponseMessage> PedirAsync(ServicioWeb servicio, string ruta, string? cookie, string idioma)
    {
        using var solicitud = new HttpRequestMessage(HttpMethod.Get, ruta);
        solicitud.Headers.AcceptLanguage.ParseAdd(idioma);
        if (cookie is not null)
        {
            solicitud.Headers.TryAddWithoutValidation("Cookie", cookie);
        }
        return await servicio.Cliente.SendAsync(solicitud);
    }

    [TestMethod]
    [Description("UI-007: sin elegir manda el navegador; la elección queda en una cookie, y solo se vuelve a una ruta del servicio")]
    public async Task Ui007_ElIdiomaElegidoMandaSobreElDelNavegador()
    {
        await using var servicio = await ServicioWeb.IniciarAsync();
        async Task<string> LoginAsync(string idioma, string? cookie = null)
        {
            using var respuesta = await PedirAsync(servicio, "/login", cookie, idioma);
            return await respuesta.Content.ReadAsStringAsync();
        }
        StringAssert.Contains(await LoginAsync("es-ES"), "<html lang=\"es\"");
        StringAssert.Contains(await LoginAsync("en-GB"), "<html lang=\"en\"");
        StringAssert.Contains(await LoginAsync("fr"), "<html lang=\"es\"");

        var (token, antiforgery) = await servicio.ObtenerTokenAsync();
        foreach (var (volver, destino) in new[] { ("/buscar?q=a", "/buscar?q=a"), ("//example.invalid", "/"), ("https://example.invalid", "/"), ("/\\example.invalid", "/") })
        {
            var (respuesta, cuerpo) = await servicio.PostAsync("/idioma", antiforgery, new("__RequestVerificationToken", token), new("idioma", "en"), new("volver", volver));
            using var _ = respuesta;
            Assert.AreEqual(HttpStatusCode.Redirect, respuesta.StatusCode, cuerpo);
            Assert.AreEqual(destino, respuesta.Headers.Location!.OriginalString);
            var cookie = respuesta.Headers.GetValues("Set-Cookie").Single(valor => valor.Contains("Culture")).Split(';')[0];
            StringAssert.Contains(await LoginAsync("es-ES", cookie), "<html lang=\"en\"");
        }
        var (rechazada, _) = await servicio.PostAsync("/idioma", antiforgery, new("__RequestVerificationToken", token), new("idioma", "xx"), new("volver", "/"));
        using (rechazada)
        {
            Assert.AreEqual(HttpStatusCode.BadRequest, rechazada.StatusCode);
        }
    }

    [TestMethod]
    [Description("AC1-06, UI-005, UI-007, UI-047, SEC-039: las vistas nuevas cargan en los dos idiomas y una imagen se sirve aislada y solo al propietario")]
    public async Task Ac106_LasVistasCarganEnLosDosIdiomasYLasImagenesSeSirvenAisladas()
    {
        using var mundo = MundoConFuentesActivas();
        await using var servicio = await ServicioWeb.IniciarAsync(mundo: mundo);
        var sesion = await CookieDeSesionAsync(servicio);
        await EsperarFuenteAsync(servicio, sesion, "personal", "manual");
        string[] rutas = ["/", "/hallazgos", "/hallazgos?vault=personal", "/instalacion", "/tokens", "/vault/personal", "/vault/personal/sin-revisar",
            "/vault/personal/paginas?vista=diagramas", "/vault/personal/historial/nota-a", "/vault/personal/grafo", "/vault/personal/reglas",
            "/vault/personal/reglas?fichero=vault.yaml", "/vault/no-existe/grafo", "/vault/personal/historial/no-existe"];
        foreach (var idioma in new[] { "es", "en" })
        {
            foreach (var ruta in rutas)
            {
                using var respuesta = await PedirAsync(servicio, ruta, sesion, idioma);
                Assert.AreEqual(HttpStatusCode.OK, respuesta.StatusCode, $"{idioma} {ruta}");
                StringAssert.Contains(await respuesta.Content.ReadAsStringAsync(), $"<html lang=\"{idioma}\"", ruta);
            }
        }
        foreach (var ruta in rutas)
        {
            using var respuesta = await PedirAsync(servicio, ruta, null, "es");
            Assert.AreNotEqual(HttpStatusCode.OK, respuesta.StatusCode, $"Sin sesión: {ruta}");
        }

        using (var imagen = await PedirAsync(servicio, "/owner/images/personal/plano.svg", sesion, "es"))
        {
            Assert.AreEqual(HttpStatusCode.OK, imagen.StatusCode);
            Assert.AreEqual("image/svg+xml", imagen.Content.Headers.ContentType!.MediaType);
            CollectionAssert.AreEqual(new[] { "sandbox" }, imagen.Headers.GetValues("Content-Security-Policy").ToArray());
            CollectionAssert.AreEqual(new[] { "nosniff" }, imagen.Headers.GetValues("X-Content-Type-Options").ToArray());
            Assert.AreEqual("attachment", imagen.Content.Headers.ContentDisposition!.DispositionType);
        }
        foreach (var (ruta, cookie) in new[] { ("personal/plano.svg", (string?)null), ("personal/no-hay.png", sesion), ("vecino/plano.svg", sesion), ("personal/..%2Fnotas%2Fmanual.md", sesion) })
        {
            using var respuesta = await PedirAsync(servicio, "/owner/images/" + ruta, cookie, "es");
            Assert.AreNotEqual(HttpStatusCode.OK, respuesta.StatusCode, ruta);
        }
    }
}
