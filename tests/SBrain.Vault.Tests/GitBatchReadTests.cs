using System.Text;
using System.Text.Json;
using SBrain.Vault;

namespace SBrain.Vault.Tests;

[TestClass]
public sealed class GitBatchReadTests
{
    [TestMethod]
    [Description("Issue #71: el lote entrega cada blob byte a byte y en el orden pedido, también vacío, binario o repetido")]
    public void ReadBlobs_VariosObjetos_EntregaLosBytesExactosEnOrden()
    {
        using var fixture = new DerivedFixture();
        var contents = new Dictionary<string, byte[]>
        {
            ["vacio"] = [],
            ["crlf"] = "uno\r\ndos\r\n"u8.ToArray(),
            ["sin-salto"] = "sin salto final"u8.ToArray(),
            ["no-utf8"] = [0xFF, 0x00, 0x0A, 0xFE, 0x0A],
            ["parece-cabecera"] = "0123456789012345678901234567890123456789 blob 3\n"u8.ToArray(),
            ["grande"] = Enumerable.Range(0, 300_000).Select(i => (byte)(i * 31 % 251)).ToArray(),
            ["repetido"] = "uno\r\ndos\r\n"u8.ToArray()
        };
        var blobs = contents.Select(item => (item.Key, Blob(fixture, item.Key, item.Value))).ToArray();
        var read = new List<(string Path, byte[] Content)>();

        new SourceGit(fixture.Repo).ReadBlobs(blobs, (path, bytes) => read.Add((path, bytes)));

        CollectionAssert.AreEqual(contents.Keys.ToArray(), read.Select(item => item.Path).ToArray());
        foreach (var (path, bytes) in read)
        {
            CollectionAssert.AreEqual(contents[path], bytes, path);
        }
    }

    [TestMethod]
    [Description("Issue #71: el lote lee del índice, incluidas rutas con espacios y caracteres no ASCII")]
    public void ReadBlobs_RutasDelIndice_LeeElContenidoPreparado()
    {
        using var fixture = new DerivedFixture();
        fixture.Write("año nuevo.md", "preparado");
        fixture.Git("add", "-A");
        fixture.Write("año nuevo.md", "posterior");
        var read = new List<string>();

        new SourceGit(fixture.Repo).ReadBlobs([("nota", ":año nuevo.md")], (_, bytes) => read.Add(Encoding.UTF8.GetString(bytes)));

        Assert.AreEqual("preparado", Assert.ContainsSingle(read));
    }

    [TestMethod]
    [Description("Issue #71: un objeto ausente o que no es un blob falla e identifica su ruta, sin entregar contenido")]
    [DataRow(false, DisplayName = "Ausente")]
    [DataRow(true, DisplayName = "Commit en lugar de blob")]
    public void ReadBlobs_ObjetoNoValido_FallaConSuRuta(bool commit)
    {
        using var fixture = new DerivedFixture();
        var valid = Blob(fixture, "valida", "bien"u8.ToArray());
        var invalid = commit ? fixture.Commit() : new string('a', 40);
        var read = new List<string>();

        var error = Assert.ThrowsExactly<IOException>(() => new SourceGit(fixture.Repo).ReadBlobs(
            [("valida", valid), ("mala", invalid), ("despues", valid)], (path, _) => read.Add(path)));

        StringAssert.Contains(error.Message, "'mala'");
        CollectionAssert.AreEqual(new[] { "valida" }, read);
    }

    [TestMethod]
    [Description("Issue #71: si Git termina sin entregar los objetos, se conserva su código de salida")]
    public void ReadBlobs_FueraDeUnRepositorio_InformaDelErrorDeGit()
    {
        using var fixture = new DerivedFixture();
        var outside = Directory.CreateDirectory(fixture.State).FullName;

        var error = Assert.ThrowsExactly<SourceGitException>(() =>
            new SourceGit(outside).ReadBlobs([("nota", new string('a', 40))], (_, _) => Assert.Fail("No hay nada que entregar.")));

        Assert.AreEqual(128, error.ExitCode);
    }

