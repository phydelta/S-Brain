using System.Diagnostics;
using System.Text;
using SBrain.Vault;

namespace SBrain.Vault.Tests;

[TestClass]
public sealed partial class VaultSynchronizationTests
{
    private const string A = "personal/wiki/tema.md";
    private const string B = "personal/wiki/otra.md";
    private const string C = "personal/wiki/tercera.md";
    private static readonly VaultSyncValidator Valid = (_, _, _) => [];
    private const string InterruptTransition = """
        CREATE TRIGGER interrumpir BEFORE UPDATE ON vault_sync_state
        WHEN OLD.transition IS NOT NULL AND NEW.transition IS NULL
        BEGIN SELECT RAISE(ABORT, 'interrupción simulada'); END;
        """;

    [TestMethod]
    public async Task Advance_ImportaEdicionExternaTalCualYPreparaAntesDeMoverLaRama()
    {
        using var repo = new Fixture();
        var old = repo.Sync.Revision;
        var external = repo.External("documento externo", (A, "edición ajena"), ("personal/index.md", "índice manual inválido"));
        VaultSyncRevisionChange? change = null;
        var sync = repo.Open(prepared =>
        {
            Assert.AreEqual(old, repo.Sync.Revision);
            Assert.AreEqual("inicial", repo.Read(old, A));
            Assert.AreEqual("edición ajena", repo.Read(prepared.Current, A));
            change = prepared;
        });

        var status = await sync.SyncNowAsync();

        Assert.AreEqual(external, sync.Revision);
        Assert.AreEqual("índice manual inválido", repo.Read(external, "personal/index.md"));
        Assert.AreEqual("edición ajena", File.ReadAllText(Path.Combine(repo.Clone, A)));
        Assert.IsNotNull(change);
        CollectionAssert.AreEqual(new[] { "personal/index.md", A }, change.Paths.ToArray());
        Assert.AreEqual(VaultSyncPhase.Ok, status.Phase);
        Assert.IsEmpty(status.Unpublished);
        Assert.AreEqual(string.Empty, Git(repo.Clone, "status", "--porcelain"));
    }

    [TestMethod]
    public void Clone_NoCreaOtroClonParaElMismoRepositorioDeEstado()
    {
        using var repo = new Fixture();
        var alternative = repo.Clone + "-duplicado";
        Assert.ThrowsExactly<InvalidOperationException>(() => repo.CloneAgain(alternative));
        Assert.IsFalse(Directory.Exists(alternative));
    }

    [TestMethod]
    public async Task Clone_DosAltasSimultaneasDejanUnSoloClon()
    {
        using var repo = new Fixture();
        using var start = new Barrier(2);
        var paths = new[] { Path.Combine(repo.Clone, "..", "primero"), Path.Combine(repo.Clone, "..", "segundo") };

        var registered = await Task.WhenAll(paths.Select(path => Task.Run(() =>
        {
            Assert.IsTrue(start.SignalAndWait(TimeSpan.FromSeconds(10)));
            try
            {
                return repo.CloneAgain(path, "simultaneo").Revision;
            }
            catch (InvalidOperationException error)
            {
                Assert.Contains("clon", error.Message);
                return null;
            }
        })));

        Assert.AreEqual(repo.RemoteHead(), Assert.ContainsSingle(registered.Where(revision => revision is not null)));
        Assert.ContainsSingle(paths.Where(Directory.Exists));
    }

    [TestMethod]
    public async Task Write_SerializaDosLlamadasYConfirmaBasesSuperadasSinChoqueOConBytesIdenticos()
    {
        using var repo = new Fixture();
        var initial = repo.Sync.Revision;
        var sync = repo.Open();
        var first = repo.Write(A, "nuevo", basis: initial);
        var second = sync.WriteAsync(Request(initial, VaultSyncActor.Owner, (B, "segundo")), Valid);
        var writes = await Task.WhenAll(first, second);

        CollectionAssert.AreEqual(new[] { VaultSyncWriteOutcome.Confirmed, VaultSyncWriteOutcome.Confirmed },
            writes.Select(write => write.Outcome).ToArray());
        Assert.AreEqual("nuevo", repo.Read(sync.Revision, A));
        Assert.AreEqual("segundo", repo.Read(sync.Revision, B));
        var identical = await repo.Write(A, "nuevo", basis: initial);
        Assert.AreEqual(VaultSyncWriteOutcome.Unchanged, identical.Outcome);
        Assert.AreEqual("2", Git(repo.Clone, "rev-list", "--count", $"{initial}..HEAD"));
        Assert.IsEmpty(sync.ListConflicts());
    }

    [TestMethod]
    [Description("FM-021: una revisión sin publicar no se aplica a la versión de la página que llega del remoto")]
    [DataRow(A, false)]
    [DataRow(B, true)]
    public async Task Replay_UnaRevisionSoloValeParaLaVersionQueVioElPropietario(string cambiada, bool sigue)
    {
        using var repo = new Fixture();
        var slug = Path.GetFileNameWithoutExtension(A);
        await repo.Write(A, "del agente", actor: VaultSyncActor.Agent);
        var marca = await repo.Sync.WriteAsync(new(repo.Sync.Revision, new(VaultSyncOperation.Review, "personal", Page: slug), []), Valid);
        Assert.AreEqual(VaultSyncWriteOutcome.Confirmed, marca.Outcome);
        // El remoto parte del mismo contenido de A y cambia una de las dos páginas.
        repo.External("igual", (A, "del agente"), (B, "otra"));
        repo.External("remoto", (cambiada, "versión nueva"));

        await repo.Sync.SyncNowAsync();

        Assert.IsEmpty(repo.Sync.ListConflicts().Where(item => cambiada == B));
        Assert.AreEqual(sigue, Git(repo.Clone, "log", "--format=%B").Contains($"S-Brain-Reviewed: {slug}"));
    }

    [TestMethod]
    public async Task Replay_ConservaAutorYMensajeRecalculaIndiceAnexaLogYTraduceBase()
    {
        using var repo = new Fixture();
        var initial = repo.Sync.Revision;
        var vault = await repo.Sync.CreateVaultAsync("secundario", "en");
        Assert.AreEqual(vault.Commit, repo.Sync.Revision);
        var first = await repo.Write(A, Page("Tema local"), actor: VaultSyncActor.Agent);
        var message = Git(repo.Clone, "show", "-s", "--format=%B", first.Revision);
        using var source = new MemoryStream("fuente registrada"u8.ToArray());
        var registration = await repo.Sync.RegisterSourceAsync(repo.Vault, new("fuente.txt", source));
        Assert.IsNotNull(registration.Commit);
        var exterior = repo.External("externo", (B, Page("Otra externa")),
            ("personal/log.md", "registro anterior sin formato"));

        var status = await repo.Sync.SyncNowAsync();
        var synchronized = repo.Sync.Revision;

        Assert.AreEqual(VaultSyncPhase.Ok, status.Phase, status.LastError);
        Assert.AreEqual(exterior, Git(repo.Clone, "rev-parse", "HEAD~3"));
        Assert.AreNotEqual(first.Revision, Git(repo.Clone, "rev-parse", "HEAD~1"));
        Assert.AreEqual(message, Git(repo.Clone, "show", "-s", "--format=%B", "HEAD~1"));
        Assert.AreEqual("token-prueba (agente)|agent@s-brain.invalid|S-Brain|system@s-brain.invalid",
            Git(repo.Clone, "show", "-s", "--format=%an|%ae|%cn|%ce", "HEAD~1"));
        var index = repo.Read(synchronized, "personal/index.md");
        Assert.IsNotNull(index);
        Assert.Contains("Tema local", index);
        Assert.Contains("Otra externa", index);
        var log = repo.Read(synchronized, "personal/log.md");
        Assert.StartsWith("registro anterior sin formato\n\n## [", log);
        Assert.Contains("register | raw/fuente.txt", log);
        Assert.AreEqual("fuente registrada", repo.Read(synchronized, "personal/raw/fuente.txt"));
        Assert.AreEqual(synchronized, repo.RemoteHead());
        Assert.AreEqual(initial, Git(repo.Clone, "merge-base", "HEAD", initial));
        Assert.AreEqual(VaultSyncWriteOutcome.Confirmed, (await repo.Write(A, Page("Edición posterior"), basis: first.Revision)).Outcome);
    }

