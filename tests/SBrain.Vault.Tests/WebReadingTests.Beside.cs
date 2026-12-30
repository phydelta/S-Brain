using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Phydelta.Ph4Blazor;
using SBrain.Service;
using SBrain.Service.Components.Pages;
using SBrain.Service.Components.Reading;
using SBrain.Service.Components.Shell;

namespace SBrain.Vault.Tests;

/// <summary>Issue #109: vista previa de los enlaces a páginas (UI-066) y página al lado (UI-067).</summary>
public sealed partial class WebReadingTests
{
    private const string PanelAlLado = "[data-sb=beside]";

    private async Task<IRenderedComponent<IComponent>?> Previsualizar(IRenderedComponent<ReadingLinks> enlaces, string clave) =>
        await enlaces.Instance.PreviewAsync(clave, CancellationToken.None) is { } fragmento ? Render(fragmento) : null;

    private async Task<IRenderedComponent<VaultView>> PaginaAncha(string slug = "inicio")
    {
        Preparar(s_syntheticRunning, new ShellVault("personal", "Personal"), new ShellVault("vecino", "Vecino"));
        var cut = Pagina("personal", slug);
        await cut.FindComponent<BesideSplit>().Instance.SetWide(true);
        return cut;
    }

    [TestMethod]
    [Description("UI-066: un enlace a una página muestra título, tipo y resumen, y el vault solo si es otro")]
    public async Task Ui066_LaVistaPreviaMuestraTituloTipoResumenYVaultSiEsOtro()
    {
        Preparar(s_syntheticRunning);
        var enlaces = Pagina("personal", "inicio").FindComponent<ReadingLinks>();

        foreach (var clave in new[] { "page|Resolved|personal|nota-a|", "/vault/personal/page/nota-a" })
        {
            var propia = (await Previsualizar(enlaces, clave))!;
            Assert.AreEqual("Nota A", propia.Find("strong").TextContent, clave);
            Assert.AreEqual("Resumen de la nota A.", propia.Find("p").TextContent, clave);
            var tipo = propia.Find(".sb-preview-kind").TextContent;
            Assert.IsFalse(string.IsNullOrWhiteSpace(tipo) || tipo.Contains("Reading_") || tipo.Contains("personal"), tipo);
        }
        var ajena = (await Previsualizar(enlaces, "/vault/vecino/page/guia-vecino"))!;
        Assert.AreEqual("Resumen de la guía.", ajena.Find("p").TextContent);
        StringAssert.EndsWith(ajena.Find(".sb-preview-kind").TextContent, " · vecino");

        Assert.IsNull(await Previsualizar(enlaces, "/vault/personal/page/inicio"), "La página abierta no se previsualiza.");
        Assert.IsNull(await Previsualizar(enlaces, "/vault/personal/page/no-existe"));
    }

    [TestMethod]
    [Description("UI-066, UI-018, UI-019: la vista previa tiene controles y, al tocarlas, solo la abren las citas y las referencias rotas")]
    public void Ui066_AlTocarSoloSeAbreEnLasCitasYLasReferenciasRotas()
    {
        Preparar(s_syntheticRunning);
        var cut = Pagina("personal", "inicio");
        var vista = cut.FindComponent<LinkPreview>().Instance;
        Assert.IsTrue(vista.Interactive);
        Assert.AreEqual(Textos["Reading_Preview"].Value, vista.PanelLabel);

        var referencias = cut.FindAll("article [data-sb-preview]");
        Assert.IsNotEmpty(referencias);
        foreach (var referencia in referencias)
        {
            var clave = referencia.GetAttribute("data-sb-preview")!;
            Assert.AreEqual(!clave.StartsWith("page|Resolved|", StringComparison.Ordinal), referencia.Matches(vista.TapSelector!), clave);
        }
        // Los enlaces a páginas de fuera del cuerpo también tienen vista previa.
        Assert.IsNotEmpty(cut.FindAll(vista.Selector).Where(enlace => !enlace.HasAttribute("data-sb-preview")));
    }

    [TestMethod]
    [Description("UI-067: con menos de 900 px no se ofrece ni se abre; al estrecharse, se oculta")]
    public async Task Ui067_SinSitioNoSeOfreceNiSeAbre()
    {
        Preparar(s_syntheticRunning);
        var cut = Pagina("personal", "inicio");
        var division = cut.FindComponent<BesideSplit>().Instance;
        var enlaces = cut.FindComponent<ReadingLinks>();

        Assert.IsEmpty((await Previsualizar(enlaces, "/vault/personal/page/nota-a"))!.FindAll("[data-sb=preview-beside]"));
        await division.OpenBeside("vault/personal/page/nota-a", null);
        Assert.IsEmpty(cut.FindAll(PanelAlLado));

        await division.SetWide(true);
        Assert.IsEmpty(cut.FindAll(PanelAlLado), "Lo que no se pudo abrir no se abre después.");
        await division.OpenBeside("vault/personal/page/nota-a", null);
        Assert.HasCount(1, cut.FindAll(PanelAlLado));
        await division.SetWide(false);
        Assert.IsEmpty(cut.FindAll(PanelAlLado));
    }

