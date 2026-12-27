using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace SBrain.Vault;

public sealed partial class SourceRepository
{
    public const long DefaultMaxBytes = 100L * 1024 * 1024;

    private const string AttributesPath = ".gitattributes";
    private static readonly string EmptyHash = Convert.ToHexStringLower(SHA256.HashData([]));
    private readonly string _root;
    private readonly SourceGit _git;
    private readonly long _maxBytes;

    public SourceRepository(string repositoryPath, long maxBytes = DefaultMaxBytes)
        : this(repositoryPath, maxBytes, requireWritableLfs: true) { }

    internal static SourceRepository OpenForInspection(string repositoryPath, long maxBytes) =>
        new(repositoryPath, maxBytes, requireWritableLfs: false);

    private SourceRepository(string repositoryPath, long maxBytes, bool requireWritableLfs)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxBytes);
        _root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(repositoryPath));
        _git = new SourceGit(_root);
        _maxBytes = maxBytes;

        var gitRoot = Path.GetFullPath(_git.Text("rev-parse", "--show-toplevel").TrimEnd('\r', '\n'));
        if (!PathEquals(_root, gitRoot))
        {
            throw new ArgumentException("Se necesita la raíz del repositorio de contenido.", nameof(repositoryPath));
        }

        if (!requireWritableLfs)
        {
            return;
        }

        try
        {
            _git.Run(["lfs", "version"]);
            var processFilter = Config("filter.lfs.process");
            var clean = Config("filter.lfs.clean");
            var smudge = Config("filter.lfs.smudge");
            if (processFilter != "git-lfs filter-process" &&
                (processFilter.Length > 0 || clean != "git-lfs clean -- %f" ||
                    smudge is not ("git-lfs smudge -- %f" or "git-lfs smudge --skip -- %f")))
            {
                throw new InvalidOperationException("El filtro de Git LFS no está configurado. Ejecute git lfs install.");
            }
        }
        catch (SourceGitException error)
        {
            throw new InvalidOperationException("Git LFS no está disponible; instálelo y configure el filtro.", error);
        }
    }

    // Se usa al preparar un repositorio de contenido. El llamador confirma estas reglas junto al alta del vault.
    public bool EnsureAttributes()
    {
        var file = SafeWorkingPath(AttributesPath);
        var contents = File.Exists(file) ? File.ReadAllText(file) : string.Empty;
        var addition = SourcePaths.AdditionalAttributes(contents);
        if (addition.Length == 0)
        {
            return false;
        }

        File.AppendAllText(file, addition, new UTF8Encoding(false));
        return true;
    }

    public SourceCatalog ReadCatalog(DiscoveredVault vault) => ReadCatalog(VaultPrefix(vault), Head());

    internal SourceCatalog ReadCatalog(DiscoveredVault vault, string commit) => ReadCatalog(VaultPrefix(vault), commit);

    public Stream OpenOriginal(DiscoveredVault vault, string citeKey) => OpenOriginal(vault, citeKey, Head());

    /// <summary>Abre el original de una fuente tal como estaba en <paramref name="commit"/>.</summary>
    internal Stream OpenOriginal(DiscoveredVault vault, string citeKey, string commit)
    {
        var catalog = ReadCatalog(vault, commit);
        var source = catalog.Find(citeKey) ??
            throw new InvalidOperationException($"La fuente '{citeKey}' no existe o es ambigua en '{vault.Name}'.");
        return OpenOriginal(catalog.Revision, $"{vault.Name}/{source.Path}");
    }

    public Stream OpenRawFile(DiscoveredVault vault, string path) => OpenRawFile(vault, path, Head());

    internal Stream OpenRawFile(DiscoveredVault vault, string path, string commit)
    {
        var prefix = VaultPrefix(vault);
        if (!path.StartsWith("raw/", StringComparison.Ordinal) || path.Split('/').Any(segment => !SourcePaths.IsPortableSegment(segment)))
        {
            throw new ArgumentException("La ruta debe identificar un fichero dentro de raw/.", nameof(path));
        }

        return OpenOriginal(commit, $"{prefix}/{path}");
    }

    public SourceTextResult ReadText(DiscoveredVault vault, string citeKey) => ReadText(vault, citeKey, Head());

    internal SourceTextResult ReadText(DiscoveredVault vault, string citeKey, string commit)
    {
        var catalog = ReadCatalog(vault, commit);
        var source = catalog.Find(citeKey) ??
            throw new InvalidOperationException($"La fuente '{citeKey}' no existe o es ambigua en '{vault.Name}'.");
        using var original = OpenOriginal(catalog.Revision, $"{vault.Name}/{source.Path}");
        return SourceTextExtractor.Extract(source.Extension, original);
    }

    public IReadOnlyList<PendingSource> ListPending(
        IEnumerable<DiscoveredVault> vaults, IEnumerable<SourcePageEvidence> pages) => ListPending(vaults, pages, Head());

    /// <summary>Fuentes pendientes de los vaults de este repositorio en <paramref name="revision"/>.</summary>
    internal IReadOnlyList<PendingSource> ListPending(
        IEnumerable<DiscoveredVault> vaults, IEnumerable<SourcePageEvidence> pages, string revision)
    {
        var pageEvidence = pages.ToArray();
        var summaries = pageEvidence.Where(page => page.SummaryOf?.Vault == page.Vault)
            .Select(page => page.SummaryOf).ToHashSet();
        var citations = pageEvidence.SelectMany(page => page.CitedSources.Distinct()
                .Select(source => (Source: source, Page: (page.Vault, page.PageSlug))))
            .ToLookup(item => item.Source, item => item.Page);
        var pending = new List<PendingSource>();

        foreach (var vault in vaults)
        {
            var catalog = ReadCatalog(VaultPrefix(vault), revision);
            foreach (var source in catalog.Sources)
            {
                var reference = new SourceReference(vault.Name, source.CiteKey);
                if (catalog.Find(source.CiteKey) is null || summaries.Contains(reference))
                {
                    continue;
                }

                SourceTextResult text;
                try
                {
                    using var original = OpenOriginal(revision, $"{vault.Name}/{source.Path}");
                    text = SourceTextExtractor.Extract(source.Extension, original);
                }
                catch (IOException error)
                {
                    text = new([], 0, null, error.Message);
                }

                var citedBy = citations[reference].Distinct().OrderBy(page => page.Vault, StringComparer.Ordinal)
                    .ThenBy(page => page.PageSlug, StringComparer.Ordinal).ToArray();
                pending.Add(new PendingSource(source, text.HasText, text.NoTextReason, text.TotalPages, citedBy));
            }
        }

        return pending.OrderBy(item => item.Source.RegisteredAt)
            .ThenBy(item => item.Source.Vault, StringComparer.Ordinal)
            .ThenBy(item => item.Source.CiteKey, StringComparer.Ordinal).ToArray();
    }

    public IReadOnlyList<SourceDiagnostic> InspectUnexpectedLfs()
    {
        var revision = Head();
        var rawPrefixes = new VaultDiscoverer().DiscoverRepository(_root).Vaults
            .Select(vault => $"{vault.Name}/raw/").ToArray();

        var unexpected = new List<SourceDiagnostic>();
        ReadSmall(Tree(revision).Where(entry => !rawPrefixes.Any(prefix => entry.Path.StartsWith(prefix, StringComparison.Ordinal))),
            (path, bytes) =>
            {
                if (SourcePointer.Parse(bytes) is not null)
                {
                    unexpected.Add(new("lfs-unexpected", path, "No se admite Git LFS fuera de raw/."));
                }
            });
        return unexpected;
    }

    private SourceCatalog ReadCatalog(string vault, string revision)
    {
        var diagnostics = new List<SourceDiagnostic>();
        var sources = new List<RegisteredSource>();
        var attributes = Tree(revision, AttributesPath).SingleOrDefault(entry => entry.IsFile);
        if (attributes is null || !SourcePaths.HasAttributes(_git.Text("cat-file", "blob", attributes.Oid)))
        {
            diagnostics.Add(new("lfs-attributes-missing", AttributesPath, "Faltan las reglas de Git LFS para raw/."));
        }

        var entries = Tree(revision, $"{vault}/raw").ToArray();
        var small = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        ReadSmall(entries, (path, bytes) => small.TryAdd(path, bytes));
        foreach (var entry in entries)
        {
            var path = entry.Path[(vault.Length + 1)..];
            if (!entry.IsFile || !path.StartsWith("raw/", StringComparison.Ordinal))
            {
                diagnostics.Add(new("invalid-raw-entry", path, "Solo se admiten ficheros regulares dentro de raw/."));
                continue;
            }

            var extension = SourcePaths.Extension(path);
            var expectedLfs = !SourcePaths.IsText(extension);
            var identity = Identify(entry, IsEmptyLfs(entry, revision), small.GetValueOrDefault(entry.Path));
            if (identity.UsesLfs != expectedLfs)
            {
                diagnostics.Add(expectedLfs
                    ? new("lfs-missing", path, "El formato requiere Git LFS.")
                    : new("lfs-unexpected", path, "El formato de texto no debe almacenarse en Git LFS."));
            }

            if (identity.Size > _maxBytes)
            {
                diagnostics.Add(new("source-too-large", path, $"El fichero supera el límite de {_maxBytes} bytes."));
            }

            var history = FirstAddition(revision, entry.Path);
            var original = Tree(history.Commit, entry.Path).Single();
            if (original.Oid != entry.Oid && (!original.IsFile || Identify(original).Hash != identity.Hash))
            {
                diagnostics.Add(new("raw-modified", path, "El contenido de raw/ cambió desde su registro."));
            }

            if (SourcePaths.IsAsset(path))
            {
                continue;
            }

            var citeKey = Path.GetFileNameWithoutExtension(path);
            if (!SourcePaths.IsSlug(citeKey) || !SourcePaths.IsExtension(extension) ||
                path.Split('/').Any(segment => !SourcePaths.IsPortableSegment(segment)))
            {
                diagnostics.Add(new("invalid-source-name", path, "El nombre o la extensión de la fuente no son válidos."));
                continue;
            }

            sources.Add(new(vault, citeKey, path, extension, identity.Size, identity.Hash,
                identity.UsesLfs, history.Date, ReadNote(history.Message, vault, citeKey)));
        }

        foreach (var group in sources.GroupBy(source => source.CiteKey, StringComparer.Ordinal).Where(group => group.Count() > 1))
        {
            foreach (var source in group)
            {
                diagnostics.Add(new("duplicate-source-name", source.Path, "El nombre de fuente es ambiguo en el vault.", source.CiteKey));
            }
        }

        foreach (var group in sources.GroupBy(source => source.Sha256, StringComparer.Ordinal).Where(group => group.Count() > 1))
        {
            var first = group.OrderBy(source => source.RegisteredAt).ThenBy(source => source.Path, StringComparer.Ordinal).First();
            foreach (var source in group.Where(source => source != first))
            {
                diagnostics.Add(new("duplicate-source-content", source.Path, "Otra fuente del vault tiene el mismo contenido.", first.CiteKey));
            }
        }

        return new SourceCatalog(revision, sources, diagnostics);
    }

    private Stream OpenOriginal(string revision, string path)
    {
        var entry = Tree(revision, path).SingleOrDefault(entry => entry.Path == path && entry.IsFile) ??
            throw new IOException($"El fichero '{path}' no existe en la revisión o no es un fichero regular.");
        var pointerBytes = entry.Size < SourcePointer.MaxLength ? _git.Bytes(["cat-file", "blob", entry.Oid]) : null;
        var pointer = pointerBytes is null ? null : SourcePointer.Parse(pointerBytes);
        var extension = SourcePaths.Extension(path);
        if (pointer is null && !SourcePaths.IsText(extension) && !IsEmptyLfs(entry, revision))
        {
            throw new IOException($"El fichero '{path}' no tiene el puntero Git LFS requerido.");
        }

        var temp = TemporaryStream();
        try
        {
            if (pointer is null)
            {
                if (pointerBytes is not null)
                {
                    temp.Write(pointerBytes);
                }
                else
                {
                    _git.Run(["cat-file", "blob", entry.Oid], output: stream => stream.CopyTo(temp));
                }
            }
            else
            {
                try
                {
                    _git.Run(["lfs", "smudge"], pointerBytes, stream => stream.CopyTo(temp));
                }
                catch (SourceGitException error)
                {
                    throw new IOException($"El objeto Git LFS de '{path}' no está disponible.", error);
                }

                temp.Position = 0;
                if (temp.Length != pointer.Size || SourceHash.Compute(temp) != pointer.Hash)
                {
                    throw new IOException($"El objeto Git LFS de '{path}' no está disponible o no coincide con su puntero.");
                }

                temp.Position = 0;
                var prefix = new byte[(int)Math.Min(temp.Length, SourcePointer.MaxLength)];
                temp.ReadExactly(prefix);
                if (SourcePointer.Parse(prefix) is not null)
                {
                    throw new IOException($"El objeto Git LFS de '{path}' contiene otro puntero, no el fichero original.");
                }
            }

            temp.Position = 0;
            return temp;
        }
        catch
        {
            temp.Dispose();
            throw;
        }
    }

    private static FileStream TemporaryStream() => new(Path.GetTempFileName(), FileMode.Open, FileAccess.ReadWrite,
        FileShare.None, 81920, FileOptions.DeleteOnClose);

    // Lee en un lote los ficheros que caben en un puntero de Git LFS: los punteros y las fuentes de texto pequeñas.
    private void ReadSmall(IEnumerable<TreeEntry> entries, Action<string, byte[]> add) =>
        _git.ReadBlobs(entries.Where(entry => entry.IsFile && entry.Size is > 0 and < SourcePointer.MaxLength)
            .Select(entry => (entry.Path, entry.Oid)).ToArray(), add);

    private ContentIdentity Identify(TreeEntry entry, bool emptyLfs = false, byte[]? content = null)
    {
        if (entry.Size == 0)
        {
            return new ContentIdentity(EmptyHash, 0, emptyLfs);
        }

        if (entry.Size < SourcePointer.MaxLength)
        {
            var bytes = content ?? _git.Bytes(["cat-file", "blob", entry.Oid]);
            return SourcePointer.Parse(bytes) is { } pointer
                ? new ContentIdentity(pointer.Hash, pointer.Size, true)
                : new ContentIdentity(Convert.ToHexStringLower(SHA256.HashData(bytes)), entry.Size, false);
        }

        return new ContentIdentity(_git.HashBlob(entry.Oid), entry.Size, false);
    }

    // Git LFS representa el objeto vacío con el blob vacío, sin fichero de puntero ni descarga.
    private bool IsEmptyLfs(TreeEntry entry, string revision) => entry.Size == 0 &&
        _git.Text("check-attr", $"--source={revision}", "-z", "filter", "--", entry.Path)
            .EndsWith("\0filter\0lfs\0", StringComparison.Ordinal);

    private IEnumerable<TreeEntry> Tree(string revision, string? path = null)
    {
        var output = path is null
            ? _git.Text("ls-tree", "-rlz", revision)
            : _git.Text("ls-tree", "-rlz", revision, "--", path);
        foreach (var line in output.Split('\0', StringSplitOptions.RemoveEmptyEntries))
        {
            var separator = line.IndexOf('\t');
            var metadata = line[..separator].Split(' ', StringSplitOptions.RemoveEmptyEntries);
            yield return new TreeEntry(line[(separator + 1)..], metadata[0], metadata[2],
                long.TryParse(metadata[3], CultureInfo.InvariantCulture, out var size) ? size : 0);
        }
    }

    private (string Commit, DateTimeOffset Date, string Message) FirstAddition(string revision, string path)
    {
        var log = _git.Text("log", "--reverse", "--full-history", "--diff-filter=A", "--no-renames",
            "--format=%H%x00%cI%x00%B", "-z", revision, "--", path).Split('\0');
        if (log.Length < 3 ||
            !DateTimeOffset.TryParse(log[1], CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var date))
        {
            throw new IOException($"No se pudo determinar el commit de registro de '{path}'.");
        }

        return (log[0], date, log[2]);
    }

    private static string? ReadNote(string message, string vault, string citeKey)
    {
        var title = $"source({vault}): ";
        var first = message.IndexOf("\n\n", StringComparison.Ordinal) + 2;
        const string marker = "S-Brain-Operation: register-source\n";
        var trailers = message.LastIndexOf("\n\n" + marker, StringComparison.Ordinal);
        return message.StartsWith(title, StringComparison.Ordinal) && first > title.Length && trailers >= first &&
            message.AsSpan(trailers + 2).StartsWith($"{marker}S-Brain-Vault: {vault}\nS-Brain-Source: {citeKey}\n",
                StringComparison.Ordinal)
            ? message[first..trailers]
            : null;
    }

    private string Head() => _git.Text("rev-parse", "--verify", "HEAD").Trim();

    private string Config(string key)
    {
        try
        {
            return _git.Text("config", "--get", key).Trim();
        }
        catch (SourceGitException error) when (error.ExitCode == 1)
        {
            return string.Empty;
        }
    }

    private string VaultPrefix(DiscoveredVault vault)
    {
        ArgumentNullException.ThrowIfNull(vault);
        if (!SourcePaths.IsSlug(vault.Name) || vault.Name.Length > 64 ||
            !PathEquals(_root, vault.RepositoryPath) || !PathEquals(Path.Combine(_root, vault.Name), vault.FolderPath))
        {
            throw new ArgumentException("El vault debe pertenecer al repositorio de contenido.", nameof(vault));
        }

        return vault.Name;
    }

    private static bool PathEquals(string first, string second) =>
        string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(first)),
            Path.TrimEndingDirectorySeparator(Path.GetFullPath(second)),
            OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);

    private string SafeWorkingPath(string path)
    {
        var current = _root;
        foreach (var segment in path.Split('/'))
        {
            current = Path.Combine(current, segment);
            try
            {
                if (File.GetAttributes(current).HasFlag(FileAttributes.ReparsePoint))
                {
                    throw new IOException($"No se permite escribir a través de un enlace: '{path}'.");
                }
            }
            catch (FileNotFoundException) { }
            catch (DirectoryNotFoundException) { }
        }

        return current;
    }

    private sealed record TreeEntry(string Path, string Mode, string Oid, long Size)
    {
        internal bool IsFile => Mode is "100644" or "100755";
    }

    private sealed record ContentIdentity(string Hash, long Size, bool UsesLfs);
}
