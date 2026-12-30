using System.Text.Json;
using Microsoft.Data.Sqlite;
using SBrain.Vault;

namespace SBrain.Vault.Tests;

[TestClass]
public sealed class DeterministicLintTests
{
    [TestMethod]
    public void RecalculaReferenciasEntreVaultsYConservaIdentidadesAunqueCambienLasLineas()
    {
        using var fixture = new DerivedFixture();
        fixture.CreateVault("castellano", "es");
        fixture.CreateVault("ingles", "en");
        const string path = "castellano/wiki/origen.md";
        fixture.Write(path, DerivedFixture.Note("Origen", "[[ingles:destino]] y [[ingles:ausente]]"));
        fixture.Write("ingles/wiki/destino.md", DerivedFixture.Note("Destination", "Visible note"));
        fixture.Write("ingles/wiki/averiada.md", "---\ntype: incorrecto\ntitle: Nota\n---\ncontenido\n");
        var firstCommit = fixture.Commit();
        var lint = new DeterministicLint([new("contenido", fixture.Repo)], fixture.State);
        var first = Run(lint);
        var absent = Assert.ContainsSingle(first.Findings.Where(finding => finding.Rule == "broken-link"));
        Assert.AreEqual("warning", absent.Severity);
        Assert.AreEqual("deterministic", absent.Kind);
        Assert.AreEqual(firstCommit, absent.Commit);
        Assert.MatchesRegex("^[0-9a-f]{16}$", absent.Id);
        Assert.IsFalse(first.Findings.Any(finding => finding.Rule == "orphan-page" && finding.Path == "wiki/destino.md"));
        var invalid = Assert.ContainsSingle(first.Findings.Where(finding => finding.Rule == "frontmatter-invalid"));
        Assert.AreEqual("Missing or invalid frontmatter.", invalid.Message);

        fixture.Write(path, DerivedFixture.Note("Origen", "\n\n[[ingles:destino]] y [[ingles:ausente]]"));
        var movedLines = fixture.Commit();
        var moved = Assert.ContainsSingle(Run(lint).Findings.Where(finding => finding.Rule == "broken-link"));
        Assert.AreEqual(absent.Id, moved.Id);
        Assert.AreNotEqual(absent.Line, moved.Line);
        Assert.AreEqual(movedLines, moved.Commit);

        File.Delete(fixture.Prepare("ingles/wiki/destino.md"));
        fixture.Write("ingles/wiki/ausente.md", DerivedFixture.Note("Ahora existe", "Disponible"));
        var lastCommit = fixture.Commit();
        var current = Run(lint);
        var broken = Assert.ContainsSingle(current.Findings.Where(finding => finding.Rule == "broken-link"));
        Assert.AreNotEqual(absent.Id, broken.Id);
        Assert.AreEqual("ingles:destino", broken.Details?["element"]);
        Assert.AreEqual(lastCommit, current.Commits["contenido"]);

        var reopened = new DeterministicLint([new("contenido", fixture.Repo)], fixture.State).ReadStatus();
        Assert.AreEqual(lastCommit, reopened.Snapshot?.Commits["contenido"]);
        Assert.AreEqual(string.Empty, fixture.Git("status", "--porcelain", "--untracked-files=all"));
        using var db = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = Path.Combine(fixture.State, "lint.db"), Mode = SqliteOpenMode.ReadOnly, Pooling = false
        }.ToString());
        db.Open();
        using var command = db.CreateCommand();
        command.CommandText = "SELECT snapshot FROM lint_state";
        using var json = JsonDocument.Parse((string)command.ExecuteScalar()!);
        var serialized = json.RootElement.GetProperty("snapshot").GetProperty("findings").EnumerateArray()
            .Single(finding => finding.GetProperty("id").GetString() == broken.Id);
        Assert.AreEqual("deterministic", serialized.GetProperty("kind").GetString());
        Assert.IsFalse(serialized.TryGetProperty("state", out _));
        Assert.IsFalse(serialized.TryGetProperty("outdated", out _));
    }

    [TestMethod]
    [Description("LINT-036: home sin exactamente una página da un aviso y el vault sigue siendo válido")]
    public void AvisaDeUnaPaginaDeEntradaQueNoExisteOEstaRepetida()
    {
        using var fixture = new DerivedFixture();
        fixture.CreateVault("casa", "es");
        fixture.CreateVault("otro", "es");
        fixture.Write("otro/wiki/inicio.md", DerivedFixture.Note("Inicio de otro", "Texto"));
        var lint = new DeterministicLint([new("contenido", fixture.Repo)], fixture.State);
        LintFinding[] Evaluar(string yaml)
        {
            fixture.Write("casa/vault.yaml", yaml);
            fixture.Commit();
            var findings = Run(lint).Findings;
            Assert.IsFalse(findings.Any(finding => finding.Rule == "vault-invalid"));
            return findings.Where(finding => finding.Rule == "broken-home").ToArray();
        }
        const string Yaml = "version: 1\nlanguage: es\nhome: inicio\n";

        Assert.IsEmpty(Evaluar("version: 1\nlanguage: es\n"));
        var falta = Assert.ContainsSingle(Evaluar(Yaml));
        Assert.AreEqual(("warning", "casa", "vault.yaml", "inicio"), (falta.Severity, falta.Vault, falta.Path, falta.Item));
        fixture.Write("casa/wiki/inicio.md", DerivedFixture.Note("Inicio", "Texto"));
        Assert.IsEmpty(Evaluar(Yaml));
        fixture.Write("casa/wiki/inicio.md", [0xFF, 0xFE]);
        Assert.IsEmpty(Evaluar(Yaml), "Existe aunque no se pueda leer.");
        fixture.Write("casa/wiki/tema/inicio.md", DerivedFixture.Note("Otro inicio", "Texto"));
        Assert.AreEqual(falta.Id, Assert.ContainsSingle(Evaluar(Yaml)).Id);
        var aceptado = Assert.ContainsSingle(Evaluar(Yaml +
            "lint:\n  exceptions:\n    - {rule: broken-home, path: vault.yaml, reason: Pendiente}\n"));
        Assert.IsNotNull(aceptado.Accepted);
    }

    [TestMethod]
    public void ConservaHallazgosMermaidAnteFalloPorBloqueYUltimoEstadoAnteFalloCompleto()
    {
        using var fixture = new DerivedFixture();
        fixture.CreateVault("cuaderno", "es");
        const string wiki = "cuaderno/wiki/diagrama.md";
        var diagrams = """
            Descripción del gráfico.

            ```mermaid
            graph TD
            a-->b
            ```
            ```mermaid
            invalido
            ```
            """;
        fixture.Write(wiki, DerivedFixture.Note("Mapa", diagrams, "engine: mermaid\n", "diagram"));
        var first = fixture.Commit();
        var validator = new StubMermaid();
        var lint = new DeterministicLint([new("contenido", fixture.Repo)], fixture.State, validator);
        var checkedSnapshot = Run(lint);
        var old = Assert.ContainsSingle(checkedSnapshot.Findings.Where(finding => finding.Rule == "mermaid-invalid"));
        Assert.AreEqual("2", old.Details?["element"]);
        Assert.AreEqual(first, old.Commit);

        validator.Available = false;
        fixture.Write(wiki, DerivedFixture.Note("Mapa", "\n" + diagrams, "engine: mermaid\n", "diagram"));
        var unchangedProblem = fixture.Commit();
        var checkFailed = Run(lint);
        Assert.AreEqual(unchangedProblem, checkFailed.Commits["contenido"]);
        Assert.AreEqual(old.Id, Assert.ContainsSingle(checkFailed.Findings.Where(item => item.Rule == "mermaid-invalid")).Id);
        Assert.HasCount(2, checkFailed.Findings.Where(item => item.Rule == "check-failed" && item.Details?["rule"] == "mermaid-invalid"));

        fixture.Write(wiki, "borrador no confirmado");
        var failed = lint.Run();
        Assert.IsNotNull(failed.Error);
        Assert.IsNotNull(failed.FailedAt);
        Assert.AreEqual(checkFailed.ComputedAt, failed.Snapshot?.ComputedAt);
        Assert.AreEqual(unchangedProblem, lint.ReadStatus().Snapshot?.Commits["contenido"]);
        Assert.AreEqual(failed.Error, lint.ReadStatus().Error);
        Assert.AreEqual("borrador no confirmado", File.ReadAllText(fixture.Prepare(wiki)));

        validator.Available = true;
        fixture.Write(wiki, DerivedFixture.Note("Mapa", diagrams.Replace("invalido", "graph TD", StringComparison.Ordinal),
            "engine: mermaid\n", "diagram"));
        fixture.Commit();
        Assert.IsEmpty(Run(lint).Findings.Where(item => item.Rule == "mermaid-invalid" ||
            item.Rule == "check-failed" && item.Details?["rule"] == "mermaid-invalid"));
    }

    [TestMethod]
    public void EvaluaCatalogoEstructuraFuentesYLfsSinModificarGitNiInvocarRemoto()
    {
        using var fixture = new DerivedFixture();
        fixture.CreateVault("cuaderno", "es");
        fixture.Write("cuaderno/wiki/incorrecta.MD", "extensión no conforme");
        fixture.Write("cuaderno/wiki/adicional.txt", "no se admite");
        fixture.Write("cuaderno/schema/fuera.md", "no se admite");
        fixture.Write("cuaderno/schema/AGENTS.md", "---\ntitle: reglas\n---\n" + new string('x', 16_010));
        fixture.Write("cuaderno/log.md", "registro incorrecto");
        fixture.Write("cuaderno/solitario.md", "entrada inesperada");
        fixture.Write("cuaderno/raw/vacia.txt", "");
        fixture.Write("cuaderno/raw/panorama.png", "objeto sintético");
        fixture.Write("cuaderno/wiki/base.md", DerivedFixture.Note("Base", """
            [[otro#falta]] ![[falta.png]] [[mal formado]] [@falta]
            """, "based_on: [no-existe]\n"));
        fixture.Write("cuaderno/wiki/otro.md", DerivedFixture.Note("Otro", "# Sección"));
        fixture.Write(".gitattributes", "*.png -filter\n");
        fixture.Write(".gitignore", ""); // La caché de lint no depende de poder escribir en .kb/.
        fixture.Commit();
        fixture.Write("cuaderno/raw/panorama.png", "bytes modificados externamente");
        var commit = fixture.Commit();
        var lint = new DeterministicLint([new("contenido", fixture.Repo, ["ausente"])], fixture.State, rawMaxBytes: 5);
        var results = Run(lint);
        var expected = new[]
        {
            "gitignore-missing", "gitattributes-missing", "required-file-missing", "unexpected-entry", "index-stale",
            "log-invalid", "file-not-allowed", "invalid-name", "agents-md-invalid", "agents-md-too-long", "link-syntax-invalid",
            "broken-section", "broken-based-on", "broken-citation", "broken-image", "page-without-source", "source-pending",
            "source-without-text", "raw-modified", "lfs-missing", "raw-too-large"
        };
        var ids = results.Findings.Select(item => item.Rule).ToHashSet(StringComparer.Ordinal);
        Assert.IsEmpty(expected.Where(rule => !ids.Contains(rule)), $"Presentes: {string.Join(", ", ids.Order())}. " +
            string.Join("; ", results.Findings.Where(item => item.Rule == "check-failed")
                .Select(item => item.Details?["reason"]).Distinct()));
        Assert.HasCount(36, LintCatalog.Rules.Select(rule => rule.Id).Distinct());
        Assert.IsTrue(results.Findings.All(item => LintCatalog.Rules.Any(rule => rule.Id == item.Rule && rule.Severity == item.Severity)));
        Assert.AreEqual(commit, fixture.Git("rev-parse", "HEAD").Trim());
        Assert.AreEqual(string.Empty, fixture.Git("status", "--porcelain", "--untracked-files=all"));
    }

    [TestMethod]
    [Description("LINT: una página con una lista YAML sin cerrar da frontmatter-invalid y no rompe el lint; la válida no se señala")]
    public void FrontmatterConListaSinCerrarDaFrontmatterInvalidSinExcepcion()
    {
        using var fixture = new DerivedFixture();
        fixture.CreateVault("cuaderno", "es");
        fixture.Write("cuaderno/wiki/rota.md", "---\ntype: concept\ntitle: [sin cerrar\n---\ncontenido\n");
        fixture.Write("cuaderno/wiki/sana.md", DerivedFixture.Note("Sana", "contenido"));
        fixture.Commit();
        var lint = new DeterministicLint([new("contenido", fixture.Repo)], fixture.State);

        var snapshot = Run(lint);

        var invalida = Assert.ContainsSingle(snapshot.Findings.Where(item => item.Rule == "frontmatter-invalid"));
        Assert.AreEqual("wiki/rota.md", invalida.Path);
        Assert.IsFalse(snapshot.Findings.Any(item => item.Rule == "check-failed"),
            string.Join("; ", snapshot.Findings.Where(item => item.Rule == "check-failed").Select(item => item.Details?["reason"])));
    }

    private static LintSnapshot Run(DeterministicLint lint)
    {
        var result = lint.Run();
        Assert.IsNull(result.Error, result.Error);
        Assert.IsNotNull(result.Snapshot);
        return result.Snapshot;
    }

    [TestMethod]
    public void InspeccionaLfsConSkipSmudgeSoloSiElObjetoEstaDisponibleLocalmente()
    {
        using var fixture = new DerivedFixture();
        fixture.CreateVault("cuaderno", "es");
        fixture.Write("cuaderno/raw/sintetico.pdf", "No es un PDF válido");
        fixture.Commit();
        fixture.Git("config", "filter.lfs.process", "git-lfs filter-process --skip");
        Assert.ThrowsExactly<InvalidOperationException>(() => new SourceRepository(fixture.Repo));

        var lint = new DeterministicLint([new("contenido", fixture.Repo)], fixture.State);
        var first = Run(lint);
        var original = Assert.ContainsSingle(first.Findings.Where(item => item.Rule == "source-without-text"));
        Assert.AreEqual("raw/sintetico.pdf", original.Path);
        Assert.IsFalse(first.Findings.Any(item => item.Rule == "check-failed"));

        var directory = fixture.Git("lfs", "env").Split('\n')
            .Single(line => line.StartsWith("LocalMediaDir=", StringComparison.Ordinal))["LocalMediaDir=".Length..].TrimEnd('\r');
        var local = Assert.ContainsSingle(Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories));
        // Evita que git status vuelva a guardar el objeto desde el fichero limpio del checkout.
        fixture.Git("update-index", "--assume-unchanged", "--", "cuaderno/raw/sintetico.pdf");
        File.Move(local, fixture.Prepare(".git/objeto-lfs-oculto"));
        var second = Run(lint);
        var unavailable = Assert.ContainsSingle(second.Findings.Where(item => item.Rule == "check-failed"));
        Assert.AreEqual("source-without-text", unavailable.Details?["rule"]);
        Assert.AreEqual("raw/sintetico.pdf", unavailable.Path);
        Assert.AreEqual(original.Id, Assert.ContainsSingle(second.Findings.Where(item => item.Rule == "source-without-text")).Id);
    }

    private sealed class StubMermaid : IMermaidValidator
    {
        internal bool Available { get; set; } = true;

        public MermaidValidation Validate(string source) => !Available
            ? new(MermaidValidationStatus.Unavailable, "Auxiliar no disponible.")
            : source.Contains("invalido", StringComparison.Ordinal)
                ? new(MermaidValidationStatus.Invalid, "Error sintético del parser.")
                : new(MermaidValidationStatus.Valid);
    }
}