    [TestMethod]
    [DataRow("depende de la primera")]
    [DataRow("edición externa")]
    public async Task Conflicts_ReaplicaLosIndependientesYAgrupaLosDependientesSinAplicarMitades(string secondContent)
    {
        using var repo = new Fixture();
        var now = repo.Sync.Revision;
        var first = await repo.Sync.WriteAsync(Request(now, VaultSyncActor.Agent, (A, "primera"), (B, "no debe entrar")), Valid);
        var second = await repo.Write(A, secondContent, actor: VaultSyncActor.Agent);
        await repo.Write(C, "independiente");
        repo.External("choque", (A, "edición externa"));

        var status = await repo.Sync.SyncNowAsync();

        Assert.AreEqual(VaultSyncPhase.Ok, status.Phase, status.LastError);
        Assert.AreEqual("edición externa", repo.Read(repo.Sync.Revision, A));
        Assert.IsNull(repo.Sync.ReadFile(repo.Sync.Revision, B));
        Assert.AreEqual("independiente", repo.Read(repo.Sync.Revision, C));
        var reopened = repo.Open();
        var saved = reopened.ListConflicts().Select(id => reopened.ReadConflict(id)!).ToArray();
        Assert.HasCount(2, saved);
        Assert.AreEqual(first.Revision, saved[0].WithdrawnCommit);
        Assert.AreEqual(second.Revision, saved[1].WithdrawnCommit);
        Assert.AreEqual(saved[0].Batch, saved[1].Batch);
        Assert.AreEqual(1, saved[1].Sequence);
        Assert.AreEqual("primera", Text(saved[1].Files.Single().Base!.Content!));
        Assert.AreEqual(secondContent, Text(saved[1].Files.Single().Incoming!.Content!));
        Assert.IsFalse(saved[0].Files.Single(file => file.Path == B).Collides);
        Assert.AreEqual(string.Empty, Git(repo.Clone, "branch", "--list", "conflict*"));
        Assert.AreEqual(VaultSyncWriteOutcome.Confirmed, (await repo.Write(A, "sin bloqueo")).Outcome);
    }

    [TestMethod]
    public async Task Resolve_ConservaEleccionesAnteBaseSuperadaOValidacionYPermiteDescartarTodo()
    {
        using var repo = new Fixture();
        var old = repo.Sync.Revision;
        await repo.Write(A, "actual");
        var incoming = Request(old, VaultSyncActor.Agent, (A, "entrante"), (B, "operación completa"));
        var web = await repo.Sync.WriteAsync(incoming with { Commit = incoming.Commit with { Actor = VaultSyncActor.Owner, Token = null } }, Valid);
        Assert.AreEqual(VaultSyncWriteOutcome.Stale, web.Outcome);
        Assert.IsEmpty(repo.Sync.ListConflicts());
        var bad = await repo.Sync.WriteAsync(incoming, (_, _, _) => ["error"]);
        Assert.AreEqual(VaultSyncWriteOutcome.Invalid, bad.Outcome);
        Assert.IsEmpty(repo.Sync.ListConflicts());
        var result = await repo.Sync.WriteAsync(incoming, Valid);
        Assert.AreEqual(VaultSyncWriteOutcome.Conflict, result.Outcome);
        var id = result.ConflictId!;
        var openedAt = repo.Sync.Revision;
        VaultSyncChoice[] edited = [new(A, VaultSyncChoiceKind.Edited, "combinada"u8.ToArray())];
        await repo.Write(B, "ahora existe");
        var stale = await repo.Sync.ResolveAsync(id, openedAt, edited, Valid);
        Assert.AreEqual(VaultSyncWriteOutcome.Stale, stale.Outcome);
        Assert.AreEqual("ahora existe", Text(stale.Files!.Single(file => file.Path == B).Current!.Content!));
        Assert.AreSame(edited, stale.Choices);
        var head = repo.Sync.Revision;
        var invalid = await repo.Sync.ResolveAsync(id, head, edited, (_, tree, _) =>
        {
            Assert.AreEqual("combinada", repo.Read(tree, A));
            Assert.AreEqual("operación completa", repo.Read(tree, B));
            return ["no válida", "segundo error"];
        });
        Assert.AreEqual(VaultSyncWriteOutcome.Invalid, invalid.Outcome);
        Assert.HasCount(2, invalid.Errors!);
        Assert.AreEqual(head, repo.Sync.Revision);
        Assert.AreEqual(VaultSyncConflictStatus.Open, repo.Sync.ReadConflict(id)!.Status);
        VaultSyncChoice[] keep = [new(A, VaultSyncChoiceKind.Current)];
        Assert.AreEqual(VaultSyncWriteOutcome.ConfirmationRequired, (await repo.Sync.ResolveAsync(id, head, keep, Valid)).Outcome);
        Assert.AreEqual(VaultSyncWriteOutcome.Discarded, (await repo.Sync.ResolveAsync(id, head, keep, Valid, true)).Outcome);
        Assert.AreEqual(head, repo.Sync.Revision);
        Assert.AreEqual("ahora existe", repo.Read(head, B));
        Assert.AreEqual(VaultSyncConflictStatus.Resolved, repo.Open().ReadConflict(id)!.Status);
    }

    [TestMethod]
    [Description("Issue #44, SYNC-035: OpenConflictAsync lee la actual de cada fichero del HEAD en el mismo turno; resolver con esa revisión confirma sobre lo que se ha visto")]
    public async Task OpenConflict_AbiertoLeeLaActualDelHeadYResolverConEsaRevisionConfirma()
    {
        using var repo = new Fixture();
        var old = repo.Sync.Revision;
        await repo.Write(A, "actual A");
        var conflict = await repo.Sync.WriteAsync(Request(old, VaultSyncActor.Agent, (A, "entrante")), Valid);
        Assert.AreEqual(VaultSyncWriteOutcome.Conflict, conflict.Outcome);
        var id = conflict.ConflictId!;
        var guardada = repo.Sync.ReadConflict(id)!.Files.Single();
        Assert.AreEqual("actual A", Text(guardada.Current!.Content!), "Precondición: lo guardado es A.");
        await repo.Write(A, "escrito despues B");

        var abierto = await repo.Sync.OpenConflictAsync(id);

        Assert.IsNotNull(abierto);
        Assert.AreEqual(repo.Sync.Revision, abierto.Revision, "Lleva la revisión del HEAD en la que se ha leído.");
        Assert.AreEqual("escrito despues B", Text(abierto.Conflict.Files.Single().Current!.Content!), "Abierto, la actual sale del HEAD.");
        Assert.AreEqual("entrante", Text(abierto.Conflict.Files.Single().Incoming!.Content!), "La entrante no cambia.");
        Assert.AreEqual("actual A", Text(repo.Sync.ReadConflict(id)!.Files.Single().Current!.Content!), "Lo guardado no se toca.");

        var resolucion = await repo.Sync.ResolveAsync(id, abierto.Revision, [new(A, VaultSyncChoiceKind.Incoming)], Valid);

        Assert.AreEqual(VaultSyncWriteOutcome.Confirmed, resolucion.Outcome);
        Assert.AreEqual("entrante", repo.Read(resolucion.Revision, A));
    }

    [TestMethod]
    [Description("Issue #44, SYNC-035: OpenConflictAsync devuelve null si el conflicto no existe (control negativo del caso válido)")]
    public async Task OpenConflict_UnIdInexistenteDevuelveNull()
    {
        using var repo = new Fixture();
        var old = repo.Sync.Revision;
        await repo.Write(A, "actual");
        var conflict = await repo.Sync.WriteAsync(Request(old, VaultSyncActor.Agent, (A, "entrante")), Valid);

        Assert.IsNotNull(await repo.Sync.OpenConflictAsync(conflict.ConflictId!), "Control positivo.");
        Assert.IsNull(await repo.Sync.OpenConflictAsync("no-existe"));
    }

