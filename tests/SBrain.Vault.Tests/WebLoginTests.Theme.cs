using System.Net;
using System.Text.RegularExpressions;
using SBrain.Service;

namespace SBrain.Vault.Tests;

public sealed partial class WebLoginTests
{
    [TestMethod]
    [Description("Issue #106, UI-076: al cerrar la sesión se borran las páginas vistas hace poco y se conserva el tema")]
    public async Task Ui076_CerrarLaSesionBorraLasPaginasVistasYConservaElTema()
    {
        await using var servicio = await ServicioWeb.IniciarAsync();
        var sesion = await CookieDeSesionAsync(servicio);
        var (respuesta, _) = await servicio.PostAsync("/logout", $"{sesion}; {RecentPages.CookieName}=x; {WebTheme.StorageKey}=y");
        using var __ = respuesta;

        Assert.AreEqual(HttpStatusCode.Redirect, respuesta.StatusCode);
        var cookies = respuesta.Headers.GetValues("Set-Cookie").ToArray();
        var borrada = cookies.Single(cookie => cookie.StartsWith(RecentPages.CookieName + "=;", StringComparison.Ordinal));
        Assert.Contains("expires=Thu, 01 Jan 1970", borrada);
        Assert.Contains("path=/", borrada, "Con otra ruta el navegador no borraría la misma cookie.");
        Assert.IsFalse(cookies.Any(cookie => cookie.StartsWith(WebTheme.StorageKey, StringComparison.Ordinal)));
    }

    [TestMethod]
    [Description("Issue #106, UI-076: también se borran si la sesión ya había caducado o la cierra un cambio de contraseña")]
    public async Task Ui076_LasPaginasVistasSeBorranEnTodosLosCierresDeSesion()
    {
        static bool Borradas(HttpResponseMessage respuesta) => respuesta.Headers.TryGetValues("Set-Cookie", out var cookies) &&
            cookies.Any(cookie => cookie.StartsWith(RecentPages.CookieName + "=;", StringComparison.Ordinal));

        await using var servicio = await ServicioWeb.IniciarAsync();
        var (caducada, _) = await servicio.PostAsync("/logout", $"{RecentPages.CookieName}=x");
        using var _1 = caducada;
        Assert.IsTrue(Borradas(caducada), "Sin sesión.");
        Assert.AreEqual("/login", caducada.Headers.Location?.OriginalString);

        var sesion = await CookieDeSesionAsync(servicio);
        var (cambio, _) = await servicio.PostAsync("/owner/password", sesion, new("current", Contrasena), new("replacement", "otra-clave-propietario-34"));
        using var _2 = cambio;
        Assert.AreEqual(HttpStatusCode.Redirect, cambio.StatusCode);
        Assert.IsTrue(Borradas(cambio), "Cambio de contraseña.");

        // La misma sesión, en otro navegador, ha dejado de valer.
        var (rechazada, _) = await servicio.GetAsync("/", cookie: $"{sesion}; {RecentPages.CookieName}=x");
        using var _3 = rechazada;
        Assert.IsTrue(Borradas(rechazada), "Sesión invalidada.");
    }

    [TestMethod]
    [Description("Issue #106, UI-073, UI-074 y SEC-037: la web enlaza la paleta y la tipografía, y el propio servicio sirve las fuentes")]
    public async Task Ui074_ElServicioSirveElTemaYSusFuentes()
    {
        await using var servicio = await ServicioWeb.IniciarAsync(conRecursosEstaticos: true, entorno: "Development");
        var (respuesta, html) = await servicio.GetAsync("/login");
        using var _ = respuesta;
        Assert.Contains("color-scheme=auto", html);
        var hojas = Referencias().Matches(html).Where(m => m.Groups[1].Value == "link").Select(m => WebUtility.HtmlDecode(m.Groups[2].Value)).ToList();
        Assert.IsTrue(hojas.Any(hoja => Regex.IsMatch(hoja, @"theme/tinta(\.\w+)?\.css")), string.Join(", ", hojas));

        var tipografia = new Uri(new Uri(servicio.Origen + "/"), hojas.Single(hoja => Regex.IsMatch(hoja, @"theme/tipografia(\.\w+)?\.css")));
        var fuentes = Regex.Matches(await servicio.Cliente.GetStringAsync(tipografia), @"url\(""([^""]+)""\)").Select(m => new Uri(tipografia, m.Groups[1].Value)).ToList();
        Assert.HasCount(4, fuentes);
        foreach (var fuente in fuentes)
        {
            Assert.AreEqual(servicio.Origen, fuente.GetLeftPart(UriPartial.Authority));
            using var recurso = await servicio.Cliente.GetAsync(fuente);
            Assert.AreEqual(HttpStatusCode.OK, recurso.StatusCode, fuente.ToString());
        }
    }
}
