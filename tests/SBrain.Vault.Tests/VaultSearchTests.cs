using Microsoft.Data.Sqlite;
using SBrain.Vault;

namespace SBrain.Vault.Tests;

[TestClass]
public sealed class VaultSearchTests
{
    [TestMethod]
    public void IndexaCamposWikiYMarkdownInvalidoSinMetadatosInventados()
    {
        using var fixture = new DerivedFixture();
        var vault = fixture.CreateVault("espanol", "es");
        var index = new VaultSearchIndex(vault);
        fixture.Write("espanol/wiki/red/nota.md", DerivedFixture.Note("Camión", """
            # Aprovisionamiento

            Texto de **Pruebas reales** y [[destino-remoto|enlace visible]].

            ```text
            codificable
            ```
            ~~~mermaid
            graph TD
            a[PostgreSQL]
            ~~~
            """, "summary: 'Resumen **contextual** de pruebas'\ntags: [etiqueta]\nextra: { dato: privilegiooculto }\n"));
        fixture.Write("espanol/wiki/averiada.md",
            "---\ntype: concept\ntitle: Título averiado\nlang: de\ntags: [etiqueta]\n---\n**Recuperable**\n");
        fixture.Write("espanol/wiki/sin-marcador.md", "Año bisiesto\n");
        fixture.Write("espanol/index.md", "contenidoexcluido\n");
        fixture.Write("espanol/log.md", "contenidoexcluido\n");
        fixture.Write("espanol/raw/fuente.txt", "contenidoexcluido\n");
        fixture.Write("espanol/wiki/ignorar.txt", "contenidoexcluido\n");
        var commit = fixture.Commit();

        var update = index.Update(commit);
        Assert.IsTrue(update.Rebuilt, update.Status.Error);
        Assert.AreEqual(3, update.UpdatedPages);
        var targets = new[] { new VaultSearchTarget(index, commit) };
        foreach (var term in new[] { "CAMION", "aprovisionamiento", "codificable", "postgresql", "destino-remoto", "\"enlace visible\"" })
        {
            var result = VaultSearch.Query(targets, new(term));
            Assert.IsNull(result.Error, result.Error?.Vaults?.GetValueOrDefault("espanol")?.Error);
            Assert.AreEqual("nota", Assert.ContainsSingle(result.Results).Slug, term);
        }
        var fallback = Assert.ContainsSingle(VaultSearch.Query(targets, new("etiqueta", Types: [PageType.Concept],
            Folder: "wiki/red", Tags: ["etiqueta"], Language: "es")).Results);
        Assert.AreEqual("Resumen contextual de pruebas", fallback.Snippet);
        var plain = Assert.ContainsSingle(VaultSearch.Query(targets, new("\"pruebas reales\"")).Results).Snippet;
        Assert.Contains("Pruebas reales", plain);
        Assert.DoesNotContain("**", plain);
        Assert.DoesNotContain("[[", plain);
        var invalid = Assert.ContainsSingle(VaultSearch.Query(targets, new("averiado")).Results);
        Assert.IsNull(invalid.Title);
        Assert.IsNull(invalid.Type);
        Assert.IsNull(invalid.Summary);
        Assert.Contains("averiado", invalid.Snippet);
        Assert.IsEmpty(VaultSearch.Query(targets, new("recuperable", Types: [PageType.Concept])).Results);
        Assert.IsEmpty(VaultSearch.Query(targets, new("recuperable", Tags: ["etiqueta"])).Results);
        Assert.AreEqual("sin-marcador", Assert.ContainsSingle(VaultSearch.Query(targets, new("ano")).Results).Slug);
        Assert.IsEmpty(VaultSearch.Query(targets, new("contenidoexcluido privilegiooculto")).Results);
        Assert.AreEqual(string.Empty, fixture.Git("status", "--porcelain", "--untracked-files=all"));
        Assert.IsTrue(File.Exists(Database(vault)));
        Assert.IsEmpty(Directory.GetFiles(Path.GetDirectoryName(Database(vault))!, "*.tmp.db"));
    }

