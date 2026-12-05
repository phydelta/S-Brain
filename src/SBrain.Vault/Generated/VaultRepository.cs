using System.Text;

namespace SBrain.Vault;

public sealed record VaultCreation(DiscoveredVault Vault, string Commit);

public sealed record VaultLogSnapshot(string Revision, VaultLogReadResult Log);

/// <summary>Operaciones locales sobre el clon de contenido. El llamador serializa las escrituras.</summary>
public sealed class VaultRepository
{
    private readonly string _root;
    private readonly SourceGit _git;
    private readonly VaultGitFiles _files;
    private readonly VaultSyncOptions? _options;
    private readonly TimeProvider _time;
    private readonly Func<string, string, string, GitAuthor, DateTimeOffset, string>? _commitPrepared;

    public VaultRepository(string repositoryPath) : this(repositoryPath, null, TimeProvider.System, null)
    {
    }

    internal VaultRepository(string repositoryPath, VaultSyncOptions? options, TimeProvider time,
        Func<string, string, string, GitAuthor, DateTimeOffset, string>? commitPrepared)
    {
        _root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(repositoryPath));
        _git = new SourceGit(_root);
        if (!SamePath(_root, _git.Text("rev-parse", "--show-toplevel").TrimEnd('\r', '\n')))
        {
            throw new ArgumentException("Se necesita la raíz del repositorio de contenido.", nameof(repositoryPath));
        }

