using System.Globalization;

namespace SBrain.Vault;

internal sealed record SyncBlob(string Mode, string Oid);

internal sealed record SyncCommitInfo(string Parent, GitAuthor Author, DateTimeOffset Date, string Message,
    IReadOnlyList<KeyValuePair<string, string>> Trailers);

internal sealed class VaultSyncGit
{
    /// <summary>Marca, en la configuración del clon, que aún no se ha abierto con la base del estado. Va en el propio clon
    /// para que una interrupción no la separe de él.</summary>
    internal const string NewKey = "s-brain.new";

    private readonly VaultSyncOptions _options;
    private readonly SourceGit _checkout;
    internal readonly SourceGit Git;
    internal readonly VaultGitFiles Files;
    internal string Root { get; }
    internal string GitDirectory { get; }
    internal string Branch => $"refs/heads/{_options.Branch}";
    private string RemoteBranch => $"refs/remotes/{_options.Remote}/{_options.Branch}";
    private string FetchedBranch => $"refs/s-brain/fetched/{_options.Id}";
    private readonly string _zero;

    internal VaultSyncGit(string root, VaultSyncOptions options)
    {
        _options = options;
        Root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        Git = new SourceGit(Root);
        _checkout = new SourceGit(Root, skipSmudge: true);
        GitDirectory = Path.GetFullPath(Git.Text("rev-parse", "--absolute-git-dir").TrimEnd('\r', '\n'));
        if (!PathEquals(Root, Git.Text("rev-parse", "--show-toplevel").TrimEnd('\r', '\n')) ||
            Git.Text("symbolic-ref", "HEAD").Trim() != Branch)
        {
            throw new ArgumentException("Use la raíz de un clon dedicado con la rama de sincronización activa.", nameof(root));
        }

        if (!Git.Text("remote").Split('\n', StringSplitOptions.TrimEntries).Contains(options.Remote, StringComparer.Ordinal))
        {
            throw new ArgumentException("El remoto de sincronización no está configurado.", nameof(options));
        }

        Git.Run(["check-ref-format", FetchedBranch]);
        _zero = new string('0', Revision.Length);
        Files = new(Root, Git);
    }

