using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;

namespace SBrain.Vault.Tests;

/// <summary>Issue #22: ficheros propuestos (UI-052) contra el servicio real, con las garantías de SEC-039.</summary>
public sealed partial class WebLoginTests
{
    [TestMethod]
    [Description("Issue #22, UI-052, SEC-039: un fichero propuesto solo se sirve al propietario, como adjunto y con CSP sandbox")]
    public async Task Sec039_ElFicheroPropuestoSoloSeSirveAlPropietarioYComoAdjuntoAislado()
    {
        using var mundo = ReadingWorld.CreateSynthetic();
        mundo.Fixture.Write("personal/vault.yaml", "version: 1\nlanguage: es\npolicy:\n  operations:\n    register_source: propose\n");
        mundo.Commit();
        await using var servicio = await ServicioWeb.IniciarAsync(mundo: mundo);
        var sesion = await CookieDeSesionAsync(servicio);
        await EsperarFuenteAsync(servicio, sesion, "personal", "manual");
        var (emision, cuerpo) = await servicio.PostAsync("/owner/agents", sesion, new("name", "agente-propuestas"), new("expiry", ""));
        using var _ = emision;
        Assert.AreEqual(HttpStatusCode.OK, emision.StatusCode, cuerpo);
        var token = JsonDocument.Parse(cuerpo).RootElement.GetProperty("token").GetString()!;
        var contenido = Encoding.UTF8.GetBytes(FuenteSvg);
        using var subida = await ApiAsync(servicio, token, HttpMethod.Post, "/api/v1/uploads",
            new ByteArrayContent(contenido) { Headers = { ContentType = new("application/octet-stream") } });
        var idSubida = (await subida.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("upload_id").GetString();
        using var registro = await ApiAsync(servicio, token, HttpMethod.Post, "/api/v1/ops/register_source",
            JsonContent.Create(new { vault = "personal", original_name = "propuesto.svg", upload_id = idSubida }));
        var respuestaRegistro = await registro.Content.ReadAsStringAsync();
        Assert.AreEqual(HttpStatusCode.OK, registro.StatusCode, respuestaRegistro);
        var id = JsonDocument.Parse(respuestaRegistro).RootElement.GetProperty("proposal").GetString()!;

        async Task<HttpResponseMessage> PedirAsync(string ruta, string? cookie, string? bearer = null)
        {
            using var solicitud = new HttpRequestMessage(HttpMethod.Get, ruta);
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

        var fichero = $"/owner/proposals/{id}/files/0";
        using (var descarga = await PedirAsync(fichero, sesion))
        {
            AfirmarDescargaSegura(descarga, "propuesto.svg", "propuesta");
            CollectionAssert.AreEqual(contenido, await descarga.Content.ReadAsByteArrayAsync());
        }
        foreach (var (cookie, bearer) in new (string?, string?)[] { (null, null), ("sbrain-owner=falsa", null), (null, token) })
        {
            using var negada = await PedirAsync(fichero, cookie, bearer);
            Assert.IsTrue(negada.StatusCode is HttpStatusCode.Redirect or HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden,
                $"Código inesperado: {(int)negada.StatusCode}.");
            Assert.DoesNotContain("<svg", await negada.Content.ReadAsStringAsync());
        }
        foreach (var ruta in new[] { $"/owner/proposals/{id}/files/1", $"/owner/proposals/{id}/files/-1", "/owner/proposals/no-existe/files/0" })
        {
            using var ausente = await PedirAsync(ruta, sesion);
            Assert.AreEqual(HttpStatusCode.NotFound, ausente.StatusCode, ruta);
        }
    }
}
