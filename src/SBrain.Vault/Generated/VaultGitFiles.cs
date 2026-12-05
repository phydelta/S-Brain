namespace SBrain.Vault;

internal sealed class VaultGitFiles(string root, SourceGit git)
{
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

    internal IEnumerable<(string Path, byte[] Content)> Wiki(string revision, string vaultName)
    {
        foreach (var entry in git.Text("ls-tree", "-rz", revision, "--", $"{vaultName}/wiki")
                     .Split('\0', StringSplitOptions.RemoveEmptyEntries))
        {
            var tab = entry.IndexOf('\t');
            var metadata = entry[..tab].Split(' ');
            var path = entry[(tab + 1)..];
            if (metadata[0] is "100644" or "100755" && path.EndsWith(".md", StringComparison.Ordinal))
            {
                yield return (path[(vaultName.Length + 1)..], git.Bytes(["cat-file", "blob", metadata[2]]));
            }
        }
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
                foreach (var change in changes)
                {
                    var bytes = git.Bytes(["cat-file", "blob", $":{change.File.Path}"]);
                    if (!bytes.AsSpan().SequenceEqual(change.Content))
                    {
                        throw new IOException($"Git no conservó los bytes previstos de '{change.File.Path}'.");
                    }
                }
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
