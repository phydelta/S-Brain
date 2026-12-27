using System.Globalization;

namespace SBrain.Vault;

internal sealed class VaultGitFiles(string root, SourceGit git)
{
    private const long WikiBatchBytes = 16 * 1024 * 1024;
    private static readonly string[] ExactBytes = ["-c", "core.autocrlf=false"];

    internal string? Head()
    {
        try
        {
            return git.Text("rev-parse", "--verify", "--quiet", "HEAD").Trim();
        }
        catch (SourceGitException error) when (error.ExitCode == 1)
        {
            return null;
        }
    }

    internal byte[]? Read(string? revision, string path)
    {
        var bytes = Read(revision, path, out var nonRegular);
        if (nonRegular)
        {
            throw new IOException($"'{path}' no es un fichero regular en Git.");
        }

        return bytes;
    }

    internal byte[]? Read(string? revision, string path, out bool nonRegular)
    {
        nonRegular = false;
        if (revision is null)
        {
            return null;
        }

        var entry = git.Text("ls-tree", "-z", revision, "--", path);
        if (entry.Length == 0)
        {
            return null;
        }

        var metadata = entry[..entry.IndexOf('\t')].Split(' ');
        nonRegular = metadata[0] is not ("100644" or "100755");
        return nonRegular ? null : git.Bytes(["cat-file", "blob", metadata[2]]);
    }

    // Cada lote se lee con un solo proceso y su tamaño acota el contenido que hay a la vez en memoria.
    internal IEnumerable<(string Path, byte[] Content)> Wiki(string revision, string vaultName,
        long batchBytes = WikiBatchBytes)
    {
        var batch = new List<(string Path, string Oid)>();
        var batchSize = 0L;
        foreach (var entry in git.Text("ls-tree", "-rlz", revision, "--", $"{vaultName}/wiki")
                     .Split('\0', StringSplitOptions.RemoveEmptyEntries))
        {
            var tab = entry.IndexOf('\t');
            var metadata = entry[..tab].Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var path = entry[(tab + 1)..];
            if (metadata[0] is not ("100644" or "100755") || !path.EndsWith(".md", StringComparison.Ordinal))
            {
                continue;
            }

            // Git no da el tamaño de un objeto que falta en el repositorio.
            if (!long.TryParse(metadata[3], NumberStyles.None, CultureInfo.InvariantCulture, out var size))
            {
                throw new IOException($"Git no pudo leer el objeto de '{path}'.");
            }

            if (batch.Count > 0 && batchSize + size > batchBytes)
            {
                foreach (var page in ReadBatch(batch))
                {
                    yield return page;
                }

                batch.Clear();
                batchSize = 0;
            }

            batch.Add((path[(vaultName.Length + 1)..], metadata[2]));
            batchSize += size;
        }

        foreach (var page in ReadBatch(batch))
        {
            yield return page;
        }
    }

    private List<(string Path, byte[] Content)> ReadBatch(List<(string Path, string Oid)> batch)
    {
        var pages = new List<(string Path, byte[] Content)>(batch.Count);
        git.ReadBlobs(batch, (path, content) => pages.Add((path, content)));
        return pages;
    }

    internal DiscoveredVault WithConfig(DiscoveredVault vault, string revision)
    {
        var marker = Read(revision, $"{vault.Name}/{VaultFiles.Marker}") ??
            throw new FileNotFoundException("Falta vault.yaml en la revisión del vault.");
        var result = new VaultLoader().LoadText(System.Text.Encoding.UTF8.GetString(marker).TrimStart('\uFEFF'));
        if (!result.IsValid)
        {
            throw new IOException(result.Errors[0].Message);
        }

        return vault with { Config = result.Config! };
    }

