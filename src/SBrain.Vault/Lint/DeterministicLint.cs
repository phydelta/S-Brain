using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace SBrain.Vault;

/// <summary>Estado derivado de una instalación. El directorio de estado se mantiene fuera de los repositorios de contenido.</summary>
public sealed class DeterministicLint
{
    public static TimeSpan DefaultFullInterval { get; } = TimeSpan.FromHours(24);

    private readonly LintRepository[] _repositories;
    private readonly string _state;
    private readonly bool _installationDatabase;
    private readonly IMermaidValidator? _mermaid;
    private readonly long _rawMaxBytes;
    private readonly TimeProvider _clock;
    private readonly Lock _run = new();
    private readonly Lock _read = new();

    public DeterministicLint(IEnumerable<LintRepository> repositories, string stateDirectory,
        IMermaidValidator? mermaid = null, long rawMaxBytes = SourceRepository.DefaultMaxBytes, TimeProvider? clock = null)
        : this(repositories, stateDirectory, false, mermaid, rawMaxBytes, clock)
    {
    }

    public static DeterministicLint ForInstallation(IEnumerable<LintRepository> repositories, string stateDatabase,
        IMermaidValidator? mermaid = null, long rawMaxBytes = SourceRepository.DefaultMaxBytes, TimeProvider? clock = null) =>
        new(repositories, stateDatabase, true, mermaid, rawMaxBytes, clock);

