using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Localization;
using SBrain.Service;
using SBrain.Service.Components.Operations;
using SBrain.Service.Components.Pages;

namespace SBrain.Vault.Tests;

/// <summary>Issue #23: renombrar, borrar y retirar desde la web (UI-043, UI-044, UI-048, AC1-03) con bUnit sobre la
/// instalación real en proceso. Cada prueba usa páginas propias.</summary>
[TestClass]
public sealed class WebOperationsTests : BunitContext
{
    private static readonly TimeSpan Espera = TimeSpan.FromSeconds(60);
    private static ReadingWorld s_world = null!;
    private static RunningInstallation s_running = null!;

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

    private void Preparar()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddLocalization(o => o.ResourcesPath = "Resources");
        Services.AddPh4Blazor();
        Services.AddSingleton(s_running.Content);
        Services.AddSingleton(new OperationDesk(s_running.Installation));
        Services.AddSingleton(new ProposalDesk(s_running.Installation, new PageEditing(s_running.Content, s_running.Installation),
            TimeProvider.System));
        Renderer.SetRendererInfo(new RendererInfo("Server", isInteractive: true));
    }

    private IStringLocalizer<OperationsTexts> Textos => Services.GetRequiredService<IStringLocalizer<OperationsTexts>>();

    private static VaultSynchronization Escritor =>
        s_running.Installation.Repositories.Single(r => r.Id == ReadingInstallation.RepositoryId).Writer!;

    private static string? Leer(string ruta)
    {
        var bytes = new VaultGitFiles(Repo, new SourceGit(Repo)).Read(Escritor.Revision, ruta);
        return bytes is null ? null : System.Text.Encoding.UTF8.GetString(bytes);
    }

    private static string Repo => s_running.Installation.Repositories.Single(r => r.Id == ReadingInstallation.RepositoryId).Root;

    private static async Task EscribirAsync(string vault, string slug, string cuerpo)
    {
        var resultado = await s_running.Installation.WriteAsync(ReadingInstallation.RepositoryId, new VaultSyncWrite(Escritor.Revision,
            new(VaultSyncOperation.WritePage, vault, Page: slug), [new($"{vault}/wiki/{slug}.md", System.Text.Encoding.UTF8.GetBytes(
                $"---\ntype: concept\ntitle: {slug}\n---\n\n{cuerpo}\n"))]), CancellationToken.None);
        Assert.AreEqual(VaultSyncWriteOutcome.Confirmed, resultado.Outcome, string.Join("|", resultado.Errors ?? []));
    }

    [TestMethod]
    [Description("AC1-03, UI-043: antes de renombrar enseña cuántas referencias se reescriben en cada vault; al confirmar las reescribe")]
    public async Task Ui043_RenombrarEnseñaElRecuentoPorVaultYReescribeLosEnlaces()
    {
        Preparar();
        await EscribirAsync("personal", "web-vieja", "Texto con [[web-vieja]].");
        await EscribirAsync("personal", "web-enlaza", "Va a [[web-vieja]] y [[web-vieja|otra vez]].");
        await EscribirAsync("vecino", "web-vecina", "Va a [[personal:web-vieja]].");

        var cut = Render<RenameForm>(p => p.Add(c => c.Vault, "personal").Add(c => c.Slug, "web-vieja"));
        bool Desactivado() => cut.Find("[data-sb=operation-accept]").HasAttribute("disabled");
        Assert.IsTrue(Desactivado(), "Sin cambios no hay nada que confirmar.");
        cut.Find("#renombrar-slug").Input("web-enlaza");
        Assert.IsTrue(Desactivado(), "El slug ya existe.");
        cut.Find("#renombrar-slug").Input("Mal Slug");
        Assert.IsTrue(Desactivado(), "El slug no es válido.");
        cut.Find("#renombrar-slug").Input("web-nueva");
        CollectionAssert.AreEqual(new[] { string.Format(Textos["Rename_Count"].Value, "personal", 2), string.Format(Textos["Rename_Count"].Value, "vecino", 1) },
            cut.FindAll("[data-sb=rename-impact] li").Select(item => item.TextContent).ToArray());
        Assert.IsFalse(Desactivado());

        await cut.Find("form").SubmitAsync();
        cut.WaitForAssertion(() => Assert.IsNotNull(Leer("personal/wiki/web-nueva.md")), Espera);

        Assert.IsNull(Leer("personal/wiki/web-vieja.md"));
        StringAssert.Contains(Leer("personal/wiki/web-enlaza.md"), "Va a [[web-nueva]] y [[web-nueva|otra vez]].");
        StringAssert.Contains(Leer("vecino/wiki/web-vecina.md"), "[[personal:web-nueva]]");
        Assert.IsEmpty(cut.FindAll("[data-sb=operation-problem]"));
    }

    [TestMethod]
    [Description("UI-044, VAULT-019: borrar enseña las referencias de todos los vaults, exige el slug y se repite si han cambiado")]
    public async Task Ui044_BorrarExigeElSlugYVuelveAPedirloSiCambianLasReferencias()
    {
        Preparar();
        await EscribirAsync("personal", "web-sobra", "Sobra.");
        await EscribirAsync("vecino", "web-apunta", "Va a [[personal:web-sobra]].");
        var cut = Render<RemoveForm>(p => p.Add(c => c.Vault, "personal").Add(c => c.Operation, VaultWritePolicies.DeletePage)
            .Add(c => c.Target, "web-sobra"));
        string[] Entrantes() => cut.FindAll("[data-sb=incoming-references] a").Select(a => a.GetAttribute("href")!).ToArray();
        CollectionAssert.AreEqual(new[] { ShellRoutes.VaultPage("vecino", "web-apunta") }, Entrantes());
        cut.Find("#confirmar-nombre").Input("web-sobr");
        Assert.IsTrue(cut.Find("[data-sb=operation-accept]").HasAttribute("disabled"));
        await cut.Find("form").SubmitAsync();
        Assert.IsNotNull(Leer("personal/wiki/web-sobra.md"), "Enviar el formulario sin el slug no borra.");

        await EscribirAsync("personal", "web-otra", "También va a [[web-sobra]].");
        cut.Find("#confirmar-nombre").Input("web-sobra");
        await cut.Find("form").SubmitAsync();
        cut.WaitForAssertion(() => cut.Find("[data-sb=operation-problem]"), Espera);
        Assert.IsNotNull(Leer("personal/wiki/web-sobra.md"), "Las referencias que se enseñaron ya no eran esas.");
        Assert.HasCount(2, Entrantes());
        Assert.IsTrue(cut.Find("[data-sb=operation-accept]").HasAttribute("disabled"), "Hay que escribirlo otra vez.");

        cut.Find("#confirmar-nombre").Input("web-sobra");
        await cut.Find("form").SubmitAsync();
        cut.WaitForAssertion(() => Assert.IsNull(Leer("personal/wiki/web-sobra.md")), Espera);
    }

    [TestMethod]
    [Description("UI-048: retirar una fuente admite la cite-key o la ruta, y una imagen la ruta; enseña quién la cita")]
    public async Task Ui048_RetirarEnseñaLasCitasYExigeElNombre()
    {
        Preparar();
        const string Fuente = "raw/notas/guia.md";
        var cut = Render<RemoveForm>(p => p.Add(c => c.Vault, "vecino").Add(c => c.Operation, VaultWritePolicies.RetireSource).Add(c => c.Target, Fuente));
        bool Desactivado(IRenderedComponent<RemoveForm> form) => form.Find("[data-sb=operation-accept]").HasAttribute("disabled");
        cut.Find("#confirmar-nombre").Input(Fuente);
        Assert.IsFalse(Desactivado(cut));
        cut.Find("#confirmar-nombre").Input("guia");
        Assert.IsFalse(Desactivado(cut));
        await cut.Find("form").SubmitAsync();
        cut.WaitForAssertion(() => Assert.IsNull(Leer("vecino/" + Fuente)), Espera);

        await EscribirAsync("personal", "web-plano", "![[plano.svg|Plano]]");
        var imagen = Render<RemoveForm>(p => p.Add(c => c.Vault, "personal").Add(c => c.Operation, VaultWritePolicies.RetireSource)
            .Add(c => c.Target, "raw/assets/plano.svg"));
        CollectionAssert.Contains(imagen.FindAll("[data-sb=incoming-references] a").Select(a => a.GetAttribute("href")).ToArray(),
            ShellRoutes.VaultPage("personal", "web-plano"));
        imagen.Find("#confirmar-nombre").Input("plano.svg");
        Assert.IsTrue(Desactivado(imagen));
        imagen.Find("#confirmar-nombre").Input("raw/assets/plano.svg");
        Assert.IsFalse(Desactivado(imagen));
    }

    [TestMethod]
    [Description("UI-052, PERM-019: la propuesta de borrar enseña el fichero que se borra y las referencias; decidida, sigue viéndose")]
    public async Task Ui052_LaPropuestaDeBorrarEnseñaLasReferenciasYSePuedeAprobar()
    {
        Preparar();
        await EscribirAsync("personal", "web-propuesta", "Texto que se borra.");
        await EscribirAsync("vecino", "web-cita", "Va a [[personal:web-propuesta]].");
        var enviada = await s_running.Installation.SubmitAsync(ReadingInstallation.RepositoryId,
            new(VaultWritePolicies.DeletePage, "personal", Escritor.Revision, "agente-prueba") { Slug = "web-propuesta" },
            null, CancellationToken.None);
        Assert.AreEqual(VaultSyncWriteOutcome.Proposed, enviada.Outcome, string.Join("|", enviada.Errors ?? []));

        var cut = Render<ProposalView>(p => p.Add(c => c.Id, enviada.ProposalId!));
        cut.WaitForAssertion(() => cut.Find("[data-sb=valid]"), Espera);
        Assert.IsNotNull(cut.Find("[data-sb=file-deleted]"));
        Assert.HasCount(1, cut.FindComponents<Phydelta.Ph4Blazor.DiffView>());
        Assert.AreEqual(ShellRoutes.VaultPage("vecino", "web-cita"), cut.Find("[data-sb=incoming-references] a").GetAttribute("href"));

        await cut.InvokeAsync(() => cut.Find("[data-sb=approve]").Click());
        cut.WaitForAssertion(() => cut.Find("[data-sb=decision]"), Espera);
        Assert.IsNull(Leer("personal/wiki/web-propuesta.md"));
        Assert.AreEqual("wiki/web-propuesta.md", cut.Find("[data-sb=proposal-file]").GetAttribute("data-path"));
    }

    [TestMethod]
    [Description("UI-008: los textos existen en los dos idiomas, con los mismos huecos")]
    public void Ui008_LosTextosEstanEnLosDosIdiomas()
    {
        var carpeta = Path.Combine(ReadingWorld.FindRoot(), "src", "SBrain.Service", "Resources");
        static Dictionary<string, string> Claves(string ruta) => System.Xml.Linq.XDocument.Load(ruta).Root!.Elements("data")
            .ToDictionary(item => item.Attribute("name")!.Value, item => item.Element("value")!.Value);
        foreach (var nombre in new[] { "OperationsTexts", "ProposalsTexts", "ConflictsTexts" })
        {
            var (es, en) = (Claves(Path.Combine(carpeta, nombre + ".resx")), Claves(Path.Combine(carpeta, nombre + ".en.resx")));
            CollectionAssert.AreEquivalent(es.Keys.ToArray(), en.Keys.ToArray(), nombre);
            foreach (var (clave, texto) in es)
            {
                Assert.AreEqual(texto.Contains("{0}", StringComparison.Ordinal), en[clave].Contains("{0}", StringComparison.Ordinal), clave);
            }
        }
    }
}
