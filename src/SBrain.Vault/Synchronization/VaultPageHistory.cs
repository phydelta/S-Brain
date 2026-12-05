using System.Globalization;

namespace SBrain.Vault;

public sealed record VaultPageDates(string Created, string Updated);

public sealed record VaultPageHistoryResult(string Revision, VaultPageDates Dates, VaultChangeAttribution Attribution);

public static class VaultPageHistory
{
    /// <summary>Calcula fechas y autoría sobre una revisión del clon, sin leer el árbol de trabajo.</summary>
    public static VaultPageHistoryResult Read(DiscoveredVault vault, string pagePath, string revision)
    {
        ArgumentNullException.ThrowIfNull(vault);
        if (!PageNames.IsValid(vault.Name, 64) || !pagePath.StartsWith("wiki/", StringComparison.Ordinal) ||
            !pagePath.EndsWith(".md", StringComparison.Ordinal) ||
            pagePath.Split('/').Any(segment => !SourcePaths.IsPortableSegment(segment)) ||
            revision.Length is not (40 or 64) || !revision.All(char.IsAsciiHexDigit))
        {
            throw new ArgumentException("Indique una página del vault y una revisión Git completa.");
        }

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
            if (added is null || VaultCommitMessage.Trailer(tags, "Operation") != "rename" ||
                VaultCommitMessage.Trailer(tags, "Page") != Path.GetFileNameWithoutExtension(added) ||
                VaultCommitMessage.Trailer(tags, "From") is not { } previousSlug ||
                !tags.Any(tag => tag.Key == "S-Brain-Vault" && tag.Value == vault))
            {
                return result[1];
            }

            var parent = git.Text("show", "-s", "--format=%P", commit).Trim();
            if (parent.Length == 0 || parent.Contains(' '))
            {
                return result[1];
            }

            var previous = git.Text("diff-tree", "-r", "--no-commit-id", "--no-renames", "--diff-filter=D",
                    "--name-only", "-z", parent, commit, "--", $"{vault}/wiki")
                .Split('\0', StringSplitOptions.RemoveEmptyEntries)
                .Where(name => Path.GetFileNameWithoutExtension(name) == previousSlug).ToArray();
            if (previous.Length != 1)
            {
                return result[1];
            }

            // Un rename del sistema conserva identidad aun si la edición impide que Git detecte similitud.
            (path, revision) = (previous[0], parent);
        }
    }
}