    internal FileState State(string? revision, string path, bool untracked = false)
    {
        var fullPath = VaultFiles.SafePath(root, path);
        var committed = Read(revision, path);
        var working = VaultFiles.Read(root, path);
        try
        {
            git.Run(revision is null
                ? ["diff", "--cached", "--quiet", "--no-ext-diff", "--", path]
                : ["diff", "--cached", "--quiet", "--no-ext-diff", revision, "--", path]);
        }
        catch (SourceGitException error) when (error.ExitCode == 1)
        {
            throw new IOException($"'{path}' tiene cambios preparados o un conflicto; no se sobrescribió.", error);
        }

        if (!path.EndsWith("/index.md", StringComparison.Ordinal) &&
            !(untracked && committed is null) && !Same(working, committed))
        {
            // Compara también el blob que Git obtendría de un checkout con core.autocrlf.
            if (committed is null || working is null || git.Text("hash-object", $"--path={path}", "--", path).Trim() !=
                git.Text("rev-parse", "--verify", $"{revision}:{path}").Trim())
            {
                throw new IOException($"'{path}' tiene cambios sin confirmar; no se sobrescribió.");
            }
        }

        return new(path, fullPath, committed, working);
    }

    internal string Commit(string? revision, string message, IReadOnlyList<Change> changes,
        string? additionalPath = null, DateTimeOffset? date = null, GitAuthor? author = null,
        Func<string, string, string, GitAuthor, DateTimeOffset, string>? commitPrepared = null)
    {
        if (Head() != revision)
        {
            throw new IOException("La revisión del repositorio cambió antes de confirmar.");
        }

        var written = new List<Change>();
        try
        {
            foreach (var change in changes)
            {
                using var file = new FileStream(change.File.FullPath,
                    change.File.Working is null ? FileMode.CreateNew : FileMode.Create);
                written.Add(change);
                file.Write(change.Content);
            }

            var paths = changes.Select(change => change.File.Path).ToArray();
            if (paths.Length != 0)
            {
                git.Run([.. ExactBytes, "add", "--force", "--", .. paths]);
                var expected = changes.ToDictionary(change => change.File.Path, change => change.Content, StringComparer.Ordinal);
                git.ReadBlobs(paths.Select(path => (path, $":{path}")).ToArray(), (path, bytes) =>
                {
                    if (!bytes.AsSpan().SequenceEqual(expected[path]))
                    {
                        throw new IOException($"Git no conservó los bytes previstos de '{path}'.");
                    }
                });
            }

            if (commitPrepared is not null && revision is not null && author is not null && date is not null)
            {
                return commitPrepared(revision, git.Text("write-tree").Trim(), message, author, date.Value);
            }

            git.Run([.. ExactBytes, "commit", "--only", "--cleanup=verbatim", "-F", "-", "--",
                .. paths, .. (additionalPath is null ? [] : new[] { additionalPath })],
                PageDocument.Utf8.GetBytes(message), committerDate: date, author: author, systemCommitter: author is not null);
        }
        catch (Exception error) when (written.Count > 0 && error is IOException or UnauthorizedAccessException)
        {
            try
            {
                var paths = written.Select(change => change.File.Path).ToArray();
                git.Run(revision is null
                    ? ["rm", "--cached", "--ignore-unmatch", "-f", "--", .. paths]
                    : ["reset", "--quiet", revision, "--", .. paths]);
                foreach (var change in written)
                {
                    if (change.File.Working is { } previous)
                    {
                        File.WriteAllBytes(change.File.FullPath, previous);
                    }
                    else
                    {
                        File.Delete(change.File.FullPath);
                    }
                }
            }
            catch (Exception cleanup) when (cleanup is IOException or UnauthorizedAccessException)
            {
                throw new IOException("No se pudieron restaurar los ficheros administrados tras el fallo de Git.",
                    new AggregateException(error, cleanup));
            }

            throw;
        }

        return Head() ?? throw new IOException("Git no devolvió el commit confirmado.");
    }

    internal static bool Same(byte[]? first, byte[]? second) =>
        first is null ? second is null : second is not null && first.AsSpan().SequenceEqual(second);

    internal sealed record FileState(string Path, string FullPath, byte[]? Committed, byte[]? Working);

    internal sealed record Change(FileState File, byte[] Content);
}