    internal static StringComparison PathComparison =>
        OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    internal static bool PathEquals(string left, string right) =>
        string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(left)),
            Path.TrimEndingDirectorySeparator(Path.GetFullPath(right)), PathComparison);

    internal string Revision => Git.Text("rev-parse", "--verify", Branch).Trim();

    internal string? TrackingRevision => TryRevision(RemoteBranch);

    internal bool IsNew => Git.Text("config", "--local", "--default", "", "--get", NewKey).Trim().Length != 0;

    internal void ClearNew() => Git.Run(["config", "--local", "--unset-all", NewKey]);

    /// <summary>Commits de la historia de una revisión y conflictos que resolvieron.</summary>
    internal (HashSet<string> Commits, HashSet<string> ResolvedConflicts, HashSet<string> ApprovedProposals) History(string revision)
    {
        var commits = new HashSet<string>(StringComparer.Ordinal);
        var conflicts = new HashSet<string>(StringComparer.Ordinal);
        var proposals = new HashSet<string>(StringComparer.Ordinal);
        foreach (var line in Git.Text("log", "--format=%H,%(trailers:key=S-Brain-Conflict,valueonly,separator=%x20)," +
                         "%(trailers:key=S-Brain-Proposal,valueonly,separator=%x20)", revision)
                     .Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            // Los identificadores son hexadecimales: una coma dentro de un trailer solo puede ser de un commit ajeno.
            var fields = line.Split(',');
            commits.Add(fields[0]);
            conflicts.UnionWith(fields[1].Split(' ', StringSplitOptions.RemoveEmptyEntries));
            proposals.UnionWith(fields[2].Split(' ', StringSplitOptions.RemoveEmptyEntries));
        }

        return (commits, conflicts, proposals);
    }

    internal string? TryRevision(string revision)
    {
        try
        {
            return Git.Text("rev-parse", "--verify", "--quiet", revision + "^{commit}").Trim();
        }
        catch (SourceGitException error) when (error.ExitCode == 1)
        {
            return null;
        }
    }

    internal void CheckClean()
    {
        if (_checkout.Text("status", "--porcelain=v1", "-z", "--untracked-files=all").Length != 0)
        {
            throw new IOException("El clon dedicado tiene cambios sin confirmar; no se sobrescribirá.");
        }
    }

    internal string Fetch(CancellationToken cancellationToken)
    {
        Git.Run(["fetch", "--no-tags", "--no-write-fetch-head", "--no-recurse-submodules", "--refmap=", _options.Remote,
            $"+{Branch}:{FetchedBranch}"], cancellationToken: cancellationToken);
        return Git.Text("rev-parse", "--verify", FetchedBranch).Trim();
    }

    internal void Publish(string revision, string remoteRevision, CancellationToken cancellationToken)
    {
        if (remoteRevision.Length != _zero.Length || !remoteRevision.All(char.IsAsciiHexDigit))
        {
            throw new IOException("Git no devolvió una revisión remota válida.");
        }

        // Dentro del clon y no en el directorio temporal: en el contenedor es un tmpfs sin permiso de ejecución, y Git
        // omitiría el hook sin fallar, con el push hecho y los objetos LFS sin subir.
        var hooks = Directory.CreateDirectory(Path.Combine(GitDirectory, $"s-brain-push-{Guid.NewGuid():N}"));
        var hook = Path.Combine(hooks.FullName, "pre-push");
        try
        {
            // Git comprueba la revisión anunciada al actualizar la rama; el hook la liga al fetch, sin forzar el push.
            var script = $$"""
                #!/bin/sh
                unset GIT_LFS_SKIP_PUSH
                while read -r local_ref local_oid remote_ref remote_oid; do
                    if [ "$remote_oid" != '{{remoteRevision}}' ]; then
                        echo "La rama remota cambió después del fetch." >&2
                        exit 1
                    fi
                    printf '%s %s %s %s\n' "$local_ref" "$local_oid" "$remote_ref" "$remote_oid" |
                        git -c lfs.allowincompletepush=false lfs pre-push "$@" || exit 1
                done
                """;
            File.WriteAllText(hook, script.ReplaceLineEndings("\n") + "\n", PageDocument.Utf8);
            if (!OperatingSystem.IsWindows())
            {
                File.SetUnixFileMode(hook, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            }

            Git.Run(["-c", $"core.hooksPath={hooks.FullName}", "-c", $"remote.{_options.Remote}.mirror=false",
                "-c", "push.followTags=false", "push", "--porcelain", "--recurse-submodules=no",
                _options.Remote, $"{revision}:{Branch}"], cancellationToken: cancellationToken);
        }
        finally
        {
            File.Delete(hook);
            hooks.Delete();
        }
    }

    internal bool Ancestor(string ancestor, string descendant)
    {
        if (ancestor == descendant)
        {
            return true;
        }

        try
        {
            Git.Run(["merge-base", "--is-ancestor", ancestor, descendant]);
            return true;
        }
        catch (SourceGitException error) when (error.ExitCode == 1)
        {
            return false;
        }
    }

    internal string[] Pending(string upstream, string local) =>
        Git.Text("rev-list", "--reverse", "--first-parent", $"{upstream}..{local}")
            .Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);

    internal SortedDictionary<string, SyncBlob> Tree(string revision)
    {
        var result = new SortedDictionary<string, SyncBlob>(StringComparer.Ordinal);
        foreach (var item in Git.Text("ls-tree", "-rz", "--full-tree", revision)
                     .Split('\0', StringSplitOptions.RemoveEmptyEntries))
        {
            var tab = item.IndexOf('\t');
            var metadata = item[..tab].Split(' ');
            result.Add(item[(tab + 1)..], new(metadata[0], metadata[2]));
        }

        return result;
    }

    internal static string[] Changed(IReadOnlyDictionary<string, SyncBlob> previous,
        IReadOnlyDictionary<string, SyncBlob> current) => previous.Keys.Union(current.Keys, StringComparer.Ordinal)
        .Where(path => previous.GetValueOrDefault(path) != current.GetValueOrDefault(path))
        .Order(StringComparer.Ordinal).ToArray();

    internal SyncBlob Blob(byte[] bytes, string mode = "100644", string? rawPath = null)
    {
        if (rawPath is not null && !SourcePaths.IsText(SourcePaths.Extension(rawPath)))
        {
            using var pointer = new MemoryStream();
            Git.Run(["lfs", "clean", "--", rawPath], bytes, stream => stream.CopyTo(pointer));
            var encoded = pointer.ToArray();
            if ((bytes.Length != 0 || encoded.Length != 0) && SourcePointer.Parse(encoded) is null)
            {
                throw new IOException($"Git LFS no creó el puntero de '{rawPath}'.");
            }

            bytes = encoded;
        }

        using var output = new MemoryStream();
        Git.Run(["hash-object", "-w", "--stdin"], bytes, stream => stream.CopyTo(output));
        return new(mode, PageDocument.Utf8.GetString(output.ToArray()).Trim());
    }

    internal byte[] BlobBytes(SyncBlob blob) => Git.Bytes(["cat-file", "blob", blob.Oid]);

    internal VaultSyncVersion? Version(SyncBlob? blob, string path, bool allowMissingLfs = false)
    {
        if (blob is null)
        {
            return null;
        }

        var bytes = blob.Mode is "160000" or "040000" ? null : BlobBytes(blob);
        if (bytes is not null && Raw(path) is not null && SourcePointer.Parse(bytes) is { } pointer)
        {
            using var original = new MemoryStream();
            try
            {
                Git.Run(["lfs", "smudge", "--", path], bytes, stream => stream.CopyTo(original));
            }
            catch (SourceGitException error) when (allowMissingLfs)
            {
                return new(blob.Mode, blob.Oid, null, $"No se pudo leer el objeto LFS '{pointer.Hash}': {error.Message}");
            }

            original.Position = 0;
            if (original.Length != pointer.Size || SourceHash.Compute(original) != pointer.Hash)
            {
                var error = $"El objeto LFS de '{path}' no coincide con su puntero.";
                return allowMissingLfs ? new(blob.Mode, blob.Oid, null, error) : throw new IOException(error);
            }

            bytes = original.ToArray();
        }

        return new(blob.Mode, blob.Oid, bytes);
    }

    internal SyncBlob Restore(VaultSyncVersion version, string path)
    {
        if (version.Unavailable is not null)
        {
            var blob = new SyncBlob(version.Mode, version.ObjectId);
            Version(blob, path);
            return blob;
        }

        if (version.Content is null)
        {
            return new(version.Mode, version.ObjectId);
        }

        var raw = Raw(path);
        var restored = raw is not null && !SourcePaths.IsText(SourcePaths.Extension(raw))
            ? Blob(version.Content, version.Mode, raw) : null;
        // El puntero original puede incluir extensiones LFS; recrearlo solo si se ha perdido el blob.
        try
        {
            Git.Run(["cat-file", "-e", version.ObjectId]);
            return new(version.Mode, version.ObjectId);
        }
        catch (SourceGitException error) when (error.ExitCode == 1)
        {
            return restored ?? Blob(version.Content, version.Mode, raw);
        }
    }

    internal string WriteTree(string parent, IReadOnlyDictionary<string, SyncBlob?> changes)
    {
        if (changes.Count == 0)
        {
            return Git.Text("rev-parse", parent + "^{tree}").Trim();
        }

        var indexPath = Path.Combine(GitDirectory, $"s-brain-index-{Guid.NewGuid():N}");
        var index = new SourceGit(Root, indexPath);
        try
        {
            index.Run(["read-tree", parent]);
            var entries = changes.Where(item => item.Value is null)
                .Select(item => $"0 {_zero}\t{item.Key}\0")
                .Concat(changes.Where(item => item.Value is not null)
                    .Select(item => $"{item.Value!.Mode} {item.Value.Oid}\t{item.Key}\0"));
            index.Run(["update-index", "-z", "--index-info"], PageDocument.Utf8.GetBytes(string.Concat(entries)));
            return index.Text("write-tree").Trim();
        }
        finally
        {
            File.Delete(indexPath);
        }
    }

    internal string Commit(string tree, string parent, string message, GitAuthor author, DateTimeOffset now)
    {
        using var output = new MemoryStream();
        Git.Run(["-c", "commit.gpgSign=false", "commit-tree", tree, "-p", parent, "-F", "-"],
            PageDocument.Utf8.GetBytes(message), stream => stream.CopyTo(output), now, author, systemCommitter: true);
        return PageDocument.Utf8.GetString(output.ToArray()).Trim();
    }

    internal void Move(string previous, string current)
    {
        if (previous != current)
        {
            _checkout.Run(["read-tree", "-m", "-u", previous, current]);
            Git.Run(["update-ref", "-m", "S-Brain: sincronización", Branch, current, previous]);
        }
    }

    internal DateTimeOffset Date(string revision) => ParseDate(Git.Text("show", "-s", "--format=%cI", revision).Trim());

    internal SyncCommitInfo CommitInfo(string commit)
    {
        var metadata = Git.Text("show", "-s", "--format=%P%x00%an%x00%ae%x00%aI%x00%cI", commit).TrimEnd('\r', '\n').Split('\0');
        if (metadata[0].Contains(' ') || metadata[0].Length == 0)
        {
            throw new IOException($"El commit local '{commit}' no tiene un único padre; no se puede reaplicar.");
        }

        var data = Git.Text("cat-file", "commit", commit);
        var message = data[(data.IndexOf("\n\n", StringComparison.Ordinal) + 2)..];
        return new(metadata[0], new(metadata[1], metadata[2], ParseDate(metadata[3])),
            ParseDate(metadata[4]), message, VaultCommitMessage.Trailers(Git, message));
    }

    internal string Bundle(string directory, DateTimeOffset now)
    {
        Directory.CreateDirectory(directory);
        var stem = $"{_options.Id}-{now:yyyyMMdd-HHmmss}";
        var path = Path.Combine(directory, $"{stem}.bundle");
        if (File.Exists(path))
        {
            throw new IOException($"Ya existe un bundle con el nombre '{stem}'; vuelva a solicitarlo.");
        }

        Git.Run(["bundle", "create", path, Branch]);
        Git.Run(["bundle", "verify", path]);
        return path;
    }

    internal static string? Raw(string path) =>
        path.IndexOf('/') is var separator && separator > 0 && path.AsSpan(separator + 1).StartsWith("raw/") ? path : null;

    internal static DateTimeOffset ParseDate(string value) =>
        DateTimeOffset.ParseExact(value, ["yyyy-MM-dd'T'HH:mm:sszzz", "yyyy-MM-dd'T'HH:mm:ss'Z'"],
            CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal);
}
