using System.Diagnostics;
using System.Security.Claims;
using System.Security.Cryptography;
using AngleSharp.Dom;
using Bunit;
using Bunit.TestDoubles;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Localization;
using Phydelta.Ph4Blazor;
using SBrain.Mcp;
using SBrain.Service;
using SBrain.Service.Components.Pages;

namespace SBrain.Vault.Tests;

/// <summary>Issue #90: tokens de API y descarga del proceso MCP desde la web (SEC-016 a SEC-019, DEP-033, DEP-035).</summary>
[TestClass]
public sealed class WebTokensTests : BunitContext
{
    private static readonly TimeSpan Espera = TimeSpan.FromSeconds(30);
    private static ReadingWorld s_world = null!;
    private static RunningInstallation s_running = null!;
    private readonly BunitAuthorizationContext _sesion;
    private readonly DirectoryInfo _mcp = Directory.CreateTempSubdirectory("sbrain-mcp-");

    [ClassInitialize]
    public static async Task Prepare(Microsoft.VisualStudio.TestTools.UnitTesting.TestContext _)
    {
        s_world = ReadingWorld.CreateSynthetic();
        s_running = await RunningInstallation.StartAsync(s_world);
    }

    [ClassCleanup]
    public static async Task Clean()
    {
        await s_running.DisposeAsync();
        s_world.Dispose();
    }

    [TestCleanup]
    public void BorrarEjecutables() => _mcp.Delete(recursive: true);

