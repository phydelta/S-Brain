using System.Text;

namespace SBrain.Vault.Tests;

// Propuestas (#22) sobre el núcleo de sincronización real: política, estados, interrupciones y restauración.
public sealed partial class VaultSynchronizationTests
{
    [TestMethod]
    [DataRow("write_page", "direct", "", false, null, DisplayName = "Política directa: se confirma")]
    [DataRow("write_page", "direct", "", true, "Requested", DisplayName = "La pide el agente")]
    [DataRow("write_page", "propose", "", false, "Operation", DisplayName = "La exige la operación")]
    [DataRow("write_page", "direct", "concept", false, "PageType", DisplayName = "La exige el tipo de página")]
    [DataRow("write_page", "direct", "entity", false, null, DisplayName = "Otro tipo no la exige")]
    [DataRow("propose_rules_change", "direct", "", false, "Rules", DisplayName = "Las reglas siempre")]
    public void Politica_DecideConfirmarOProponer(string operation, string mode, string type, bool requested, string? expected)
    {
        var yaml = "version: 1\nlanguage: es\npolicy:\n  operations:\n    write_page: " + mode +
            (type.Length == 0 ? "\n" : $"\n  page_types:\n    {type}: propose\n");
        var config = new VaultLoader().LoadText(yaml).Config!;

        Assert.AreEqual(expected, VaultWritePolicies.Decide(config, operation, [PageType.Concept], requested)?.ToString());
    }

    [TestMethod]
    public void Politica_SinConfiguracionProponeTodoYLosValoresPorDefectoSonLosDeLaEspecificacion()
    {
        Assert.AreEqual(VaultProposalReason.Operation, VaultWritePolicies.Decide(null, "write_page", [], requested: false));
        var config = new VaultLoader().LoadText("version: 1\nlanguage: es\n").Config!;
        foreach (var operation in new[] { "write_page", "ingest", "archive", "register_source", "rename_page" })
        {
            Assert.AreEqual(VaultWritePolicy.Direct, VaultWritePolicies.ForOperation(config, operation), operation);
        }
        Assert.AreEqual(VaultWritePolicy.Propose, VaultWritePolicies.ForOperation(config, "delete_page"));
        Assert.AreEqual(VaultWritePolicy.Propose, VaultWritePolicies.ForOperation(config, "retire_source"));
    }

    [TestMethod]
    public async Task Propuesta_NoCambiaElRepositorioYAlAprobarlaConfirmaConSusTrailers()
    {
        using var repo = new Fixture();
        var head = repo.Sync.Revision;

        var proposed = await repo.Sync.SubmitAsync(Proposed(head, "Propuesta"), Valid);

        Assert.AreEqual(VaultSyncWriteOutcome.Proposed, proposed.Outcome);
        Assert.AreEqual(head, repo.Sync.Revision);
        var pending = repo.Proposals.Find(proposed.ProposalId!)!;
        Assert.AreEqual(VaultProposalState.Pending, pending.State);
        Assert.AreEqual(VaultProposalReason.Requested, pending.Reason);
        CollectionAssert.AreEqual(new[] { "wiki/propuesta.md" }, pending.Paths.ToArray());

        var approved = await repo.Sync.ApproveProposalAsync(pending.Id, Valid);

        Assert.AreEqual(VaultSyncWriteOutcome.Confirmed, approved.Outcome);
        Assert.AreEqual(approved.Revision, repo.Sync.Revision);
        var message = Git(repo.Clone, "show", "-s", "--format=%B", approved.Revision);
        Assert.Contains($"S-Brain-Proposal: {pending.Id}", message);
        Assert.Contains("S-Brain-Approved-By: owner", message);
        Assert.Contains("S-Brain-Token: agente", message);
        var decided = repo.Proposals.Find(pending.Id)!;
        Assert.AreEqual(VaultProposalState.Approved, decided.State);
        Assert.AreEqual(approved.Revision, decided.Commit);

        var again = await repo.Sync.ApproveProposalAsync(pending.Id, Valid);
        Assert.IsTrue(again.Replayed);
        Assert.AreEqual(approved.Revision, repo.Sync.Revision, "Repetir la aprobación no crea otro commit.");
        Assert.IsFalse(await repo.Sync.RejectProposalAsync(pending.Id, "tarde"));
    }

