using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace SBrain.Vault.Tests;

/// <summary>
/// Inicio de sesión web del propietario (#54, defecto de v0): política de referrer, comprobación
/// de origen estricta y respuestas 400 ante fallos de antiforgery. Levanta el servicio real como
/// proceso (Program.cs es de nivel superior) con configuración y datos temporales, sin red externa.
/// </summary>
[TestClass]
public sealed partial class WebLoginTests
{
    private const string Contrasena = "clave-propietario-12";

    [TestMethod]
    public async Task ReferrerPolicyEsSameOriginEnTodasLasRespuestasWeb()
    {
        await using var servicio = await ServicioWeb.IniciarAsync();
        foreach (var ruta in new[] { "/login", "/no-existe" })
        {
            using var respuesta = await servicio.Cliente.GetAsync(ruta);
            Assert.IsTrue(respuesta.Headers.TryGetValues("Referrer-Policy", out var valores),
                $"{ruta}: falta Referrer-Policy.");
            CollectionAssert.AreEqual(new[] { "same-origin" }, valores!.ToArray(), $"{ruta}: valor de Referrer-Policy.");
        }

        // Una respuesta de rechazo (403) también debe llevar la cabecera.
        using var rechazo = await servicio.PostLoginAsync("http://ajeno.invalid", "x", null, Contrasena);
        Assert.AreEqual(HttpStatusCode.Forbidden, rechazo.StatusCode);
        Assert.IsTrue(rechazo.Headers.TryGetValues("Referrer-Policy", out var enRechazo));
        CollectionAssert.AreEqual(new[] { "same-origin" }, enRechazo!.ToArray());
    }

    [TestMethod]
    public async Task PostConOrigenNullSigueRespondiendo403()
    {
        await using var servicio = await ServicioWeb.IniciarAsync();
        var (token, cookie) = await servicio.ObtenerTokenAsync();
        using var respuesta = await servicio.PostLoginAsync("null", token, cookie, Contrasena);
        Assert.AreEqual(HttpStatusCode.Forbidden, respuesta.StatusCode);
        Assert.AreEqual("Origen no autorizado.", await respuesta.Content.ReadAsStringAsync());
    }

    [TestMethod]
    public async Task PostConOrigenAjenoSigueRespondiendo403()
    {
        await using var servicio = await ServicioWeb.IniciarAsync();
        var (token, cookie) = await servicio.ObtenerTokenAsync();
        using var respuesta = await servicio.PostLoginAsync("http://ajeno.invalid", token, cookie, Contrasena);
        Assert.AreEqual(HttpStatusCode.Forbidden, respuesta.StatusCode);
        Assert.AreEqual("Origen no autorizado.", await respuesta.Content.ReadAsStringAsync());
    }

    [TestMethod]
    public async Task PostConOtroPuertoDelMismoHostEsOrigenAjeno()
    {
        await using var servicio = await ServicioWeb.IniciarAsync();
        var (token, cookie) = await servicio.ObtenerTokenAsync();
        using var respuesta = await servicio.PostLoginAsync(
            $"http://127.0.0.1:{servicio.Puerto + 1}", token, cookie, Contrasena);
        Assert.AreEqual(HttpStatusCode.Forbidden, respuesta.StatusCode);
    }

    [TestMethod]
    public async Task InicioDeSesionCompletoConOrigenPropioRedirigeAInicioYFijaCookieDeSesion()
    {
        await using var servicio = await ServicioWeb.IniciarAsync();
        var (token, cookie) = await servicio.ObtenerTokenAsync();
        using var respuesta = await servicio.PostLoginAsync(servicio.Origen, token, cookie, Contrasena);

        Assert.AreEqual(HttpStatusCode.Redirect, respuesta.StatusCode);
        Assert.AreEqual("/", respuesta.Headers.Location?.AbsolutePath);
        Assert.IsTrue(respuesta.Headers.TryGetValues("Set-Cookie", out var cookies));
        Assert.IsTrue(cookies!.Any(c => c.StartsWith("sbrain-owner=", StringComparison.Ordinal)),
            "Falta la cookie de sesión de OwnerCookie (sbrain-owner).");
    }

    [TestMethod]
    public async Task ContrasenaIncorrectaConOrigenPropioRedirigeAErrorSinCookieDeSesion()
    {
        // Control negativo: demuestra que la comprobación de contraseña sigue activa tras pasar el origen.
        await using var servicio = await ServicioWeb.IniciarAsync();
        var (token, cookie) = await servicio.ObtenerTokenAsync();
        using var respuesta = await servicio.PostLoginAsync(servicio.Origen, token, cookie, "contrasena-incorrecta");

        Assert.AreEqual(HttpStatusCode.Redirect, respuesta.StatusCode);
        Assert.AreEqual("/login", respuesta.Headers.Location?.AbsolutePath);
        Assert.AreEqual("?error=credenciales", respuesta.Headers.Location?.Query);
        if (respuesta.Headers.TryGetValues("Set-Cookie", out var cookies))
        {
            Assert.IsFalse(cookies.Any(c => c.StartsWith("sbrain-owner=", StringComparison.Ordinal)));
        }
    }

    [TestMethod]
    public async Task PostSinOriginSeComportaComoHoyYPasaLaComprobacionDeOrigen()
    {
        // Comportamiento vigente: sin cabecera Origin la comprobación no rechaza; decide el antiforgery.
        await using var servicio = await ServicioWeb.IniciarAsync();
        var (token, cookie) = await servicio.ObtenerTokenAsync();
        using var respuesta = await servicio.PostLoginAsync(null, token, cookie, Contrasena);
        Assert.AreEqual(HttpStatusCode.Redirect, respuesta.StatusCode);
        Assert.AreEqual("/", respuesta.Headers.Location?.AbsolutePath);
    }

    [TestMethod]
    public async Task PostLoginSinTokenAntiforgeryResponde400()
    {
        await using var servicio = await ServicioWeb.IniciarAsync();
        var (_, cookie) = await servicio.ObtenerTokenAsync();
        using var sinToken = await servicio.PostLoginAsync(servicio.Origen, null, cookie, Contrasena);
        Assert.AreEqual(HttpStatusCode.BadRequest, sinToken.StatusCode);

        // Sin token ni cookie antiforgery.
        using var sinNada = await servicio.PostLoginAsync(servicio.Origen, null, null, Contrasena);
        Assert.AreEqual(HttpStatusCode.BadRequest, sinNada.StatusCode);
    }

    [TestMethod]
    public async Task PostLoginConTokenAntiforgeryInvalidoResponde400()
    {
        await using var servicio = await ServicioWeb.IniciarAsync();
        var (_, cookie) = await servicio.ObtenerTokenAsync();
        using var respuesta = await servicio.PostLoginAsync(servicio.Origen, "token-que-no-es-valido", cookie, Contrasena);
        Assert.AreEqual(HttpStatusCode.BadRequest, respuesta.StatusCode);
    }

    [TestMethod]
    public async Task PostLoginConTokenValidoPeroSinCookieAntiforgeryResponde400()
    {
        await using var servicio = await ServicioWeb.IniciarAsync();
        var (token, _) = await servicio.ObtenerTokenAsync();
        using var respuesta = await servicio.PostLoginAsync(servicio.Origen, token, null, Contrasena);
        Assert.AreEqual(HttpStatusCode.BadRequest, respuesta.StatusCode);
    }

    // ---- #40: componente Ph4Blazor en SSR estático, CSP con nonce y textos en recursos ----

    private static string Csp(HttpResponseMessage r)
    {
        Assert.IsTrue(r.Headers.TryGetValues("Content-Security-Policy", out var valores), "Falta Content-Security-Policy.");
        // Las páginas Razor llevan además la cabecera frame-ancestors 'self' de Blazor; la de S-Brain es la que trae nonce.
        return valores!.Single(v => v.Contains("script-src", StringComparison.Ordinal));
    }

    private static string Directiva(string csp, string nombre) =>
        csp.Split(';', StringSplitOptions.TrimEntries).Single(d => d.StartsWith(nombre + " ", StringComparison.Ordinal));

    private static string Nonce(string csp) =>
        Regex.Match(Directiva(csp, "script-src"), "'nonce-([^']+)'").Groups[1].Value;