        _files = new VaultGitFiles(_root, _git);
        _options = options;
        _time = time;
        _commitPrepared = commitPrepared;
    }

    public VaultCreation Create(string name, string language, string? title = null,
        IEnumerable<string>? otherRepositories = null)
    {
        ArgumentNullException.ThrowIfNull(name);
        if (!PageNames.IsValid(name, 64) || !SourcePaths.IsPortableSegment(name))
        {
            throw new ArgumentException("El nombre del vault debe ser un identificador portable de 1 a 64 caracteres.", nameof(name));
        }

        if (language is not ("es" or "en"))
        {
            throw new ArgumentException("El idioma debe ser 'es' o 'en'.", nameof(language));
        }

        if (title is not null && (title.Length is < 1 or > 200 || title != VaultFiles.SingleLine(title) ||
            title.Any(character => char.IsControl(character) && character != '\t')))
        {
            throw new ArgumentException("El título debe ocupar una línea de 1 a 200 caracteres.", nameof(title));
        }

        var path = VaultFiles.SafePath(_root, name);
        var revision = _files.Head();
        if (File.Exists(path) || Directory.Exists(path) ||
            _git.Text("ls-files", "-z", "--", name).Length != 0 ||
            revision is not null && _git.Text("ls-tree", "-z", revision, "--", name).Length != 0)
        {
            throw new IOException($"La entrada '{name}' ya existe en el repositorio de destino.");
        }

        foreach (var repository in otherRepositories ?? [])
        {
            var discovery = new VaultDiscoverer().DiscoverRepository(repository);
            if (discovery.Diagnostics.Any(diagnostic => diagnostic.Field == "repository"))
            {
                throw new IOException($"No se pudo comprobar la unicidad del vault: {discovery.Diagnostics.First(diagnostic => diagnostic.Field == "repository").Message}");
            }

            if (discovery.Vaults.Any(vault => vault.Name == name))
            {
                throw new IOException($"Ya existe un vault llamado '{name}' en otro repositorio.");
            }
        }

        var vault = new DiscoveredVault(name, _root, path, new VaultConfig(1, language, title, null, null));
        var marker = $"version: 1\nlanguage: {language}\n" +
            (title is null ? "" : $"title: '{title.Replace("'", "''", StringComparison.Ordinal)}'\n");
        var changes = new List<VaultGitFiles.Change>
        {
            new(_files.State(revision, $"{name}/{VaultFiles.Marker}"), PageDocument.Utf8.GetBytes(marker)),
            new(_files.State(revision, $"{name}/{VaultFiles.Index}"), VaultIndex.Render(vault, [])),
            new(_files.State(revision, $"{name}/{VaultFiles.Log}"), VaultLog.Initial(vault)),
            new(_files.State(revision, $"{name}/{VaultFiles.Rules}"), VaultRules.Initial(vault))
        };

        var ignore = _files.State(revision, VaultFiles.Ignore, untracked: true);
        var currentIgnore = ignore.Committed ?? ignore.Working ?? [];
        var ignoreContent = VaultFiles.HasIgnoreRule(currentIgnore)
            ? currentIgnore
            : [.. currentIgnore, .. (currentIgnore.Length > 0 && currentIgnore[^1] != (byte)'\n' ? "\n.kb/\n"u8 : ".kb/\n"u8)];
        if (!VaultGitFiles.Same(ignore.Committed, ignoreContent))
        {
            changes.Add(new(ignore, ignoreContent));
        }

        var attributes = _files.State(revision, ".gitattributes", untracked: true);
        var currentAttributes = attributes.Committed ?? attributes.Working ?? [];
        var addition = SourcePaths.AdditionalAttributes(Encoding.UTF8.GetString(currentAttributes));
        var attributeContent = addition.Length == 0
            ? currentAttributes : [.. currentAttributes, .. PageDocument.Utf8.GetBytes(addition)];
        if (!VaultGitFiles.Same(attributes.Committed, attributeContent))
        {
            changes.Add(new(attributes, attributeContent));
        }

        var schema = Path.Combine(path, "schema");
        try
        {
            Directory.CreateDirectory(schema);
            var commit = Commit(revision, new(VaultSyncOperation.CreateVault, name), changes);
            return new(vault, commit);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            RemoveIfEmpty(schema);
            RemoveIfEmpty(path);
            throw;
        }
    }

    public string? RegenerateIndex(DiscoveredVault vault)
    {
        CheckVault(vault);
        var revision = RequiredHead();
        var current = _files.WithConfig(vault, revision);
        var index = _files.State(revision, $"{vault.Name}/{VaultFiles.Index}");
        var generated = VaultIndex.Render(current, VaultIndex.ReadCatalog(current, _files.Wiki(revision, vault.Name)));
        if (VaultGitFiles.Same(index.Committed, generated))
        {
            if (!VaultGitFiles.Same(index.Working, generated))
            {
                File.WriteAllBytes(index.FullPath, generated);
            }

            return null;
        }

        return Commit(revision, new(VaultSyncOperation.RegenerateIndex, vault.Name), [new(index, generated)]);
    }

    public string ReadInstructions(DiscoveredVault vault, string systemVersion, IEnumerable<string> availableVaults)
        => ReadInstructions(vault, systemVersion, availableVaults, RequiredHead());

    public string ReadInstructions(DiscoveredVault vault, string systemVersion, IEnumerable<string> availableVaults,
        string revision)
    {
        CheckVault(vault);
        CheckRevision(revision);
        var specific = _files.Read(revision, $"{vault.Name}/{VaultFiles.Rules}", out var nonRegular);
        return VaultRules.Compose(_files.WithConfig(vault, revision), systemVersion, revision, availableVaults, specific, nonRegular);
    }

    public VaultLogSnapshot ReadLog(DiscoveredVault vault) => ReadLog(vault, RequiredHead());

    public VaultLogSnapshot ReadLog(DiscoveredVault vault, string revision)
    {
        CheckVault(vault);
        CheckRevision(revision);
        var content = _files.Read(revision, $"{vault.Name}/{VaultFiles.Log}") ??
            throw new FileNotFoundException("Falta log.md en el vault.");
        return new(revision, VaultLog.Read(content));
    }

    public IReadOnlyList<VaultIndexPage> ReadIndex(DiscoveredVault vault, string revision)
    {
        CheckVault(vault);
        CheckRevision(revision);
        return VaultIndex.ReadCatalog(_files.WithConfig(vault, revision), _files.Wiki(revision, vault.Name));
    }

    private static void CheckRevision(string revision)
    {
        if (!SearchRevision.IsCommit(revision))
        {
            throw new ArgumentException("Se requiere un identificador completo de commit.", nameof(revision));
        }
    }

    public string FindLogEntryCommit(DiscoveredVault vault, VaultLogSnapshot snapshot, VaultLogEntry entry)
    {
        CheckVault(vault);
        if (!snapshot.Log.Entries.Contains(entry) || snapshot.Revision.Length is not (40 or 64) ||
            !snapshot.Revision.All(char.IsAsciiHexDigit) || entry.LineNumber <= 0)
        {
            throw new ArgumentException("La entrada no pertenece a una lectura válida del log.", nameof(entry));
        }

        var range = FormattableString.Invariant($"{entry.LineNumber},{entry.LineNumber}");
        return _git.Text("blame", "--line-porcelain", "-L", range, snapshot.Revision, "--",
            $"{vault.Name}/{VaultFiles.Log}").Split(' ', 2)[0];
    }

    private void CheckVault(DiscoveredVault vault)
    {
        ArgumentNullException.ThrowIfNull(vault);
        if (!PageNames.IsValid(vault.Name, 64) || !SamePath(_root, vault.RepositoryPath) ||
            !SamePath(Path.Combine(_root, vault.Name), vault.FolderPath))
        {
            throw new ArgumentException("El vault debe pertenecer al repositorio de contenido.", nameof(vault));
        }
    }

    private string RequiredHead() => _files.Head() ??
        throw new IOException("El repositorio de contenido no tiene ningún commit.");

    private string Commit(string? revision, VaultSyncCommit operation, IReadOnlyList<VaultGitFiles.Change> changes)
    {
        var date = _time.GetLocalNow();
        var actor = VaultCommitMessage.Author(operation, _options ?? new("local", "main")) with { Date = date };
        return _files.Commit(revision, VaultCommitMessage.Format(operation), changes, date: date, author: actor,
            commitPrepared: _commitPrepared);
    }

    private static bool SamePath(string first, string second) =>
        string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(first)),
            Path.TrimEndingDirectorySeparator(Path.GetFullPath(second)),
            OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);

    private static void RemoveIfEmpty(string directory)
    {
        if (Directory.Exists(directory) && !Directory.EnumerateFileSystemEntries(directory).Any())
        {
            Directory.Delete(directory);
        }
    }
}
