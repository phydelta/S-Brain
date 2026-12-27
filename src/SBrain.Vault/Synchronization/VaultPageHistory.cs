using System.Globalization;

namespace SBrain.Vault;

public sealed record VaultPageDates(string Created, string Updated);

public sealed record VaultPageHistoryResult(string Revision, VaultPageDates Dates, VaultChangeAttribution Attribution);

/// <summary>Commit que cambió una página.</summary>
/// <param name="Path">Ruta que tenía la página en ese commit, relativa al vault.</param>
public sealed record VaultPageVersion(string Commit, string Date, string Subject, string Path, VaultChangeAttribution Attribution);

/// <summary>Último cambio de una página y si está revisada (FM-021).</summary>
public sealed record VaultPageState(string Commit, string Updated, VaultChangeAttribution Attribution);

public static class VaultPageHistory
{
    // %(trailers) lee el mensaje sin divisor «---», igual que VaultCommitMessage.Trailers.
    private const string Format = "--format=%x01%H%x02%cI%x02%s%x02%(trailers:only,unfold)%x02";

    /// <summary>Commits que cambiaron una página, del más reciente al más antiguo, a través de sus renombrados
    /// (UI-023).</summary>
    public static IReadOnlyList<VaultPageVersion> List(DiscoveredVault vault, string pagePath, string revision)
    {
        Check(vault, pagePath, revision);
        var git = new SourceGit(vault.RepositoryPath);
        var versions = new List<VaultPageVersion>();
        var (path, from) = ($"{vault.Name}/{pagePath}", revision);
        while (true)
        {
            var records = Records(git.Text("-c", "core.quotepath=false", "log", "--follow", "--find-renames", "--name-only", "-z", Format, from, "--", path));
            if (records.Count == 0)
            {
                return versions;
            }
            foreach (var record in records)
            {
                // Una página que viene de fuera de un vault sigue siendo la misma: su ruta se enseña entera.
                var file = record.Files.FirstOrDefault() ?? path;
                versions.Add(new(record.Commit, FormatDate(record.Date), record.Subject, file.StartsWith(vault.Name + "/", StringComparison.Ordinal)
                        ? file[(vault.Name.Length + 1)..] : file,
                    VaultCommitMessage.Attribution(record.Trailers, Path.GetFileNameWithoutExtension(file))));
            }
            var oldest = records[^1];
            if (Previous(git, vault.Name, oldest.Commit, oldest.Files.FirstOrDefault() ?? path, oldest.Trailers) is not { } previous)
            {
                return versions;
            }
            (path, from) = previous;
        }
    }

    /// <summary>Texto de una página en una de las versiones de <see cref="List"/>.</summary>
    /// <returns><c>null</c> si no existe o no es texto UTF-8.</returns>
    public static string? ReadText(DiscoveredVault vault, VaultPageVersion version)
    {
        try
        {
            return new VaultGitFiles(vault.RepositoryPath, new SourceGit(vault.RepositoryPath))
                .Read(version.Commit, $"{vault.Name}/{version.Path}") is { } bytes ? PageDocument.Utf8.GetString(bytes) : null;
        }
        catch (Exception error) when (error is IOException or System.Text.DecoderFallbackException)
        {
            return null;
        }
    }

    /// <summary>Último cambio y revisión de todas las páginas del vault, por ruta relativa, con dos lecturas del historial.</summary>
    public static IReadOnlyDictionary<string, VaultPageState> ReadAll(DiscoveredVault vault, string revision)
    {
        Check(vault, "wiki/pagina.md", revision);
        var git = new SourceGit(vault.RepositoryPath);
        var order = git.Text("rev-list", "--topo-order", revision).Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select((commit, index) => (commit, index)).ToDictionary(item => item.commit, item => item.index, StringComparer.Ordinal);
        var reviews = Records(git.Text("log", "--fixed-strings", "--grep=S-Brain-Reviewed: ", "-z", Format, revision))
            .Where(record => record.Trailers.Any(tag => tag.Key.Equals("S-Brain-Vault", StringComparison.OrdinalIgnoreCase) &&
                tag.Value == vault.Name))
            .SelectMany(record => record.Trailers.Where(tag => tag.Key.Equals("S-Brain-Reviewed", StringComparison.OrdinalIgnoreCase))
                .Select(tag => (Slug: tag.Value, Order: order[record.Commit])))
            .GroupBy(item => item.Slug, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.Min(item => item.Order), StringComparer.Ordinal);

        var states = new Dictionary<string, VaultPageState>(StringComparer.Ordinal);
        foreach (var record in Records(git.Text("-c", "core.quotepath=false", "log", "--topo-order", "--no-renames", "--name-only", "-z", Format, revision, "--",
                     $"{vault.Name}/wiki")))
        {
            foreach (var file in record.Files)
            {
                var path = file[(vault.Name.Length + 1)..];
                if (states.ContainsKey(path))
                {
                    continue;
                }
                var slug = Path.GetFileNameWithoutExtension(path);
                var attribution = VaultCommitMessage.Attribution(record.Trailers, slug);
                states.Add(path, new(record.Commit, FormatDate(record.Date), attribution with
                {
                    IsReviewed = attribution.IsReviewed || reviews.TryGetValue(slug, out var review) && review < order[record.Commit]
                }));
            }
        }
        return states;
    }

    private sealed record Record(string Commit, string Date, string Subject, List<KeyValuePair<string, string>> Trailers, string[] Files);

