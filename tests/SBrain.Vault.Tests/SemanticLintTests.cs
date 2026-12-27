using SBrain.Service;
using SBrain.Vault;

namespace SBrain.Vault.Tests;

/// <summary>Issue #24: lint semántico (LINT-002, LINT-023 a LINT-030) y excepciones (LINT-017 a LINT-020), AC1-04.</summary>
[TestClass]
public sealed class SemanticLintTests
{
    private static readonly LintEvidence[] Prueba = [new("uno", "Fragmento", "Sección")];

    private sealed class Escena : IDisposable
    {
        internal DerivedFixture Fixture { get; } = new();
        internal SemanticLint Lint { get; }

        internal Escena()
        {
            Fixture.CreateVault("casa", "es");
            foreach (var slug in new[] { "uno", "dos", "tres", "lejos" })
            {
                Escribir(slug, "Texto.");
            }
            Escribir("enlaza", "Va a [[uno]].");
            Directory.CreateDirectory(Fixture.State);
            Lint = new(Path.Combine(Fixture.State, "estado.db"));
        }

        internal void Escribir(string slug, string cuerpo) => Fixture.Write($"casa/wiki/{slug}.md", DerivedFixture.Note(slug, cuerpo));

        internal VaultRevision Confirmar() => ReadingWorldTarget(Fixture.Commit());

        internal VaultRevision ReadingWorldTarget(string commit)
        {
            Snapshot = ReadingWorld.Snapshot_(Fixture, commit, out var revisiones);
            return revisiones.Single();
        }

        internal ContentSnapshot Snapshot { get; private set; } = null!;

        internal SemanticReportResult Registrar(VaultRevision target, params SemanticFindingReport[] hallazgos) =>
            Lint.Report("contenido", target, target.Commit, hallazgos, [target])!;

        public void Dispose() => Fixture.Dispose();
    }

    private static SemanticFindingReport Contradiccion(params string[] paginas) => new("contradiction", paginas, "Se contradicen.", Prueba);

    [TestMethod]
    [Description("LINT-002, MCP-029: se rechaza una regla fuera del catálogo y una severidad que no es la suya, sin perder los válidos")]
    public void Lint002_RechazaReglasFueraDelCatalogoYSeveridadesNoAprobadas()
    {
        using var escena = new Escena();
        var target = escena.Confirmar();
        var resultado = escena.Registrar(target,
            Contradiccion("uno") with { Rule = "inventada" },
            Contradiccion("uno") with { Rule = "broken-link" },
            Contradiccion("uno") with { Severity = "error" },
            Contradiccion("uno", "no-existe"),
            Contradiccion("uno", "dos") with { Severity = "warning" });
        CollectionAssert.AreEqual(new[] { 0, 1, 2, 3 }, resultado.Rejected.Select(item => item.Position).ToArray());
        StringAssert.StartsWith(resultado.Rejected[0].Errors.Single(), "rule:");
        StringAssert.StartsWith(resultado.Rejected[1].Errors.Single(), "rule:", "Una regla determinista no se registra como semántica.");
        StringAssert.StartsWith(resultado.Rejected[2].Errors.Single(), "severity:");
        StringAssert.StartsWith(resultado.Rejected[3].Errors.Single(), "pages:");
        var guardado = Assert.ContainsSingle(escena.Lint.List([target]));
        Assert.AreEqual(resultado.Stored.Single().Id, guardado.Id);
        Assert.AreEqual("warning", guardado.Severity);
        Assert.AreEqual(SemanticLintState.Open, guardado.State);
    }

    [TestMethod]
    [Description("LINT-006, LINT-029: el hallazgo se desactualiza al cambiar una de sus páginas, y registrarlo de nuevo lo actualiza")]
    public void Lint029_SeDesactualizaCuandoCambiaUnaDeSusPaginas()
    {
        using var escena = new Escena();
        var primero = escena.Confirmar();
        var id = escena.Registrar(primero, Contradiccion("dos", "uno")).Stored.Single().Id;

        escena.Escribir("lejos", "Otra cosa.");
        var ajeno = escena.Confirmar();
        Assert.IsFalse(escena.Lint.Find(id, [ajeno])!.Outdated, "Un cambio en otra página no le afecta.");

        escena.Escribir("uno", "Corregido.");
        var cambiado = escena.Confirmar();
        var viejo = escena.Lint.Find(id, [cambiado])!;
        Assert.IsTrue(viejo.Outdated);
        Assert.IsFalse(viejo.IsCurrent && LintListing.Filter([viejo], new(IncludeOutdated: false)).Any());

        var otraVez = escena.Registrar(cambiado, Contradiccion("uno", "casa:dos")).Stored.Single();
        Assert.AreEqual((id, "updated"), (otraVez.Id, otraVez.Result), "El orden y el prefijo del propio vault no cambian la identidad.");
        Assert.IsFalse(escena.Lint.Find(id, [cambiado])!.Outdated);
    }

