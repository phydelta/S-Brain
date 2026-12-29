using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;

namespace SBrain.Vault.Tests;

/// <summary>Issue #90: rutas de los tokens y de la descarga del proceso MCP contra el servicio real.</summary>
public sealed partial class WebLoginTests
{
    [TestMethod]
    [Description("DEP-033, SEC-020: el ejecutable solo se descarga con la sesión del propietario, y su SHA-256 es el que enseña la web")]
    public async Task Dep033_ElEjecutableSoloSeDescargaConLaSesionYSuSha256EsElMostrado()
    {
        var mcp = Directory.CreateTempSubdirectory("sbrain-mcp-");
        try
        {
            var contenido = RandomNumberGenerator.GetBytes(4096);
            File.WriteAllBytes(Path.Combine(mcp.CreateSubdirectory("win-x64").FullName, "sbrain-mcp.exe"), contenido);
            await using var servicio = await ServicioWeb.IniciarAsync(mcp: mcp.FullName);
            var sesion = await CookieDeSesionAsync(servicio);
            var (emision, cuerpo) = await servicio.PostAsync("/owner/agents", sesion, new("name", "portatil"), new("expiry", "90"));
            using var _ = emision;
            Assert.AreEqual(HttpStatusCode.OK, emision.StatusCode, cuerpo);
            var token = JsonDocument.Parse(cuerpo).RootElement.GetProperty("token").GetString()!;

            foreach (var ruta in new[] { "/owner/mcp/win-x64", "/tokens", "/owner/agents" })
            {
                foreach (var credencial in new[] { null, token })
                {
                    using var solicitud = new HttpRequestMessage(HttpMethod.Get, ruta);
                    solicitud.Headers.Authorization = credencial is null ? null : new AuthenticationHeaderValue("Bearer", credencial);
                    using var rechazo = await servicio.Cliente.SendAsync(solicitud);
                    Assert.AreEqual(HttpStatusCode.Redirect, rechazo.StatusCode, ruta);
                    Assert.AreEqual("/login", rechazo.Headers.Location?.AbsolutePath, ruta);
                }
            }

            foreach (var ruta in new[] { "/owner/agents", "/owner/agents/portatil/revoke" })
            {
                using var conToken = await ApiAsync(servicio, token, HttpMethod.Post, ruta,
                    new FormUrlEncodedContent([new("name", "otro"), new("expiry", "")]));
                Assert.AreEqual(HttpStatusCode.Redirect, conToken.StatusCode, ruta);
            }
            var (lista, agentes) = await servicio.GetAsync("/owner/agents", cookie: sesion);
            using var ____ = lista;
            var unico = JsonDocument.Parse(agentes).RootElement.EnumerateArray().Single();
            Assert.IsFalse(unico.GetProperty("revoked").GetBoolean(), "Un token de API ni emite ni revoca.");

            using var peticion = new HttpRequestMessage(HttpMethod.Get, "/owner/mcp/win-x64");
            peticion.Headers.TryAddWithoutValidation("Cookie", sesion);
            using var descarga = await servicio.Cliente.SendAsync(peticion);
            Assert.AreEqual(HttpStatusCode.OK, descarga.StatusCode);
            Assert.AreEqual("attachment", descarga.Content.Headers.ContentDisposition?.DispositionType);
            Assert.AreEqual("sbrain-mcp.exe", descarga.Content.Headers.ContentDisposition?.FileName);
            var bytes = await descarga.Content.ReadAsByteArrayAsync();
            CollectionAssert.AreEqual(contenido, bytes);
            var (vista, html) = await servicio.GetAsync("/tokens", cookie: sesion);
            using var __ = vista;
            StringAssert.Contains(html, Convert.ToHexStringLower(SHA256.HashData(bytes)));
            Assert.DoesNotContain(token, html);

            foreach (var ruta in new[] { "/owner/mcp/linux-x64", "/owner/mcp/otra", "/owner/mcp/..%2Fwin-x64" })
            {
                var (ausente, _) = await servicio.GetAsync(ruta, cookie: sesion);
                using var ___ = ausente;
                Assert.AreEqual(HttpStatusCode.NotFound, ausente.StatusCode, ruta);
            }
        }
        finally
        {
            mcp.Delete(recursive: true);
        }
    }

    [TestMethod]
    [Description("SEC-016, SEC-019: la ruta rechaza un nombre repetido o no válido, y un token revocado deja de aceptarse en la API")]
    public async Task Sec019_LaRutaRechazaNombresRepetidosYUnTokenRevocadoDejaDeValer()
    {
        await using var servicio = await ServicioWeb.IniciarAsync();
        var sesion = await CookieDeSesionAsync(servicio);
        async Task<(HttpStatusCode Codigo, JsonElement Cuerpo)> EmitirAsync(string nombre)
        {
            var (respuesta, cuerpo) = await servicio.PostAsync("/owner/agents", sesion, new("name", nombre), new("expiry", ""));
            using var _ = respuesta;
            return (respuesta.StatusCode, JsonDocument.Parse(cuerpo).RootElement);
        }
        var token = (await EmitirAsync("portatil")).Cuerpo.GetProperty("token").GetString()!;
        var repetido = await EmitirAsync("portatil");
        Assert.AreEqual((HttpStatusCode.Conflict, "name-taken"), (repetido.Codigo, repetido.Cuerpo.GetProperty("error").GetString()));
        Assert.AreEqual(HttpStatusCode.BadRequest, (await EmitirAsync("uno\ndos")).Codigo);

        using var antes = await ApiAsync(servicio, token, HttpMethod.Post, "/api/v1/ops/list_vaults", new StringContent("{}", new MediaTypeHeaderValue("application/json")));
        Assert.AreNotEqual(HttpStatusCode.Unauthorized, antes.StatusCode);
        var (revocacion, _) = await servicio.PostAsync("/owner/agents/portatil/revoke", sesion);
        using var __ = revocacion;
        Assert.AreEqual(HttpStatusCode.NoContent, revocacion.StatusCode);
        using var despues = await ApiAsync(servicio, token, HttpMethod.Post, "/api/v1/ops/list_vaults", new StringContent("{}", new MediaTypeHeaderValue("application/json")));
        Assert.AreEqual(HttpStatusCode.Unauthorized, despues.StatusCode);
    }
}
