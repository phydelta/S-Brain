using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Phydelta.Ph4Blazor;
using SBrain.Service;
using SBrain.Service.Components.Shell;
using SBrain.Vault;

namespace SBrain.Vault.Tests;

/// <summary>Issue #109: buscador rápido (UI-065).</summary>
public sealed partial class WebShellTests
{
    private IShellSearch _busqueda = new BusquedaSimulada();

    private sealed class BusquedaConResultados(params VaultSearchHit[] resultados) : IShellSearch
    {
        public List<(string Query, string? Vault)> Consultas { get; } = [];

        public ShellSearchOutcome Search(string query, string? vault, int limit)
        {
            Consultas.Add((query, vault));
            return new([.. resultados.Take(limit)]);
        }
    }

    private static CommandPalette<PaletteEntry> Buscador(IRenderedComponent<ShellFrame> marco) =>
        marco.FindComponent<CommandPalette<PaletteEntry>>().Instance;

    private static async Task<PaletteEntry[]> SinTexto(IRenderedComponent<ShellFrame> marco)
    {
        await marco.Find(".sb-quick").ClickAsync(new());
        marco.WaitForAssertion(() => Assert.IsTrue(Buscador(marco).IsVisible));
        marco.WaitForAssertion(() => Assert.IsNotEmpty(Buscador(marco).RecentItems!));
        return [.. Buscador(marco).RecentItems!];
    }

    private static async Task<CommandGroup<PaletteEntry>[]> ConTexto(IRenderedComponent<ShellFrame> marco, string texto) =>
        [.. await marco.InvokeAsync(() => Buscador(marco).Search!(texto, CancellationToken.None))];

    [TestMethod]
    [Description("UI-065: el botón, con nombre accesible, abre el buscador; con menos de 992 px, el suyo está fuera de la caja de búsqueda")]
    public async Task Ui065_ElBotonAbreElBuscador()
    {
        Preparar();
        var marco = MarcoEn("vault/personal");
        var boton = marco.Find(".sb-quick");
        Assert.AreEqual(Textos["Palette_Label"].Value, boton.GetAttribute("aria-label"));
        StringAssert.Contains(boton.GetAttribute("aria-keyshortcuts"), "Control+K");
        StringAssert.Contains(boton.GetAttribute("aria-keyshortcuts"), "Meta+K");
        Assert.IsFalse(Buscador(marco).IsVisible);

        await Assert.ContainsSingle(marco.FindAll(".d-lg-none .sb-quick")).ClickAsync(new());
        marco.WaitForAssertion(() => Assert.IsNotNull(marco.Find(".sb-palette input[role=combobox]")));
    }

    [TestMethod]
    [Description("UI-065: sin texto, tres páginas recientes del vault actual, sin la abierta, y las acciones principales")]
    public async Task Ui065_SinTextoOfreceLasRecientesYLasAccionesPrincipales()
    {
        _navegacion.Arbol = ArbolDePrueba();
        _cookie.Poner(new("trabajo", "dns"), new("personal", "vlan"), new("personal", "dns"), new("personal", "notas"));
        Preparar();
        var entradas = await SinTexto(MarcoEn("vault/personal/page/inicio"));

        CollectionAssert.AreEqual(new[] { "VLAN", "DNS", "Notas" }, entradas.Where(e => e.Page is not null).Select(e => e.Text).ToArray());
        CollectionAssert.AreEqual(new[]
        {
            "/vault/personal/page/vlan", "/vault/personal/page/dns", "/vault/personal/page/notas",
            null, "/editar/personal/inicio", "/vault/personal", "/vault/personal/indice", "/fuentes?vault=personal",
            "/vault/personal/sin-revisar", "/vault/personal/reglas", "/vault/personal/grafo", "/vault/personal/cronologia",
            "/propuestas?vault=personal"
        }, entradas.Select(e => e.Href).ToArray());
        Assert.AreEqual(PaletteAction.NewPage, entradas[3].Action);
    }

