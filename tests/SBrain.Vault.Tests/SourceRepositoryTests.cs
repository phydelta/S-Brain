using System.Diagnostics;
using System.Globalization;
using System.IO.Compression;
using System.Text;
using SBrain.Vault;

namespace SBrain.Vault.Tests;

[TestClass]
public sealed class SourceRepositoryTests
{
    [TestMethod]
    [Description("VAULT-021 a VAULT-023, BIN-002 y BIN-004, ING-002 a ING-004")]
    public void Register_DerivaSlugYConservaBytesSinIncluirOtrosCambios()
    {
        using var repo = new SourceFixture();
        repo.Write("sin-confirmar.txt", "cambio independiente"u8);
        repo.Git("add", "sin-confirmar.txt");
        byte[] input = "uno\r\ndos\r\n"u8.ToArray();
        var result = repo.Register("Gestión de cambios.TXT", input, "año/ediciones", note: "Primera línea\n\nSegunda línea");

        var source = result.Source!;
        Assert.AreEqual("gestion-de-cambios", source.CiteKey);
        Assert.AreEqual("raw/año/ediciones/gestion-de-cambios.txt", source.Path);
        Assert.IsFalse(source.UsesLfs);
        Assert.AreEqual("Primera línea\n\nSegunda línea", source.IngestNote);
        Assert.AreEqual("source(personal): gestion-de-cambios", repo.Git("log", "-1", "--format=%s"));
        var changed = repo.Git("diff-tree", "--no-commit-id", "--name-only", "-r", "-z", "HEAD");
        Assert.AreEqual($"personal/index.md\0personal/log.md\0personal/{source.Path}\0", changed);
        var generated = new VaultRepository(repo.Path);
        var snapshot = generated.ReadLog(repo.Vault);
        var entry = Assert.ContainsSingle(snapshot.Log.Entries);
        Assert.IsTrue(snapshot.Log.IsValid);
        Assert.AreEqual("register", entry.Operation);
        Assert.AreEqual(DateOnly.FromDateTime(source.RegisteredAt.DateTime), entry.Date);
        Assert.AreEqual(source.Path, entry.Title);
        Assert.AreEqual(source.CiteKey, entry.Fields["source"]);
        Assert.AreEqual(result.Commit, generated.FindLogEntryCommit(repo.Vault, snapshot, entry));
        Assert.AreEqual("sin-confirmar.txt", repo.Git("diff", "--cached", "--name-only"));
        using var original = repo.Store.OpenOriginal(repo.Vault, source.CiteKey);
        CollectionAssert.AreEqual(input, Bytes(original));
        Assert.AreEqual("uno\r\ndos\r\n", repo.Store.ReadText(repo.Vault, source.CiteKey).Parts.Single().Text);
        Assert.AreEqual(source, repo.Store.ReadCatalog(repo.Vault).Find(source.CiteKey));
    }

    [TestMethod]
    [Description("VAULT-022, VAULT-023, BIN-006, BIN-011, BIN-012 e ING-002")]
    public void Register_AcumulaErroresYSenalaCiteKeyDelDuplicado()
    {
        using var repo = new SourceFixture();
        repo.Write("personal/raw/a/primera.txt", "original"u8);
        repo.Commit("alta externa");
        var limited = new SourceRepository(repo.Path, 7);
        var head = repo.Git("rev-parse", "HEAD");
        using var input = new MemoryStream("original"u8.ToArray());
        var result = limited.Register(repo.Vault, new SourceRegistration("fichero.extensión", input, "assets", "primera",
            new string('á', 2001)));

        CollectionAssert.AreEqual(
            new[] { "invalid-source-extension", "invalid-source-folder", "invalid-ingest-note", "duplicate-source-name",
                "source-too-large", "duplicate-source-content" },
            result.Errors.Select(error => error.Code).ToArray());
        Assert.AreEqual("primera", result.Errors[^1].ExistingCiteKey);
        Assert.IsNull(result.Commit);
        Assert.AreEqual(head, repo.Git("rev-parse", "HEAD"));
        Assert.AreEqual(string.Empty, repo.Git("status", "--porcelain"));
    }

