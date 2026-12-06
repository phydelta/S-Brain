using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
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
        Assert.AreEqual("/", respuesta.Headers.Location?.OriginalString);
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
        Assert.AreEqual("/login?error=credenciales", respuesta.Headers.Location?.OriginalString);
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
        Assert.AreEqual("/", respuesta.Headers.Location?.OriginalString);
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

        public static async Task<ServicioWeb> IniciarAsync()
        {
            var directorio = Directory.CreateTempSubdirectory("sbrain-web-login-");
            var config = Directory.CreateDirectory(Path.Combine(directorio.FullName, "config")).FullName;
            var datos = Directory.CreateDirectory(Path.Combine(directorio.FullName, "data")).FullName;
            var puerto = PuertoLibre();
            File.WriteAllText(Path.Combine(config, "repos.yaml"),
                "version: 1\nrepos:\n  - id: demo\n    provider: github\n    remote: https://example.invalid/demo-vault.git\n    branch: main\n");
            File.WriteAllText(Path.Combine(config, "settings.yaml"),
                $"server:\n  allow_http: true\n  http_port: {puerto}\n");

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
                inicio.Environment["ASPNETCORE_ENVIRONMENT"] = "Production";
                inicio.Environment.Remove("ASPNETCORE_URLS");
                return Process.Start(inicio) ?? throw new InvalidOperationException("No se inició el servicio.");
            }

            // Fija la contraseña como lo hace `sbrain password set`.
            using (var fijar = Crear("password", "set"))
            {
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
            var campos = new List<KeyValuePair<string, string>> { new("password", contrasena) };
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
                _directorio.Delete(recursive: true);
            }
            catch (IOException)
            {
            }
        }
    }
}