    [TestMethod]
    [Description("LINT-028, LINT-030: un descartado no reaparece mientras sus páginas no cambien")]
    public void Lint030_UnDescartadoSoloReapareceSiCambianSusPaginas()
    {
        using var escena = new Escena();
        var target = escena.Confirmar();
        var id = escena.Registrar(target, Contradiccion("uno")).Stored.Single().Id;
        Assert.IsNull(escena.Lint.SetState(id, SemanticLintState.Resolved, [target], from: SemanticLintState.Discarded));
        Assert.AreEqual(SemanticLintState.Discarded, escena.Lint.SetState(id, SemanticLintState.Discarded, [target])!.State);

        Assert.AreEqual("kept_discarded", escena.Registrar(target, Contradiccion("uno")).Stored.Single().Result);
        Assert.AreEqual(SemanticLintState.Discarded, escena.Lint.Find(id, [target])!.State);

        escena.Escribir("uno", "Cambia.");
        var nuevo = escena.Confirmar();
        Assert.AreEqual("updated", escena.Registrar(nuevo, Contradiccion("uno")).Stored.Single().Result);
        Assert.AreEqual(SemanticLintState.Open, escena.Lint.Find(id, [nuevo])!.State);
    }

    [TestMethod]
    [Description("LINT-023, LINT-026: el alcance es lo cambiado y sus vecinas desde el último cierre; un cierre custom no lo mueve")]
    public void Lint023_ElAlcanceParteDelUltimoCierre()
    {
        using var escena = new Escena();
        var primero = escena.Confirmar();
        var entero = escena.Lint.Scope(primero, escena.Snapshot.Graph!);
        Assert.IsTrue(entero.FullVault);
        Assert.HasCount(5, entero.Pages);
        Assert.IsTrue(escena.Lint.Close(primero.Vault, primero.Commit, SemanticLintScopes.Default));
        Assert.IsNull(escena.Lint.Close(primero.Vault, new string('0', 40), SemanticLintScopes.Default));

        escena.Escribir("uno", "Cambia.");
        var segundo = escena.Confirmar();
        Assert.IsFalse(escena.Lint.Close(segundo.Vault, segundo.Commit, SemanticLintScopes.Custom));
        Assert.AreEqual(SemanticLintScopes.Custom, escena.Lint.LastClose("casa")!.Scope);
        var alcance = escena.Lint.Scope(segundo, escena.Snapshot.Graph!);
        Assert.IsFalse(alcance.FullVault);
        Assert.AreEqual(primero.Commit, alcance.SinceCommit);
        CollectionAssert.AreEqual(new[] { new SemanticScopePage("enlaza", "neighbor"), new SemanticScopePage("uno", "changed") },
            alcance.Pages.ToArray());
    }

    [TestMethod]
    [Description("LINT-017 a LINT-020: una excepción acepta sus hallazgos con motivo, y la que no cubre ninguno se avisa")]
    public void Lint019_LasExcepcionesAceptanSusHallazgosYSeAvisaDeLasQueSobran()
    {
        using var escena = new Escena();
        escena.Escribir("rota", "[[ausente]] y [[perdida]]");
        escena.Fixture.Write("casa/vault.yaml", """
            version: 1
            language: es
            lint:
              exceptions:
                - rule: broken-link
                  path: wiki/rota.md
                  item: ausente
                  reason: Se escribirá
                - rule: orphan-page
                  path: wiki/ya-no-esta.md
                  reason: Sobra
            """.ReplaceLineEndings("\n") + "\n");
        escena.Fixture.Commit();
        var hallazgos = new DeterministicLint([new("contenido", escena.Fixture.Repo)], escena.Fixture.State).Run().Snapshot!.Findings;

        var rotos = hallazgos.Where(item => item.Rule == "broken-link").ToArray();
        Assert.HasCount(2, rotos);
        Assert.AreEqual("Se escribirá", rotos.Single(item => item.Accepted is not null).Accepted!.Reason);
        Assert.AreEqual("wiki/ya-no-esta.md", Assert.ContainsSingle(hallazgos.Where(item => item.Rule == "unused-exception")).Details!["path"]);
        Assert.AreEqual(1, LintListing.Filter(hallazgos, new(Rules: ["broken-link"])).Count());
        Assert.AreEqual(2, LintListing.Filter(hallazgos, new(Rules: ["broken-link"], IncludeAccepted: true)).Count());
        Assert.AreEqual(hallazgos.Count(item => item.Severity == "warning" && item.Accepted is null),
            LintListing.Counts(hallazgos, "casa").GetValueOrDefault("warning"), "Los aceptados no cuentan (LINT-035).");
    }