    [TestMethod]
    public async Task Propuesta_InvalidaNoSeGuardaYSiDejaDeSerValidaSigueComoEstaba()
    {
        using var repo = new Fixture();
        VaultSyncValidator invalid = (_, _, _) => ["primer error", "segundo error"];

        var refused = await repo.Sync.SubmitAsync(Proposed(repo.Sync.Revision, "Mala"), invalid);
        Assert.AreEqual(VaultSyncWriteOutcome.Invalid, refused.Outcome);
        Assert.IsEmpty(repo.Proposals.List());

        var id = (await repo.Sync.SubmitAsync(Proposed(repo.Sync.Revision, "Buena"), Valid)).ProposalId!;
        var head = repo.Sync.Revision;
        var review = await repo.Sync.ReviewProposalAsync(id, invalid);
        CollectionAssert.AreEqual(new[] { "primer error", "segundo error" }, review.Errors.ToArray());
        var failed = await repo.Sync.ApproveProposalAsync(id, invalid);

        Assert.AreEqual(VaultSyncWriteOutcome.Invalid, failed.Outcome);
        CollectionAssert.AreEqual(new[] { "primer error", "segundo error" }, failed.Errors!.ToArray());
        Assert.AreEqual(VaultProposalState.Pending, repo.Proposals.Find(id)!.State);
        Assert.AreEqual(head, repo.Sync.Revision);
    }

    [TestMethod]
    [DataRow(VaultSyncChoiceKind.Incoming, VaultProposalState.Approved, DisplayName = "Resolver aprueba")]
    [DataRow(VaultSyncChoiceKind.Current, VaultProposalState.Rejected, DisplayName = "Descartar rechaza")]
    public async Task Propuesta_ConFicherosCambiadosPasaAConflictoYSuResolucionLaDecide(VaultSyncChoiceKind choice,
        VaultProposalState expected)
    {
        using var repo = new Fixture();
        var id = await repo.ProposeOverChange();
        Assert.IsTrue((await repo.Sync.ChangedProposalsAsync(repo.Proposals.List())).Contains(id));
        Assert.IsTrue((await repo.Sync.ReviewProposalAsync(id, Valid)).Changed);
        var head = repo.Sync.Revision;

        var conflict = await repo.Sync.ApproveProposalAsync(id, Valid);

        Assert.AreEqual(VaultSyncWriteOutcome.Conflict, conflict.Outcome);
        Assert.AreEqual(head, repo.Sync.Revision);
        var proposal = repo.Proposals.Find(id)!;
        Assert.AreEqual(VaultProposalState.Conflict, proposal.State);
        Assert.AreEqual(conflict.ConflictId, proposal.Conflict);
        Assert.IsNull(proposal.DecidedAt);
        Assert.AreEqual(VaultSyncConflictOrigin.Proposal, repo.Sync.ReadConflict(conflict.ConflictId!)!.Origin);

        var resolved = await repo.Sync.ResolveAsync(conflict.ConflictId!, repo.Sync.Revision, [new(Target, choice)], Valid,
            confirmDiscard: true);

        proposal = repo.Proposals.Find(id)!;
        Assert.AreEqual(expected, proposal.State);
        Assert.IsNotNull(proposal.DecidedAt);
        Assert.AreEqual(expected == VaultProposalState.Approved ? resolved.Revision : null, proposal.Commit);
    }