    private static async Task<string> CookieDeSesionAsync(ServicioWeb servicio)
    {
        var (token, cookie) = await servicio.ObtenerTokenAsync();
        using var respuesta = await servicio.PostLoginAsync(servicio.Origen, token, cookie, Contrasena);
        Assert.AreEqual(HttpStatusCode.Redirect, respuesta.StatusCode);
        return respuesta.Headers.GetValues("Set-Cookie").Select(c => c.Split(';')[0]).Single(c => c.StartsWith("sbrain-owner=", StringComparison.Ordinal));
    }

    [TestMethod]
    public async Task Ui001_LoginSeSirveEnSsrEstaticoConFormularioAntiforgeryYSinCircuito()
    {
        await using var servicio = await ServicioWeb.IniciarAsync();
        var (respuesta, html) = await servicio.GetAsync("/login");
        using var _ = respuesta;
        Assert.AreEqual(HttpStatusCode.OK, respuesta.StatusCode);
        Assert.Contains("name=\"_handler\"", html);
        Assert.Contains("name=\"Input.Password\"", html);
        Assert.Contains("__RequestVerificationToken", html);
        Assert.Contains("type=\"password\"", html);
        // SSR estático: nada de marcadores de componente interactivo.
        Assert.IsFalse(html.Contains("<!--Blazor:{", StringComparison.Ordinal), "La página no debe ser interactiva.");
    }

    [TestMethod]
    public async Task Sec038_CspPresenteEnLoginYEnInicioSinUnsafeInlineYConFrameAncestorsNone()
    {
        await using var servicio = await ServicioWeb.IniciarAsync();
        var sesion = await CookieDeSesionAsync(servicio);
        foreach (var (ruta, cookie) in new[] { ("/login", (string?)null), ("/", sesion) })
        {
            var (respuesta, _) = await servicio.GetAsync(ruta, cookie: cookie);
            using var __ = respuesta;
            Assert.AreEqual(HttpStatusCode.OK, respuesta.StatusCode, ruta);
            Assert.IsTrue(respuesta.Headers.TryGetValues("Content-Security-Policy", out var cabeceras) && cabeceras.Any(c => c.Contains("script-src", StringComparison.Ordinal)),
                $"{ruta} ({(int)respuesta.StatusCode}): sin la política general; cabeceras CSP: [{(respuesta.Headers.TryGetValues("Content-Security-Policy", out var otras) ? string.Join(" ; ", otras) : "ninguna")}]");
            var csp = Csp(respuesta);
            Assert.DoesNotContain("'unsafe-inline'", Directiva(csp, "script-src"), ruta);
            Assert.DoesNotContain("'unsafe-inline'", Directiva(csp, "script-src-elem"), ruta);
            Assert.DoesNotContain("'unsafe-inline'", Directiva(csp, "style-src"), ruta);
            Assert.AreEqual("frame-ancestors 'none'", Directiva(csp, "frame-ancestors"), ruta);
            Assert.AreEqual("default-src 'self'", Directiva(csp, "default-src"), ruta);
            Assert.AreEqual("object-src 'none'", Directiva(csp, "object-src"), ruta);
            Assert.IsTrue(Nonce(csp).Length >= 16, ruta);
            Assert.IsTrue(respuesta.Headers.TryGetValues("X-Content-Type-Options", out var nosniff), ruta);
            CollectionAssert.AreEqual(new[] { "nosniff" }, nosniff!.ToArray(), ruta);
        }
    }

    [TestMethod]
    public async Task Sec038_ElNonceCambiaEnCadaRespuestaYEsDeUnSoloUso()
    {
        await using var servicio = await ServicioWeb.IniciarAsync();
        var (r1, h1) = await servicio.GetAsync("/login");
        var (r2, h2) = await servicio.GetAsync("/login");
        using var _1 = r1;
        using var _2 = r2;
        var n1 = Nonce(Csp(r1));
        var n2 = Nonce(Csp(r2));
        Assert.AreNotEqual(n1, n2);
        // Control positivo: el nonce de una respuesta no aparece en el HTML de la otra.
        Assert.DoesNotContain(n2, h1);
        Assert.DoesNotContain(n1, h2);
    }

    [TestMethod]
    public async Task Ui001_ElMismoNonceVaEnLaCabeceraEnElMetaCspNonceYEnElScriptDelTema()
    {
        await using var servicio = await ServicioWeb.IniciarAsync();
        var (respuesta, html) = await servicio.GetAsync("/login");
        using var _ = respuesta;
        var nonce = Nonce(Csp(respuesta));
        // Razor codifica en HTML los '+' del base64; el navegador los decodifica al leer el atributo.
        html = WebUtility.HtmlDecode(html);
        Assert.IsTrue(MetaCspNonce().Matches(html).Any(m => m.Value.Contains($"nonce=\"{nonce}\"", StringComparison.Ordinal)
            || m.Value.Contains($"content=\"{nonce}\"", StringComparison.Ordinal)),
            $"<meta property=\"csp-nonce\"> sin el nonce {nonce}.");
        var scriptsEnLinea = ScriptEnLinea().Matches(html).Where(m => !m.Value.Contains("src=", StringComparison.Ordinal)).ToList();
        Assert.IsNotEmpty(scriptsEnLinea, "No hay script en línea del tema.");
        Assert.IsTrue(scriptsEnLinea.All(m => m.Value.Contains($"nonce=\"{nonce}\"", StringComparison.Ordinal)),
            "Hay un script en línea sin el nonce de la respuesta.");
    }

    [TestMethod]
    public void Sec038_ControlPositivo_UnScriptEnLineaSinNonceSeDetecta()
    {
        // Demuestra que la comprobación de scripts en línea es capaz de fallar.
        const string html = "<script nonce=\"A\">x</script><script>y</script>";
        var enLinea = ScriptEnLinea().Matches(html).ToList();
        Assert.AreEqual(2, enLinea.Count);
        Assert.IsFalse(enLinea.All(m => m.Value.Contains("nonce=\"A\"", StringComparison.Ordinal)));
    }

    [TestMethod]
    public async Task Ui001_LoginNoReferenciaOrigenesExternosYSusRecursosDevuelven200()
    {
        // Los recursos estáticos (_content/..., _framework/blazor.web.js, sbrain.css) solo están en disco en una
        // publicación. Desde la salida del build, el servicio los sirve con el manifiesto de recursos web estáticos,
        // que solo se carga en Development; desde el runtime 11.0.1, en Production todos devuelven 404.
        await using var servicio = await ServicioWeb.IniciarAsync(conRecursosEstaticos: true, entorno: "Development");
        var (respuesta, html) = await servicio.GetAsync("/login");
        using var _ = respuesta;
        var referencias = Referencias().Matches(html).Select(m => WebUtility.HtmlDecode(m.Groups[2].Value)).ToList();
        Assert.IsNotEmpty(referencias);
        foreach (var url in referencias)
        {
            Assert.IsFalse(url.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
                || url.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
                || url.StartsWith("//", StringComparison.Ordinal),
                $"Referencia a origen externo: {url}");
        }

        var recursos = Referencias().Matches(html)
            .Where(m => m.Groups[1].Value == "link" || m.Groups[1].Value == "script")
            .Select(m => WebUtility.HtmlDecode(m.Groups[2].Value)).ToList();
        Assert.IsTrue(recursos.Any(u => u.Contains(".css", StringComparison.Ordinal)), "Sin hojas de estilo.");
        Assert.IsTrue(recursos.Any(u => u.Contains("blazor.web.js", StringComparison.Ordinal)), "Sin blazor.web.js.");
        foreach (var url in recursos)
        {
            using var recurso = await servicio.Cliente.GetAsync(new Uri(new Uri(servicio.Origen + "/"), url));
            Assert.AreEqual(HttpStatusCode.OK, recurso.StatusCode, $"El recurso {url} no devolvió 200.");
        }
    }