    [TestMethod]
    [Description("IDX-016, IDX-018 e IDX-026: conserva el registro previo y no pisa un conflicto local")]
    public void Register_AnadeAlLogDanadoConfirmadoPeroNoPisaCambiosPreparados()
    {
        using var repo = new SourceFixture();
        const string logPath = "personal/log.md";
        var file = repo.Write(logPath, "registro antiguo sin gramática"u8);
        repo.Commit("edición externa de log.md");
        var registered = repo.Register("apunte.txt", "contenido"u8.ToArray());
        var log = new VaultRepository(repo.Path).ReadLog(repo.Vault).Log;
        Assert.IsFalse(log.IsValid);
        var entry = Assert.ContainsSingle(log.Entries);
        Assert.AreEqual("apunte", entry.Fields["source"]);
        Assert.StartsWith("registro antiguo sin gramática\n\n## [", repo.Git("show", "HEAD:personal/log.md"));

        File.AppendAllText(file, "\nEdición pendiente\n");
        repo.Git("add", logPath);
        Assert.Throws<IOException>(() => repo.Register("otro.txt", "segundo contenido"u8.ToArray()));
        Assert.AreEqual(registered.Commit, repo.Git("rev-parse", "HEAD"));
        Assert.AreEqual($"M  {logPath}", repo.Git("status", "--porcelain"));
        Assert.EndsWith("\nEdición pendiente\n", File.ReadAllText(file));
        Assert.IsFalse(File.Exists(Path.Combine(repo.Vault.FolderPath, "raw", "otro.txt")));
    }

    [TestMethod]
    [Description("VAULT-024 y BIN-015: no sobrescribir ni reutilizar un fichero de raw retirado externamente")]
    public void Register_NoSobrescribeFicherosNiReutilizaRutasHistoricas()
    {
        using var repo = new SourceFixture();
        var file = repo.Write("personal/raw/a.txt", "original"u8);
        var rejected = repo.Register("a.txt", "contenido distinto"u8.ToArray());
        Assert.AreEqual("raw-immutable", rejected.Errors.Single().Code);
        Assert.AreEqual("original", File.ReadAllText(file));

        repo.Commit("alta externa");
        File.Delete(file);
        repo.Commit("retirada externa");
        Assert.AreEqual("raw-immutable", repo.Register("a.txt", "otro"u8.ToArray()).Errors.Single().Code);
        Assert.IsFalse(File.Exists(file));
    }

    [TestMethod]
    [Description("BIN-011 y BIN-012: admite el límite exacto, excluye assets y distingue vaults")]
    public void Register_LimiteExactoYDuplicadoSoloEntreFuentesDelMismoVault()
    {
        using var repo = new SourceFixture();
        var other = repo.AddVault("otro");
        repo.Write("personal/raw/assets/ayuda.txt", "igual"u8);
        repo.Commit("alta de recurso");
        var limited = new SourceRepository(repo.Path, 5);
        using var first = new MemoryStream("igual"u8.ToArray());
        using var second = new MemoryStream("igual"u8.ToArray());
        using var over = new MemoryStream("mayor!"u8.ToArray());
        Assert.AreEqual(5L, limited.Register(repo.Vault, new SourceRegistration("1.TXT", first)).Source!.Size);
        Assert.AreEqual("otro", limited.Register(other, new SourceRegistration("1.TXT", second)).Source!.Vault);
        Assert.AreEqual("source-too-large", limited.Register(other, new SourceRegistration("2.TXT", over)).Errors.Single().Code);
        Assert.HasCount(1, limited.ReadCatalog(repo.Vault).Sources);
    }