    [TestMethod]
    [Description("Issue #71: cancelar durante la lectura termina el proceso y se informa como cancelación")]
    public void ReadBlobs_CanceladoALaMitad_LanzaCancelacion()
    {
        using var fixture = new DerivedFixture();
        var oid = Blob(fixture, "grande", new byte[1024 * 1024]);
        using var cancellation = new CancellationTokenSource();
        var read = 0;

        Assert.ThrowsExactly<OperationCanceledException>(() => new SourceGit(fixture.Repo).ReadBlobs(
            Enumerable.Range(0, 200).Select(i => ($"{i}", oid)).ToArray(), (_, _) =>
            {
                read++;
                cancellation.Cancel();
            }, cancellation.Token));

        Assert.IsInRange(1, 199, read);
    }

    [TestMethod]
    [Description("Issue #71: partir la wiki en lotes por tamaño no pierde, repite ni desordena páginas")]
    [DataRow(1L, DisplayName = "Una página por lote")]
    [DataRow(40L, DisplayName = "Varias páginas por lote")]
    [DataRow(1_000_000L, DisplayName = "Un solo lote")]
    public void Wiki_ConDistintosTamanosDeLote_DevuelveLasMismasPaginas(long batchBytes)
    {
        using var fixture = new DerivedFixture();
        fixture.CreateVault("personal", "es");
        for (var i = 0; i < 7; i++)
        {
            fixture.Write($"personal/wiki/lote/p{i}.md", $"contenido {i}\r\n");
        }
        fixture.Write("personal/wiki/lote/vacia.md", "");
        fixture.Write("personal/wiki/lote/otra.txt", "no es una página");
        var commit = fixture.Commit();

        var pages = new VaultGitFiles(fixture.Repo, new SourceGit(fixture.Repo)).Wiki(commit, "personal", batchBytes)
            .Where(page => page.Path.StartsWith("wiki/lote/", StringComparison.Ordinal))
            .Select(page => $"{page.Path}={Encoding.UTF8.GetString(page.Content)}").ToArray();

        CollectionAssert.AreEqual(Enumerable.Range(0, 7).Select(i => $"wiki/lote/p{i}.md=contenido {i}\r\n")
            .Append("wiki/lote/vacia.md=").ToArray(), pages);
    }

    [TestMethod]
    [Description("Issue #71: una página que no es UTF-8 solo produce su propio diagnóstico, como en la lectura una a una")]
    public void Inspect_DeUnaRevisionConPaginaNoUtf8_LeeLasDemas()
    {
        using var fixture = new DerivedFixture();
        var vault = fixture.CreateVault("personal", "es");
        fixture.Write("personal/wiki/buena.md", DerivedFixture.Note("Buena", "Texto"));
        fixture.Write("personal/wiki/mala.md", [0xFF, 0xFE]);
        fixture.Write("personal/wiki/zeta.md", DerivedFixture.Note("Zeta", "Texto"));

        var catalog = Pages(vault, fixture.Commit()).Inspect();

        CollectionAssert.IsSubsetOf(new[] { "buena", "zeta" }, catalog.Pages.Select(page => page.Slug).ToArray());
        Assert.AreEqual("wiki/mala.md", Assert.ContainsSingle(
            catalog.Diagnostics.Where(item => item.Code is "invalid_encoding" or "read_error")).PagePath);
    }

    [TestMethod]
    [Description("Issue #71: una página cuyo objeto falta en el repositorio produce un IOException, que los llamadores tratan")]
    public void Wiki_ConUnObjetoAusente_LanzaIOExceptionConLaRuta()
    {
        using var fixture = new DerivedFixture();
        fixture.CreateVault("personal", "es");
        fixture.Write("personal/wiki/perdida.md", "contenido perdido");
        var commit = fixture.Commit();
        var oid = fixture.Git("rev-parse", $"{commit}:personal/wiki/perdida.md").Trim();
        var loose = new FileInfo(Path.Combine(fixture.Repo, ".git", "objects", oid[..2], oid[2..])) { IsReadOnly = false };
        loose.Delete();

        var error = Assert.Throws<IOException>(() =>
            new VaultGitFiles(fixture.Repo, new SourceGit(fixture.Repo)).Wiki(commit, "personal").ToArray());

        StringAssert.Contains(error.Message, "personal/wiki/perdida.md");
    }