    [TestMethod]
    [Description("Issue #77: la web enlaza el CSS aislado de los componentes antes de sbrain.css y sirve la hoja y sus @import")]
    public async Task Issue77_LaWebEnlazaYSirveElCssAisladoDeLosComponentes()
    {
        await using var servicio = await ServicioWeb.IniciarAsync(conRecursosEstaticos: true, entorno: "Development");
        var (respuesta, html) = await servicio.GetAsync("/login");
        using var _ = respuesta;
        var hojas = Referencias().Matches(html).Where(m => m.Groups[1].Value == "link")
            .Select(m => WebUtility.HtmlDecode(m.Groups[2].Value)).ToList();
        var aislada = hojas.FindIndex(u => Regex.IsMatch(u, @"SBrain\.Service(\.\w+)?\.styles\.css$"));
        var propia = hojas.FindIndex(u => Regex.IsMatch(u, @"sbrain(\.\w+)?\.css$"));
        Assert.IsGreaterThanOrEqualTo(0, aislada, $"Sin la hoja del CSS aislado: {string.Join(", ", hojas)}");
        Assert.IsGreaterThan(aislada, propia, "sbrain.css ajusta el CSS aislado: debe ir después.");

        var direccion = new Uri(new Uri(servicio.Origen + "/"), hojas[aislada]);
        var importadas = Regex.Matches(await servicio.Cliente.GetStringAsync(direccion), @"@import\s+'([^']+)'")
            .Select(m => new Uri(direccion, m.Groups[1].Value)).ToList();
        foreach (var paquete in new[] { "Icons", "Integrations.CodeEditor", "Integrations.Diagrams" })
        {
            var hoja = importadas.SingleOrDefault(u => u.AbsolutePath.Contains($"/_content/Phydelta.Ph4Blazor.{paquete}/", StringComparison.Ordinal));
            Assert.IsNotNull(hoja, $"La hoja no importa el CSS de {paquete}.");
            using var recurso = await servicio.Cliente.GetAsync(hoja);
            Assert.AreEqual(HttpStatusCode.OK, recurso.StatusCode, hoja.AbsolutePath);
        }
    }

    [TestMethod]
    public async Task Sec010_SinContrasenaFijadaMuestraLaNotaYNingunFormulario()
    {
        await using var servicio = await ServicioWeb.IniciarAsync(fijarContrasena: false);
        var (respuesta, html) = await servicio.GetAsync("/login");
        using var _ = respuesta;
        Assert.AreEqual(HttpStatusCode.OK, respuesta.StatusCode);
        Assert.Contains("sbrain password set", html);
        Assert.IsTrue(Regex.Matches(html, "<form[^>]*>").All(form => form.Value.Contains("action=\"/idioma\"")),
            "Sin contraseña no debe haber más formulario que el del idioma (UI-007).");
        Assert.IsFalse(html.Contains("type=\"password\"", StringComparison.OrdinalIgnoreCase));
    }

    [TestMethod]
    public async Task Sec010_ControlPositivo_ConContrasenaFijadaHayFormulario()
    {
        await using var servicio = await ServicioWeb.IniciarAsync();
        var (respuesta, html) = await servicio.GetAsync("/login");
        using var _ = respuesta;
        Assert.Contains("<form", html);
        Assert.IsFalse(html.Contains("sbrain password set", StringComparison.Ordinal));
    }

    [TestMethod]
    public async Task Ui001_ContrasenaVaciaRedirigeAErrorSinCookie()
    {
        await using var servicio = await ServicioWeb.IniciarAsync();
        var (token, cookie) = await servicio.ObtenerTokenAsync();
        using var respuesta = await servicio.PostLoginAsync(servicio.Origen, token, cookie, "");
        Assert.AreEqual(HttpStatusCode.Redirect, respuesta.StatusCode);
        Assert.AreEqual("/login", respuesta.Headers.Location?.AbsolutePath);
        Assert.AreEqual("?error=credenciales", respuesta.Headers.Location?.Query);
        Assert.IsFalse(respuesta.Headers.TryGetValues("Set-Cookie", out var cookies)
            && cookies.Any(c => c.StartsWith("sbrain-owner=", StringComparison.Ordinal)));
    }

    [TestMethod]
    public async Task Ui001_ElMensajeDeErrorEsVisibleSoloConErrorCredenciales()
    {
        await using var servicio = await ServicioWeb.IniciarAsync();
        var (conError, htmlError) = await servicio.GetAsync("/login?error=credenciales");
        var (sinError, htmlLimpio) = await servicio.GetAsync("/login");
        using var _1 = conError;
        using var _2 = sinError;
        Assert.Contains("Credenciales no válidas.", WebUtility.HtmlDecode(htmlError));
        Assert.DoesNotContain("Credenciales no válidas.", WebUtility.HtmlDecode(htmlLimpio));
    }

    [TestMethod]
    public async Task Ui008_LosTextosSalenDeRecursosEnEspanolPorDefectoYEnInglesConAcceptLanguage()
    {
        await using var servicio = await ServicioWeb.IniciarAsync();
        var (es, htmlEs) = await servicio.GetAsync("/login?error=credenciales");
        var (en, htmlEn) = await servicio.GetAsync("/login?error=credenciales", idioma: "en");
        using var _1 = es;
        using var _2 = en;
        htmlEs = WebUtility.HtmlDecode(htmlEs);
        htmlEn = WebUtility.HtmlDecode(htmlEn);
        Assert.Contains("Inicio de sesión", htmlEs);
        Assert.Contains("Contraseña", htmlEs);
        Assert.Contains("Entrar", htmlEs);
        Assert.Contains("Sign in", htmlEn);
        Assert.Contains("Password", htmlEn);
        Assert.Contains("Invalid credentials.", htmlEn);
        Assert.DoesNotContain("Credenciales no válidas.", htmlEn);
        Assert.DoesNotContain("Inicio de sesión", htmlEn);
    }

    [TestMethod]
    public void Ui008_LosRecursosEsYEnTienenLasMismasClavesYNingunValorVacio()
    {
        var carpeta = Path.Combine(FindRepositoryRoot(), "src", "SBrain.Service", "Resources");
        var es = ClavesDe(Path.Combine(carpeta, "LoginTexts.resx"));
        var en = ClavesDe(Path.Combine(carpeta, "LoginTexts.en.resx"));
        CollectionAssert.AreEquivalent(es.Keys.ToList(), en.Keys.ToList());
        Assert.IsNotEmpty(es);
        foreach (var (clave, valor) in es.Concat(en))
        {
            Assert.IsFalse(string.IsNullOrWhiteSpace(valor), $"Valor vacío en {clave}.");
        }
        // Control positivo: la comparación detecta una clave que falta.
        var incompleto = new Dictionary<string, string>(en);
        incompleto.Remove("Submit");
        CollectionAssert.AreNotEquivalent(es.Keys.ToList(), incompleto.Keys.ToList());
    }

    // ---- #41: marco común de la web (UI-002, UI-003), páginas 404/500 y API intacta ----

    private static string Normalizado(string html) => WebUtility.HtmlDecode(html);

    [TestMethod]
    public async Task Ui002_UnaRutaInexistenteFueraDeApiDa404ConLaPaginaDeErrorSinSesion()
    {
        await using var servicio = await ServicioWeb.IniciarAsync();
        var (respuesta, html) = await servicio.GetAsync("/no-existe");
        using var _ = respuesta;
        Assert.AreEqual(HttpStatusCode.NotFound, respuesta.StatusCode);
        Assert.AreEqual("text/html", respuesta.Content.Headers.ContentType?.MediaType);
        Assert.Contains("404", html, "La página de error debe mostrar el código.");
        // Sin sesión no se enseña nada de la instalación: ni selector, ni contadores, ni vaults.
        Assert.DoesNotContain("data-counter", html);
        Assert.DoesNotContain("Vault actual", Normalizado(html));
    }

    [TestMethod]
    public async Task Ui002_UnaRutaInexistenteConSesionDa404ConLaPaginaDeErrorDentroDelMarco()
    {
        await using var servicio = await ServicioWeb.IniciarAsync();
        var sesion = await CookieDeSesionAsync(servicio);
        var (respuesta, html) = await servicio.GetAsync("/no-existe", cookie: sesion);
        using var _ = respuesta;
        Assert.AreEqual(HttpStatusCode.NotFound, respuesta.StatusCode);
        Assert.Contains("404", html);
        Assert.Contains("data-counter=\"conflicts\"", html);
    }

    [TestMethod]
    public async Task Ui002_ControlPositivo_LaRutaDeLaPagina404SeSirveDirectamenteCon200()
    {
        // Distingue «la página se pinta» de «el código lo pone la reejecución»: /not-found existe como ruta.
        await using var servicio = await ServicioWeb.IniciarAsync();
        var (respuesta, html) = await servicio.GetAsync("/not-found");
        using var _ = respuesta;
        Assert.AreEqual(HttpStatusCode.OK, respuesta.StatusCode);
        Assert.Contains("404", html);
    }