    [TestMethod]
    [Description("BIN-001, BIN-008 y BIN-012: Git LFS real, descarga local bajo demanda y detección por hash del puntero")]
    public void Lfs_PublicaYLeeOriginalEnClonSinSmudge()
    {
        using var repo = new SourceFixture();
        var remote = repo.MakeRemote("origin");
        var data = new byte[] { 0, 34, 255, 1, 2, 3 };
        var result = repo.Register("recurso.DAT", data, publication: new SourcePublicationTarget("origin", "main"));
        Assert.IsTrue(result.Published, result.PublicationError);
        Assert.IsTrue(result.Source!.UsesLfs);
        var pointer = repo.Git("show", "HEAD:personal/raw/recurso.dat");
        Assert.StartsWith("version https://git-lfs.github.com/spec/v1\n", pointer);
        Assert.Contains($"oid sha256:{result.Source.Sha256}", pointer);
        Assert.AreEqual(result.Commit, repo.Git($"--git-dir={remote}", "rev-parse", "refs/heads/main"));

        var clone = repo.CloneWithoutSmudge(remote);
        var cloneStore = new SourceRepository(clone);
        var cloneVault = new VaultDiscoverer().DiscoverRepository(clone).Vaults.Single();
        Assert.AreEqual(pointer.TrimEnd(), File.ReadAllText(System.IO.Path.Combine(clone, "personal", "raw", "recurso.dat")).TrimEnd());
        using var input = new MemoryStream(data);
        var duplicate = cloneStore.Register(cloneVault, new SourceRegistration("otra.dat", input));
        Assert.AreEqual("recurso", duplicate.Errors.Single().ExistingCiteKey);
        using var original = cloneStore.OpenOriginal(cloneVault, "recurso");
        CollectionAssert.AreEqual(data, Bytes(original));
    }

    [TestMethod]
    [Description("BIN-008 y BIN-010: un fallo de publicación no borra el commit ni permite servir punteros")]
    public void Lfs_ConservaRegistroSiFallaPushYNuncaDevuelvePuntero()
    {
        using var repo = new SourceFixture();
        repo.Git("remote", "add", "ausente", new Uri(System.IO.Path.Combine(repo.Path, "ausente.git")).AbsoluteUri);
        var result = repo.Register("material.dat", [1, 2, 3], publication: new SourcePublicationTarget("ausente", "main"));
        Assert.IsFalse(result.Published);
        Assert.IsTrue(result.PendingPublication);
        Assert.IsNotNull(result.PublicationError);
        Assert.AreEqual(result.Commit, repo.Git("rev-parse", "HEAD"));
        var source = result.Source!;
        Assert.IsNotNull(repo.Store.ReadCatalog(repo.Vault).Find(source.CiteKey));

        File.Delete(repo.FindLfsObject(source.Sha256));
        var error = Assert.ThrowsExactly<IOException>(() => repo.Store.OpenOriginal(repo.Vault, source.CiteKey));
        Assert.Contains("no está disponible", error.Message);
        var pointer = repo.Git("show", "HEAD:personal/raw/material.dat");
        Assert.AreEqual("source-is-lfs-pointer", repo.Register("otra.txt", Encoding.UTF8.GetBytes(pointer)).Errors.Single().Code);
    }

    [TestMethod]
    [Description("BIN-001 y BIN-008: el blob vacío es la representación nativa de LFS para cero bytes")]
    public void Lfs_EntregaBinarioVacioSinConfundirloConObjetoAusente()
    {
        using var repo = new SourceFixture();
        var result = repo.Register("vacio.bin", []);
        Assert.IsTrue(result.Source!.UsesLfs);
        Assert.AreEqual(0L, result.Source.Size);
        Assert.IsEmpty(repo.Store.ReadCatalog(repo.Vault).Diagnostics);
        using var original = repo.Store.OpenOriginal(repo.Vault, "vacio");
        Assert.AreEqual(0, Bytes(original).Length);
    }

    [TestMethod]
    [Description("ING-003: un commit fallido no altera otro trabajo ni deja una fuente parcial")]
    public void Register_RetiraSoloSuFicheroSiGitNoConfirmaElCommit()
    {
        using var repo = new SourceFixture();
        var head = repo.Git("rev-parse", "HEAD");
        repo.Write("trabajo-ajeno.txt", "no se debe tocar"u8);
        repo.Git("add", "trabajo-ajeno.txt");
        repo.Git("config", "--local", "commit.gpgsign", "true");
        repo.Git("config", "--local", "gpg.program", "sbrain-gpg-inexistente");

        Assert.Throws<IOException>(() => repo.Register("fallido.txt", "fuente"u8.ToArray()));
        Assert.AreEqual(head, repo.Git("rev-parse", "HEAD"));
        Assert.AreEqual("A  trabajo-ajeno.txt", repo.Git("status", "--porcelain"));
        Assert.IsNull(repo.Store.ReadCatalog(repo.Vault).Find("fallido"));
    }