    [TestMethod]
    [Description("UI-067: se abre desde la vista previa, solo para leer, y se cierra o se abre en la vista principal")]
    public async Task Ui067_SeAbreDesdeLaVistaPreviaYSeCierra()
    {
        var cut = await PaginaAncha();
        var enlaces = cut.FindComponent<ReadingLinks>();
        var vista = (await Previsualizar(enlaces, "page|Resolved|personal|nota-a|Sección dos"))!;
        var boton = vista.Find("[data-sb=preview-beside]");
        Assert.AreEqual(Textos["Beside_Open"].Value, boton.TextContent.Trim());
        await boton.ClickAsync(new());

        cut.WaitForAssertion(() => Assert.HasCount(1, cut.FindAll(PanelAlLado)));
        var panel = cut.Find(PanelAlLado);
        Assert.AreEqual(string.Format(Textos["Beside_Label"].Value, "Nota A"), panel.GetAttribute("aria-label"));
        Assert.AreEqual("0", panel.GetAttribute("tabindex"), "Se desplaza con el teclado.");
        StringAssert.Contains(panel.QuerySelector("article")!.TextContent, "Texto dos");
        Assert.AreEqual("/vault/personal/page/nota-a", panel.QuerySelector("[data-sb-main]")!.GetAttribute("href"));
        Assert.IsEmpty(panel.QuerySelectorAll("[data-sb=rename], [data-sb=delete], [data-sb=mark-reviewed], a[href^='/editar/personal/nota-a']"));
        Assert.AreEqual("inicio", cut.FindComponent<BesideSplit>().Instance.Slug, "La página principal sigue abierta.");
        // Va a la sección del enlace.
        cut.WaitForAssertion(() => Assert.IsTrue(JSInterop.Invocations.Any(i => i.Identifier == "reveal"
            && Equals(i.Arguments[0], PageRenderer.SectionAnchor("Sección dos")))));

        await cut.Find("[data-sb=beside-close]").ClickAsync(new());
        Assert.IsEmpty(cut.FindAll(PanelAlLado));
    }

    [TestMethod]
    [Description("UI-067: la página abierta no se ofrece al lado, y si pasa a la vista principal el panel se cierra")]
    public async Task Ui067_UnaPaginaNoSeMuestraDosVeces()
    {
        var cut = await PaginaAncha();
        var division = cut.FindComponent<BesideSplit>();
        await division.Instance.OpenBeside("vault/personal/page/inicio", null);
        Assert.IsEmpty(cut.FindAll(PanelAlLado));

        await division.Instance.OpenBeside("vault/vecino/page/guia-vecino", null);
        StringAssert.Contains(cut.Find(PanelAlLado).TextContent, "vecino");
        cut.Render(p => p.Add(c => c.vaultName, "personal").Add(c => c.slug, "nota-a"));
        Assert.HasCount(1, cut.FindAll(PanelAlLado), "Se conserva al cambiar la principal.");
        cut.Render(p => p.Add(c => c.vaultName, "vecino").Add(c => c.slug, "guia-vecino"));
        Assert.IsEmpty(cut.FindAll(PanelAlLado));
    }

    [TestMethod]
    [Description("UI-065, UI-067: la vista de una página dice al marco qué se puede abrir al lado, y lo retira al salir")]
    public async Task Ui067_LaVistaOfreceAlMarcoAbrirAlLadoMientrasEstaAbierta()
    {
        Preparar(s_syntheticRunning);
        var marco = new ShellFrame();
        var division = Render<BesideSplit>(p => p.Add(c => c.Vault, "personal").Add(c => c.Slug, "inicio").AddCascadingValue(marco));
        Assert.IsNull(marco.OfferBeside);
        await division.Instance.SetWide(true);
        Assert.IsTrue(marco.OfferBeside!("personal", "nota-a"));
        Assert.IsFalse(marco.OfferBeside("personal", "inicio"));
        await division.Instance.SetWide(false);
        Assert.IsFalse(marco.OfferBeside!("personal", "nota-a"));
        await DisposeComponentsAsync();
        Assert.IsNull(marco.OfferBeside);
    }

    [TestMethod]
    [Description("UI-067: una página que no existe se avisa en el panel y no ofrece abrirla en la vista principal")]
    public async Task Ui067_UnaPaginaInexistenteSeAvisa()
    {
        var cut = await PaginaAncha();
        await cut.FindComponent<BesideSplit>().Instance.OpenBeside("vault/personal/page/no-existe", null);
        StringAssert.Contains(cut.Find(PanelAlLado).TextContent, Textos["Reading_NotFound"].Value);
        Assert.IsEmpty(cut.FindAll("[data-sb-main]"));
    }
}