    [TestMethod]
    [Description("AC1 (§15): el estado de lint que dejó v0 se sigue leyendo, y el lint semántico empieza vacío")]
    public void V0_ElEstadoDeLintAnteriorSeConservaAlActualizar()
    {
        using var escena = new Escena();
        var commit = escena.Confirmar().Commit;
        var fichero = Path.Combine(escena.Fixture.State, "instalacion.db");
        using (var conexion = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={fichero};Pooling=False"))
        {
            conexion.Open();
            using var orden = conexion.CreateCommand();
            orden.CommandText = "CREATE TABLE lint_state(version INTEGER PRIMARY KEY, snapshot TEXT NOT NULL); INSERT INTO lint_state VALUES(1, $json);";
            orden.Parameters.AddWithValue("$json", $$$"""
                {"snapshot":{"computed_at":"2026-01-01T00:00:00+00:00","commits":{"contenido":"{{{commit}}}"},"findings":[{"id":"abc",
                "rule":"broken-link","severity":"warning","message":"No existe.","repo":"contenido","vault":"casa","path":"wiki/uno.md",
                "commit":"{{{commit}}}","line":4,"details":{"element":"ausente"},"kind":"deterministic"}]}}
                """);
            orden.ExecuteNonQuery();
        }
        var lint = DeterministicLint.ForInstallation([new("contenido", escena.Fixture.Repo)], fichero);
        var anterior = Assert.ContainsSingle(lint.ReadStatus().Snapshot!.Findings);
        Assert.IsTrue(anterior.IsCurrent);
        Assert.AreEqual("ausente", anterior.Item);
        Assert.IsNull(lint.Run().Error);
        var semantico = new SemanticLint(fichero);
        Assert.IsEmpty(semantico.List([escena.ReadingWorldTarget(commit)]));
        Assert.IsNull(semantico.LastClose("casa"));
    }

    [TestMethod]
    [Description("UI-050: añadir una excepción conserva los comentarios y el formato de vault.yaml")]
    [DataRow("version: 1\nlanguage: es\n", DisplayName = "sin lint")]
    [DataRow("version: 1\nlanguage: es # idioma\nlint:\n  exceptions:\n    - rule: orphan-page\n      path: wiki/a.md\n      reason: Vale\n\n# final\ntitle: Casa\n", DisplayName = "lista de bloque")]
    [DataRow("version: 1\nlanguage: es\nlint: {exceptions: []}\n", DisplayName = "lista de flujo")]
    [DataRow("version: 1\nlanguage: es\nlint: {}\n", DisplayName = "lint vacío")]
    [DataRow("version: 1\nlint:\n  exceptions: [{rule: orphan-page, path: wiki/a.md, reason: \"]\"}] # nota\nlanguage: es\n", DisplayName = "lista de flujo con otra")]
    public void Ui050_AnadirUnaExcepcionSoloCambiaLoQueSePide(string yaml)
    {
        var excepcion = new VaultLintException("broken-link", "wiki/b.md", "casa: \"rara\"", "Motivo: con # y 'comillas'");
        var nuevo = LintExceptionText.Add(yaml, excepcion);
        Assert.IsNotNull(nuevo);
        Assert.AreEqual(excepcion, new VaultLoader().LoadText(nuevo).Config!.Lint!.Exceptions[^1]);
        if (yaml.Contains("# nota"))
        {
            Assert.Contains("# nota\nlanguage: es\n", nuevo);
        }
        if (!yaml.Contains('{'))
        {
            var resto = nuevo.Split('\n').ToList();
            foreach (var linea in yaml.Split('\n'))
            {
                Assert.IsTrue(resto.Remove(linea), $"Se ha perdido la línea «{linea}».");
            }
        }
        Assert.IsNull(LintExceptionText.Add("version: 1\nlanguage: [\n", excepcion), "Un marcador roto se corrige a mano.");
    }
}