    [TestMethod]
    public void ConservaRelevanciaFrasesAcentosYOrdenEstableAlFederar()
    {
        using var fixture = new DerivedFixture();
        var es = fixture.CreateVault("a-vault", "es");
        var en = fixture.CreateVault("b-vault", "en");
        fixture.Write("a-vault/wiki/a.md", DerivedFixture.Note("Servidores", "una réplica de alta disponibilidad"));
        fixture.Write("a-vault/wiki/b.md", DerivedFixture.Note("Servidor", "alta y luego disponibilidad"));
        fixture.Write("b-vault/wiki/c.md", DerivedFixture.Note("Cache", "a distributed server with pagination"));
        fixture.Write("b-vault/wiki/d.md", DerivedFixture.Note("Mirrors", "a distributed server with pagination"));
        var commit = fixture.Commit();
        var indexes = new[] { new VaultSearchIndex(es), new VaultSearchIndex(en) };
        var targets = indexes.Select(item => new VaultSearchTarget(item, commit)).ToArray();
        foreach (var index in indexes)
        {
            var update = index.Update(commit);
            Assert.AreEqual(SearchIndexAvailability.Current, update.Status.Availability, update.Status.Error);
        }

        CollectionAssert.AreEqual(new[] { "a", "b" }, Slugs("servidores"));
        CollectionAssert.AreEqual(new[] { "a" }, Slugs("\"alta disponibilidad\""));
        CollectionAssert.AreEqual(new[] { "c", "d" }, Slugs("servers"));
        var federated = VaultSearch.Query(targets.Reverse(), new("servidores servers", Limit: 2));
        CollectionAssert.AreEqual(new[] { "a", "b" }, federated.Results.Select(hit => hit.Slug).ToArray());
        Assert.IsTrue(federated.HasMore);
        var second = VaultSearch.Query(targets, new("servidores servers", Limit: 2, Offset: 2));
        CollectionAssert.AreEqual(new[] { "c", "d" }, second.Results.Select(hit => hit.Slug).ToArray());
        Assert.IsFalse(second.HasMore);
        CollectionAssert.AreEquivalent(new[] { "a", "b" }, Slugs("AND:^servidores*"));
        Assert.AreEqual("invalid-arguments", VaultSearch.Query(targets, new(" ** ()\"!\" ")).Error?.Code);
        Assert.AreEqual("invalid-arguments", VaultSearch.Query(targets, new("servers", Folder: "wiki")).Error?.Code);

        string[] Slugs(string query)
        {
            var result = VaultSearch.Query(targets, new(query));
            Assert.IsNull(result.Error, result.Error?.Message);
            return result.Results.Select(hit => hit.Slug).ToArray();
        }
    }