    [TestMethod]
    [Description("VAULT-024 y BIN-013: comprueba historia y almacenamiento también para assets")]
    public void Catalog_DiagnosticaCambiosExternosYNoResuelveIdentidadesAmbiguas()
    {
        using var repo = new SourceFixture();
        repo.Write("personal/raw/a/ambiguo.txt", "fuente a"u8);
        repo.Write("personal/raw/b/ambiguo.txt", "fuente b"u8);
        repo.Write("personal/raw/assets/imagen.dat", new byte[] { 9, 8, 7 });
        repo.Write("personal/raw/MAYUS.TXT", "nombre no válido"u8);
        repo.Commit("alta externa");
        repo.Write("personal/raw/assets/imagen.dat", new byte[] { 1, 2, 3 });
        repo.Write("personal/raw/a/ambiguo.txt", "fuente modificada"u8);
        var blob = repo.Git("hash-object", "-w", "--no-filters", "personal/raw/assets/imagen.dat");
        repo.Git("update-index", "--cacheinfo", $"100644,{blob},personal/raw/assets/imagen.dat");
        repo.Git("add", "personal/raw/a/ambiguo.txt");
        repo.Git("commit", "-m", "edición externa");

        var catalog = repo.Store.ReadCatalog(repo.Vault);
        Assert.IsNull(catalog.Find("ambiguo"));
        Assert.HasCount(2, catalog.Sources);
        Assert.HasCount(2, catalog.Diagnostics.Where(diagnostic => diagnostic.Code == "duplicate-source-name").ToArray());
        Assert.HasCount(2, catalog.Diagnostics.Where(diagnostic => diagnostic.Code == "raw-modified").ToArray());
        Assert.Contains(("lfs-missing", "raw/assets/imagen.dat"), catalog.Diagnostics.Select(d => (d.Code, d.Path)));
        Assert.Contains(("invalid-source-name", "raw/MAYUS.TXT"), catalog.Diagnostics.Select(d => (d.Code, d.Path)));
    }

    [TestMethod]
    [Description("BIN-003, BIN-005, BIN-007 y BIN-013: configuración y lint de LFS")]
    public void Attributes_CompletaReglasSinBorrarLasAjenasYDiagnosticaLfsFueraDeRaw()
    {
        using var repo = new SourceFixture();
        repo.Write(".gitattributes", "*.png filter=lfs diff=lfs merge=lfs -text\n"u8);
        repo.Write("personal/wiki/ajeno.png", [3, 5, 7]);
        repo.Commit("atributos externos");
        Assert.AreEqual("lfs-attributes-missing", repo.Store.ReadCatalog(repo.Vault).Diagnostics.Single().Code);
        Assert.AreEqual("personal/wiki/ajeno.png", repo.Store.InspectUnexpectedLfs().Single().Path);
        Assert.IsTrue(repo.Store.EnsureAttributes());
        Assert.IsFalse(repo.Store.EnsureAttributes());
        Assert.StartsWith("*.png filter=lfs", File.ReadAllText(System.IO.Path.Combine(repo.Path, ".gitattributes")));
        repo.Commit("reglas del vault");
        Assert.IsEmpty(repo.Store.ReadCatalog(repo.Vault).Diagnostics);
        Assert.AreEqual("personal/raw/sin-extension: filter: lfs", repo.Git("check-attr", "filter", "--", "personal/raw/sin-extension"));
        Assert.AreEqual("personal/wiki/pagina.md: filter: unspecified", repo.Git("check-attr", "filter", "--", "personal/wiki/pagina.md"));

        repo.Git("config", "--local", "filter.lfs.process", "filtro-no-configurado");
        var error = Assert.ThrowsExactly<InvalidOperationException>(() => new SourceRepository(repo.Path));
        Assert.Contains("no está configurado", error.Message);
    }