    private DeterministicLint(IEnumerable<LintRepository> repositories, string state, bool installationDatabase,
        IMermaidValidator? mermaid, long rawMaxBytes, TimeProvider? clock)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(rawMaxBytes);
        _repositories = repositories.Select(repo => repo with
        {
            Root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(repo.Root))
        }).OrderBy(repo => repo.Id, StringComparer.Ordinal).ToArray();
        _installationDatabase = installationDatabase;
        _state = Path.GetFullPath(state);
        var stateRoot = installationDatabase ? Path.GetDirectoryName(_state)! : _state;
        var roots = new HashSet<string>(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var repo in _repositories)
        {
            var relative = Path.GetRelativePath(repo.Root, stateRoot);
            if (string.IsNullOrWhiteSpace(repo.Id) || !ids.Add(repo.Id) || !roots.Add(repo.Root) ||
                (!Path.IsPathRooted(relative) && relative != ".." &&
                    !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal)))
            {
                throw new ArgumentException("Los repositorios deben ser únicos y el estado del lint debe estar fuera de ellos.",
                    nameof(repositories));
            }
        }
        _mermaid = mermaid;
        _rawMaxBytes = rawMaxBytes;
        _clock = clock ?? TimeProvider.System;
    }

    public LintRunResult ReadStatus()
    {
        try
        {
            lock (_read)
            {
                return ReadState();
            }
        }
        catch (Exception error) when (IsOperational(error))
        {
            return new(null, error.Message, _clock.GetUtcNow());
        }
    }

    /// <summary>Recalcula el estado tras un cambio confirmado, periódicamente o a petición. No escribe en los repositorios.</summary>
    /// <remarks>El consumidor serializa los cambios de los clones de contenido mientras se toma la instantánea.</remarks>
    public LintRunResult Run()
    {
        lock (_run)
        {
            var prior = ReadStatus();
            try
            {
                var repositories = _repositories.Select(repo => new LintClone(repo)).ToArray();
                var findings = new LintEvaluation(repositories, prior.Snapshot?.Findings ?? [], _mermaid, _rawMaxBytes).Evaluate();
                foreach (var repo in repositories)
                {
                    repo.Verify();
                }
                var commits = repositories.ToDictionary(repo => repo.Repository.Id, repo => repo.Commit, StringComparer.Ordinal);
                var current = new LintRunResult(new(_clock.GetUtcNow(), commits, findings));
                WriteState(current);
                return current;
            }
            catch (Exception error) when (IsOperational(error))
            {
                var status = new LintRunResult(prior.Snapshot, error.Message, _clock.GetUtcNow());
                try
                {
                    WriteState(status);
                    return status;
                }
                catch (Exception writeError) when (IsOperational(writeError))
                {
                    return status with { Error = $"{status.Error} No se pudo guardar el estado: {writeError.Message}" };
                }
            }
        }
    }

    private LintRunResult ReadState()
    {
        var path = _installationDatabase ? _state : VaultFiles.SafePath(_state, "lint.db");
        if (!File.Exists(path))
        {
            return new(null);
        }
        using var db = new SqliteConnection(ConnectionString(path, SqliteOpenMode.ReadOnly));
        db.Open();
        using var query = db.CreateCommand();
        if (_installationDatabase)
        {
            query.CommandText = "SELECT name FROM sqlite_schema WHERE type = 'table' AND name = 'lint_state'";
            if (query.ExecuteScalar() is null)
            {
                return new(null);
            }
        }
        query.CommandText = "SELECT snapshot FROM lint_state WHERE version = 1";
        var value = query.ExecuteScalar();
        if (value is null && _installationDatabase)
        {
            return new(null);
        }
        return value is string payload &&
            JsonSerializer.Deserialize(payload, LintJsonContext.Default.LintRunResult) is { } result
            ? result : throw new IOException("El estado de lint no tiene una instantánea válida.");
    }

    private void WriteState(LintRunResult status)
    {
        if (_installationDatabase)
        {
            using var db = new SqliteConnection(ConnectionString(_state, SqliteOpenMode.ReadWrite));
            db.Open();
            using var command = db.CreateCommand();
            command.CommandText = """
                CREATE TABLE IF NOT EXISTS lint_state(version INTEGER PRIMARY KEY, snapshot TEXT NOT NULL);
                INSERT INTO lint_state(version, snapshot) VALUES(1, $payload)
                ON CONFLICT(version) DO UPDATE SET snapshot = excluded.snapshot;
                """;
            command.Parameters.AddWithValue("$payload", JsonSerializer.Serialize(status, LintJsonContext.Default.LintRunResult));
            command.ExecuteNonQuery();
            return;
        }
        var path = VaultFiles.SafePath(_state, "lint.db");
        Directory.CreateDirectory(_state);
        var temporary = Path.Combine(_state, $"lint-{Guid.NewGuid():N}.tmp.db");
        try
        {
            using (var db = new SqliteConnection(ConnectionString(temporary, SqliteOpenMode.ReadWriteCreate)))
            {
                db.Open();
                using var create = db.CreateCommand();
                create.CommandText = """
                    CREATE TABLE lint_state(version INTEGER PRIMARY KEY, snapshot TEXT NOT NULL);
                    INSERT INTO lint_state(version, snapshot) VALUES(1, $payload);
                    """;
                create.Parameters.AddWithValue("$payload", JsonSerializer.Serialize(status, LintJsonContext.Default.LintRunResult));
                create.ExecuteNonQuery();
            }
            lock (_read)
            {
                File.Move(temporary, path, overwrite: true);
            }
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    private static string ConnectionString(string path, SqliteOpenMode mode) => new SqliteConnectionStringBuilder
    {
        DataSource = path, Mode = mode, Pooling = false, DefaultTimeout = 2
    }.ToString();

    internal static bool IsOperational(Exception error) =>
        error is IOException or UnauthorizedAccessException or JsonException or SqliteException;
}

internal sealed class LintClone
{
    internal LintClone(LintRepository repository)
    {
        Repository = repository;
        Git = new SourceGit(repository.Root);
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(Git.Text("rev-parse", "--show-toplevel").TrimEnd('\r', '\n')));
        if (!string.Equals(root, repository.Root,
                OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
        {
            throw new IOException($"'{repository.Id}' no identifica la raíz de un repositorio de contenido.");
        }
        Commit = Head();
        Verify();
    }

    internal LintRepository Repository { get; }
    internal SourceGit Git { get; }
    internal string Commit { get; }

    internal void Verify()
    {
        if (Head() != Commit || Git.Text("status", "--porcelain", "-z", "--untracked-files=all").Length > 0)
        {
            throw new IOException($"El repositorio '{Repository.Id}' no conserva un checkout limpio del commit evaluado.");
        }
    }

    private string Head() => Git.Text("rev-parse", "--verify", "HEAD").TrimEnd('\r', '\n');
}

internal sealed class LintFindings(IEnumerable<LintFinding> previous)
{
    private readonly Dictionary<string, LintFinding> _current = new(StringComparer.Ordinal);
    private readonly ILookup<(string Rule, string? Repo, string? Vault), LintFinding> _prior =
        previous.ToLookup(finding => (finding.Rule, finding.Repo, finding.Vault));

    internal IReadOnlyList<LintFinding> Ordered() => _current.Values
        .OrderBy(item => item.Repo, StringComparer.Ordinal).ThenBy(item => item.Vault, StringComparer.Ordinal)
        .ThenBy(item => item.Path, StringComparer.Ordinal).ThenBy(item => item.Line)
        .ThenBy(item => item.Rule, StringComparer.Ordinal).ThenBy(item => item.Id, StringComparer.Ordinal).ToArray();

    internal void Add(LintClone clone, DiscoveredVault? vault, string rule, string? path, string? element = null,
        int? line = null, IReadOnlyDictionary<string, string>? details = null)
    {
        var definition = LintCatalog.ById[rule];
        var identity = JsonSerializer.Serialize(new[] { rule, vault?.Name ?? clone.Repository.Id, path, element });
        var id = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(identity)))[..16];
        var message = vault?.Config.Language == "en" ? definition.English : definition.Spanish;
        var finding = new LintFinding(id, rule, definition.Severity, message, clone.Commit, clone.Repository.Id,
            vault?.Name, path, line, details);
        if (!_current.TryGetValue(id, out var earlier) || (line ?? int.MaxValue) < (earlier.Line ?? int.MaxValue))
        {
            _current[id] = finding;
        }
    }

    /// <summary>Marca los hallazgos cubiertos por las excepciones de un vault (LINT-019) y devuelve las que no cubren
    /// ninguno (LINT-020). Si su regla no se pudo evaluar en el fichero, no se sabe si sobran.</summary>
    internal IReadOnlyList<VaultLintException> Accept(string vault, IReadOnlyList<VaultLintException> exceptions)
    {
        var findings = _current.Values.Where(finding => finding.Vault == vault).ToArray();
        foreach (var finding in findings)
        {
            var match = exceptions.FirstOrDefault(exception => Covers(exception, finding));
            _current[finding.Id] = finding with { Accepted = match is null ? null : new(match.Reason) };
        }
        return exceptions.Where(exception => !findings.Any(finding => Covers(exception, finding) ||
            finding.Rule == "check-failed" && finding.Details?.GetValueOrDefault("rule") == exception.Rule &&
            (finding.Path is null || exception.Path == finding.Path ||
                exception.Path.StartsWith(finding.Path + "/", StringComparison.Ordinal)))).Distinct().ToArray();
    }

    private static bool Covers(VaultLintException exception, LintFinding finding) =>
        exception.Rule == finding.Rule && exception.Path == finding.Path &&
        (exception.Item is null || exception.Item == finding.Details?.GetValueOrDefault("element") ||
            exception.Item == finding.Item);

    internal void Failed(LintClone clone, DiscoveredVault? vault, string rule, string? path, string reason,
        string? element = null, int? line = null, bool tree = false)
    {
        Add(clone, vault, "check-failed", path, rule + ":" + element, line,
            new Dictionary<string, string> { ["rule"] = rule, ["reason"] = reason });
        foreach (var old in _prior[(rule, clone.Repository.Id, vault?.Name)])
        {
            if ((path == old.Path || tree && (path is null || old.Path?.StartsWith(path + "/", StringComparison.Ordinal) == true)) &&
                (element is null || old.Details?.GetValueOrDefault("element") == element))
            {
                _current.TryAdd(old.Id, old);
            }
        }
    }
}
