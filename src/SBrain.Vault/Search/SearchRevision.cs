using System.Text;

namespace SBrain.Vault;

internal sealed class SearchRevision(DiscoveredVault vault)
{
    private readonly SourceGit _git = new(vault.RepositoryPath);

    internal void ProtectDerivedFiles(string name, string commit)
    {
        var folder = $"{vault.Name}/.kb";
        // Un índice jamás debe sustituir un fichero versionado ni quedar expuesto a git add.
        if (_git.Text("ls-files", "-z", "--", folder).Length > 0 ||
            _git.Text("ls-tree", "-z", commit, "--", folder).Length > 0)
        {
            throw new IOException("La carpeta de derivados .kb/ contiene ficheros versionados.");
        }
        try
        {
            _git.Run(["--no-literal-pathspecs", "check-ignore", "--quiet", "--no-index", "--", $"{folder}/{name}"]);
        }
        catch (SourceGitException error) when (error.ExitCode == 1)
        {
            throw new IOException("Git no ignora el fichero derivado en .kb/.", error);
        }
    }

    internal string Language(string commit)
    {
        if (_git.Text("cat-file", "-t", commit).TrimEnd() != "commit")
        {
            throw new IOException("La revisión del índice no identifica un commit.");
        }

        var snapshot = new VaultGitFiles(vault.RepositoryPath, _git).WithConfig(vault, commit);
        return snapshot.Config.Language;
    }

    internal bool IsAncestor(string before, string after)
    {
        try
        {
            _git.Run(["cat-file", "-e", $"{before}^{{commit}}"]);
            _git.Run(["merge-base", "--is-ancestor", before, after]);
            return true;
        }
        catch (SourceGitException error) when (error.ExitCode is 1 or 128)
        {
            return false;
        }
    }

    internal HashSet<string> Changes(string before, string after) =>
        Paths("diff", "--name-only", "-z", "--no-renames", "--no-ext-diff", before, after, "--", $"{vault.Name}/wiki")
            .Split('\0', StringSplitOptions.RemoveEmptyEntries)
            .Select(RelativePath).Where(IsWikiMarkdown).ToHashSet(StringComparer.Ordinal);

    internal void Read(string commit, IReadOnlySet<string>? paths, Action<string, string> add)
    {
        if (paths is { Count: 0 })
        {
            return;
        }

        var entries = Paths("ls-tree", "-rz", "--full-tree", commit, "--", $"{vault.Name}/wiki")
            .Split('\0', StringSplitOptions.RemoveEmptyEntries)
            .Select(entry =>
            {
                var tab = entry.IndexOf('\t');
                var metadata = entry[..tab].Split(' ');
                return (Path: RelativePath(entry[(tab + 1)..]), Mode: metadata[0], Oid: metadata[2]);
            })
            .Where(entry => entry.Mode is "100644" or "100755" && IsWikiMarkdown(entry.Path) &&
                (paths is null || paths.Contains(entry.Path)))
            .Select(entry => (entry.Path, entry.Oid)).ToArray();
        _git.ReadBlobs(entries, (path, bytes) =>
        {
            try
            {
                add(path, PageDocument.Utf8.GetString(bytes));
            }
            catch (DecoderFallbackException error)
            {
                throw new IOException($"'{path}' no se puede indexar porque no está en UTF-8 válido.", error);
            }
        });
    }

    internal static bool IsCommit(string? value) => value is { Length: 40 or 64 } &&
        value.All(character => character is >= '0' and <= '9' or >= 'a' and <= 'f');

    private string Paths(params string[] arguments)
    {
        try
        {
            return PageDocument.Utf8.GetString(_git.Bytes(arguments));
        }
        catch (DecoderFallbackException error)
        {
            throw new IOException("Git contiene una ruta de wiki/ que no está en UTF-8 válido.", error);
        }
    }

    private string RelativePath(string path) => path[(vault.Name.Length + 1)..];

    private static bool IsWikiMarkdown(string path) => path.StartsWith("wiki/", StringComparison.Ordinal) &&
        path.EndsWith(".md", StringComparison.Ordinal);
}