    [TestMethod]
    [DoNotParallelize] // La traza de Git se activa con una variable de entorno del proceso.
    [Description("Issue #71: el número de procesos cat-file no crece con las páginas, los enlaces entre vaults ni las fuentes pequeñas")]
    public void LecturaDeUnaRevision_NoLanzaUnProcesoPorFichero()
    {
        using var fixture = new DerivedFixture();
        var personal = fixture.CreateVault("personal", "es");
        var work = fixture.CreateVault("trabajo", "es");
        var store = SourceRepository.OpenForInspection(fixture.Repo, SourceRepository.DefaultMaxBytes);
        store.EnsureAttributes();
        Add(0, 3);
        var few = Read(fixture.Commit(), 3);
        Add(3, 12);
        var many = Read(fixture.Commit(), 12);

        CollectionAssert.AreEqual(few, many, $"Con 3 ficheros: {string.Join(", ", few)}. Con 12: {string.Join(", ", many)}.");
        Assert.IsTrue(few.All(count => count > 0), "Control: la traza registra los procesos de cada lectura.");

        void Add(int from, int to)
        {
            for (var i = from; i < to; i++)
            {
                fixture.Write($"personal/wiki/p{i}.md", DerivedFixture.Note($"P{i}", $"[[trabajo:t{i}]]"));
                fixture.Write($"trabajo/wiki/t{i}.md", DerivedFixture.Note($"T{i}", "Texto"));
                fixture.Write($"personal/raw/f{i}.txt", $"fuente {i}");
            }
        }

        int[] Read(string commit, int files)
        {
            var revisions = new Dictionary<string, string> { [personal.Name] = commit, [work.Name] = commit };
            return
            [
                CatFiles(fixture, () => Assert.HasCount(files, Pages(personal, commit).Inspect().Pages)),
                CatFiles(fixture, () => Assert.HasCount(files, new VaultPages(personal, (_, _) => true, [work], null, revisions)
                    .InspectReferenceGraph().Pages.Where(page => page.Vault == "trabajo"))),
                CatFiles(fixture, () => Assert.HasCount(files,
                    new VaultGitFiles(fixture.Repo, new SourceGit(fixture.Repo)).Wiki(commit, "personal"))),
                CatFiles(fixture, () => Assert.HasCount(files, store.ReadCatalog(personal, commit).Sources)),
                CatFiles(fixture, () => Assert.IsEmpty(store.InspectUnexpectedLfs()))
            ];
        }
    }

    [TestMethod]
    [DoNotParallelize] // La traza de Git se activa con una variable de entorno del proceso.
    [Description("Issue #71: comprobar los bytes preparados de un commit usa un solo proceso, sean cuantos sean los ficheros")]
    public void Commit_DeVariosFicheros_LosCompruebaConUnProceso()
    {
        using var fixture = new DerivedFixture();
        var head = fixture.Commit();
        var files = new VaultGitFiles(fixture.Repo, new SourceGit(fixture.Repo));
        var changes = Enumerable.Range(0, 5).Select(i =>
            new VaultGitFiles.Change(files.State(head, $"f{i}.md"), Encoding.UTF8.GetBytes($"contenido {i}\r\n"))).ToArray();
        var commit = "";

        Assert.AreEqual(1, CatFiles(fixture, () => commit = files.Commit(head, "Varios ficheros", changes)));

        for (var i = 0; i < 5; i++)
        {
            CollectionAssert.AreEqual(changes[i].Content, files.Read(commit, $"f{i}.md"));
        }
    }

    /// <summary>Procesos <c>git cat-file</c> que lanza la acción.</summary>
    private static int CatFiles(DerivedFixture fixture, Action action)
    {
        var trace = Directory.CreateDirectory(Path.Combine(fixture.State, Guid.NewGuid().ToString("N"))).FullName;
        var previous = Environment.GetEnvironmentVariable("GIT_TRACE2_EVENT");
        Environment.SetEnvironmentVariable("GIT_TRACE2_EVENT", trace);
        try
        {
            action();
        }
        finally
        {
            Environment.SetEnvironmentVariable("GIT_TRACE2_EVENT", previous);
        }

        return Directory.EnumerateFiles(trace).SelectMany(File.ReadLines).Count(line =>
        {
            using var item = JsonDocument.Parse(line);
            return item.RootElement.GetProperty("event").GetString() == "start" &&
                item.RootElement.GetProperty("argv").EnumerateArray().Any(argument => argument.GetString() == "cat-file");
        });
    }

    private static VaultPages Pages(DiscoveredVault vault, string commit) =>
        new(vault, (_, _) => true, null, null, new Dictionary<string, string> { [vault.Name] = commit });

    private static string Blob(DerivedFixture fixture, string name, byte[] content)
    {
        fixture.Write(name, content);
        return fixture.Git("hash-object", "-w", "--no-filters", "--", name).Trim();
    }
}