    [TestMethod]
    public async Task Ui002_LaPaginaDeErrorDelServidorSeSirveSinMarcoNiDatosDeLaInstalacion()
    {
        await using var servicio = await ServicioWeb.IniciarAsync();
        var (respuesta, html) = await servicio.GetAsync("/error");
        using var _ = respuesta;
        Assert.AreEqual(HttpStatusCode.OK, respuesta.StatusCode);
        Assert.Contains("500", html);
        Assert.DoesNotContain("data-counter", html);
        Assert.IsFalse(html.Contains("<!--Blazor:{", StringComparison.Ordinal), "/error debe ser SSR estático.");
    }

    [TestMethod]
    public async Task Ui002_BajoApiLosErroresNoCambianNiSeSustituyenPorLaPaginaWeb()
    {
        await using var servicio = await ServicioWeb.IniciarAsync();
        // Sin token de agente: 401 con el cuerpo de error JSON del contrato de la API, no HTML.
        using var sinToken = await servicio.Cliente.PostAsync("/api/v1/ops/search",
            new StringContent("{}", System.Text.Encoding.UTF8, "application/json"));
        Assert.AreEqual(HttpStatusCode.Unauthorized, sinToken.StatusCode);
        Assert.AreNotEqual("text/html", sinToken.Content.Headers.ContentType?.MediaType);
        Assert.AreEqual("application/json", sinToken.Content.Headers.ContentType?.MediaType);
        StringAssert.StartsWith(await sinToken.Content.ReadAsStringAsync(), "{\"error\":{\"code\":\"unauthorized\"");

        // Ruta inexistente bajo /api: 404 sin cuerpo, no la página de la web.
        foreach (var ruta in new[] { "/api/v1/no-existe", "/api/otra" })
        {
            using var noExiste = await servicio.Cliente.GetAsync(ruta);
            Assert.AreEqual(HttpStatusCode.NotFound, noExiste.StatusCode, ruta);
            Assert.AreNotEqual("text/html", noExiste.Content.Headers.ContentType?.MediaType, ruta);
            Assert.AreEqual("", await noExiste.Content.ReadAsStringAsync(), ruta);
        }

        // Control positivo: la API sigue sirviendo su contrato.
        using var estado = await servicio.Cliente.GetAsync("/api/v1/status");
        Assert.AreEqual(HttpStatusCode.OK, estado.StatusCode);
        Assert.AreEqual("application/json", estado.Content.Headers.ContentType?.MediaType);
    }

    [TestMethod]
    public async Task Ui002_ElInicioSinSesionRedirigeAlLoginYElLoginNoLlevaElMarco()
    {
        await using var servicio = await ServicioWeb.IniciarAsync();
        var (inicio, _) = await servicio.GetAsync("/");
        using var _1 = inicio;
        Assert.AreEqual(HttpStatusCode.Redirect, inicio.StatusCode);
        Assert.AreEqual("/login", inicio.Headers.Location?.AbsolutePath);

        var (login, html) = await servicio.GetAsync("/login");
        using var _2 = login;
        Assert.AreEqual(HttpStatusCode.OK, login.StatusCode);
        foreach (var marca in new[] { "data-counter", "data-notice", "Vault actual", "skip-link", "Navegación principal" })
        {
            Assert.DoesNotContain(marca, Normalizado(html), $"El login no debe llevar el marco ({marca}).");
        }
    }

    [TestMethod]
    public async Task Ui002_ConSesionElInicioLlevaElMarcoConSelectorBusquedaContadoresYNavegacion()
    {
        await using var servicio = await ServicioWeb.IniciarAsync();
        var sesion = await CookieDeSesionAsync(servicio);
        var (respuesta, html) = await servicio.GetAsync("/", cookie: sesion);
        using var _ = respuesta;
        Assert.AreEqual(HttpStatusCode.OK, respuesta.StatusCode);
        html = Normalizado(html);
        Assert.Contains("Vault actual", html, "Falta el selector de vault.");
        Assert.Contains("data-counter=\"proposals\"", html);
        Assert.Contains("data-counter=\"conflicts\"", html);
        Assert.Contains("href=\"/conflictos\"", html, "El contador de conflictos enlaza a su lista.");
        Assert.IsTrue(Regex.IsMatch(html, "type=\"search\"|role=\"search\"|role=\"combobox\"|aria-label=\"Buscar"),
            "Falta la caja de búsqueda.");
        Assert.Contains("href=\"/fuentes\"", html);
        Assert.Contains("href=\"/sincronizacion\"", html);
        Assert.Contains("id=\"contenido\"", html);
        Assert.Contains("Navegación principal", html);
    }

    [TestMethod]
    public async Task Ui003_ConSesionYServicioPorHttpElAvisoDeHttpSinCifrarSeVeEnLasVistas()
    {
        // El servicio de pruebas arranca con allow_http: true (SEC-003), así que el aviso debe verse.
        await using var servicio = await ServicioWeb.IniciarAsync();
        var sesion = await CookieDeSesionAsync(servicio);
        foreach (var ruta in new[] { "/", "/fuentes", "/conflictos", "/sincronizacion", "/no-existe" })
        {
            var (respuesta, html) = await servicio.GetAsync(ruta, cookie: sesion);
            using var _ = respuesta;
            Assert.Contains("data-notice=\"InsecureTransport\"", html, $"{ruta}: falta el aviso de HTTP sin cifrar.");
        }
    }

    [TestMethod]
    public async Task Ui002_LasVistasDelPropietarioConSesionLlevanElMarcoYLaCspSigueSinUnsafeInline()
    {
        await using var servicio = await ServicioWeb.IniciarAsync();
        var sesion = await CookieDeSesionAsync(servicio);
        foreach (var ruta in new[] { "/", "/fuentes", "/conflictos", "/sincronizacion", "/buscar?q=x", "/no-existe" })
        {
            var (respuesta, html) = await servicio.GetAsync(ruta, cookie: sesion);
            using var _ = respuesta;
            Assert.IsTrue(respuesta.StatusCode is HttpStatusCode.OK or HttpStatusCode.NotFound, $"{ruta}: {respuesta.StatusCode}");
            Assert.Contains("data-counter=\"conflicts\"", html, $"{ruta}: falta el marco.");
            Assert.IsTrue(respuesta.Headers.TryGetValues("Content-Security-Policy", out var cabeceras) && cabeceras.Any(c => c.Contains("script-src", StringComparison.Ordinal)),
                $"{ruta} ({(int)respuesta.StatusCode}): sin la política general; cabeceras CSP: [{(respuesta.Headers.TryGetValues("Content-Security-Policy", out var otras) ? string.Join(" ; ", otras) : "ninguna")}]");
            var csp = Csp(respuesta);
            Assert.DoesNotContain("'unsafe-inline'", Directiva(csp, "script-src"), ruta);
            Assert.DoesNotContain("'unsafe-inline'", Directiva(csp, "style-src"), ruta);
            // Todos los scripts en línea llevan el nonce de la respuesta.
            var nonce = Nonce(csp);
            var decodificado = Normalizado(html);
            foreach (var script in ScriptEnLinea().Matches(decodificado).Where(m => !m.Value.Contains("src=", StringComparison.Ordinal)))
            {
                Assert.Contains($"nonce=\"{nonce}\"", script.Value, $"{ruta}: script en línea sin nonce.");
            }
        }
    }

    [TestMethod]
    public async Task Ui002_ElNonceDeLaCspNoSeFiltraEnLaPaginaDeErrorEnLaReejecucion()
    {
        // La reejecución de /not-found crea otra petición lógica: la CSP y el nonce del HTML deben coincidir.
        await using var servicio = await ServicioWeb.IniciarAsync();
        var (respuesta, html) = await servicio.GetAsync("/no-existe");
        using var _ = respuesta;
        var nonce = Nonce(Csp(respuesta));
        Assert.Contains($"nonce=\"{nonce}\"", Normalizado(html));
    }

    [TestMethod]
    public async Task Ui002_ElLoginSigueEnSsrEstaticoYElMarcoNoAfectaASuFormulario()
    {
        await using var servicio = await ServicioWeb.IniciarAsync();
        var (respuesta, html) = await servicio.GetAsync("/login?error=credenciales");
        using var _ = respuesta;
        Assert.IsFalse(html.Contains("<!--Blazor:{", StringComparison.Ordinal));
        Assert.Contains("name=\"Input.Password\"", html);
        Assert.Contains("__RequestVerificationToken", html);
    }