    [TestMethod]
    public async Task Propuesta_RechazarlaEnConflictoCierraElConflictoSinCommitYGuardaElMotivo()
    {
        using var repo = new Fixture();
        var id = await repo.ProposeOverChange();
        var conflict = (await repo.Sync.ApproveProposalAsync(id, Valid)).ConflictId!;
        var head = repo.Sync.Revision;

        await Assert.ThrowsExactlyAsync<ArgumentException>(() => repo.Sync.RejectProposalAsync(id, new string('x', 1001)));
        Assert.IsTrue(await repo.Sync.RejectProposalAsync(id, "  Falta la fuente.  "));

        var proposal = repo.Proposals.Find(id)!;
        Assert.AreEqual(VaultProposalState.Rejected, proposal.State);
        Assert.AreEqual("Falta la fuente.", proposal.RejectionReason);
        Assert.IsEmpty(repo.Sync.ListConflicts());
        Assert.IsNull(repo.Sync.ReadConflict(conflict)!.Resolution!.Commit);
        Assert.AreEqual(head, repo.Sync.Revision);
        await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => repo.Sync.ApproveProposalAsync(id, Valid));
    }

    [TestMethod]
    public async Task Propuesta_ConUnSeparadorEnElMotivoConservaSuAtribucionYSeDecideAlResolver()
    {
        using var repo = new Fixture();
        var id = (await repo.Sync.SubmitAsync(new(VaultWritePolicies.RulesChange, "personal", repo.Sync.Revision, "agente")
        {
            Path = "vault.yaml", Content = "version: 1\nlanguage: en\n", Reason = "Motivo\n---\ndetalle"
        }, Valid)).ProposalId!;
        await repo.Sync.WriteAsync(new(repo.Sync.Revision,
            new(VaultSyncOperation.EditRules, "personal", Body: "Otro cambio.", Path: "vault.yaml"),
            [new("personal/vault.yaml", Encoding.UTF8.GetBytes("version: 1\nlanguage: es\ntitle: Otro\n"))]), Valid);

        var conflict = (await repo.Sync.ApproveProposalAsync(id, Valid)).ConflictId!;

        var saved = repo.Sync.ReadConflict(conflict)!;
        Assert.AreEqual(id, saved.Proposal);
        Assert.AreEqual(VaultSyncActor.Agent, saved.Actor);
        await repo.Sync.ResolveAsync(conflict, repo.Sync.Revision, [new("personal/vault.yaml", VaultSyncChoiceKind.Incoming)], Valid);
        Assert.AreEqual(VaultProposalState.Approved, repo.Proposals.Find(id)!.State);
    }

    [TestMethod]
    public async Task Propuesta_NoSeRechazaMientrasSuAprobacionEstaAMedias()
    {
        using var repo = new Fixture();
        var id = (await repo.Sync.SubmitAsync(Proposed(repo.Sync.Revision, "Cruzada"), Valid)).ProposalId!;
        repo.StateSql(InterruptTransition);
        await Assert.ThrowsExactlyAsync<Microsoft.Data.Sqlite.SqliteException>(() => repo.Sync.ApproveProposalAsync(id, Valid));
        repo.StateSql("DROP TRIGGER interrumpir;");

        Assert.ThrowsExactly<IOException>(() => repo.Proposals.Reject(id, null, DateTimeOffset.UtcNow));

        Assert.IsFalse(await repo.Open().RejectProposalAsync(id, null), "Al recuperarse queda aprobada.");
        Assert.AreEqual(VaultProposalState.Approved, repo.Proposals.Find(id)!.State);
    }

    [TestMethod]
    public async Task Propuesta_InterrumpidaEntreElCommitYSuEstadoSeCompletaAlReabrirSinSegundoCommit()
    {
        using var repo = new Fixture();
        var head = repo.Sync.Revision;
        var id = (await repo.Sync.SubmitAsync(Proposed(head, "Interrumpida"), Valid)).ProposalId!;
        repo.StateSql(InterruptTransition);
        await Assert.ThrowsExactlyAsync<Microsoft.Data.Sqlite.SqliteException>(() => repo.Sync.ApproveProposalAsync(id, Valid));
        Assert.AreEqual(VaultProposalState.Pending, repo.Proposals.Find(id)!.State);
        repo.StateSql("DROP TRIGGER interrumpir;");

        var reopened = repo.Open();
        var repeated = await reopened.ApproveProposalAsync(id, Valid);

        Assert.AreEqual(VaultSyncWriteOutcome.Confirmed, repeated.Outcome);
        Assert.IsTrue(repeated.Replayed);
        Assert.AreEqual(reopened.Revision, repeated.Revision);
        Assert.AreEqual(head, Git(repo.Clone, "rev-parse", $"{repeated.Revision}^"));
        Assert.AreEqual(VaultProposalState.Approved, repo.Proposals.Find(id)!.State);
    }

    [TestMethod]
    public async Task Propuesta_ReaplicadaAlSincronizarSigueASuCommit()
    {
        using var repo = new Fixture();
        var id = (await repo.Sync.SubmitAsync(Proposed(repo.Sync.Revision, "Reaplicada"), Valid)).ProposalId!;
        var original = (await repo.Sync.ApproveProposalAsync(id, Valid)).Revision;
        repo.External("ajena", (C, "externa"));

        Assert.AreEqual(VaultSyncPhase.Ok, (await repo.Sync.SyncNowAsync()).Phase);

        var commit = repo.Proposals.Find(id)!.Commit!;
        Assert.AreNotEqual(original, commit);
        Assert.Contains($"S-Brain-Proposal: {id}", Git(repo.Clone, "show", "-s", "--format=%B", commit));
        Assert.AreEqual(repo.RemoteHead(), commit);
    }

    [TestMethod]
    public async Task Restore_PropuestaAprobadaSinPublicarVuelveAEstarPendienteYLaPublicadaNo()
    {
        using var repo = new Fixture();
        var key = new VaultSyncRequest("propuesta");
        var published = (await repo.Sync.SubmitAsync(Proposed(repo.Sync.Revision, "Publicada"), Valid)).ProposalId!;
        await repo.Sync.ApproveProposalAsync(published, Valid);
        Assert.AreEqual(VaultSyncPhase.Ok, (await repo.Sync.SyncNowAsync()).Phase);
        var lost = (await repo.Sync.SubmitAsync(Proposed(repo.Sync.Revision, "Perdida"), Valid, key)).ProposalId!;
        await repo.Sync.ApproveProposalAsync(lost, Valid);
        repo.Lose();

        var restored = repo.CloneAgain(repo.Clone);

        Assert.AreEqual(VaultProposalState.Approved, repo.Proposals.Find(published)!.State);
        var proposal = repo.Proposals.Find(lost)!;
        Assert.AreEqual(VaultProposalState.Pending, proposal.State);
        Assert.IsNull(proposal.Commit);
        Assert.IsNull(proposal.DecidedAt);
        var replay = await restored.SubmitAsync(Proposed(restored.Revision, "Perdida"), Valid, key);
        Assert.IsTrue(replay.Replayed);
        Assert.AreEqual(lost, replay.ProposalId);
        Assert.AreEqual(VaultSyncWriteOutcome.Confirmed, (await restored.ApproveProposalAsync(lost, Valid)).Outcome);
    }

    [TestMethod]
    public async Task Propuesta_AprobacionAMediasSePierdeConElClonYSiguePendiente()
    {
        using var repo = new Fixture();
        var id = (await repo.Sync.SubmitAsync(Proposed(repo.Sync.Revision, "A medias"), Valid)).ProposalId!;
        repo.StateSql(InterruptTransition);
        await Assert.ThrowsExactlyAsync<Microsoft.Data.Sqlite.SqliteException>(() => repo.Sync.ApproveProposalAsync(id, Valid));
        repo.StateSql("DROP TRIGGER interrumpir;");
        repo.Lose();

        repo.CloneAgain(repo.Clone);

        Assert.AreEqual(VaultProposalState.Pending, repo.Proposals.Find(id)!.State);
    }

    [TestMethod]
    public async Task Propuesta_EstadoDeV0SeAmpliaSinPerderNada()
    {
        using var repo = new Fixture();
        var conflict = await repo.OpenConflict();
        // Una base de v0 no tiene las tablas de propuestas.
        repo.StateSql("DROP TABLE vault_proposal; DROP TABLE vault_proposal_file;");

        var upgraded = repo.Open();

        Assert.AreEqual(conflict, Assert.ContainsSingle(upgraded.ListConflicts()));
        Assert.IsEmpty(repo.Proposals.List());
        Assert.AreEqual(VaultSyncWriteOutcome.Proposed,
            (await upgraded.SubmitAsync(Proposed(upgraded.Revision, "Tras actualizar"), Valid)).Outcome);
    }

    private const string Target = "personal/wiki/chocante.md";

    private static VaultOperationRequest Proposed(string basis, string title, string body = "Texto.") =>
        new(VaultWritePolicies.WritePage, "personal", basis, "agente")
        {
            Content = $"---\ntype: concept\ntitle: {title}\n---\n{body}\n", Propose = true
        };

    private sealed partial class Fixture
    {
        internal VaultProposalStore Proposals => new(Database);

        /// <summary>Propone una página y la crea después con otro contenido.</summary>
        internal async Task<string> ProposeOverChange()
        {
            var id = (await Sync.SubmitAsync(Proposed(Sync.Revision, "Chocante"), Valid)).ProposalId!;
            await Write(Target, Encoding.UTF8.GetString("---\ntype: concept\ntitle: Chocante\n---\nOtro texto.\n"u8));
            return id;
        }
    }
}
