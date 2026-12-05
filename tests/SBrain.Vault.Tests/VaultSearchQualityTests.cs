using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using SBrain.Vault;

namespace SBrain.Vault.Tests;

[TestClass]
public sealed class VaultSearchQualityTests
{
    public TestContext TestContext { get; set; } = null!;

    [TestMethod]
    public void RecallAt10PorCategoriaSobre64ConsultasEsperadas()
    {
        using var fixture = new DerivedFixture();
        var es = fixture.CreateVault("espanol", "es");
        var en = fixture.CreateVault("ingles", "en");
        var cases = new List<Trial>();
        Add("Exacta", ("quorum", "quorum"), ("postgresql", "postgresql"), ("acueducto", "acueducto"),
            ("kubernetes", "kubernetes"), ("valvula", "valvula"), ("bluetooth", "bluetooth"), ("metadatos", "metadatos"), ("cortafuegos", "cortafuegos"));
        Add("Acentos", ("camion", "Camión"), ("ANO", "año"), ("arbol", "Árbol"), ("cafe", "Café"),
            ("REVISION", "revisión"), ("oceano", "océano"), ("pinguino", "pingüino"), ("area", "Área"));
        Add("Flexión", ("servidores", "servidor"), ("libros", "libro"), ("jardines", "jardín"), ("nodos", "nodo"),
            ("relational", "relations"), ("running", "runs"), ("policies", "policy"), ("connections", "connection"));
        Add("Frase", ("\"alta disponibilidad\"", "alta disponibilidad"), ("\"long term\"", "long term"),
            ("\"banco de pruebas\"", "banco de pruebas"), ("\"fault tolerance\"", "fault tolerance"),
            ("\"plan de guardia\"", "plan de guardia"), ("\"memory pressure\"", "memory pressure"),
            ("\"copia de seguridad\"", "copia de seguridad"), ("\"rapid response\"", "rapid response"));
        Add("Título y etiquetas", ("sismografia", "Sismografía"), ("laguna", "Laguna"), ("archipielago", "Archipiélago"),
            ("hidrologia", "Hidrología"), ("redes", "redes"), ("estela", "estela"), ("orbita", "orbita"), ("penguin", "penguin"));
        Add("Diagrama", ("frontend", "Frontend"), ("quiosco", "Quiosco"), ("subestacion", "Subestación"),
            ("radiotelescopio", "Radiotelescopio"), ("cacheproxy", "CacheProxy"), ("cordillera", "Cordillera"),
            ("compuerta", "Compuerta"), ("arenisca", "Arenisca"));
        Add("Federada", ("radioenlace", "radioenlace"), ("guitarra", "guitarra"), ("volcano", "volcano"),
            ("petroglyph", "petroglyph"), ("cascada", "cascada"), ("packet", "packet"), ("pyrite", "pyrite"), ("sintaxis", "sintaxis"));
        Add("Sinónimos", ("contenedores", "Docker"), ("avión", "aeronave"), ("emergency", "crisis"), ("sueño", "reposo"),
            ("castillo", "fortaleza"), ("bike", "bicycle"), ("fiscal", "tributario"), ("lighthouse", "beacon"));
        Assert.HasCount(64, cases);

        var revision = fixture.Commit();
        var indexes = new[] { new VaultSearchIndex(es), new VaultSearchIndex(en) };
        foreach (var index in indexes)
        {
            var rebuilt = index.Update(revision);
            Assert.IsTrue(rebuilt.Rebuilt, rebuilt.Status.Error);
        }
        var targets = indexes.Select(index => new VaultSearchTarget(index, revision)).ToArray();
        foreach (var category in cases.GroupBy(item => item.Category))
        {
            var found = 0;
            var expected = 0;
            foreach (var trial in category)
            {
                var result = VaultSearch.Query(targets, new(trial.Query, Limit: 10));
                Assert.IsNull(result.Error, result.Error?.Message);
                var hits = result.Results.Select(hit => $"{hit.Vault}:{hit.Slug}").ToHashSet(StringComparer.Ordinal);
                found += trial.Expected.Count(hits.Contains);
                expected += trial.Expected.Length;
            }
            var recall = (double)found / expected;
            TestContext.WriteLine($"{category.Key}: recall@10 = {recall:P1} ({found}/{expected}; {category.Count()} consultas)");
            if (category.Key != "Sinónimos")
            {
                Assert.IsGreaterThanOrEqualTo(0.9, recall, category.Key);
            }
        }

        void Add(string category, params (string Query, string Text)[] pairs)
        {
            for (var i = 0; i < pairs.Length; i++)
            {
                var (query, text) = pairs[i];
                var names = category == "Federada" ? new[] { es.Name, en.Name } : [i < 4 ? es.Name : en.Name];
                var slug = $"nota-{cases.Count}";
                foreach (var name in names)
                {
                    var title = $"Ficha {cases.Count}";
                    var body = $"Lectura de referencia: {text}.";
                    var fields = "";
                    if (category == "Título y etiquetas")
                    {
                        (title, body, fields) = i < 4
                            ? (text, "Contexto sin coincidencia.", "")
                            : (title, "Contexto sin coincidencia.", $"tags: [{text}]\n");
                    }
                    if (category == "Diagrama")
                    {
                        body = $"```mermaid\ngraph TD\n  a[{text}] --> b[Salida]\n```";
                    }
                    fixture.Write($"{name}/wiki/{slug}.md", DerivedFixture.Note(title, body, fields));
                    if (category == "Frase")
                    {
                        // Distractor explícito: mismos términos no contiguos.
                        fixture.Write($"{name}/wiki/ruido-{slug}.md",
                            DerivedFixture.Note("Ruido", string.Join(" otro ", text.Split(' '))));
                    }
                }
                cases.Add(new(category, query, names.Select(name => $"{name}:{slug}").ToArray()));
            }
        }
    }