    [TestMethod]
    public void ActualizaCambiosYIdiomaHeredadoSinServirUnaRevisionAtrasada()
    {
        using var fixture = new DerivedFixture();
        var vault = fixture.CreateVault("cuaderno", "es");
        var index = new VaultSearchIndex(vault);
        fixture.Write("cuaderno/wiki/original.md", DerivedFixture.Note("Original", "vieja rotación"));
        fixture.Write("cuaderno/wiki/solo.md", DerivedFixture.Note("Fuente", "hablar heredado"));
        fixture.Write("cuaderno/wiki/explicita.md", DerivedFixture.Note("Referencia", "hablar explícito", "lang: es\n"));
        fixture.Write("cuaderno/wiki/borrar.md", DerivedFixture.Note("Borrar", "obsoleta"));
        var before = fixture.Commit();
        Assert.IsTrue(index.Update(before).Rebuilt);

        File.Move(fixture.Prepare("cuaderno/wiki/original.md"), fixture.Prepare("cuaderno/wiki/movida.md"));
        fixture.Write("cuaderno/wiki/movida.md", DerivedFixture.Note("Renombrada", "nueva rotación"));
        File.Delete(fixture.Prepare("cuaderno/wiki/borrar.md"));
        fixture.Write("cuaderno/wiki/nueva.md", DerivedFixture.Note("Añadida", "nueva materia"));
        fixture.Write("cuaderno/vault.yaml", "version: 1\nlanguage: en\n");
        var after = fixture.Commit();
        Assert.AreEqual(SearchIndexAvailability.Outdated, index.GetStatus(after).Availability);
        Assert.AreEqual("index-unavailable", Query(after, "vieja").Error?.Code);

        var updated = index.Update(after);
        Assert.AreEqual(SearchIndexAvailability.Current, updated.Status.Availability, updated.Status.Error);
        Assert.IsFalse(updated.Rebuilt);
        Assert.AreEqual(3, updated.UpdatedPages);
        Assert.AreEqual(2, updated.RemovedPages);
        Assert.IsEmpty(Query(after, "vieja obsoleta").Results);
        CollectionAssert.AreEquivalent(new[] { "movida", "nueva" }, Query(after, "nueva").Results.Select(hit => hit.Slug).ToArray());
        Assert.AreEqual("solo", Assert.ContainsSingle(Query(after, "hablar", "en").Results).Slug);
        Assert.AreEqual("explicita", Assert.ContainsSingle(Query(after, "hablando", "es").Results).Slug);
        Assert.IsEmpty(Query(after, "hablando", "en").Results);

        fixture.Write("cuaderno/wiki/ilegible.md", [0xff, 0xfe, 0x00]);
        var invalid = fixture.Commit();
        var failure = index.Update(invalid);
        Assert.AreEqual(SearchIndexAvailability.Unavailable, failure.Status.Availability);
        Assert.Contains("UTF-8", failure.Status.Error!);
        Assert.AreEqual(after, failure.Status.IndexedCommit);
        Assert.AreEqual("index-unavailable", Query(invalid, "nueva").Error?.Code);
        Assert.IsEmpty(Query(invalid, "nueva").Results);
        Assert.HasCount(2, Query(after, "nueva").Results);
        Assert.IsNotNull(new VaultLoader().LoadDirectory(vault.FolderPath).Config);

        VaultSearchResult Query(string commit, string query, string? language = null) =>
            VaultSearch.Query([new(index, commit)], new(query, Language: language));
    }

    [TestMethod]
    public void ReconstruyeTrasPerderCorromperDesversionarOReescribirElIndice()
    {
        using var fixture = new DerivedFixture();
        var vault = fixture.CreateVault("cuaderno", "en");
        var index = new VaultSearchIndex(vault);
        var baseCommit = fixture.Git("rev-parse", "HEAD").Trim();
        fixture.Write("cuaderno/wiki/primera.md", DerivedFixture.Note("Primera", "first"));
        var first = fixture.Commit();
        Assert.AreEqual(SearchIndexAvailability.Unavailable, index.GetStatus(first).Availability);
        Assert.IsTrue(index.Update(first).Rebuilt);
        Assert.IsFalse(index.Update(first).Rebuilt);
        File.Delete(Database(vault));
        Assert.IsTrue(index.Update(first).Rebuilt);
        File.WriteAllText(Database(vault), "SQLite dañado");
        Assert.AreEqual(SearchIndexAvailability.Unavailable, index.GetStatus(first).Availability);
        Assert.IsTrue(index.Update(first).Rebuilt);
        using (var sqlite = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = Database(vault), Pooling = false }.ToString()))
        {
            sqlite.Open();
            using var command = sqlite.CreateCommand();
            command.CommandText = "UPDATE meta SET analyzer = -1";
            command.ExecuteNonQuery();
        }
        Assert.IsTrue(index.Update(first).Rebuilt);
        Assert.IsTrue(index.Update(first, rebuild: true).Rebuilt);

        fixture.Git("checkout", "--quiet", "--detach", baseCommit);
        fixture.Write("cuaderno/wiki/segunda.md", DerivedFixture.Note("Segunda", "second"));
        var replacement = fixture.Commit();
        Assert.IsTrue(index.Update(replacement).Rebuilt);
        var hit = Assert.ContainsSingle(VaultSearch.Query([new(index, replacement)], new("first second")).Results);
        Assert.AreEqual("segunda", hit.Slug);
    }

    private static string Database(DiscoveredVault vault) => Path.Combine(vault.FolderPath, ".kb", "search.db");
}
