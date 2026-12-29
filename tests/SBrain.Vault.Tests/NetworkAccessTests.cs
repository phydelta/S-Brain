using System.Net;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;
using SBrain.Service;

namespace SBrain.Vault.Tests;

/// <summary>Issue #91: redes permitidas (SEC-001) y proxies de confianza (DEP-032).</summary>
[TestClass]
public sealed class NetworkAccessTests
{
    [TestMethod]
    [DataRow("127.0.0.1", true)]
    [DataRow("::1", true)]
    [DataRow("10.255.255.255", true)]
    [DataRow("172.16.0.1", true)]
    [DataRow("172.31.255.255", true)]
    [DataRow("192.168.1.20", true)]
    [DataRow("169.254.10.1", true)]
    [DataRow("100.64.0.1", true)]
    [DataRow("100.127.255.255", true)]
    [DataRow("fd12:3456::1", true)]
    [DataRow("fe80::1%7", true)]
    [DataRow("::ffff:192.168.1.20", true)]
    [DataRow("8.8.8.8", false)]
    [DataRow("::ffff:8.8.8.8", false)]
    [DataRow("172.32.0.1", false)]
    [DataRow("100.128.0.1", false)]
    [DataRow("192.169.0.1", false)]
    [DataRow("2001:db8::1", false)]
    public async Task SinConfiguracion_RigenLasRedesPorDefecto(string origen, bool admitida) =>
        Assert.AreEqual(admitida, (await PedirAsync(Cargar(""), origen)).Admitida);

    [TestMethod]
    [DataRow("192.168.1.20", true)]
    [DataRow("203.0.113.7", true)]
    [DataRow("fd00:1234::9", true)]
    [DataRow("203.0.113.8", false)]
    [DataRow("10.0.0.1", false)]
    [DataRow("172.20.9.9", true)]
    [DataRow("172.21.0.1", false)]
    [DataRow("127.0.0.1", false)]
    public async Task ConConfiguracion_LaListaSustituyeALaDePorDefecto(string origen, bool admitida) =>
        Assert.AreEqual(admitida, (await PedirAsync(
            Cargar("  allowed: [192.168.1.0/24, 203.0.113.7, 172.20.0.1/16, \"fd00:1234::/64\"]\n"), origen)).Admitida);

    [TestMethod]
    [DataRow("10.0.0.5", "8.8.8.8", "10.0.0.5", DisplayName = "la conexión no es de un proxy: se ignora")]
    [DataRow("10.0.0.2", null, "10.0.0.2", DisplayName = "proxy sin cabecera")]
    [DataRow("10.0.0.2", "192.168.1.9", "192.168.1.9", DisplayName = "un cliente")]
    [DataRow("::ffff:10.0.0.2", "192.168.1.9", "192.168.1.9", DisplayName = "proxy IPv4 representado como IPv6")]
    [DataRow("10.0.0.2", "192.168.1.9, 8.8.8.8", null, DisplayName = "el cliente falsifica el principio")]
    [DataRow("10.0.0.2", "8.8.8.8, 192.168.1.9, 10.0.0.3", "192.168.1.9", DisplayName = "dos proxies de confianza")]
    [DataRow("10.0.0.2", "192.168.1.9:51000", "192.168.1.9", DisplayName = "con puerto")]
    [DataRow("10.0.0.2", "[fd00::9]:51000", "fd00::9", DisplayName = "IPv6 con puerto")]
    [DataRow("10.0.0.2", "192.168.1.9, desconocido", null, DisplayName = "dirección ilegible")]
    [DataRow("10.0.0.2", "", null, DisplayName = "cabecera vacía")]
    [DataRow("10.0.0.2", "192.168.1.9|8.8.8.8", null, DisplayName = "dos cabeceras")]
    public async Task OrigenTrasUnProxy(string conexion, string? cabecera, string? origen)
    {
        var (admitida, direccion) = await PedirAsync(Cargar("  trusted_proxies: [10.0.0.2/31]\n"), conexion, cabecera);
        Assert.AreEqual(origen is not null, admitida);
        if (origen is not null)
        {
            Assert.AreEqual(origen, direccion);
        }
    }