    [TestMethod]
    [Description("ING-017 a ING-020: pendientes por fecha, resúmenes del mismo vault y citas cruzadas")]
    public void Pending_SoloResumenValidoDelMismoVaultQuitaLaFuente()
    {
        using var repo = new SourceFixture();
        var other = repo.AddVault("otro");
        repo.Date = "2025-01-03T12:00:00+00:00";
        repo.Write("personal/raw/zeta.txt", "primero"u8);
        repo.Git("add", "personal/raw/zeta.txt");
        repo.Git("commit", "-m", "source(personal): zeta", "-m", "nota", "-m",
            "S-Brain-Operation: register-source\nS-Brain-Vault: personal\nS-Brain-Source: zeta");
        repo.Date = "2025-01-04T12:00:00+00:00";
        repo.Write("personal/raw/alfa.dat", [1, 2, 3]);
        repo.Commit("alta posterior");
        repo.Write("personal/raw/assets/recurso.txt", "no es fuente"u8);
        repo.Commit("recurso auxiliar");
        var zeta = new SourceReference("personal", "zeta");
        var alfa = new SourceReference("personal", "alfa");
        SourcePageEvidence[] pages = [new("otro", "cita", zeta, [zeta]), new("personal", "resumen", alfa, [zeta])];

        var item = repo.Store.ListPending([repo.Vault, other], pages).Single();
        Assert.AreEqual("zeta", item.Source.CiteKey);
        Assert.AreEqual("nota", item.Source.IngestNote);
        Assert.IsTrue(item.HasText);
        CollectionAssert.AreEqual(new[] { ("otro", "cita"), ("personal", "resumen") }, item.CitedBy.ToArray());

        var withoutValidSummary = repo.Store.ListPending([repo.Vault], pages[..1]);
        CollectionAssert.AreEqual(new[] { "zeta", "alfa" }, withoutValidSummary.Select(value => value.Source.CiteKey).ToArray());
        Assert.IsFalse(withoutValidSummary[1].HasText);
        Assert.Contains("no tiene extractor", withoutValidSummary[1].NoTextReason!);
    }

    [TestMethod]
    [Description("ING-007 a ING-016: extractores locales, paginación y estados sin texto")]
    public void Text_ExtraePdfDocxHtmlYConservaPaginasYCaracteres()
    {
        using var repo = new SourceFixture();
        var pdfReceipt = repo.Register("informe.pdf", TinyPdf("Primera", "", "Tercera"));
        Assert.AreEqual(3, pdfReceipt.Text!.TotalPages);
        var pdf = repo.Store.ReadText(repo.Vault, "informe");
        Assert.Contains("Primera", pdf.ByPages(1, 1).Parts.Single().Text);
        Assert.AreEqual(2, pdf.ByPages(1, 1).NextPage);
        Assert.AreEqual(2, pdf.ByPages(2, 2).Parts.Single().Page);
        Assert.AreEqual(string.Empty, pdf.ByPages(2, 2).Parts.Single().Text.Trim());
        Assert.AreEqual(3, pdf.ByPages(3, 3).Parts.Single().Page);
        Assert.Contains("Tercera", pdf.ByPages(3, 3).Parts.Single().Text);
        Assert.AreEqual(pdfReceipt.Text.TotalCharacters, pdf.TotalCharacters);

        repo.Register("hoja.docx", WordDocument());
        Assert.AreEqual("Párrafo uno\tcon tabulador\nPárrafo dos", repo.Store.ReadText(repo.Vault, "hoja").Parts.Single().Text);
        repo.Register("pagina.HTML", "<h1>Uno &amp; dos</h1><p>A🔥B</p><script>oculto()</script>"u8.ToArray());
        var html = repo.Store.ReadText(repo.Vault, "pagina");
        Assert.AreEqual("Uno & dos A🔥B", html.Parts.Single().Text);
        Assert.AreEqual(13, html.TotalCharacters);
        var slice = html.ByCharacters(11, 1);
        Assert.AreEqual("🔥", slice.Parts.Single().Text);
        Assert.AreEqual(12, slice.NextOffset);
        Assert.IsNull(html.ByCharacters(12, 1).NextOffset);

        var scanned = repo.Register("escaneado.pdf", TinyPdf(""));
        Assert.IsNotNull(scanned.Source);
        Assert.IsFalse(scanned.Text!.HasText);
        Assert.Contains("no contiene capa", scanned.Text.NoTextReason!);
        var corruptPdf = repo.Register("corrupto.pdf", [0, 8, 1]);
        Assert.IsNotNull(corruptPdf.Source);
        Assert.Contains("No se pudo extraer", corruptPdf.Text!.NoTextReason!);
        Assert.IsFalse(repo.Register("dañado.docx", [1, 7]).Text!.HasText);
        var invalidEncoding = repo.Register("codificacion.txt", [255, 254, 0, 1]);
        Assert.Contains("UTF-8 válido", invalidEncoding.Text!.NoTextReason!);
        Assert.IsNotNull(invalidEncoding.Source);
    }

