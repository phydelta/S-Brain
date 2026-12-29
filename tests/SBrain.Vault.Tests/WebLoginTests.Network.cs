using System.Net;

namespace SBrain.Vault.Tests;

/// <summary>Issue #91: el filtro de redes en el servicio real (SEC-001, SEC-014, DEP-032).</summary>
public sealed partial class WebLoginTests
{
    [TestMethod]
    public async Task Sec001_ElOrigenNoPermitidoSeRechazaEnTodasLasRutas()
    {
        await using var servicio = await ServicioWeb.IniciarAsync(conRecursosEstaticos: true,
            ajustes: "network:\n  allowed: [10.0.0.0/8]\n  trusted_proxies: [127.0.0.0/8, \"::1\"]\n");
        foreach (var (metodo, ruta) in new[]
        {
            (HttpMethod.Get, "/login"), (HttpMethod.Get, "/sbrain.css"), (HttpMethod.Get, "/no-existe"),
            (HttpMethod.Get, "/api/v1/status"), (HttpMethod.Post, "/api/v1/ops/list_vaults"),
            (HttpMethod.Post, "/_blazor/negotiate?negotiateVersion=1")
        })
        {
            using var excluida = await PedirDesdeAsync(servicio, metodo, ruta, "203.0.113.5");
            Assert.AreEqual(HttpStatusCode.Forbidden, excluida.StatusCode, ruta);
            Assert.AreEqual("", await excluida.Content.ReadAsStringAsync(), ruta);
            using var permitida = await PedirDesdeAsync(servicio, metodo, ruta, "10.1.1.1");
            Assert.AreNotEqual(HttpStatusCode.Forbidden, permitida.StatusCode, ruta);
        }
        using var salud = await servicio.Cliente.GetAsync("/api/v1/status");
        Assert.AreEqual(HttpStatusCode.OK, salud.StatusCode, "Comprobación de salud por loopback.");
    }

    [TestMethod]
    public async Task Sec014_LosIntentosSeCuentanPorLaDireccionRealTrasElProxy()
    {
        await using var servicio = await ServicioWeb.IniciarAsync(
            ajustes: "network:\n  trusted_proxies: [127.0.0.0/8, \"::1\"]\n");
        for (var i = 0; i < 5; i++)
        {
            Assert.Contains("/login", await EntrarDesdeAsync(servicio, "10.1.1.1", "incorrecta"));
        }
        Assert.Contains("/login", await EntrarDesdeAsync(servicio, "10.1.1.1", Contrasena), "Dirección bloqueada.");
        Assert.DoesNotContain("/login", await EntrarDesdeAsync(servicio, "10.1.1.2", Contrasena), "Otra dirección.");
    }

    [TestMethod]
    public async Task Dep032_LaOpcionDeAspNetNoPermiteFalsificarElOrigen()
    {
        await using var servicio = await ServicioWeb.IniciarAsync(cabecerasReenviadas: true,
            ajustes: "network:\n  allowed: [10.0.0.0/8]\n");
        using var respuesta = await PedirDesdeAsync(servicio, HttpMethod.Get, "/login", "10.1.1.1");
        Assert.AreEqual(HttpStatusCode.Forbidden, respuesta.StatusCode);
    }

    private static async Task<HttpResponseMessage> PedirDesdeAsync(ServicioWeb servicio, HttpMethod metodo, string ruta, string origen)
    {
        using var solicitud = new HttpRequestMessage(metodo, ruta);
        solicitud.Headers.Add("X-Forwarded-For", origen);
        return await servicio.Cliente.SendAsync(solicitud);
    }

    private static async Task<string> EntrarDesdeAsync(ServicioWeb servicio, string origen, string contrasena)
    {
        var (token, cookie) = await servicio.ObtenerTokenAsync();
        using var solicitud = new HttpRequestMessage(HttpMethod.Post, "/login")
        {
            Content = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["_handler"] = "signin", ["Input.Password"] = contrasena, ["__RequestVerificationToken"] = token
            })
        };
        solicitud.Headers.Add("X-Forwarded-For", origen);
        solicitud.Headers.Add("Cookie", cookie);
        using var respuesta = await servicio.Cliente.SendAsync(solicitud);
        Assert.AreEqual(HttpStatusCode.Redirect, respuesta.StatusCode);
        return respuesta.Headers.Location!.ToString();
    }
}