    [TestMethod]
    [Description("Issue #44, SYNC-035, SYNC-036: un conflicto resuelto se devuelve tal como quedó, con las versiones guardadas, aunque el fichero cambie después")]
    public async Task OpenConflict_ResueltoDevuelveLasVersionesGuardadas()
    {
        using var repo = new Fixture();
        var old = repo.Sync.Revision;
        await repo.Write(A, "actual A");
        var conflict = await repo.Sync.WriteAsync(Request(old, VaultSyncActor.Agent, (A, "entrante")), Valid);
        var id = conflict.ConflictId!;
        var resolucion = await repo.Sync.ResolveAsync(id, repo.Sync.Revision, [new(A, VaultSyncChoiceKind.Incoming)], Valid);
        Assert.AreEqual(VaultSyncWriteOutcome.Confirmed, resolucion.Outcome);
        await repo.Write(A, "posterior a la resolucion");

        var abierto = await repo.Sync.OpenConflictAsync(id);

        Assert.IsNotNull(abierto);
        Assert.IsNotNull(abierto.Conflict.Resolution);
        Assert.AreEqual(resolucion.Revision, abierto.Conflict.Resolution.Commit);
        Assert.AreEqual("actual A", Text(abierto.Conflict.Files.Single().Current!.Content!), "No se relee del HEAD.");
        Assert.AreEqual(repo.Sync.Revision, abierto.Revision);
    }

    [TestMethod]
    public async Task Resolve_BaseDesconocidaYResolucionConservanOperacionAutorYTrailers()
    {
        using var repo = new Fixture();
        var unknown = new string('f', 40);
        var request = Request(unknown, VaultSyncActor.Agent, (A, Page("Entrante")), (C, Page("Tercera")));
        var write = await repo.Sync.WriteAsync(request with { Commit = request.Commit with { Proposal = "propuesta-prueba" } }, Valid);
        var id = write.ConflictId!;
        Assert.AreEqual(VaultSyncWriteOutcome.Conflict, write.Outcome);
        Assert.AreEqual(VaultSyncConflictOrigin.Proposal, repo.Sync.ReadConflict(id)!.Origin);
        Assert.IsTrue(write.Files!.All(file => file.Collides && file.Base is null));
        VaultSyncChoice[] choices = [new(A, VaultSyncChoiceKind.Incoming), new(C, VaultSyncChoiceKind.Incoming)];
        var head = repo.Sync.Revision;

        var resolution = await repo.Sync.ResolveAsync(id, head, choices, Valid);

        Assert.AreEqual(VaultSyncWriteOutcome.Confirmed, resolution.Outcome);
        Assert.AreEqual(head, Git(repo.Clone, "rev-parse", "HEAD^"));
        Assert.AreEqual(Page("Entrante"), repo.Read(resolution.Revision, A));
        Assert.AreEqual(Page("Tercera"), repo.Read(resolution.Revision, C));
        var message = Git(repo.Clone, "show", "-s", "--format=%B", "HEAD");
        Assert.EndsWith($"S-Brain-Actor: agent\nS-Brain-Token: token-prueba\nS-Brain-Proposal: propuesta-prueba\n" +
            $"S-Brain-Approved-By: owner\nS-Brain-Conflict: {id}\nS-Brain-Resolved-By: owner", message.ReplaceLineEndings("\n"));
        Assert.AreEqual(resolution.Revision, repo.Open().ReadConflict(id)!.Resolution!.Commit);
        Assert.IsEmpty(repo.Sync.ListConflicts());
    }

    [TestMethod]
    public async Task Retry_ConservaCommitsSinRedReiniciaYRespetaEsperaManualYTope()
    {
        var clock = new Clock();
        using var repo = new Fixture(clock);
        var initial = repo.Sync.Revision;
        Directory.Move(repo.Remote, repo.Offline);
        var write = await repo.Write(A, "desconectado");
        var first = await repo.Sync.SyncNowAsync();
        Assert.AreEqual(VaultSyncPhase.Retrying, first.Phase);
        Assert.AreEqual(clock.GetUtcNow().AddSeconds(15), first.NextAttempt);
        CollectionAssert.AreEqual(new[] { write.Revision }, first.Unpublished.ToArray());
        var reopened = repo.Open();
        clock.Advance(TimeSpan.FromMinutes(11));
        var persisted = await reopened.GetStatusAsync();
        Assert.AreEqual(first.NextAttempt, persisted.NextAttempt);
        Assert.IsTrue(persisted.WarnUnpublished);
        Assert.AreEqual(clock.GetUtcNow().AddSeconds(30), (await reopened.SyncNowAsync()).NextAttempt);
        Assert.AreEqual(clock.GetUtcNow().AddSeconds(35), (await reopened.SyncNowAsync()).NextAttempt);
        Directory.Move(repo.Offline, repo.Remote);
        Assert.AreEqual(initial, repo.RemoteHead());

        var recovered = await reopened.SyncNowAsync();

        Assert.AreEqual(VaultSyncPhase.Ok, recovered.Phase);
        Assert.AreEqual(clock.GetUtcNow(), recovered.LastSuccess);
        Assert.AreEqual(clock.GetUtcNow().AddSeconds(15), recovered.NextAttempt);
        Assert.IsNull(recovered.LastError);
        Assert.IsEmpty(recovered.Unpublished);
        Assert.AreEqual(write.Revision, repo.RemoteHead());
    }

    [TestMethod]
    public async Task Publish_IntegraUnAvanceEntreFetchYPushEnLaMismaSincronizacion()
    {
        using var repo = new Fixture();
        var local = await repo.Write(A, "local");
        var outside = repo.External("externo intercalado", (B, "competidor"), target: "competidor");
        repo.Hook("""
            #!/bin/sh
            if [ "$(git rev-parse refs/heads/main)" != "$(git rev-parse refs/heads/competidor)" ]; then
                unset GIT_QUARANTINE_PATH GIT_OBJECT_DIRECTORY GIT_ALTERNATE_OBJECT_DIRECTORIES
                git update-ref refs/heads/main refs/heads/competidor
                exit 1
            fi
            exit 0
            """);

        var status = await repo.Sync.SyncNowAsync();

        Assert.AreEqual(VaultSyncPhase.Ok, status.Phase, status.LastError);
        Assert.AreNotEqual(local.Revision, repo.Sync.Revision);
        Assert.AreEqual(outside, Git(repo.Clone, "rev-parse", "HEAD^"));
        Assert.AreEqual("local", repo.Read(repo.Sync.Revision, A));
        Assert.AreEqual("competidor", repo.Read(repo.Sync.Revision, B));
        Assert.AreEqual(repo.Sync.Revision, repo.RemoteHead());
        Assert.AreEqual(string.Empty, Git(repo.Clone, "rev-list", "--merges", $"{outside}..HEAD"));
    }

    [TestMethod]
    public async Task Publish_DetieneUnaReescrituraEntreFetchYLaOfertaDelPush()
    {
        using var repo = new Fixture();
        var initial = repo.RemoteHead();
        var published = await repo.Write(A, "publicado");
        Assert.AreEqual(VaultSyncPhase.Ok, (await repo.Sync.SyncNowAsync()).Phase);
        Assert.AreEqual(published.Revision, repo.RemoteHead());
        var pending = await repo.Write(B, "pendiente");
        repo.ReceivePack("""
            #!/bin/sh
            git --git-dir="$1" update-ref refs/heads/main refs/heads/main^ || exit 1
            exec git receive-pack "$@"
            """);

        var status = await repo.Sync.SyncNowAsync();

        Assert.AreEqual(VaultSyncPhase.Stopped, status.Phase, status.LastError);
        Assert.Contains(published.Revision, status.LastError!);
        Assert.AreEqual(initial, repo.RemoteHead());
        Assert.AreEqual(pending.Revision, repo.Sync.Revision);
        CollectionAssert.AreEqual(new[] { pending.Revision }, status.Unpublished.ToArray());
    }