    // ---- #41 (UI-002): las páginas de error HTML no deben pisar las respuestas de /owner ----

    [TestMethod]
    public async Task Ui002_OwnerRevocarAgenteInexistenteConservaElNotFoundSinCuerpoNiPaginaDeError()
    {
        await using var servicio = await ServicioWeb.IniciarAsync();
        var sesion = await CookieDeSesionAsync(servicio);
        var (respuesta, cuerpo) = await servicio.PostAsync("/owner/agents/agente-que-no-existe/revoke", sesion);
        using var _ = respuesta;
        Assert.AreEqual(HttpStatusCode.NotFound, respuesta.StatusCode);
        Assert.AreEqual("", cuerpo, "El endpoint /owner no debe devolver la página HTML de error.");
        Assert.AreNotEqual("text/html", respuesta.Content.Headers.ContentType?.MediaType);
    }

    [TestMethod]
    public async Task Nfr026_BajoLaReservaSeIniciaSesionYSeRevocaPeroNoSeEmitenTokens()
    {
        await using var servicio = await ServicioWeb.IniciarAsync(ajustes: "storage:\n  reserve_gib: 1000000\n");
        var sesion = await CookieDeSesionAsync(servicio);
        var (emision, cuerpo) = await servicio.PostAsync("/owner/agents", sesion, new("name", "agente"), new("expiry", ""));
        using var _ = emision;
        Assert.AreEqual(HttpStatusCode.InsufficientStorage, emision.StatusCode, cuerpo);
        Assert.AreEqual("storage-full", JsonDocument.Parse(cuerpo).RootElement.GetProperty("error").GetString());
        var (revocacion, _) = await servicio.PostAsync("/owner/agents/no-existe/revoke", sesion);
        using var __ = revocacion;
        Assert.AreEqual(HttpStatusCode.NotFound, revocacion.StatusCode);
        var (cambio, _) = await servicio.PostAsync("/owner/password", sesion,
            new("current", Contrasena), new("replacement", "otra-contrasena-0123456789"));
        using var ___ = cambio;
        Assert.AreEqual(HttpStatusCode.Redirect, cambio.StatusCode);
    }

    [TestMethod]
    public async Task Ui002_OwnerPasswordConContrasenaActualErroneaConserva403SinCuerpoNiPaginaDeError()
    {
        // Servicio propio: el intento fallido cuenta para el límite de intentos.
        await using var servicio = await ServicioWeb.IniciarAsync();
        var sesion = await CookieDeSesionAsync(servicio);
        var (respuesta, cuerpo) = await servicio.PostAsync("/owner/password", sesion,
            new("current", "contrasena-erronea-0123456789"), new("replacement", "otra-contrasena-0123456789"));
        using var _ = respuesta;
        Assert.AreEqual(HttpStatusCode.Forbidden, respuesta.StatusCode);
        Assert.AreEqual("", cuerpo, "El endpoint /owner no debe devolver la página HTML de error.");
    }

    [TestMethod]
    public async Task Ui002_OwnerAgentsSinSesionNoDevuelveLaPaginaHtml404DelMarco()
    {
        await using var servicio = await ServicioWeb.IniciarAsync();
        var (respuesta, html) = await servicio.GetAsync("/owner/agents");
        using var _ = respuesta;
        Assert.AreNotEqual(HttpStatusCode.NotFound, respuesta.StatusCode);
        Assert.IsFalse(html.Contains("<html", StringComparison.OrdinalIgnoreCase), "No debe servirse una página HTML del marco.");
        // Conserva la respuesta del esquema de autenticación (redirige al login o rechaza).
        Assert.IsTrue(respuesta.StatusCode is HttpStatusCode.Redirect or HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden,
            $"Código inesperado: {(int)respuesta.StatusCode}");
    }

    [TestMethod]
    public async Task Ui002_RutaInexistenteDeNavegacionSigueDando404ConLaPaginaDeError()
    {
        // Control positivo: la exclusión por prefijo no ha desactivado las páginas de error en la web.
        await using var servicio = await ServicioWeb.IniciarAsync();
        var (respuesta, html) = await servicio.GetAsync("/ruta-inexistente");
        using var _ = respuesta;
        Assert.AreEqual(HttpStatusCode.NotFound, respuesta.StatusCode);
        Assert.Contains("<html", html.ToLowerInvariant());
        Assert.IsGreaterThan(200, html.Length);
    }

    // ---- #42: lectura de páginas por HTTP con un vault real (sin red) ----

    /// <summary>Solo deshace la codificación del nonce (<c>+</c> y <c>=</c> del base64); el resto del HTML se deja tal cual
    /// para no convertir en marcado el texto escapado del contenido.</summary>
    private static string SinCodificarNonce(string html) => html.Replace("&#x2B;", "+").Replace("&#x3D;", "=");

    /// <summary>Espera a que el servicio haya derivado el vault: el inicio de un vault que existe enlaza a su índice, y el
    /// aviso de «no encontrado» no.</summary>
    private static async Task EsperarVaultAsync(ServicioWeb servicio, string sesion, string vault)
    {
        var limite = DateTime.UtcNow.AddSeconds(90);
        while (true)
        {
            var (respuesta, html) = await servicio.GetAsync($"/vault/{vault}", cookie: sesion);
            respuesta.Dispose();
            if (respuesta.StatusCode == HttpStatusCode.OK && html.Contains($"href=\"/vault/{vault}/indice\"", StringComparison.Ordinal))
            {
                return;
            }
            Assert.IsTrue(DateTime.UtcNow < limite, $"El vault {vault} no apareció en 90 s. Última respuesta: {(int)respuesta.StatusCode}");
            await Task.Delay(500);
        }
    }

    [TestMethod]
    [Description("Issue #42 (UI-013, UI-015, UI-020, IDX-013, IDX-028, SEC-038): vistas de lectura con sesión, CSP y sin estilos ni scripts en línea sin nonce")]
    public async Task Ui015_LasVistasDeLecturaDelVaultDeEjemploResponden200ConCspYSinEnLineaSinNonce()
    {
        using var mundo = ReadingWorld.CreateDemo();
        await using var servicio = await ServicioWeb.IniciarAsync(mundo: mundo, conRecursosEstaticos: true);
        var sesion = await CookieDeSesionAsync(servicio);
        await EsperarVaultAsync(servicio, sesion, "demo");

        var rutas = new[]
        {
            "/vault/demo", "/vault/demo/indice", "/vault/demo/cronologia",
            "/vault/demo/page/control-biologico", "/vault/demo/page/estados-de-una-planta", "/vault/demo/page/huerto-urbano"
        };
        foreach (var ruta in rutas)
        {
            var (respuesta, html) = await servicio.GetAsync(ruta, cookie: sesion);
            using var _ = respuesta;
            Assert.AreEqual(HttpStatusCode.OK, respuesta.StatusCode, ruta);
            Assert.IsTrue(respuesta.Headers.TryGetValues("Content-Security-Policy", out var cabeceras) && cabeceras.Any(c => c.Contains("script-src", StringComparison.Ordinal)),
                $"{ruta} ({(int)respuesta.StatusCode}): sin la política general; cabeceras CSP: [{(respuesta.Headers.TryGetValues("Content-Security-Policy", out var otras) ? string.Join(" ; ", otras) : "ninguna")}]");
            var csp = Csp(respuesta);
            Assert.DoesNotContain("'unsafe-inline'", Directiva(csp, "script-src"), ruta);
            Assert.DoesNotContain("'unsafe-inline'", Directiva(csp, "style-src"), ruta);
            var nonce = Nonce(csp);
            html = SinCodificarNonce(html);
            Assert.IsFalse(Regex.IsMatch(html, "<style\\b", RegexOptions.IgnoreCase), $"{ruta}: hay un <style> en línea (SEC-038).");
            foreach (var script in ScriptEnLinea().Matches(html).Where(m => !m.Value.Contains("src=", StringComparison.Ordinal)))
            {
                Assert.Contains($"nonce=\"{nonce}\"", script.Value, $"{ruta}: script en línea sin el nonce de la respuesta.");
            }
            Assert.IsFalse(Regex.IsMatch(html, "\\son(click|error|load|mouseover)\\s*=", RegexOptions.IgnoreCase), $"{ruta}: atributo de evento en línea.");
            foreach (var referencia in Referencias().Matches(html).Where(m => m.Groups[1].Value != "a").Select(m => m.Groups[2].Value))
            {
                Assert.IsFalse(referencia.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
                    || referencia.StartsWith("https://", StringComparison.OrdinalIgnoreCase) || referencia.StartsWith("//", StringComparison.Ordinal),
                    $"{ruta}: referencia a un origen externo: {referencia}");
            }
        }

        // Control positivo: sin sesión las mismas rutas no entregan contenido del vault.
        var (anonima, htmlAnonimo) = await servicio.GetAsync("/vault/demo/page/control-biologico");
        using var __ = anonima;
        Assert.AreEqual(HttpStatusCode.Redirect, anonima.StatusCode);
        Assert.DoesNotContain("Control biológico", htmlAnonimo);
    }