    [TestMethod]
    [DataRow("")]
    [DataRow("vault/caido")]
    [Description("UI-065, REPO-013: sin un vault disponible no ofrece sus vistas ni editar, y dice de qué vault es cada página")]
    public async Task Ui065_SinVaultDisponibleOfreceLosVaultsYLasVistasComunes(string ruta)
    {
        _navegacion.Arbol = ArbolDePrueba();
        _cookie.Poner(new RecentPage("personal", "dns"));
        Preparar();
        var entradas = await SinTexto(MarcoEn(ruta));

        CollectionAssert.AreEqual(new[]
        {
            "/vault/personal/page/dns", null, ShellRoutes.Home, "/vault/personal", "/vault/trabajo", "/fuentes", "/sincronizacion", "/propuestas"
        }, entradas.Select(e => e.Href).ToArray());
        StringAssert.StartsWith(entradas[0].Detail, "personal");
    }

    [TestMethod]
    [Description("UI-065, SRCH-015, UI-026: con texto, los resultados de la búsqueda en el vault actual, las acciones que coinciden y la búsqueda completa")]
    public async Task Ui065_ConTextoOfreceResultadosAccionesYLaBusquedaCompleta()
    {
        var busqueda = new BusquedaConResultados(
            new("personal", "wiki/crono.md", "crono", "Mi crono", null, null, ""), new("personal", "wiki/sin.md", "sin-titulo", null, null, null, ""));
        _busqueda = busqueda;
        Preparar();
        var marco = MarcoEn("vault/personal");
        // Sin acento y en minúsculas también encuentra «Cronología».
        var grupos = await ConTexto(marco, " cronologia ");

        Assert.AreEqual(("cronologia", "personal"), Assert.ContainsSingle(busqueda.Consultas));
        CollectionAssert.AreEqual(new[] { Textos["Palette_Group_Pages"].Value, Textos["Palette_Group_Go"].Value, Textos["Nav_Search"].Value },
            grupos.Select(g => g.Title).ToArray());
        CollectionAssert.AreEqual(new[] { "Mi crono", "sin-titulo" }, grupos[0].Items.Select(e => e.Text).ToArray());
        Assert.AreEqual("/vault/personal/page/crono", grupos[0].Items[0].Href);
        Assert.AreEqual("/vault/personal/cronologia", Assert.ContainsSingle(grupos[1].Items).Href);
        Assert.AreEqual(ShellRoutes.SearchFor("cronologia", "personal"), Assert.ContainsSingle(grupos[2].Items).Href);
    }

    [TestMethod]
    [Description("UI-065: sin coincidencias queda el paso a la vista de búsqueda, sin grupos vacíos")]
    public async Task Ui065_SinCoincidenciasQuedaLaBusquedaCompleta()
    {
        Preparar();
        var grupos = await ConTexto(MarcoEn(""), "zzzz");
        Assert.AreEqual(ShellRoutes.SearchFor("zzzz", null), Assert.ContainsSingle(Assert.ContainsSingle(grupos).Items).Href);
    }

    [TestMethod]
    [Description("UI-065, UI-067: «Al lado» solo sale en las páginas, y solo si la vista lo ofrece")]
    public async Task Ui065_SoloOfreceAbrirAlLadoSiLaVistaLoOfrece()
    {
        _navegacion.Arbol = ArbolDePrueba();
        _cookie.Poner(new("personal", "vlan"), new("personal", "dns"));
        Preparar();
        var marco = MarcoEn("vault/personal/page/inicio");
        await SinTexto(marco);
        Assert.IsEmpty(marco.FindAll("[data-sb-beside]"));

        marco.Instance.OfferBeside = (vault, slug) => (vault, slug) == ("personal", "dns");
        marco.Render();
        StringAssert.Contains(Assert.ContainsSingle(marco.FindAll("[data-sb-beside]")).Closest("[role=option]")!.TextContent, "DNS");
    }
}