    [TestMethod]
    [DataRow("127.0.0.1", "/api/v1/status", null, true)]
    [DataRow("::1", "/api/v1/status", null, true)]
    [DataRow("127.0.0.1", "/api/v1/status", "127.0.0.1", false)]
    [DataRow("127.0.0.1", "/api/v1/status/otra", null, false)]
    [DataRow("127.0.0.1", "/login", null, false)]
    [DataRow("10.0.0.1", "/api/v1/status", null, false)]
    public async Task ComprobacionDeSalud_FuncionaAunqueLoopbackNoEstePermitido(string origen, string ruta, string? cabecera, bool admitida) =>
        Assert.AreEqual(admitida, (await PedirAsync(Cargar("  allowed: [192.168.1.0/24]\n"), origen, cabecera, ruta)).Admitida);

    [TestMethod]
    [DataRow("allowed: [10.0.0.0/8, casa]", "network.allowed[1]")]
    [DataRow("allowed: [10.0.0.0/33]", "network.allowed[0]")]
    [DataRow("allowed: [\"10\"]", "network.allowed[0]")]
    [DataRow("allowed: [10.1/16]", "network.allowed[0]")]
    [DataRow("allowed: [010.0.0.0/8]", "network.allowed[0]")]
    [DataRow("allowed: [\"::ffff:10.0.0.0/104\"]", "network.allowed[0]")]
    [DataRow("allowed: [{a: b}]", "network.allowed[0]")]
    [DataRow("allowed: []", "network.allowed")]
    [DataRow("allowed: 10.0.0.0/8", "network.allowed")]
    [DataRow("trusted_proxies: [proxy.local]", "network.trusted_proxies[0]")]
    [DataRow("trusted_proxies: 10.0.0.1", "network.trusted_proxies")]
    public void ValorNoValido_ImpideArrancarEIndicaElCampo(string ajuste, string campo)
    {
        var error = Assert.Throws<InvalidDataException>(() => Cargar($"  {ajuste}\n"));
        StringAssert.StartsWith(error.Message, campo + ": ");
    }

    private static InstallationOptions Cargar(string red)
    {
        var carpeta = Directory.CreateTempSubdirectory("sbrain-red-");
        try
        {
            var repos = Path.Combine(carpeta.FullName, "repos.yaml");
            var ajustes = Path.Combine(carpeta.FullName, "settings.yaml");
            File.WriteAllText(repos, "version: 1\nrepos:\n  - id: alfa\n    remote: https://github.com/owner/alfa.git\n    provider: github\n");
            File.WriteAllText(ajustes, red.Length == 0 ? "server:\n  allow_http: false\n" : "network:\n" + red);
            return InstallationOptions.Load(repos, ajustes, carpeta.FullName);
        }
        finally
        {
            carpeta.Delete(recursive: true);
        }
    }

    private static async Task<(bool Admitida, string? Direccion)> PedirAsync(InstallationOptions opciones, string conexion,
        string? cabecera = null, string ruta = "/login")
    {
        var contexto = new DefaultHttpContext();
        contexto.Request.Method = "GET";
        contexto.Request.Path = ruta;
        contexto.Connection.RemoteIpAddress = IPAddress.Parse(conexion);
        if (cabecera is not null)
        {
            contexto.Request.Headers["X-Forwarded-For"] = cabecera.Split('|');
        }
        var admitida = false;
        await opciones.Network.InvokeAsync(contexto, _ =>
        {
            admitida = true;
            return Task.CompletedTask;
        }, NullLogger.Instance);
        Assert.AreEqual(admitida ? 200 : 403, contexto.Response.StatusCode);
        return (admitida, contexto.Connection.RemoteIpAddress?.ToString());
    }
}