    [TestMethod]
    [Description("Issue #42 (UI-017 a UI-020, UI-016): la página del vault de ejemplo distingue el enlace roto, enlaza la cita a su fuente y muestra metadatos y enlaces entrantes")]
    public async Task Ui018_LaPaginaDeEjemploConEnlaceRotoMuestraBrokenCitaFuenteMetadatosYBacklinks()
    {
        using var mundo = ReadingWorld.CreateDemo();
        await using var servicio = await ServicioWeb.IniciarAsync(mundo: mundo, conRecursosEstaticos: true);
        var sesion = await CookieDeSesionAsync(servicio);
        await EsperarVaultAsync(servicio, sesion, "demo");

        var (respuesta, html) = await servicio.GetAsync("/vault/demo/page/control-biologico", cookie: sesion);
        using var _ = respuesta;
        html = SinCodificarNonce(html);
        Assert.AreEqual(HttpStatusCode.OK, respuesta.StatusCode);
        // UI-018: el wikilink a «mildiu» (página inexistente) está marcado como roto y ofrece crearla.
        Assert.IsTrue(Regex.IsMatch(html, "<a[^>]*class=\"sb-link sb-broken\"[^>]*href=\"/editar/demo/mildiu\""), "Falta el enlace roto a mildiu.");
        // UI-017: el válido a «pulgon» enlaza a su página.
        Assert.Contains("href=\"/vault/demo/page/pulgon\"", html);
        // UI-019: la cita lleva a la fuente con su localizador visible cuando lo tiene.
        Assert.Contains("href=\"/fuentes/demo/diario-del-bancal\"", html);
        // UI-016: metadatos (tipo, etiquetas) y UI-020: enlaces entrantes agrupados.
        Assert.Contains("plaga", html);
        Assert.Contains("class=\"sb-meta", html);
        Assert.Contains("Huerto urbano", html);
        // UI-015: encabezados con ancla y prefijo sec-.
        Assert.Contains("id=\"sec-mariquitas\"", html);
        // SEC-036/SEC-037: ni scripts ni imágenes del contenido.
        Assert.IsFalse(Regex.IsMatch(html, "<img\\b", RegexOptions.IgnoreCase), "La página no debe cargar imágenes del contenido.");
        // UI-019: el destino de la cita existe: la lista de fuentes pinta el id al que enlaza.
        var (fuentes, htmlFuentes) = await servicio.GetAsync("/fuentes", cookie: sesion);
        using var __ = fuentes;
        Assert.AreEqual(HttpStatusCode.OK, fuentes.StatusCode);
        Assert.Contains("id=\"fuente-demo-diario-del-bancal\"", htmlFuentes);
        // UI-060: desde una página, la entrada Explorar lleva al catálogo y desde él las pestañas, a la cronología.
        Assert.Contains("href=\"/vault/demo/indice\"", html);
        var (indice, htmlIndice) = await servicio.GetAsync("/vault/demo/indice", cookie: sesion);
        using var ___ = indice;
        Assert.AreEqual(HttpStatusCode.OK, indice.StatusCode);
        Assert.Contains("href=\"/vault/demo/cronologia\"", htmlIndice);
    }

    [TestMethod]
    [Description("Issue #42 (DIAG-015 a DIAG-018, criterio 1): en el HTML servido los diagramas van en su sitio, entre los párrafos que los rodean")]
    public async Task Diag017_ElHtmlServidoColocaCadaDiagramaEntreSusParrafos()
    {
        using var mundo = ReadingWorld.CreateSynthetic();
        await using var servicio = await ServicioWeb.IniciarAsync(mundo: mundo, conRecursosEstaticos: true);
        var sesion = await CookieDeSesionAsync(servicio);
        await EsperarVaultAsync(servicio, sesion, "personal");

        var (respuesta, html) = await servicio.GetAsync("/vault/personal/page/diagramas", cookie: sesion);
        using var _ = respuesta;
        html = SinCodificarNonce(html);
        Assert.AreEqual(HttpStatusCode.OK, respuesta.StatusCode);
        var figuras = Regex.Matches(html, "<figure[^>]*class=\"sb-diagram\"").Select(m => m.Index).ToArray();
        Assert.HasCount(4, figuras, "Los cuatro diagramas de primer nivel deben ser figuras.");
        int Pos(string texto) { var i = html.IndexOf(texto, StringComparison.Ordinal); Assert.IsGreaterThanOrEqualTo(0, i, texto); return i; }
        Assert.IsLessThan(figuras[0], Pos("Primer párrafo"));
        Assert.IsGreaterThan(figuras[0], Pos("Entre uno y dos"));
        Assert.IsLessThan(figuras[1], Pos("Entre uno y dos"));
        Assert.IsGreaterThan(figuras[2], Pos("Tras el tercero"));
        Assert.IsLessThan(figuras[3], Pos("Tras el tercero"));
        Assert.IsGreaterThan(figuras[3], Pos("Final."));
    }

    [TestMethod]
    [Description("Issue #42 (DIAG-015, SEC-038, ADR-0121): el documento de render propio ya no existe y ninguna respuesta lleva política distinta de la general")]
    public async Task Sec038_ElRenderPropioEnIframeNoExisteYTodasLasRespuestasLlevanLaPoliticaGeneral()
    {
        // En Development el servicio añade los recursos del paquete (_content/...) desde el manifiesto de recursos web
        // estáticos; en Production el arnés solo ve el wwwroot del proyecto y no los serviría.
        await using var servicio = await ServicioWeb.IniciarAsync(conRecursosEstaticos: true, entorno: "Development");
        var sesion = await CookieDeSesionAsync(servicio);

        // El documento de render y sus scripts retirados ya no se sirven.
        foreach (var ruta in new[] { "/mermaid/render.html", "/mermaid/render.mjs", "/mermaid/host.js", "/mermaid/mermaid/mermaid.esm.min.mjs" })
        {
            var (retirado, _) = await servicio.GetAsync(ruta, cookie: sesion);
            using var _ = retirado;
            Assert.AreEqual(HttpStatusCode.NotFound, retirado.StatusCode, $"{ruta} ya no debe existir (ADR-0121).");
        }

        // SEC-038: ninguna respuesta, incluidas las de /mermaid/*, el recurso del paquete y los 404, lleva otra política.
        var general = string.Empty;
        var rutas = new[] { "/", "/login", "/mermaid/render.html", "/mermaid/inexistente.html", "/sbrain.css", MermaidDelPaquete };
        foreach (var ruta in rutas)
        {
            var (respuesta, _) = await servicio.GetAsync(ruta, cookie: sesion);
            using var _ = respuesta;
            Assert.IsTrue(respuesta.Headers.TryGetValues("Content-Security-Policy", out var cabeceras) && cabeceras.Any(c => c.Contains("script-src", StringComparison.Ordinal)),
                $"{ruta} ({(int)respuesta.StatusCode}): sin la política general; cabeceras CSP: [{(respuesta.Headers.TryGetValues("Content-Security-Policy", out var otras) ? string.Join(" ; ", otras) : "ninguna")}]");
            var csp = Csp(respuesta);
            var nonce = Nonce(csp);
            Assert.IsGreaterThanOrEqualTo(16, nonce.Length, ruta);
            general = SBrain.Service.CspPolicy.Build(nonce);
            Assert.AreEqual(general, csp, $"{ruta}: la política debe ser exactamente la general.");
            Assert.AreEqual("frame-ancestors 'none'", Directiva(csp, "frame-ancestors"), ruta);
            Assert.DoesNotContain("'unsafe-inline'", Directiva(csp, "script-src"), ruta);
            Assert.DoesNotContain("'unsafe-eval'", csp, ruta);
        }
        Assert.IsNotEmpty(general);
        // Control positivo: la comparación exacta distingue una política distinta de la general.
        Assert.AreNotEqual(general, general.Replace("frame-ancestors 'none'", "frame-ancestors 'self'", StringComparison.Ordinal));
    }

