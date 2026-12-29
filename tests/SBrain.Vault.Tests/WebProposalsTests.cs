using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Localization;
using Phydelta.Ph4Blazor;
using SBrain.Service;
using SBrain.Service.Components.Pages;

namespace SBrain.Vault.Tests;

/// <summary>Issue #22: lista y detalle de propuestas (UI-051, UI-052) con bUnit sobre la instalación real en proceso.</summary>
[TestClass]
public sealed class WebProposalsTests : BunitContext
{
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
        Services.AddSingleton(new ProposalDesk(s_running.Installation, new PageEditing(s_running.Content, s_running.Installation),
            TimeProvider.System));
        Renderer.SetRendererInfo(new RendererInfo("Server", isInteractive: true));
    }

    private IStringLocalizer<ProposalsTexts> Textos => Services.GetRequiredService<IStringLocalizer<ProposalsTexts>>();

    private static VaultSynchronization Escritor =>
        s_running.Installation.Repositories.Single(r => r.Id == ReadingInstallation.RepositoryId).Writer!;

    private static string Pagina(string titulo, string cuerpo) =>
        $"---\ntype: concept\ntitle: {titulo}\nsources: [manual]\n---\n\n# {titulo}\n\n{cuerpo} [@manual]\n";

    private static async Task<string> ProponerAsync(string titulo, string cuerpo = "Texto propuesto.")
    {
        var resultado = await s_running.Installation.SubmitAsync(ReadingInstallation.RepositoryId,
            new(VaultWritePolicies.WritePage, "personal", Escritor.Revision, "agente-prueba")
            {
                Content = Pagina(titulo, cuerpo), Propose = true
            }, null, CancellationToken.None);
        Assert.AreEqual(VaultSyncWriteOutcome.Proposed, resultado.Outcome, string.Join("|", resultado.Errors ?? []));
        return resultado.ProposalId!;
    }

    private static VaultProposal Propuesta(string id) => s_running.Installation.Proposals.Find(id)!;

    private IRenderedComponent<ProposalView> Vista(string id)
    {
        var cut = Render<ProposalView>(p => p.Add(c => c.Id, id));
        cut.WaitForAssertion(() => Assert.IsEmpty(cut.FindAll("[data-sb=proposal-loading]")), TimeSpan.FromSeconds(30));
        return cut;
    }

    [TestMethod]
    [Description("UI-051: por defecto las abiertas, de la más antigua a la más reciente; el interruptor añade las decididas")]
    public async Task Ui051_LaListaOrdenaPorAntiguedadYSeparaLasDecididas()
    {
        Preparar();
        var primera = await ProponerAsync("Lista primera");
        var segunda = await ProponerAsync("Lista segunda");
        var decidida = await ProponerAsync("Lista decidida");
        Assert.IsTrue(await s_running.Installation.RejectAsync(Propuesta(decidida), null, CancellationToken.None));

        var cut = Render<ProposalsPage>();
        cut.WaitForAssertion(() => cut.Find("[data-sb=proposals]"), TimeSpan.FromSeconds(30));

        string[] Enlaces() => cut.FindAll("[data-sb=proposals] a").Select(a => a.GetAttribute("href")!).ToArray();
        var enlaces = Enlaces();
        Assert.IsTrue(Array.IndexOf(enlaces, ShellRoutes.Proposal(primera)) >= 0);
        Assert.IsTrue(Array.IndexOf(enlaces, ShellRoutes.Proposal(primera)) < Array.IndexOf(enlaces, ShellRoutes.Proposal(segunda)));
        CollectionAssert.DoesNotContain(enlaces, ShellRoutes.Proposal(decidida));
        StringAssert.Contains(cut.Find("[data-sb=proposals]").TextContent, "personal");

        cut.Find("[data-sb=show-decided] input, input[data-sb=show-decided]").Change(true);
        cut.WaitForAssertion(() => CollectionAssert.Contains(Enlaces(), ShellRoutes.Proposal(decidida)), TimeSpan.FromSeconds(30));
    }

    [TestMethod]
    [Description("UI-060: con ?vault= la lista se limita a ese vault y sus enlaces lo conservan; sin él, todas")]
    public async Task Ui060_LaListaSeFiltraPorElVaultDeLaDireccion()
    {
        Preparar();
        var propia = await ProponerAsync("Filtro por vault");
        var navegacion = Services.GetRequiredService<NavigationManager>();

        string[] Enlaces(string ruta)
        {
            navegacion.NavigateTo(ruta);
            var cut = Render<ProposalsPage>();
            cut.WaitForAssertion(() => Assert.IsEmpty(cut.FindAll("[data-sb=proposals-loading]")), TimeSpan.FromSeconds(30));
            return cut.FindAll("[data-sb=proposals] a").Select(a => a.GetAttribute("href")!).ToArray();
        }

        CollectionAssert.Contains(Enlaces("propuestas"), ShellRoutes.Proposal(propia));
        CollectionAssert.Contains(Enlaces("propuestas?vault=personal"), ShellRoutes.In(ShellRoutes.Proposal(propia), "personal"));
        Assert.IsEmpty(Enlaces("propuestas?vault=vecino"));
    }

    [TestMethod]
    [Description("UI-052, PERM-019: el detalle enseña qué cambia, por qué, que es válida y la página renderizada; aprobarla la confirma")]
    public async Task Ui052_ElDetalleMuestraElCambioYLoAprueba()
    {
        Preparar();
        var id = await ProponerAsync("Detalle aprobado", "Texto **destacado**.");

        var cut = Vista(id);

        StringAssert.Contains(cut.Find("[data-sb=proposal-meta]").TextContent, Textos["Reason_Requested"].Value);
        StringAssert.Contains(cut.Find("[data-sb=proposal-meta]").TextContent, "agente-prueba");
        Assert.IsNotNull(cut.Find("[data-sb=valid]"));
        Assert.HasCount(1, cut.FindComponents<DiffView>());
        cut.Find("[data-sb=toggle-preview]").Click();
        Assert.AreEqual("destacado", cut.Find("[data-sb=proposal-preview] strong").TextContent);

        await cut.InvokeAsync(() => cut.Find("[data-sb=approve]").Click());
        cut.WaitForAssertion(() => cut.Find("[data-sb=decision]"), TimeSpan.FromSeconds(60));

        Assert.AreEqual(VaultProposalState.Approved, Propuesta(id).State);
        Assert.AreEqual(Escritor.Revision, Propuesta(id).Commit);
        Assert.IsEmpty(cut.FindAll("[data-sb=approve], [data-sb=reject]"));
    }

    [TestMethod]
    [Description("PERM-022, SYNC-033: con ficheros cambiados el detalle avisa y aprobar la deja en conflicto, con su enlace")]
    public async Task Perm022_AprobarConFicherosCambiadosLlevaAlConflicto()
    {
        Preparar();
        var id = await ProponerAsync("Detalle chocante");
        var escrita = await s_running.Installation.WriteAsync(ReadingInstallation.RepositoryId, new VaultSyncWrite(Escritor.Revision,
            new(VaultSyncOperation.WritePage, "personal", Page: "detalle-chocante"), [new("personal/wiki/detalle-chocante.md",
                System.Text.Encoding.UTF8.GetBytes(Pagina("Detalle chocante", "Texto del propietario.")))]), CancellationToken.None);
        Assert.AreEqual(VaultSyncWriteOutcome.Confirmed, escrita.Outcome, string.Join("|", escrita.Errors ?? []));

        var cut = Vista(id);
        Assert.IsNotNull(cut.Find("[data-sb=changed]"));
        Assert.IsNotNull(cut.Find("[data-sb=file-changed]"));

        await cut.InvokeAsync(() => cut.Find("[data-sb=approve]").Click());
        cut.WaitForAssertion(() => cut.Find("[data-sb=in-conflict]"), TimeSpan.FromSeconds(60));

        Assert.AreEqual(ShellRoutes.Conflict(ReadingInstallation.RepositoryId, Propuesta(id).Conflict!),
            cut.Find("[data-sb=in-conflict] a").GetAttribute("href"));
        Assert.IsNotNull(cut.Find("[data-sb=reject]"), "En conflicto todavía se puede rechazar.");

        // UI-060: abierta desde un vault, el enlace al conflicto lo conserva.
        Services.GetRequiredService<NavigationManager>().NavigateTo($"propuestas/{id}?vault=personal");
        Assert.AreEqual(ShellRoutes.In(ShellRoutes.Conflict(ReadingInstallation.RepositoryId, Propuesta(id).Conflict!), "personal"),
            Vista(id).Find("[data-sb=in-conflict] a").GetAttribute("href"));
    }

    [TestMethod]
    [Description("UI-052: una propuesta rechazada enseña su motivo y ya no se puede decidir; una inexistente se explica")]
    public async Task Ui052_LaRechazadaEnsenaSuMotivoYLaInexistenteSeExplica()
    {
        Preparar();
        var id = await ProponerAsync("Detalle rechazado");
        Assert.IsTrue(await s_running.Installation.RejectAsync(Propuesta(id), "Falta una fuente.", CancellationToken.None));

        var cut = Vista(id);
        StringAssert.Contains(cut.Find("[data-sb=decision]").TextContent, "Falta una fuente.");
        Assert.IsNotNull(cut.Find("[data-sb=proposed-text]"), "Lo propuesto se sigue viendo.");
        Assert.IsEmpty(cut.FindAll("[data-sb=approve], [data-sb=reject]"));

        StringAssert.Contains(Vista("no-existe").Markup, Textos["NotFound_Text"].Value);
    }

    [TestMethod]
    [Description("PERM-024: rechazar pide confirmación y guarda el motivo escrito")]
    public async Task Perm024_RechazarPideConfirmacionYGuardaElMotivo()
    {
        Preparar();
        var id = await ProponerAsync("Detalle por rechazar");
        var dialogos = Render<ModalHost>();
        var cut = Vista(id);
        cut.Find("textarea").Change("No aporta nada nuevo.");

        cut.Find("[data-sb=reject]").Click();
        dialogos.WaitForAssertion(() => StringAssert.Contains(dialogos.Markup, Textos["RejectConfirm_Text"].Value),
            TimeSpan.FromSeconds(30));
        Assert.AreEqual(VaultProposalState.Pending, Propuesta(id).State, "Sin confirmar no se rechaza.");
        dialogos.FindAll("button").Last(boton => boton.TextContent.Trim() == Textos["Reject"].Value).Click();
        cut.WaitForAssertion(() => cut.Find("[data-sb=decision]"), TimeSpan.FromSeconds(60));

        Assert.AreEqual("No aporta nada nuevo.", Propuesta(id).RejectionReason);
    }

    [TestMethod]
    [Description("UI-008: cada texto que compone su clave existe en los dos idiomas")]
    [DataRow("es")]
    [DataRow("en")]
    public void Ui008_LasClavesCompuestasTienenTexto(string idioma)
    {
        Preparar();
        var anterior = System.Globalization.CultureInfo.CurrentUICulture;
        System.Globalization.CultureInfo.CurrentUICulture = new(idioma);
        try
        {
            var claves = Enum.GetNames<VaultProposalState>().Select(estado => "State_" + estado)
                .Concat(Enum.GetNames<VaultProposalReason>().Select(motivo => "Reason_" + motivo))
                .Concat(new[] { "write_page", "ingest", "archive", "register_source", "propose_rules_change" }
                    .Select(operacion => "Operation_" + operacion));
            foreach (var clave in claves)
            {
                Assert.IsFalse(Textos[clave].ResourceNotFound, clave);
            }
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentUICulture = anterior;
        }
    }
}