    private static byte[] Bytes(Stream stream)
    {
        using var output = new MemoryStream();
        stream.CopyTo(output);
        return output.ToArray();
    }

    private static byte[] WordDocument()
    {
        using var buffer = new MemoryStream();
        using (var zip = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
        {
            Add("[Content_Types].xml", """
                <Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types">
                <Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/>
                <Override PartName="/word/document.xml" ContentType="application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml"/>
                </Types>
                """);
            Add("_rels/.rels", """
                <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
                <Relationship Id="R1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="word/document.xml"/>
                </Relationships>
                """);
            Add("word/document.xml", """
                <w:document xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main"><w:body>
                <w:p><w:r><w:t>Párrafo uno</w:t><w:tab/><w:t>con tabulador</w:t></w:r></w:p>
                <w:p><w:r><w:t>Párrafo dos</w:t></w:r></w:p></w:body></w:document>
                """);

            void Add(string path, string value)
            {
                var entry = zip.CreateEntry(path);
                entry.LastWriteTime = new DateTimeOffset(2025, 1, 1, 0, 0, 0, TimeSpan.Zero);
                using var writer = new StreamWriter(entry.Open());
                writer.Write(value);
            }
        }

        return buffer.ToArray();
    }

    private static byte[] TinyPdf(params string[] pages)
    {
        var objects = new List<string>
        {
            "<< /Type /Catalog /Pages 2 0 R >>",
            $"<< /Type /Pages /Kids [{string.Join(' ', Enumerable.Range(0, pages.Length).Select(i => $"{4 + i * 2} 0 R"))}] /Count {pages.Length} >>",
            "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>"
        };
        foreach (var page in pages)
        {
            var stream = page.Length == 0 ? "" : $"BT /F1 12 Tf 10 100 Td ({page}) Tj ET";
            objects.Add($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 200 200] /Resources << /Font << /F1 3 0 R >> >> /Contents {objects.Count + 2} 0 R >>");
            objects.Add($"<< /Length {stream.Length} >>\nstream\n{stream}\nendstream");
        }

        var document = new StringBuilder("%PDF-1.4\n");
        var offsets = new List<int>();
        for (var i = 0; i < objects.Count; i++)
        {
            offsets.Add(document.Length);
            document.Append($"{i + 1} 0 obj\n{objects[i]}\nendobj\n");
        }

        var xref = document.Length;
        document.Append($"xref\n0 {objects.Count + 1}\n0000000000 65535 f \n");
        foreach (var offset in offsets)
        {
            document.Append(offset.ToString("D10", CultureInfo.InvariantCulture)).Append(" 00000 n \n");
        }

        document.Append($"trailer\n<< /Size {objects.Count + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n");
        return Encoding.ASCII.GetBytes(document.ToString());
    }

    private sealed class SourceFixture : IDisposable
    {
        private readonly DirectoryInfo _sandbox = Directory.CreateTempSubdirectory("sbrain-source-tests-");
        internal string Path { get; }
        internal DiscoveredVault Vault { get; }
        internal SourceRepository Store { get; }
        internal string Date { get; set; } = "2025-01-02T12:00:00+00:00";

        internal SourceFixture()
        {
            Path = _sandbox.CreateSubdirectory("contenido").FullName;
            try
            {
                Git("init", "--initial-branch=main");
                Configure(Path);
                Store = new SourceRepository(Path);
                Vault = AddVault("personal");
                Assert.IsTrue(Store.EnsureAttributes());
                Commit("configuración LFS");
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        internal DiscoveredVault AddVault(string name)
        {
            Write($"{name}/vault.yaml", "version: 1\nlanguage: es\n"u8);
            Git("add", $"{name}/vault.yaml");
            Git("commit", "--only", "-m", "alta del vault", "--", $"{name}/vault.yaml");
            return new VaultDiscoverer().DiscoverRepository(Path).Vaults.Single(vault => vault.Name == name);
        }

        internal SourceRegistrationResult Register(string name, byte[] content, string? folder = null,
            string? note = null, SourcePublicationTarget? publication = null)
        {
            using var stream = new MemoryStream(content);
            return Store.Register(Vault, new SourceRegistration(name, stream, folder, IngestNote: note), publication);
        }

        internal string Write(string path, ReadOnlySpan<byte> data)
        {
            var file = System.IO.Path.Combine(Path, path.Replace('/', System.IO.Path.DirectorySeparatorChar));
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(file)!);
            File.WriteAllBytes(file, data);
            return file;
        }

        internal void Commit(string message)
        {
            Git("add", "-A");
            Git("commit", "-m", message);
        }

        internal string MakeRemote(string name)
        {
            var remote = _sandbox.CreateSubdirectory($"{name}.git").FullName;
            GitAt(remote, "init", "--bare", "--initial-branch=main");
            Git("remote", "add", name, new Uri(remote).AbsoluteUri);
            return remote;
        }

        internal string CloneWithoutSmudge(string remote)
        {
            var clone = _sandbox.CreateSubdirectory("clon").FullName;
            Run(_sandbox.FullName, ["clone", new Uri(remote).AbsoluteUri, clone], skipSmudge: true);
            Configure(clone);
            return clone;
        }

        internal string FindLfsObject(string hash) => System.IO.Path.Combine(Path, ".git", "lfs", "objects", hash[..2], hash[2..4], hash);

        private void Configure(string directory)
        {
            GitAt(directory, "config", "--local", "user.name", "Pruebas sintéticas");
            GitAt(directory, "config", "--local", "user.email", "pruebas@example.invalid");
            GitAt(directory, "config", "--local", "user.signingKey", "");
            GitAt(directory, "config", "--local", "commit.gpgsign", "false");
            GitAt(directory, "config", "--local", "core.autocrlf", "true");
            GitAt(directory, "config", "--local", "core.hooksPath", _sandbox.CreateSubdirectory("sin-hooks").FullName);
            GitAt(directory, "config", "--local", "lfs.transfer.maxretries", "1");
            GitAt(directory, "lfs", "install", "--local", "--skip-repo");
        }

        internal string Git(params string[] arguments) => GitAt(Path, arguments);

        internal string GitAt(string directory, params string[] arguments) => Run(directory, arguments);

        private string Run(string directory, string[] arguments, bool skipSmudge = false)
        {
            var start = new ProcessStartInfo("git")
            {
                WorkingDirectory = directory,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
                UseShellExecute = false
            };
            start.ArgumentList.Add("--no-pager");
            start.ArgumentList.Add("-c");
            start.ArgumentList.Add("core.quotepath=false");
            foreach (var argument in arguments)
            {
                start.ArgumentList.Add(argument);
            }

            start.Environment["GIT_CONFIG_NOSYSTEM"] = "1";
            start.Environment["GIT_CONFIG_GLOBAL"] = System.IO.Path.Combine(_sandbox.FullName, "config-vacia");
            start.Environment["GIT_AUTHOR_DATE"] = Date;
            start.Environment["GIT_COMMITTER_DATE"] = Date;
            start.Environment["GIT_LFS_SKIP_SMUDGE"] = skipSmudge ? "1" : "0";
            using var process = Process.Start(start)!;
            var stderr = process.StandardError.ReadToEndAsync();
            var stdout = process.StandardOutput.ReadToEnd();
            process.WaitForExit();
            Assert.AreEqual(0, process.ExitCode, $"git {string.Join(' ', arguments)}: {stderr.GetAwaiter().GetResult()}");
            return stdout.TrimEnd('\r', '\n');
        }

        public void Dispose()
        {
            if (OperatingSystem.IsWindows())
            {
                foreach (var file in _sandbox.EnumerateFiles("*", SearchOption.AllDirectories))
                {
                    file.IsReadOnly = false;
                }
            }

            _sandbox.Delete(recursive: true);
        }
    }
}