    private static List<Record> Records(string log) => log.Split('\x01').Skip(1).Select(text =>
    {
        var parts = text.Split('\x02', 5);
        return new Record(parts[0], parts[1], parts[2],
            parts[3].Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(line => line.Split(':', 2))
                .Where(tag => tag.Length == 2).Select(tag => KeyValuePair.Create(tag[0].Trim(), tag[1].Trim())).ToList(),
            parts[4].Split('\0').Select(name => name.TrimStart('\n')).Where(name => name.Length > 0).ToArray());
    }).ToList();

    private static void Check(DiscoveredVault vault, string pagePath, string revision)
    {
        ArgumentNullException.ThrowIfNull(vault);
        if (!PageNames.IsValid(vault.Name, 64) || !pagePath.StartsWith("wiki/", StringComparison.Ordinal) ||
            !pagePath.EndsWith(".md", StringComparison.Ordinal) ||
            pagePath.Split('/').Any(segment => !SourcePaths.IsPortableSegment(segment)) ||
            revision.Length is not (40 or 64) || !revision.All(char.IsAsciiHexDigit))
        {
            throw new ArgumentException("Indique una página del vault y una revisión Git completa.");
        }
    }

    /// <summary>Calcula fechas y autoría sobre una revisión del clon, sin leer el árbol de trabajo.</summary>
    public static VaultPageHistoryResult Read(DiscoveredVault vault, string pagePath, string revision)
    {
        Check(vault, pagePath, revision);
        var git = new SourceGit(vault.RepositoryPath);
        var path = $"{vault.Name}/{pagePath}";
        var entry = git.Text("ls-tree", "-z", revision, "--", path);
        if (entry.Length == 0 || !entry.StartsWith("100644 ", StringComparison.Ordinal) &&
            !entry.StartsWith("100755 ", StringComparison.Ordinal))
        {
            throw new FileNotFoundException($"'{path}' no es una página en la revisión solicitada.");
        }

        var created = FindCreation(git, vault.Name, path, revision);
        var changed = git.Text("log", "-1", "--follow", "--find-renames",
            "--format=%H%x00%cI", revision, "--", path).TrimEnd('\r', '\n').Split('\0');
        if (changed.Length != 2 || created.Length == 0)
        {
            throw new IOException($"No se pudo determinar el historial de '{path}'.");
        }

        var last = changed[0];
        var slug = Path.GetFileNameWithoutExtension(pagePath);
        List<KeyValuePair<string, string>> Trailers(string commit) =>
            VaultCommitMessage.Trailers(git, git.Text("show", "-s", "--format=%B", commit));
        var actor = VaultCommitMessage.Attribution(Trailers(last), slug);
        if (!actor.IsReviewed && last != revision)
        {
            var newer = git.Text("log", "--format=%H", "--fixed-strings", $"--grep=S-Brain-Reviewed: {slug}", $"{last}..{revision}")
                .Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            var reviewed = newer.Select(Trailers).Any(tags => tags.Any(tag =>
                    tag.Key.Equals("S-Brain-Vault", StringComparison.OrdinalIgnoreCase) && tag.Value == vault.Name) &&
                VaultCommitMessage.Attribution(tags, slug, changed: false).IsReviewed);
            actor = actor with { IsReviewed = reviewed };
        }

        return new(revision, new(FormatDate(created), FormatDate(changed[1])), actor);
    }

    private static string FormatDate(string date) =>
        VaultSyncGit.ParseDate(date).ToString("yyyy-MM-dd'T'HH:mm:sszzz", CultureInfo.InvariantCulture);

    private static string FindCreation(SourceGit git, string vault, string path, string revision)
    {
        while (true)
        {
            var result = git.Text("log", "-1", "--follow", "--find-renames", "--diff-filter=A",
                "--format=%H%x00%cI", "--name-only", "-z", revision, "--", path).Split('\0');
            if (result.Length < 3)
            {
                return "";
            }

            var added = result.Skip(2).Select(value => value.TrimStart('\n')).FirstOrDefault(value => value.Length != 0);
            var commit = result[0];
            var tags = VaultCommitMessage.Trailers(git, git.Text("show", "-s", "--format=%B", commit));
            if (Previous(git, vault, commit, added, tags) is not { } previous)
            {
                return result[1];
            }

            (path, revision) = previous;
        }
    }

    /// <summary>La página antes de un renombrado del sistema, que conserva la identidad aunque la edición impida que Git
    /// detecte la similitud.</summary>
    private static (string Path, string Revision)? Previous(SourceGit git, string vault, string commit, string? added,
        List<KeyValuePair<string, string>> tags)
    {
        if (added is null || VaultCommitMessage.Trailer(tags, "Operation") != "rename" ||
            VaultCommitMessage.Trailer(tags, "Page") != Path.GetFileNameWithoutExtension(added) ||
            VaultCommitMessage.Trailer(tags, "From") is not { } slug ||
            !tags.Any(tag => tag.Key == "S-Brain-Vault" && tag.Value == vault))
        {
            return null;
        }
        var parent = git.Text("show", "-s", "--format=%P", commit).Trim();
        if (parent.Length == 0 || parent.Contains(' '))
        {
            return null;
        }
        var previous = git.Text("diff-tree", "-r", "--no-commit-id", "--no-renames", "--diff-filter=D",
                "--name-only", "-z", parent, commit, "--", $"{vault}/wiki")
            .Split('\0', StringSplitOptions.RemoveEmptyEntries)
            .Where(name => Path.GetFileNameWithoutExtension(name) == slug).ToArray();
        return previous.Length == 1 ? (previous[0], parent) : null;
    }
}