    [TestMethod]
    public async Task Publish_EscrituraLocalNoEsperaUnPushEnCurso()
    {
        using var repo = new Fixture();
        var first = await repo.Write(A, "saliente");
        repo.Hook("""
            #!/bin/sh
            cat > /dev/null
            touch hooks/push-esperando
            while [ ! -f hooks/continuar ]; do sleep 0.05; done
            exit 0
            """);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(25));
        var exchange = repo.Sync.SyncNowAsync(timeout.Token);
        VaultSyncWriteResult second;
        try
        {
            while (!File.Exists(Path.Combine(repo.Remote, "hooks", "push-esperando")))
            {
                await Task.Delay(40, timeout.Token);
            }

            second = await repo.Write(B, "confirmado sin esperar", cancellationToken: timeout.Token);
            Assert.AreEqual(VaultSyncWriteOutcome.Confirmed, second.Outcome);
            Assert.IsFalse(exchange.IsCompleted);
            Assert.AreEqual("confirmado sin esperar", repo.Read(second.Revision, B));
        }
        finally
        {
            File.WriteAllText(Path.Combine(repo.Remote, "hooks", "continuar"), "");
            await exchange;
        }

        var published = await exchange;
        Assert.AreEqual(VaultSyncPhase.Ok, published.Phase, published.LastError);
        Assert.AreEqual(first.Revision, repo.RemoteHead());
        CollectionAssert.AreEqual(new[] { second.Revision }, (await repo.Sync.GetStatusAsync()).Unpublished.ToArray());
        await repo.Sync.SyncNowAsync();
        Assert.AreEqual(second.Revision, repo.RemoteHead());
    }

    [TestMethod]
    public async Task Recovery_FinalizaConflictosDeUnCambioDeRamaTrasInterrumpirLaTransaccion()
    {
        using var repo = new Fixture();
        var local = await repo.Write(A, "no publicado", actor: VaultSyncActor.Agent);
        var outside = repo.External("choque", (A, "publicado fuera"));
        repo.StateSql("""
            CREATE TRIGGER interrumpir_commit_estado BEFORE UPDATE ON vault_sync_state
            WHEN OLD.transition IS NOT NULL AND NEW.transition IS NULL
            BEGIN SELECT RAISE(ABORT, 'interrupción simulada'); END;
            """);

        await Assert.ThrowsExactlyAsync<Microsoft.Data.Sqlite.SqliteException>(() => repo.Sync.SyncNowAsync());
        Assert.AreEqual(outside, repo.Sync.Revision);
        Assert.IsEmpty(repo.Sync.ListConflicts());
        repo.StateSql("DROP TRIGGER interrumpir_commit_estado;");

        var recovered = repo.Open();
        var id = Assert.ContainsSingle(recovered.ListConflicts());
        Assert.AreEqual(local.Revision, recovered.ReadConflict(id)!.WithdrawnCommit);
        Assert.AreEqual("no publicado", Text(recovered.ReadConflict(id)!.Files.Single().Incoming!.Content!));
        Assert.AreEqual(outside, recovered.Revision);
        Assert.AreEqual(id, Assert.ContainsSingle(repo.Open().ListConflicts()));
    }

    [TestMethod]
    public async Task Restore_CopiaAntiguaConservaLoValidoYDescartaLoQueSoloEstabaEnElClon()
    {
        using var repo = new Fixture();
        var initial = repo.Sync.Revision;
        var publishedKey = new VaultSyncRequest("publicada");
        var published = await repo.Sync.WriteAsync(Request(initial, VaultSyncActor.Agent, (A, "publicada")), Valid, publishedKey);
        async Task<string> Conflict(string content) =>
            (await repo.Sync.WriteAsync(Request(initial, VaultSyncActor.Agent, (A, content)), Valid)).ConflictId!;
        async Task Resolve(string id) => Assert.AreEqual(VaultSyncWriteOutcome.Confirmed, (await repo.Sync.ResolveAsync(id,
            repo.Sync.Revision, [new(A, VaultSyncChoiceKind.Incoming)], Valid)).Outcome);
        var open = await Conflict("abierta");
        var resolved = await Conflict("resuelta y publicada");
        await Resolve(resolved);
        Assert.AreEqual(VaultSyncPhase.Ok, (await repo.Sync.SyncNowAsync()).Phase);
        var lostResolution = await Conflict("resuelta sin publicar");
        await Resolve(lostResolution);
        var lostKey = new VaultSyncRequest("perdida");
        var lost = await repo.Sync.WriteAsync(Request(repo.Sync.Revision, VaultSyncActor.Agent, (B, "perdida")), Valid, lostKey);
        repo.Lose();
        var remote = repo.External("más nuevo que la copia", (C, "externa"), pull: true);

        var restored = repo.CloneAgain(repo.Clone);

        Assert.AreEqual(remote, restored.Revision);
        CollectionAssert.AreEquivalent(new[] { open, lostResolution }, restored.ListConflicts().ToArray());
        Assert.AreEqual("resuelta sin publicar", Text(restored.ReadConflict(lostResolution)!.Files.Single().Incoming!.Content!));
        Assert.IsNotNull(restored.ReadConflict(resolved)!.Resolution);
        var status = await restored.SyncNowAsync();
        Assert.AreEqual(VaultSyncPhase.Ok, status.Phase, status.LastError);
        Assert.IsEmpty(status.Unpublished);

        var replay = await restored.WriteAsync(Request(initial, VaultSyncActor.Agent, (A, "publicada")), Valid, publishedKey);
        Assert.IsTrue(replay.Replayed);
        Assert.AreEqual(published.Revision, replay.Revision);
        // La base solo existía en el clon perdido: conflicto, no fallo ni confirmación (SYNC-004).
        var retry = await restored.WriteAsync(Request(lost.Revision, VaultSyncActor.Agent, (B, "perdida")), Valid, lostKey);
        Assert.IsFalse(retry.Replayed);
        Assert.AreEqual(VaultSyncWriteOutcome.Conflict, retry.Outcome);

        Assert.AreEqual(VaultSyncWriteOutcome.Confirmed, (await restored.ResolveAsync(open, restored.Revision,
            [new(A, VaultSyncChoiceKind.Incoming)], Valid)).Outcome);
        Assert.AreEqual(VaultSyncPhase.Ok, (await restored.SyncNowAsync()).Phase);
        Assert.AreEqual(restored.Revision, repo.RemoteHead());
        Assert.AreEqual(2, repo.Open().ListConflicts().Count, "Al volver a abrirlo no se ajusta otra vez.");
    }

    [TestMethod]
    [DataRow(false, DisplayName = "La transición acababa en el remoto")]
    [DataRow(true, DisplayName = "La transición acababa en un commit perdido")]
    public async Task Restore_TransicionAMediasConservaSusConflictos(bool replayed)
    {
        using var repo = new Fixture();
        await repo.Write(A, "no publicado", actor: VaultSyncActor.Agent);
        if (replayed)
        {
            await repo.Write(B, "se reaplica", actor: VaultSyncActor.Agent);
        }
        var outside = repo.External("choque", (A, "publicado fuera"));
        repo.StateSql(InterruptTransition);
        await Assert.ThrowsExactlyAsync<Microsoft.Data.Sqlite.SqliteException>(() => repo.Sync.SyncNowAsync());
        repo.StateSql("DROP TRIGGER interrumpir;");
        repo.Lose();

        var restored = repo.CloneAgain(repo.Clone);

        Assert.AreEqual(outside, restored.Revision);
        var id = Assert.ContainsSingle(restored.ListConflicts());
        Assert.AreEqual("no publicado", Text(restored.ReadConflict(id)!.Files.Single().Incoming!.Content!));
        var status = await restored.SyncNowAsync();
        Assert.AreEqual(VaultSyncPhase.Ok, status.Phase, status.LastError);
    }

    [TestMethod]
    public async Task Restore_ResolucionAMediasDejaElConflictoAbierto()
    {
        using var repo = new Fixture();
        var id = await repo.OpenConflict();
        await repo.Sync.SyncNowAsync();
        repo.StateSql(InterruptTransition);
        await Assert.ThrowsExactlyAsync<Microsoft.Data.Sqlite.SqliteException>(() => repo.Sync.ResolveAsync(id,
            repo.Sync.Revision, [new(A, VaultSyncChoiceKind.Incoming)], Valid));
        repo.StateSql("DROP TRIGGER interrumpir;");
        repo.Lose();

        var restored = repo.CloneAgain(repo.Clone);

        Assert.AreEqual(id, Assert.ContainsSingle(restored.ListConflicts()));
        Assert.IsNull(restored.ReadConflict(id)!.Resolution);
    }

    [TestMethod]
    public async Task Restore_NoReabreUnDescarteNiUnaResolucionQueGuardaOtroConflicto()
    {
        using var repo = new Fixture();
        var discarded = await repo.OpenConflict();
        Assert.AreEqual(VaultSyncWriteOutcome.Discarded, (await repo.Sync.ResolveAsync(discarded, repo.Sync.Revision,
            [new(A, VaultSyncChoiceKind.Current)], Valid, confirmDiscard: true)).Outcome);
        await repo.Sync.SyncNowAsync();
        var resolved = await repo.OpenConflict();
        Assert.AreEqual(VaultSyncWriteOutcome.Confirmed, (await repo.Sync.ResolveAsync(resolved, repo.Sync.Revision,
            [new(A, VaultSyncChoiceKind.Incoming)], Valid)).Outcome);
        // La resolución choca con el remoto y sale de la rama: su contenido pasa a otro conflicto.
        repo.External("choque", (A, "publicado fuera"), pull: true);
        var withdrawn = (await repo.Sync.SyncNowAsync()).OpenConflicts;
        Assert.DoesNotContain(resolved, withdrawn);
        Assert.IsNotEmpty(withdrawn);
        repo.Lose();

        var restored = repo.CloneAgain(repo.Clone);

        CollectionAssert.AreEquivalent(withdrawn.ToArray(), restored.ListConflicts().ToArray());
    }

    [TestMethod]
    public async Task Restore_EscrituraAMediasNoSeDaPorConfirmada()
    {
        using var repo = new Fixture();
        var initial = repo.Sync.Revision;
        var key = new VaultSyncRequest("a medias");
        repo.StateSql(InterruptTransition);
        await Assert.ThrowsExactlyAsync<Microsoft.Data.Sqlite.SqliteException>(() =>
            repo.Sync.WriteAsync(Request(initial, VaultSyncActor.Agent, (A, "a medias")), Valid, key));
        repo.StateSql("DROP TRIGGER interrumpir;");
        repo.Lose();

        var restored = repo.CloneAgain(repo.Clone);

        Assert.AreEqual(initial, restored.Revision);
        var retry = await restored.WriteAsync(Request(initial, VaultSyncActor.Agent, (A, "a medias")), Valid, key);
        Assert.IsFalse(retry.Replayed);
        Assert.AreEqual(VaultSyncWriteOutcome.Confirmed, retry.Outcome);
    }

    [TestMethod]
    public async Task Restore_PushAMediasOHistoriaReescritaNoDetienenLaSincronizacion()
    {
        using var repo = new Fixture();
        await repo.Write(A, "publicado");
        await repo.Sync.SyncNowAsync();
        var lost = await repo.Write(B, "push a medias");
        repo.StateSql($"UPDATE vault_sync_state SET state = json_set(state, '$.PushInFlight', '{lost.Revision}');");
        repo.Lose();
        var rewritten = repo.External("historia nueva", (C, "externa"), force: true);

        var restored = repo.CloneAgain(repo.Clone);

        var status = await restored.SyncNowAsync();
        Assert.AreEqual(VaultSyncPhase.Ok, status.Phase, status.LastError);
        Assert.AreEqual(rewritten, restored.Revision);
    }

    [TestMethod]
    public async Task Restore_InterrumpidaTrasClonarSeCompletaAlAbrir()
    {
        using var repo = new Fixture();
        await repo.Write(A, "perdido");
        repo.Lose();
        var remote = repo.External("más nuevo", (C, "externa"));
        repo.StateSql("""
            CREATE TRIGGER interrumpir BEFORE UPDATE ON vault_sync_state
            BEGIN SELECT RAISE(ABORT, 'interrupción simulada'); END;
            """);
        Assert.ThrowsExactly<Microsoft.Data.Sqlite.SqliteException>(() => repo.CloneAgain(repo.Clone));
        repo.StateSql("DROP TRIGGER interrumpir;");

        var status = await repo.Open().GetStatusAsync();

        Assert.IsEmpty(status.Unpublished);
        Assert.AreEqual(remote, repo.Open().Revision);
    }

    [TestMethod]
    public async Task Clone_NoSustituyeUnClonExistente()
    {
        using var repo = new Fixture();
        var pending = await repo.Write(A, "sin publicar");

        Assert.ThrowsExactly<IOException>(() => repo.CloneAgain(repo.Clone));

        Assert.AreEqual(pending.Revision, repo.Open().Revision);
        CollectionAssert.AreEqual(new[] { pending.Revision }, (await repo.Open().GetStatusAsync()).Unpublished.ToArray());
    }

    [TestMethod]
    public async Task Idempotency_ReintentoDevuelveElPrimerCommitYCaducaALas24Horas()
    {
        var clock = new Clock();
        using var repo = new Fixture(clock);
        var key = new VaultSyncRequest("clave-1", "datos");
        var first = await repo.Sync.WriteAsync(Request(repo.Sync.Revision, VaultSyncActor.Agent, (A, "primera")), Valid, key);
        var commits = Git(repo.Clone, "rev-list", "--count", "HEAD");

        var replay = await repo.Sync.WriteAsync(Request(repo.Sync.Revision, VaultSyncActor.Agent, (A, "distinta")),
            (_, _, _) => throw new AssertFailedException("Un reintento no vuelve a validar."), key);

        Assert.AreEqual(VaultSyncWriteOutcome.Confirmed, replay.Outcome);
        Assert.IsTrue(replay.Replayed);
        Assert.AreEqual(first.Revision, replay.Revision);
        Assert.AreEqual("datos", replay.Payload);
        Assert.AreEqual(commits, Git(repo.Clone, "rev-list", "--count", "HEAD"));
        Assert.AreEqual("primera", repo.Read(repo.Sync.Revision, A));

        clock.Advance(VaultSyncRequest.Retention + TimeSpan.FromSeconds(1));
        var expired = await repo.Open().WriteAsync(Request(repo.Sync.Revision, VaultSyncActor.Agent, (A, "distinta")),
            Valid, key);
        Assert.AreEqual(VaultSyncWriteOutcome.Confirmed, expired.Outcome);
        Assert.IsFalse(expired.Replayed);
        Assert.AreNotEqual(first.Revision, expired.Revision);
    }

    [TestMethod]
    public async Task Idempotency_ValidacionFallidaNoSeGuardaYConflictoSeReproduceSinDuplicarlo()
    {
        using var repo = new Fixture();
        var key = new VaultSyncRequest("clave-invalida");
        var invalid = await repo.Sync.WriteAsync(Request(repo.Sync.Revision, VaultSyncActor.Agent, (A, "mal")),
            (_, _, _) => ["error simulado"], key);
        Assert.AreEqual(VaultSyncWriteOutcome.Invalid, invalid.Outcome);
        var fixedWrite = await repo.Sync.WriteAsync(Request(repo.Sync.Revision, VaultSyncActor.Agent, (A, "bien")), Valid, key);
        Assert.AreEqual(VaultSyncWriteOutcome.Confirmed, fixedWrite.Outcome);
        Assert.IsFalse(fixedWrite.Replayed);

        var basis = repo.Sync.Revision;
        await repo.Write(A, "actual");
        var conflictKey = new VaultSyncRequest("clave-conflicto");
        var conflict = await repo.Sync.WriteAsync(Request(basis, VaultSyncActor.Agent, (A, "dentro")), Valid, conflictKey);
        Assert.AreEqual(VaultSyncWriteOutcome.Conflict, conflict.Outcome);

        var again = await repo.Open().WriteAsync(Request(basis, VaultSyncActor.Agent, (A, "dentro")), Valid, conflictKey);
        Assert.AreEqual(VaultSyncWriteOutcome.Conflict, again.Outcome);
        Assert.IsTrue(again.Replayed);
        Assert.AreEqual(conflict.ConflictId, again.ConflictId);
        Assert.AreEqual(conflict.ConflictId, Assert.ContainsSingle(repo.Sync.ListConflicts()));
    }

    [TestMethod]
    public async Task Idempotency_InterrupcionTrasMoverLaRamaRecuperaElRecibidoSinSegundoCommit()
    {
        using var repo = new Fixture();
        var key = new VaultSyncRequest("clave-interrumpida");
        repo.StateSql("""
            CREATE TRIGGER interrumpir_recibo BEFORE UPDATE ON vault_sync_state
            WHEN OLD.transition IS NOT NULL AND NEW.transition IS NULL
            BEGIN SELECT RAISE(ABORT, 'interrupción simulada'); END;
            """);

        await Assert.ThrowsExactlyAsync<Microsoft.Data.Sqlite.SqliteException>(() =>
            repo.Sync.WriteAsync(Request(repo.Sync.Revision, VaultSyncActor.Agent, (A, "confirmada")), Valid, key));
        repo.StateSql("DROP TRIGGER interrumpir_recibo;");
        var head = Git(repo.Clone, "rev-parse", "HEAD");
        var commits = Git(repo.Clone, "rev-list", "--count", "HEAD");

        var recovered = repo.Open();
        var retry = await recovered.WriteAsync(Request(recovered.Revision, VaultSyncActor.Agent, (A, "confirmada")),
            (_, _, _) => throw new AssertFailedException("Un reintento recuperado no vuelve a validar."), key);

        Assert.IsTrue(retry.Replayed);
        Assert.AreEqual(VaultSyncWriteOutcome.Confirmed, retry.Outcome);
        Assert.AreEqual(head, retry.Revision);
        Assert.AreEqual(commits, Git(repo.Clone, "rev-list", "--count", "HEAD"));
        Assert.AreEqual("confirmada", repo.Read(recovered.Revision, A));
    }

    [TestMethod]
    public async Task Idempotency_LlamadasConcurrentesConLaMismaClaveConfirmanUnaSolaVez()
    {
        using var repo = new Fixture();
        var key = new VaultSyncRequest("clave-concurrente");
        var basis = repo.Sync.Revision;
        var results = await Task.WhenAll(Enumerable.Range(0, 4).Select(index =>
            repo.Sync.WriteAsync(Request(basis, VaultSyncActor.Agent, (A, "concurrente")), Valid, key)));

        Assert.AreEqual(1, results.Count(result => !result.Replayed));
        Assert.AreEqual(1, results.Select(result => result.Revision).Distinct().Count());
        Assert.IsTrue(results.All(result => result.Outcome == VaultSyncWriteOutcome.Confirmed));
        Assert.AreEqual(basis, Git(repo.Clone, "rev-parse", "HEAD~1"));
    }

    [TestMethod]
    public async Task Rewrite_DetieneAlPerderUltimoPublicadoYAdoptaSoloConBundleYConfirmacion()
    {
        using var repo = new Fixture();
        var published = await repo.Write(A, "publicado");
        await repo.Sync.SyncNowAsync();
        var pending = await repo.Write(B, "pendiente");
        var external = repo.External("historia nueva", (C, "externa"), force: true);

        var stopped = await repo.Open().SyncNowAsync();

        Assert.AreEqual(VaultSyncPhase.Stopped, stopped.Phase);
        Assert.IsTrue(stopped.WarnUnpublished);
        Assert.Contains(published.Revision, stopped.LastError!);
        Assert.AreEqual(pending.Revision, repo.Sync.Revision);
        Assert.AreEqual(external, repo.RemoteHead());
        var further = await repo.Write("personal/wiki/cuarta.md", "durante la parada");
        Assert.AreEqual(VaultSyncPhase.Stopped, (await repo.Sync.SyncNowAsync()).Phase);
        await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => repo.Sync.AdoptRemoteAsync(false));

        var bundle = await repo.Sync.AdoptRemoteAsync(true);
        Assert.IsTrue(File.Exists(bundle));
        Assert.StartsWith(further.Revision, Git(repo.Clone, "bundle", "list-heads", bundle));
        var recovered = await repo.Sync.SyncNowAsync();
        Assert.AreEqual(VaultSyncPhase.Ok, recovered.Phase, recovered.LastError);
        Assert.AreEqual(bundle, (await repo.Open().GetStatusAsync()).LastBundle);
        Assert.AreEqual(external, Git(repo.Clone, "rev-parse", "HEAD~2"));
        Assert.AreEqual("inicial", repo.Read(repo.Sync.Revision, A));
        Assert.AreEqual("pendiente", repo.Read(repo.Sync.Revision, B));
        Assert.AreEqual("externa", repo.Read(repo.Sync.Revision, C));
        Assert.AreEqual(repo.RemoteHead(), repo.Sync.Revision);
    }

    [TestMethod]
    public async Task Lfs_NoPublicaElCommitSiFaltaElObjetoYElClonLectorRecibeLosBytes()
    {
        using var repo = new Fixture();
        var before = repo.RemoteHead();
        byte[] bytes = [0, 1, 2, 13, 10, 255];
        using var input = new MemoryStream(bytes);
        var result = await repo.Sync.RegisterSourceAsync(repo.Vault, new("binario.zip", input));
        Assert.IsNotNull(result.Source);
        var location = repo.Media(result.Source.Sha256);
        Assert.IsTrue(File.Exists(location));
        File.Move(location, location + ".ausente");

        var failed = await repo.Sync.SyncNowAsync();

        Assert.AreEqual(VaultSyncPhase.Retrying, failed.Phase, failed.LastError);
        Assert.AreEqual(before, repo.RemoteHead());
        Assert.AreEqual(result.Commit, repo.Sync.Revision);
        File.Move(location + ".ausente", location);
        var success = await repo.Sync.SyncNowAsync();
        Assert.AreEqual(VaultSyncPhase.Ok, success.Phase, success.LastError);
        Assert.AreEqual(result.Commit, repo.RemoteHead());

        Git(repo.Editor, "fetch", "origin", "main");
        Git(repo.Editor, "merge", "--ff-only", "origin/main");
        var editorVault = new VaultDiscoverer().DiscoverRepository(repo.Editor).Vaults.Single();
        using var original = new SourceRepository(repo.Editor).OpenOriginal(editorVault, "binario");
        using var received = new MemoryStream();
        original.CopyTo(received);
        CollectionAssert.AreEqual(bytes, received.ToArray());
    }

    [TestMethod]
    public async Task Lfs_ConflictoGuardaOriginalesYReconstruyeObjetoLocalAlResolver()
    {
        using var repo = new Fixture();
        byte[] local = [0, 1, 2, 255];
        byte[] remote = [0, 7, 8, 255];
        using var incoming = new MemoryStream(local);
        var registered = await repo.Sync.RegisterSourceAsync(repo.Vault, new("adjunto.zip", incoming));
        Assert.IsNotNull(registered.Source);
        var editorVault = new VaultDiscoverer().DiscoverRepository(repo.Editor).Vaults.Single();
        using var other = new MemoryStream(remote);
        var exterior = new SourceRepository(repo.Editor).Register(editorVault, new("adjunto.zip", other),
            new("origin", "main"));
        Assert.IsTrue(exterior.Published, exterior.PublicationError);

        var status = await repo.Sync.SyncNowAsync();

        Assert.AreEqual(VaultSyncPhase.Ok, status.Phase, status.LastError);
        var reopened = repo.Open();
        var conflict = reopened.ReadConflict(Assert.ContainsSingle(reopened.ListConflicts()))!;
        var file = Assert.ContainsSingle(conflict.Files);
        Assert.AreEqual("personal/raw/adjunto.zip", file.Path);
        Assert.IsNull(file.Base);
        CollectionAssert.AreEqual(local, file.Incoming!.Content);
        CollectionAssert.AreEqual(remote, file.Current!.Content);
        Assert.AreEqual(exterior.Commit, reopened.Revision);
        File.Delete(repo.Media(registered.Source.Sha256));
        var edited = await reopened.ResolveAsync(conflict.Id, reopened.Revision, [new(file.Path, VaultSyncChoiceKind.Edited, local)], Valid);
        Assert.AreEqual(VaultSyncWriteOutcome.Invalid, edited.Outcome);
        var resolved = await reopened.ResolveAsync(conflict.Id, reopened.Revision, [new(file.Path, VaultSyncChoiceKind.Incoming)], Valid);
        Assert.AreEqual(VaultSyncWriteOutcome.Confirmed, resolved.Outcome);
        CollectionAssert.AreEqual(local, reopened.ReadFile(resolved.Revision, file.Path));
        Assert.IsTrue(File.Exists(repo.Media(registered.Source.Sha256)));
        Assert.AreEqual(VaultSyncPhase.Ok, (await reopened.SyncNowAsync()).Phase);
        Assert.AreEqual(resolved.Revision, repo.RemoteHead());
    }

    [TestMethod]
    public async Task Replay_NoSobrescribeDirectorioExternoEnLugarDelLogYRetieneLaOperacion()
    {
        using var repo = new Fixture();
        using var source = new MemoryStream("fuente"u8.ToArray());
        var registered = await repo.Sync.RegisterSourceAsync(repo.Vault, new("fuente.txt", source));
        Git(repo.Editor, "rm", "personal/log.md");
        var exterior = repo.External("estructura externa inválida", ("personal/log.md/nota", "preservar"));
        var status = await repo.Sync.SyncNowAsync();

        Assert.AreEqual(VaultSyncPhase.Ok, status.Phase, status.LastError);
        Assert.AreEqual(exterior, repo.Sync.Revision);
        Assert.AreEqual("preservar", repo.Read(exterior, "personal/log.md/nota"));
        Assert.IsNull(repo.Sync.ReadFile(exterior, "personal/raw/fuente.txt"));
        var conflict = repo.Sync.ReadConflict(Assert.ContainsSingle(status.OpenConflicts))!;
        Assert.AreEqual(registered.Commit, conflict.WithdrawnCommit);
        Assert.Contains("personal/log.md", conflict.Obstruction!);
        Assert.IsFalse(Assert.ContainsSingle(conflict.Files).Collides);
        Assert.AreEqual(VaultSyncWriteOutcome.Invalid,
            (await repo.Sync.ResolveAsync(conflict.Id, exterior, [], Valid)).Outcome);

        Git(repo.Editor, "rm", "-r", "personal/log.md");
        var repaired = repo.External("restaura log", ("personal/log.md", "nuevo log del propietario"));
        await repo.Sync.SyncNowAsync();
        var resolution = await repo.Sync.ResolveAsync(conflict.Id, repaired, [], Valid);
        Assert.AreEqual(VaultSyncWriteOutcome.Confirmed, resolution.Outcome);
        Assert.AreEqual("fuente", repo.Read(resolution.Revision, "personal/raw/fuente.txt"));
        Assert.StartsWith("nuevo log del propietario\n\n## [", repo.Read(resolution.Revision, "personal/log.md"));
    }

    [TestMethod]
    public async Task Replay_MantieneRevisionVaciaSobreIndiceExternoDesfasado()
    {
        using var repo = new Fixture();
        var review = await repo.Sync.WriteAsync(new(repo.Sync.Revision,
            new(VaultSyncOperation.Review, "personal", Page: "tema"), []), Valid);
        var outside = repo.External("cambio externo", ("personal/index.md", "edición externa"));

        var status = await repo.Sync.SyncNowAsync();

        Assert.AreEqual(VaultSyncPhase.Ok, status.Phase, status.LastError);
        Assert.AreNotEqual(review.Revision, repo.Sync.Revision);
        Assert.AreEqual(outside, Git(repo.Clone, "rev-parse", "HEAD^"));
        Assert.AreEqual("edición externa", repo.Read(repo.Sync.Revision, "personal/index.md"));
        Assert.AreEqual(string.Empty, Git(repo.Clone, "diff", "--name-only", "HEAD^", "HEAD"));
        Assert.Contains("S-Brain-Reviewed: tema", Git(repo.Clone, "show", "-s", "--format=%B", "HEAD"));
    }

    [TestMethod]
    public async Task History_SigueRenombradosConZonaYReviewVacioNoCambiaFechas()
    {
        using var repo = new Fixture();
        const string onMove = "personal/wiki/carpeta/movida.md";
        const string created = "2025-01-13T21:45:30-03:30";
        const string renamed = "2025-02-14T09:20:00+05:45";
        const string updated = "2025-03-25T23:00:00-07:00";
        repo.External("alta", (C, Page("Tercera")), date: created);
        Directory.CreateDirectory(Path.Combine(repo.Editor, "personal", "wiki", "carpeta"));
        Git(repo.Editor, "mv", C, onMove);
        repo.CommitEditor("renombrado", renamed);
        var external = repo.External("edición", (onMove, Page("Movida")), date: updated);
        await repo.Sync.SyncNowAsync();
        var before = VaultPageHistory.Read(repo.Vault, onMove["personal/".Length..], external);
        Assert.AreEqual(created, before.Dates.Created);
        Assert.AreEqual(updated, before.Dates.Updated);
        Assert.IsTrue(before.Attribution.IsExternal);
        Assert.AreEqual(VaultSyncActor.Owner, before.Attribution.Actor);
        var write = await repo.Write(onMove, Page("Agente"), actor: VaultSyncActor.Agent);
        var agent = VaultPageHistory.Read(repo.Vault, onMove["personal/".Length..], write.Revision);
        Assert.IsFalse(agent.Attribution.IsReviewed);

        var reviewed = await repo.Sync.WriteAsync(new(write.Revision, new(VaultSyncOperation.Review, "personal", Page: "movida"), []), Valid);

        Assert.AreEqual(VaultSyncWriteOutcome.Confirmed, reviewed.Outcome);
        Assert.AreEqual(string.Empty, Git(repo.Clone, "diff", "--name-only", "HEAD^", "HEAD"));
        var history = VaultPageHistory.Read(repo.Vault, onMove["personal/".Length..], reviewed.Revision);
        Assert.AreEqual(agent.Dates, history.Dates);
        Assert.IsTrue(history.Attribution.IsReviewed);
        Assert.AreEqual("token-prueba", history.Attribution.Token);
    }

    [TestMethod]
    public async Task History_SigueRenombradoDeclaradoAunqueGitNoDetecteSimilitud()
    {
        using var repo = new Fixture();
        const string creation = "2025-03-15T16:45:38+05:30";
        repo.External("alta", (C, "abcdef original completamente distinto\n"), date: creation);
        await repo.Sync.SyncNowAsync();
        const string target = "personal/wiki/carpeta/final.md";
        var operation = new VaultSyncCommit(VaultSyncOperation.Rename, "personal", Page: "final", From: "tercera");
        var rename = await repo.Sync.WriteAsync(new(repo.Sync.Revision, operation,
            [new(C, null), new(target, "XYZ sin coincidencia alguna\n"u8.ToArray())]), Valid);
        Assert.AreEqual(VaultSyncWriteOutcome.Confirmed, rename.Outcome);
        Assert.Contains("A\t" + target, Git(repo.Clone, "diff", "--find-renames", "--name-status", "HEAD^", "HEAD"));
        Assert.AreEqual(creation, VaultPageHistory.Read(repo.Vault, "wiki/carpeta/final.md", rename.Revision).Dates.Created);
    }

    [TestMethod]
    public async Task Worker_SincronizaAlArrancarYPublicaAlConfirmarSinEsperarSondeo()
    {
        using var repo = new Fixture();
        var exterior = repo.External("remoto al arrancar", (B, "desde fuera"));
        using var done = new CancellationTokenSource(TimeSpan.FromSeconds(25));
        var worker = repo.Sync.RunAsync(done.Token);
        try
        {
            while (repo.Sync.Revision != exterior)
            {
                await Task.Delay(40, done.Token);
            }

            var local = await repo.Write(A, "publicación inmediata");
            while (repo.RemoteHead() != local.Revision)
            {
                await Task.Delay(40, done.Token);
            }

            Assert.AreEqual("publicación inmediata", repo.Read(local.Revision, A));
        }
        finally
        {
            await done.CancelAsync();
            await Assert.ThrowsAsync<OperationCanceledException>(() => worker);
        }
    }

    [TestMethod]
    [DataRow(8, 100, 72, true)]
    [DataRow(8, 56, 72, false)]
    [DataRow(63, 5, 72, true)]
    [DataRow(64, 5, 73, true)]
    public void Message_RecortaSoloElResumenYSoloExcede72SiElPrefijoConElipsisLoExige(
        int scopeLength, int subjectLength, int length, bool truncated)
    {
        var scope = new string('a', scopeLength);
        var title = new string('z', subjectLength);
        var message = VaultCommitMessage.Format(new(VaultSyncOperation.WritePage, scope, Page: title));
        var headline = message.Split('\n')[0];
        Assert.HasCount(length, headline.EnumerateRunes().ToArray());
        Assert.StartsWith($"page({scope}): ", headline);
        Assert.AreEqual(truncated, headline.EndsWith('…'));
        Assert.Contains($"S-Brain-Vault: {scope}\nS-Brain-Page: {title}\n", message);
    }

    private static VaultSyncWrite Request(string basis, VaultSyncActor actor, params (string Path, string Content)[] changes) =>
        new(basis, new(VaultSyncOperation.WritePage, "personal", Page: Path.GetFileNameWithoutExtension(changes[0].Path),
                Actor: actor, Token: actor == VaultSyncActor.Agent ? "token-prueba" : null),
            changes.Select(edit => new VaultSyncEdit(edit.Path, Encoding.UTF8.GetBytes(edit.Content))).ToArray());

    private static string Page(string title) => $"---\ntitle: {title}\ntype: concept\n---\n\n# {title}\n";

    private static string Text(byte[] bytes) => Encoding.UTF8.GetString(bytes);

    private static string Git(string directory, params string[] args) => Git(directory, null, args);

    private static string Git(string directory, string? date, string[] args)
    {
        var info = new ProcessStartInfo("git")
        {
            WorkingDirectory = directory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            UseShellExecute = false
        };
        info.Environment["GIT_TERMINAL_PROMPT"] = "0";
        info.Environment["GIT_LFS_SKIP_SMUDGE"] = "1";
        if (date is not null)
        {
            info.Environment["GIT_AUTHOR_DATE"] = date;
            info.Environment["GIT_COMMITTER_DATE"] = date;
        }

        foreach (var argument in args)
        {
            info.ArgumentList.Add(argument);
        }

        using var process = Process.Start(info)!;
        var error = process.StandardError.ReadToEndAsync();
        var output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        Assert.AreEqual(0, process.ExitCode, $"git {string.Join(' ', args)}: {error.GetAwaiter().GetResult()}");
        return output.TrimEnd('\r', '\n');
    }

    private sealed class Clock : TimeProvider
    {
        private DateTimeOffset _now = new(2026, 1, 29, 12, 34, 20, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => _now;
        public void Advance(TimeSpan increment) => _now += increment;
    }

    private sealed partial class Fixture : IDisposable
    {
        private readonly string _root = Directory.CreateTempSubdirectory("sbrain-sync-").FullName;
        private readonly TimeProvider? _clock;
        private readonly VaultSyncOptions _options = new("pruebas", "main", 15, 35);
        internal string Remote => Path.Combine(_root, "remoto.git");
        internal string Offline => Path.Combine(_root, "desconectado.git");
        internal string Editor => Path.Combine(_root, "editor");
        internal string Clone => Path.Combine(_root, "clon");
        private string Database => Path.Combine(_root, "state.db");
        internal VaultSynchronization Sync { get; }
        internal DiscoveredVault Vault => new VaultDiscoverer().DiscoverRepository(Clone).Vaults.Single(vault => vault.Name == "personal");

        internal Fixture(TimeProvider? clock = null)
        {
            _clock = clock;
            Git(_root, "init", "--bare", "--initial-branch=main", Remote);
            Git(_root, "init", "--initial-branch=main", Editor);
            Git(Editor, "config", "user.name", "Editor externo");
            Git(Editor, "config", "user.email", "editor@example.invalid");
            Git(Editor, "config", "core.autocrlf", "false");
            Git(Editor, "config", "commit.gpgSign", "false");
            Git(Editor, "lfs", "install", "--local");
            Git(Editor, "remote", "add", "origin", Remote);
            new VaultRepository(Editor).Create("personal", "es");
            External("inicial", (A, "inicial"));
            Sync = VaultSynchronization.Clone(Remote, Clone, Database, _options, timeProvider: clock);
        }

        internal VaultSynchronization Open(Action<VaultSyncRevisionChange>? change = null) =>
            new(Clone, Database, _options, change, _clock);

        internal VaultSynchronization CloneAgain(string path, string? id = null) =>
            VaultSynchronization.Clone(Remote, path, Database, id is null ? _options : _options with { Id = id });

        internal Task<VaultSyncWriteResult> Write(string path, string content, string? basis = null,
            VaultSyncActor actor = VaultSyncActor.Owner, CancellationToken cancellationToken = default) =>
            Sync.WriteAsync(Request(basis ?? Sync.Revision, actor, (path, content)), Valid, cancellationToken);

        internal string? Read(string revision, string path) =>
            Sync.ReadFile(revision, path) is { } bytes ? Text(bytes) : null;

        internal string External(string message, (string Path, string Content) one, (string Path, string Content)? two = null,
            string? target = null, bool force = false, string? date = null, bool pull = false)
        {
            if (pull)
            {
                Git(Editor, "pull", "--ff-only", "origin", "main");
            }

            Put(one);
            if (two is { } other)
            {
                Put(other);
            }

            CommitEditor(message, date);
            Git(Editor, "push", "origin", $"{(force ? "+" : "")}HEAD:refs/heads/{target ?? "main"}");
            return Git(Editor, "rev-parse", "HEAD");
        }

        internal void CommitEditor(string message, string? date)
        {
            Git(Editor, "add", ".");
            Git(Editor, date, ["commit", "-m", message]);
        }

        /// <summary>Un agente escribe sobre una versión ya superada por otra escritura.</summary>
        internal async Task<string> OpenConflict()
        {
            var basis = Sync.Revision;
            await Write(A, $"actual sobre {basis}");
            return (await Write(A, $"entrante sobre {basis}", basis, VaultSyncActor.Agent)).ConflictId!;
        }

        /// <summary>Pierde el clon y conserva la base del estado, como al restaurar una copia.</summary>
        internal void Lose()
        {
            foreach (var file in Directory.EnumerateFiles(Clone, "*", SearchOption.AllDirectories))
            {
                File.SetAttributes(file, FileAttributes.Normal);
            }

            Directory.Delete(Clone, recursive: true);
        }

        internal string RemoteHead() => Git(_root, "--git-dir", Remote, "rev-parse", "refs/heads/main");

        internal string Media(string hash)
        {
            var media = Git(Clone, "lfs", "env").Split('\n')
                .Single(line => line.StartsWith("LocalMediaDir=", StringComparison.Ordinal)).TrimEnd('\r')["LocalMediaDir=".Length..];
            return Path.Combine(media, hash[..2], hash[2..4], hash);
        }

        internal void StateSql(string sql)
        {
            using var database = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={Database};Pooling=False");
            database.Open();
            using var command = database.CreateCommand();
            command.CommandText = sql;
            command.ExecuteNonQuery();
        }

        internal void Hook(string script)
        {
            Script(Path.Combine(Remote, "hooks", "pre-receive"), script);
        }

        internal void ReceivePack(string script)
        {
            Script(Path.Combine(Clone, ".git", "s-brain-test-receive-pack"), script);
            Git(Clone, "config", "remote.origin.receivepack", "sh .git/s-brain-test-receive-pack");
        }

        private static void Script(string path, string script)
        {
            File.WriteAllText(path, script.ReplaceLineEndings("\n") + "\n", new UTF8Encoding(false));
            if (!OperatingSystem.IsWindows())
            {
                File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            }
        }

        private void Put((string Path, string Content) file)
        {
            var destination = Path.Combine(Editor, file.Path);
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            File.WriteAllText(destination, file.Content, new UTF8Encoding(false));
        }

        public void Dispose()
        {
            if (OperatingSystem.IsWindows())
            {
                foreach (var file in Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories))
                {
                    File.SetAttributes(file, FileAttributes.Normal);
                }
            }

            Directory.Delete(_root, recursive: true);
        }
    }
}