    public WebTokensTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddLocalization(o => o.ResourcesPath = "Resources");
        Services.AddPh4Blazor();
        Services.AddSingleton(new AgentDesk(s_running.State, s_running.Installation, TimeProvider.System));
        Services.AddSingleton(new McpDownloads(_mcp.FullName));
        _sesion = this.AddAuthorization().SetAuthorized("owner");
        _sesion.SetClaims(new Claim("sbrain_epoch", s_running.State.PasswordEpoch().ToString()));
        Renderer.SetRendererInfo(new RendererInfo("Server", isInteractive: true));
    }

    private IStringLocalizer<AgentsTexts> Textos => Services.GetRequiredService<IStringLocalizer<AgentsTexts>>();

    /// <summary>La vista, ya con las descargas: su SHA-256 se calcula aparte y repinta al terminar.</summary>
    private IRenderedComponent<TokensPage> Abrir()
    {
        var cut = Render<TokensPage>();
        cut.WaitForElement("[data-sb=downloads], [data-sb=downloads-empty]", Espera);
        return cut;
    }

    private static async Task EmitirAsync(IRenderedComponent<TokensPage> cut, string nombre, string caducidad = "90")
    {
        await cut.Find("#nombre-token").ChangeAsync(new() { Value = nombre });
        await cut.Find("#caducidad").ChangeAsync(new() { Value = caducidad });
        await cut.Find("form").SubmitAsync();
    }

    private static IElement Fila(IRenderedComponent<TokensPage> cut, string nombre) =>
        cut.FindAll("[data-sb=tokens] tbody tr").Single(tr => tr.QuerySelector("th")!.TextContent == nombre);

    [TestMethod]
    [Description("SEC-017, SEC-019, DEP-035: el token emitido se ve una sola vez, con los pasos y la orden de registro; la lista enseña sus fechas y no su valor")]
    public async Task Sec017_ElTokenEmitidoSeVeUnaSolaVezConLosPasosYLaListaNoLoEnseña()
    {
        var cut = Abrir();
        await EmitirAsync(cut, "emitido", "30");

        var token = cut.Find("[data-sb=token-value]").TextContent;
        StringAssert.StartsWith(token, "sbk_");
        Assert.AreEqual("emitido", s_running.State.AuthenticateAgent(token, DateTimeOffset.UtcNow));
        Assert.AreEqual("claude mcp add --scope user s-brain -- \"$env:LOCALAPPDATA\\Programs\\S-Brain\\sbrain-mcp.exe\"",
            cut.Find("[data-sb=register]").TextContent);
        Assert.DoesNotContain(token, cut.Find("[data-sb=setup]").TextContent, "El token no va en ninguna orden.");
        cut.Find("#plataforma").Change("linux-x64");
        Assert.AreEqual("claude mcp add --scope user s-brain -- \"$HOME/.local/bin/sbrain-mcp\"", cut.Find("[data-sb=register]").TextContent);

        var estado = s_running.State.ListAgents().Single(agente => agente.Name == "emitido");
        Assert.AreEqual(30 * 86400L, estado.ExpiresAt - estado.IssuedAt);
        var otra = Abrir();
        Assert.DoesNotContain(token, otra.Markup);
        Assert.IsEmpty(otra.FindAll("[data-sb=token-issued]"));
        var fila = Fila(otra, "emitido").TextContent;
        StringAssert.Contains(fila, SourceRows.Date(DateTimeOffset.FromUnixTimeSeconds(estado.IssuedAt)));
        StringAssert.Contains(fila, SourceRows.Date(DateTimeOffset.FromUnixTimeSeconds(estado.ExpiresAt!.Value)));
    }

    [TestMethod]
    [Description("SEC-019: un token sin caducidad no caduca, y uno caducado se señala")]
    public async Task Sec019_SinCaducidadYCaducadoSeDistinguen()
    {
        var cut = Abrir();
        await EmitirAsync(cut, "eterno", "0");
        Assert.IsNull(s_running.State.ListAgents().Single(agente => agente.Name == "eterno").ExpiresAt);
        s_running.State.IssueAgent("viejo", 30, DateTimeOffset.UtcNow.AddDays(-31));

        var otra = Abrir();
        StringAssert.Contains(Fila(otra, "eterno").TextContent, Textos["State_Active"].Value);
        StringAssert.Contains(Fila(otra, "viejo").TextContent, Textos["State_Expired"].Value);
    }

    [TestMethod]
    [Description("SEC-019: revocar pide confirmación y el token deja de aceptarse de inmediato")]
    public async Task Sec019_RevocarTieneEfectoInmediato()
    {
        var token = s_running.State.IssueAgent("a-revocar", null, DateTimeOffset.UtcNow)!;
        var dialogos = Render<ModalHost>();
        var cut = Abrir();

        var revocando = Fila(cut, "a-revocar").QuerySelector("[data-sb=revoke-token]")!.ClickAsync(new());
        dialogos.WaitForAssertion(() => StringAssert.Contains(dialogos.Markup, Textos["Revoke_Message"].Value), Espera);
        Assert.IsNotNull(s_running.State.AuthenticateAgent(token, DateTimeOffset.UtcNow), "Sin confirmar no se revoca.");
        dialogos.FindAll("button").Last(boton => boton.TextContent.Trim() == Textos["Revoke"].Value).Click();
        await revocando;

        Assert.IsNull(s_running.State.AuthenticateAgent(token, DateTimeOffset.UtcNow));
        cut.WaitForAssertion(() => StringAssert.Contains(Fila(cut, "a-revocar").TextContent, Textos["State_Revoked"].Value), Espera);
        Assert.IsNull(Fila(cut, "a-revocar").QuerySelector("[data-sb=revoke-token]"));
    }

    [TestMethod]
    [Description("SEC-016: un nombre repetido, también el de un token revocado, o no válido da un error comprensible y no emite nada")]
    public async Task Sec016_UnNombreRepetidoONoValidoDaUnErrorComprensible()
    {
        s_running.State.IssueAgent("repetido", null, DateTimeOffset.UtcNow);
        s_running.State.RevokeAgent("repetido");
        var antes = s_running.State.ListAgents().Count;
        var cut = Abrir();
        await EmitirAsync(cut, "repetido");
        Assert.AreEqual(Textos["Problem_NameTaken"].Value, cut.Find("[data-sb=token-problem]").TextContent.Trim());
        foreach (var nombre in new[] { "", "-guion", "con/barra", "autor <a@b.invalid>", "salto\nS-Brain-Actor: owner", new string('a', 65) })
        {
            await EmitirAsync(cut, nombre);
            Assert.AreEqual(Textos["Problem_Invalid"].Value, cut.Find("[data-sb=token-problem]").TextContent.Trim(), nombre);
        }
        Assert.IsEmpty(cut.FindAll("[data-sb=token-issued]"));
        Assert.HasCount(antes, s_running.State.ListAgents());

        await EmitirAsync(cut, "Portátil de casa_2");
        Assert.IsEmpty(cut.FindAll("[data-sb=token-problem]"));
    }

    [TestMethod]
    [Description("DEP-033: solo se ofrecen los ejecutables que hay, con el SHA-256 de su fichero; sin ninguno, se explica")]
    public void Dep033_SeOfrecenLosEjecutablesConSuSha256()
    {
        Assert.IsNotEmpty(Abrir().FindAll("[data-sb=downloads-empty]"));
        byte[] contenido = [1, 2, 3];
        var carpeta = _mcp.CreateSubdirectory("osx-arm64").FullName;
        File.WriteAllBytes(Path.Combine(carpeta, "sbrain-mcp"), contenido);
        var descargas = new McpDownloads(_mcp.FullName).ListAsync().GetAwaiter().GetResult();
        var unica = descargas.Single();
        Assert.AreEqual(("osx-arm64", 3L, Convert.ToHexStringLower(SHA256.HashData(contenido))),
            (unica.Platform.Rid, unica.Size, unica.Sha256));
        Assert.IsEmpty(new McpDownloads(null).ListAsync().GetAwaiter().GetResult());
    }

    [TestMethod]
    [Description("DEP-034, SEC-003: mcp.yaml lleva la dirección de la web y allow_http solo con HTTP; existe un ejecutable por plataforma de NFR-044")]
    public void Dep034_LasOrdenesUsanLaDireccionDelServicio()
    {
        Assert.HasCount(6, McpDownloads.Platforms);
        foreach (var plataforma in McpDownloads.Platforms)
        {
            var seguro = McpSetup.For(plataforma, "https://sbrain.example:8443/");
            StringAssert.Contains(seguro.Config, "https://sbrain.example:8443");
            Assert.DoesNotContain("8443/", seguro.Config);
            Assert.DoesNotContain("allow_http", seguro.Config);
            StringAssert.Contains(McpSetup.For(plataforma, "http://sbrain.example:8080/").Config, "allow_http: true");
            Assert.AreEqual(plataforma.MacOS, seguro.Install.Contains("com.apple.quarantine"));
        }
    }

    [TestMethod]
    [Description("DEP-034, DEP-035: la orden que crea mcp.yaml, ejecutada en este sistema, da una configuración que el proceso MCP acepta, y no sustituye la que ya hay")]
    public void Dep034_LaOrdenDeConfiguracionCreaUnFicheroQueElProcesoMcpAcepta()
    {
        var windows = OperatingSystem.IsWindows();
        var plataforma = McpDownloads.Platforms.First(item => item.Rid == (windows ? "win-x64" : "linux-x64"));
        var fichero = Path.Combine(_mcp.CreateSubdirectory(windows ? "S-Brain" : "s-brain").FullName, "mcp.yaml");
        void Ejecutar(string url)
        {
            var inicio = new ProcessStartInfo(windows ? "powershell" : "bash") { RedirectStandardOutput = true, RedirectStandardError = true };
            foreach (var argumento in windows ? new[] { "-NoProfile", "-EncodedCommand",
                         Convert.ToBase64String(System.Text.Encoding.Unicode.GetBytes(McpSetup.For(plataforma, url).Config)) }
                         : ["-c", McpSetup.For(plataforma, url).Config])
            {
                inicio.ArgumentList.Add(argumento);
            }
            inicio.Environment["APPDATA"] = inicio.Environment["XDG_CONFIG_HOME"] = _mcp.FullName;
            using var proceso = Process.Start(inicio)!;
            _ = proceso.StandardError.ReadToEndAsync();
            _ = proceso.StandardOutput.ReadToEndAsync();
            Assert.IsTrue(proceso.WaitForExit(Espera));
        }
        Ejecutar("http://sbrain.example:8080/");
        Ejecutar("https://otro.example/");

        var errores = new List<string>();
        var opciones = AdapterOptions.Load(fichero, _ => "sbk_prueba", errores);
        Assert.IsNotNull(opciones, string.Join('|', errores));
        Assert.AreEqual((new Uri("http://sbrain.example:8080"), true), (opciones.ServiceUrl, opciones.AllowHttp));
    }

    [TestMethod]
    [Description("SEC-008, SEC-011: una pestaña abierta antes de cambiar la contraseña no emite ni revoca; lleva a iniciar sesión")]
    public async Task Sec011_UnaSesionInvalidadaNoEmiteTokens()
    {
        var cut = Abrir();
        _sesion.SetClaims(new Claim("sbrain_epoch", (s_running.State.PasswordEpoch() - 1).ToString()));
        var antes = s_running.State.ListAgents().Count;
        await EmitirAsync(cut, "pestana-antigua");
        Assert.HasCount(antes, s_running.State.ListAgents());
        StringAssert.EndsWith(Services.GetRequiredService<NavigationManager>().Uri, "/login");
    }
}