    [TestMethod]
    [DoNotParallelize]
    [TestCategory("MedicionBusqueda")]
    public void P95De200ConsultasSobre5000PaginasYTiempoDeReconstruccion()
    {
        using var fixture = new DerivedFixture();
        var vault = fixture.CreateVault("referencia", "en");
        var paragraph = string.Join(' ', Enumerable.Repeat("""
            Maintenance schedule, network topology and backups. Dashboards track operating capacity,
            availability, latency and storage; runbooks document each escalation.
            """.ReplaceLineEndings(" "), 60));
        var content = paragraph[..7_940];
        for (var i = 0; i < 5_000; i++)
        {
            fixture.Write($"referencia/wiki/lote-{i / 100}/nota-{i}.md",
                DerivedFixture.Note($"Registro {i}", $"folio{i} grupo{i % 20}\n\n{content}"));
        }
        var revision = fixture.Commit();
        var index = new VaultSearchIndex(vault);
        var timer = Stopwatch.StartNew();
        var rebuild = index.Update(revision);
        timer.Stop();
        Assert.IsTrue(rebuild.Rebuilt, rebuild.Status.Error);
        Assert.AreEqual(5_000, rebuild.UpdatedPages);
        var targets = new[] { new VaultSearchTarget(index, revision) };
        Assert.HasCount(1, VaultSearch.Query(targets, new("folio4999")).Results);
        var samples = new double[200];
        for (var i = 0; i < samples.Length; i++)
        {
            var query = i % 10 == 0 ? "maintenance" : i % 2 == 0 ? $"grupo{i % 20}" : $"folio{i * 23}";
            var start = Stopwatch.GetTimestamp();
            var result = VaultSearch.Query(targets, new(query, Limit: 10));
            samples[i] = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            Assert.IsNull(result.Error, result.Error?.Message);
            Assert.HasCount(i % 2 == 0 ? 10 : 1, result.Results);
        }

        Array.Sort(samples);
        var p95 = samples[189];
        TestContext.WriteLine(string.Create(CultureInfo.InvariantCulture,
            $"5 000 páginas (~8 000 caracteres/página), 200 consultas calentadas, p95 {p95:F2} ms; reconstrucción {timer.Elapsed.TotalSeconds:F2} s. {RuntimeInformation.OSDescription} {RuntimeInformation.ProcessArchitecture}; .NET {Environment.Version}; {Environment.ProcessorCount} CPU lógicas visibles."));
        Assert.IsLessThan(300, p95, "Objetivo local SRCH-026 (núcleo, no ensayo de servicio NFR-002/003).");
        Assert.IsLessThan(TimeSpan.FromMinutes(2), timer.Elapsed, "Objetivo local de reconstrucción NFR-009.");
    }

    private sealed record Trial(string Category, string Query, string[] Expected);
}