    private const string MermaidDelPaquete = "/_content/Phydelta.Ph4Blazor.Integrations.Diagrams/vendor/mermaid/mermaid.js";

    [TestMethod]
    [Description("Issue #42 (DIAG-008): la versión de Mermaid que sirve el paquete de Ph4Blazor es exactamente la fijada en el motor del validador")]
    public async Task Diag008_LaVersionDeMermaidDelPaqueteCoincideConLaDelMotor()
    {
        var motor = System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(
            ReadingWorld.FindRoot(), "src", "SBrain.Vault", "Diagrams", "Engine", "package.json")));
        var version = motor.RootElement.GetProperty("dependencies").GetProperty("mermaid").GetString()!;
        Assert.IsTrue(Regex.IsMatch(version, @"^\d+\.\d+\.\d+$"), $"El motor debe fijar una versión exacta, no «{version}».");
        Assert.AreEqual(version, SBrain.Vault.MermaidEngine.Version, "El validador y package.json declaran la misma versión.");
        Assert.AreEqual(version, Phydelta.Ph4Blazor.Integrations.Diagrams.MermaidDiagram.MermaidVersion,
            "La constante del paquete declara otra versión de Mermaid que la del motor.");

        // Lo que importa es lo que se sirve: el mermaid.js del paquete lleva la versión exacta como literal.
        // En Development el servicio añade los recursos del paquete (_content/...) desde el manifiesto de recursos web
        // estáticos; en Production el arnés solo ve el wwwroot del proyecto y no los serviría.
        await using var servicio = await ServicioWeb.IniciarAsync(conRecursosEstaticos: true, entorno: "Development");
        var sesion = await CookieDeSesionAsync(servicio);
        var (respuesta, js) = await servicio.GetAsync(MermaidDelPaquete, cookie: sesion);
        using var _ = respuesta;
        Assert.AreEqual(HttpStatusCode.OK, respuesta.StatusCode, "El paquete debe servir su mermaid.js.");
        Assert.Contains($"\"{version}\"", js, "El mermaid.js servido no lleva la versión fijada en el motor.");
        // Control positivo: una versión vecina no aparece, así que la búsqueda anterior distingue versiones.
        var partes = version.Split('.').Select(int.Parse).ToArray();
        Assert.DoesNotContain($"\"{partes[0]}.{partes[1]}.{partes[2] + 1}\"", js);
        Assert.DoesNotContain($"\"{partes[0]}.{partes[1] + 1}.0\"", js);
    }

    [TestMethod]
    [Description("Issue #42 (SEC-036 de extremo a extremo): una página con HTML y enlaces hostiles no entrega marcado ejecutable")]
    public async Task Sec036_LaPaginaHostilNoEntregaScriptsNiManejadoresNiEnlacesJavascript()
    {
        using var mundo = ReadingWorld.CreateSynthetic();
        await using var servicio = await ServicioWeb.IniciarAsync(mundo: mundo, conRecursosEstaticos: true);
        var sesion = await CookieDeSesionAsync(servicio);
        await EsperarVaultAsync(servicio, sesion, "personal");

        var (respuesta, html) = await servicio.GetAsync("/vault/personal/page/seguridad", cookie: sesion);
        using var _ = respuesta;
        Assert.AreEqual(HttpStatusCode.OK, respuesta.StatusCode);
        var nonce = Nonce(Csp(respuesta));
        html = SinCodificarNonce(html);
        Assert.IsFalse(Regex.IsMatch(html, "<iframe\\b", RegexOptions.IgnoreCase));
        Assert.IsFalse(Regex.IsMatch(html, "<img\\b", RegexOptions.IgnoreCase));
        Assert.IsFalse(Regex.IsMatch(html, "href=\"\\s*(javascript|data|vbscript):", RegexOptions.IgnoreCase));
        // El texto escapado del contenido (p. ej. «onerror=») es visible: se mira el DOM, no el texto del HTML.
        var documento = new AngleSharp.Html.Parser.HtmlParser().ParseDocument(html);
        var articulo = documento.QuerySelector("article") ?? throw new AssertFailedException("La página no tiene <article>.");
        Assert.IsGreaterThan(5, articulo.QuerySelectorAll("*").Length, "El artículo está vacío.");
        foreach (var elemento in articulo.QuerySelectorAll("*"))
        {
            Assert.IsFalse(elemento.TagName is "SCRIPT" or "IFRAME" or "IMG" or "STYLE" or "OBJECT" or "EMBED" or "FORM" or "LINK" or "META",
                $"Elemento no permitido en el contenido: {elemento.TagName}");
            foreach (var atributo in elemento.Attributes)
            {
                Assert.IsFalse(atributo.Name.StartsWith("on", StringComparison.OrdinalIgnoreCase) || atributo.Name == "style" || atributo.Name == "srcdoc",
                    $"Atributo no permitido en el contenido: {elemento.TagName} {atributo.Name}");
            }
        }
        // Control positivo: la misma comprobación detecta un contenido que sí fuera peligroso.
        var peligroso = new AngleSharp.Html.Parser.HtmlParser().ParseDocument("<article><img src=x onerror=alert(1)></article>").QuerySelector("article")!;
        Assert.IsTrue(peligroso.QuerySelectorAll("*").Any(e => e.TagName == "IMG" || e.Attributes.Any(a => a.Name.StartsWith("on", StringComparison.Ordinal))));
        foreach (var script in ScriptEnLinea().Matches(html).Where(m => !m.Value.Contains("src=", StringComparison.Ordinal)))
        {
            Assert.Contains($"nonce=\"{nonce}\"", script.Value, "Un <script> del contenido llegó al HTML sin nonce.");
        }
        Assert.IsFalse(Regex.IsMatch(html, "<style\\b"), "El <style> del contenido no debe llegar como elemento.");
    }

    private static Dictionary<string, string> ClavesDe(string ruta) =>
        System.Xml.Linq.XDocument.Load(ruta).Root!.Elements("data")
            .ToDictionary(d => (string)d.Attribute("name")!, d => (string?)d.Element("value") ?? "");

    private static string FindRepositoryRoot()
    {
        var directorio = new DirectoryInfo(AppContext.BaseDirectory);
        while (directorio is not null && !File.Exists(Path.Combine(directorio.FullName, "SBrain.sln")))
        {
            directorio = directorio.Parent;
        }
        return directorio?.FullName ?? throw new DirectoryNotFoundException("No se encontró la raíz de SBrain.");
    }

    [GeneratedRegex("<meta[^>]*property=\"csp-nonce\"[^>]*>", RegexOptions.IgnoreCase)]
    private static partial Regex MetaCspNonce();

    [GeneratedRegex("<script\\b[^>]*>", RegexOptions.IgnoreCase)]
    private static partial Regex ScriptEnLinea();

    [GeneratedRegex("<(link|script|img|a|form|iframe)\\b[^>]*?\\s(?:src|href|action)=\"([^\"]*)\"", RegexOptions.IgnoreCase)]
    private static partial Regex Referencias();

    [GeneratedRegex("name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"")]
    private static partial Regex TokenEnHtml();

    /// <summary>Servicio S-Brain real en un proceso hijo, con datos y configuración temporales.</summary>
    private sealed class ServicioWeb : IAsyncDisposable
    {
        private readonly Process _proceso;
        private readonly DirectoryInfo _directorio;
        private readonly List<string> _salida = [];

        public HttpClient Cliente { get; }
        public int Puerto { get; }
        public string Origen => $"http://127.0.0.1:{Puerto}";

        private ServicioWeb(Process proceso, DirectoryInfo directorio, int puerto)
        {
            _proceso = proceso;
            _directorio = directorio;
            Puerto = puerto;
            Cliente = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })
            {
                BaseAddress = new Uri(Origen),
                Timeout = TimeSpan.FromSeconds(30)
            };
        }

        public static async Task<ServicioWeb> IniciarAsync(bool fijarContrasena = true, ReadingWorld? mundo = null, bool conRecursosEstaticos = false, string entorno = "Production", string ajustes = "", bool cabecerasReenviadas = false, string? mcp = null)
        {
            var directorio = Directory.CreateTempSubdirectory("sbrain-web-login-");
            var config = Directory.CreateDirectory(Path.Combine(directorio.FullName, "config")).FullName;
            var datos = Directory.CreateDirectory(Path.Combine(directorio.FullName, "data")).FullName;
            var puerto = PuertoLibre();
            if (mundo is not null)
            {
                // #42: contenido ya clonado (sin red) para que el servicio derive sus vaults al arrancar.
                ReadingInstallation.Seed(mundo.Repo, datos);
            }
            File.WriteAllText(Path.Combine(config, "repos.yaml"),
                "version: 1\nrepos:\n  - id: demo\n    provider: github\n    remote: https://example.invalid/demo-vault.git\n    branch: main\n");
            File.WriteAllText(Path.Combine(config, "settings.yaml"),
                $"server:\n  allow_http: true\n  http_port: {puerto}\n{ajustes}");

            var dll = Path.Combine(AppContext.BaseDirectory, "SBrain.Service.dll");
            Assert.IsTrue(File.Exists(dll), "No se encontró SBrain.Service.dll junto a las pruebas.");

            Process Crear(params string[] argumentos)
            {
                var inicio = new ProcessStartInfo("dotnet")
                {
                    RedirectStandardInput = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                    WorkingDirectory = AppContext.BaseDirectory
                };
                inicio.ArgumentList.Add(dll);
                foreach (var argumento in argumentos)
                {
                    inicio.ArgumentList.Add(argumento);
                }
                inicio.Environment["SBrain__ConfigDirectory"] = config;
                inicio.Environment["SBrain__DataDirectory"] = datos;
                inicio.Environment["SBrain__McpDirectory"] = mcp;
                inicio.Environment["ASPNETCORE_ENVIRONMENT"] = entorno;
                inicio.Environment["ASPNETCORE_FORWARDEDHEADERS_ENABLED"] = cabecerasReenviadas ? "true" : null;
                if (conRecursosEstaticos)
                {
                    // Sin el manifiesto de recursos web estáticos (el servicio no corre desde su publicación), el
                    // wwwroot del proyecto es lo que sirve sbrain.css (#42); los recursos del paquete de diagramas salen de su manifiesto.
                    var wwwroot = Path.Combine(ReadingWorld.FindRoot(), "src", "SBrain.Service", "wwwroot");
                    Assert.IsTrue(File.Exists(Path.Combine(wwwroot, "sbrain.css")),
                        "Falta wwwroot/sbrain.css del proyecto SBrain.Service.");
                    inicio.Environment["ASPNETCORE_WEBROOT"] = wwwroot;
                }
                inicio.Environment.Remove("ASPNETCORE_URLS");
                return Process.Start(inicio) ?? throw new InvalidOperationException("No se inició el servicio.");
            }

            // Fija la contraseña como lo hace `sbrain password set`.
            if (fijarContrasena)
            {
                using var fijar = Crear("password", "set");
                await fijar.StandardInput.WriteLineAsync(Contrasena);
                await fijar.StandardInput.WriteLineAsync(Contrasena);
                fijar.StandardInput.Close();
                await fijar.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(60));
                Assert.AreEqual(0, fijar.ExitCode, await fijar.StandardError.ReadToEndAsync());
            }

            var proceso = Crear();
            var servicio = new ServicioWeb(proceso, directorio, puerto);
            proceso.OutputDataReceived += (_, e) => { if (e.Data is not null) { lock (servicio._salida) { servicio._salida.Add(e.Data); } } };
            proceso.ErrorDataReceived += (_, e) => { if (e.Data is not null) { lock (servicio._salida) { servicio._salida.Add(e.Data); } } };
            proceso.BeginOutputReadLine();
            proceso.BeginErrorReadLine();
            await servicio.EsperarListoAsync();
            return servicio;
        }

        private async Task EsperarListoAsync()
        {
            var limite = DateTime.UtcNow.AddSeconds(60);
            while (DateTime.UtcNow < limite)
            {
                if (_proceso.HasExited)
                {
                    break;
                }
                try
                {
                    using var respuesta = await Cliente.GetAsync("/login");
                    return;
                }
                catch (HttpRequestException)
                {
                    await Task.Delay(200);
                }
            }
            string salida;
            lock (_salida) { salida = string.Join(Environment.NewLine, _salida); }
            await DisposeAsync();
            Assert.Fail($"El servicio no arrancó. Salida:{Environment.NewLine}{salida}");
        }

        public async Task<(HttpResponseMessage Respuesta, string Html)> GetAsync(string ruta, string? idioma = null, string? cookie = null)
        {
            using var solicitud = new HttpRequestMessage(HttpMethod.Get, ruta);
            if (idioma is not null)
            {
                solicitud.Headers.TryAddWithoutValidation("Accept-Language", idioma);
            }
            if (cookie is not null)
            {
                solicitud.Headers.TryAddWithoutValidation("Cookie", cookie);
            }
            var respuesta = await Cliente.SendAsync(solicitud);
            return (respuesta, await respuesta.Content.ReadAsStringAsync());
        }

        public async Task<(HttpResponseMessage Respuesta, string Cuerpo)> PostAsync(string ruta, string? cookie, params KeyValuePair<string, string>[] campos)
        {
            using var solicitud = new HttpRequestMessage(HttpMethod.Post, ruta)
            {
                Content = new FormUrlEncodedContent(campos)
            };
            if (cookie is not null)
            {
                solicitud.Headers.TryAddWithoutValidation("Cookie", cookie);
            }
            var respuesta = await Cliente.SendAsync(solicitud);
            return (respuesta, await respuesta.Content.ReadAsStringAsync());
        }

        public async Task<(string Token, string Cookie)> ObtenerTokenAsync()
        {
            using var respuesta = await Cliente.GetAsync("/login");
            Assert.AreEqual(HttpStatusCode.OK, respuesta.StatusCode);
            var html = await respuesta.Content.ReadAsStringAsync();
            var coincidencia = TokenEnHtml().Match(html);
            Assert.IsTrue(coincidencia.Success, "GET /login no incluye el token antiforgery.");
            Assert.IsTrue(respuesta.Headers.TryGetValues("Set-Cookie", out var cookies));
            var cookie = cookies!.Select(c => c.Split(';')[0]).First(c => c.Contains("Antiforgery", StringComparison.OrdinalIgnoreCase));
            return (System.Net.WebUtility.HtmlDecode(coincidencia.Groups[1].Value), cookie);
        }

        public async Task<HttpResponseMessage> PostLoginAsync(string? origen, string? token, string? cookie, string contrasena)
        {
            var campos = new List<KeyValuePair<string, string>> { new("_handler", "signin"), new("Input.Password", contrasena) };
            if (token is not null)
            {
                campos.Add(new("__RequestVerificationToken", token));
            }
            using var solicitud = new HttpRequestMessage(HttpMethod.Post, "/login")
            {
                Content = new FormUrlEncodedContent(campos)
            };
            if (origen is not null)
            {
                solicitud.Headers.TryAddWithoutValidation("Origin", origen);
            }
            if (cookie is not null)
            {
                solicitud.Headers.TryAddWithoutValidation("Cookie", cookie);
            }
            return await Cliente.SendAsync(solicitud);
        }

        private static int PuertoLibre()
        {
            var escucha = new TcpListener(IPAddress.Loopback, 0);
            escucha.Start();
            var puerto = ((IPEndPoint)escucha.LocalEndpoint).Port;
            escucha.Stop();
            return puerto;
        }

        public async ValueTask DisposeAsync()
        {
            Cliente.Dispose();
            try
            {
                if (!_proceso.HasExited)
                {
                    _proceso.Kill(entireProcessTree: true);
                    await _proceso.WaitForExitAsync();
                }
            }
            catch (InvalidOperationException)
            {
            }
            _proceso.Dispose();
            try
            {
                // Los objetos de un clon sembrado (#42) son de solo lectura en Windows.
                foreach (var fichero in _directorio.EnumerateFiles("*", SearchOption.AllDirectories))
                {
                    fichero.IsReadOnly = false;
                }
                _directorio.Delete(recursive: true);
            }
            catch (IOException)
            {
            }
        }
    }
}
