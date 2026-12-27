using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace SBrain.Vault;

/// <summary>Estados de un hallazgo semántico (LINT-028).</summary>
public static class SemanticLintState
{
    public const string Open = "open";
    public const string Resolved = "resolved";
    public const string Discarded = "discarded";
}

/// <summary>Alcances con los que se cierra un lint semántico (LINT-026).</summary>
public static class SemanticLintScopes
{
    public const string Default = "default";
    public const string Vault = "vault";
    public const string Custom = "custom";
}

/// <param name="Severity">Opcional: la fija el catálogo, y una distinta se rechaza (LINT-002).</param>
public sealed record SemanticFindingReport(string Rule, IReadOnlyList<string> Pages, string Message,
    IReadOnlyList<LintEvidence> Evidence, IReadOnlyList<string>? Sources = null, string? Suggestion = null, string? Severity = null);

/// <param name="Result"><c>created</c>, <c>updated</c> o <c>kept_discarded</c> (LINT-030).</param>
public sealed record StoredSemanticFinding(string Id, string Result);

/// <param name="Position">Posición en la lista enviada, desde cero.</param>
public sealed record RejectedSemanticFinding(int Position, IReadOnlyList<string> Errors);

public sealed record SemanticReportResult(IReadOnlyList<StoredSemanticFinding> Stored, IReadOnlyList<RejectedSemanticFinding> Rejected);

public sealed record SemanticLintClosure(string Vault, string Commit, string Scope, DateTimeOffset ClosedAt);

/// <param name="Reason"><c>changed</c>, <c>neighbor</c> o <c>source</c>.</param>
public sealed record SemanticScopePage(string Ref, string Reason);

public sealed record SemanticLintScope(string Commit, string? SinceCommit, bool FullVault, IReadOnlyList<SemanticScopePage> Pages);

/// <summary>
/// Hallazgos y cierres del lint semántico (LINT-023 a LINT-030). El sistema no ejecuta sus reglas: guarda lo que registra el
/// agente en la base del estado y calcula el alcance y la vigencia con los objetos de Git.
/// </summary>
public sealed class SemanticLint
{
    private const int MaxFindingCharacters = 20_000;
    private readonly string _connection;
    private readonly TimeProvider _clock;
    private readonly ConcurrentDictionary<string, ContentTree?> _trees = new(StringComparer.Ordinal);

    public SemanticLint(string databasePath, TimeProvider? clock = null)
    {
        _clock = clock ?? TimeProvider.System;
        _connection = new SqliteConnectionStringBuilder { DataSource = databasePath, Pooling = false }.ToString();
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            CREATE TABLE IF NOT EXISTS semantic_finding(
                id TEXT PRIMARY KEY, vault TEXT NOT NULL, state TEXT NOT NULL CHECK(state IN ('open','resolved','discarded')),
                finding TEXT NOT NULL, evaluated TEXT NOT NULL, discarded TEXT);
            CREATE INDEX IF NOT EXISTS semantic_finding_vault ON semantic_finding(vault);
            CREATE TABLE IF NOT EXISTS semantic_lint_close(
                id INTEGER PRIMARY KEY AUTOINCREMENT, vault TEXT NOT NULL, commit_id TEXT NOT NULL,
                scope TEXT NOT NULL CHECK(scope IN ('default','vault','custom')), closed_at INTEGER NOT NULL);
            """;
        command.ExecuteNonQuery();
    }

    /// <summary>Registra los hallazgos válidos y rechaza los demás por separado (MCP-029).</summary>
    /// <param name="target">El vault, en la revisión vigente.</param>
    /// <param name="commit">Commit que evaluó el agente. Las páginas y fuentes de otro repositorio se comprueban en su revisión
    /// vigente, porque ese commit no es suyo.</param>
    /// <param name="vaults">Vaults de la instalación, en su revisión vigente.</param>
    /// <returns><c>null</c> si el vault no existe en ese commit.</returns>
    public SemanticReportResult? Report(string repository, VaultRevision target, string commit,
        IReadOnlyList<SemanticFindingReport> reports, IReadOnlyList<VaultRevision> vaults)
    {
        if (Tree(target.Vault, commit) is null)
        {
            return null;
        }
        var stored = new List<StoredSemanticFinding>();
        var rejected = new List<RejectedSemanticFinding>();
        using var connection = Open();
        using var transaction = connection.BeginTransaction();
        for (var position = 0; position < reports.Count; position++)
        {
            var report = reports[position];
            var errors = new List<string>();
            var rule = LintCatalog.SemanticRules.FirstOrDefault(item => item.Id == report.Rule);
            if (rule is null)
            {
                errors.Add($"rule: '{report.Rule}' no está en el catálogo semántico.");
            }
            else if (report.Severity is { } severity && severity != rule.Severity)
            {
                errors.Add($"severity: la de '{rule.Id}' es '{rule.Severity}', no '{severity}'.");
            }
            var pages = Normalize(report.Pages, target.Vault.Name);
            var sources = Normalize(report.Sources ?? [], target.Vault.Name);
            if (pages.Length == 0)
            {
                errors.Add("pages: indique al menos una página.");
            }
            if (string.IsNullOrWhiteSpace(report.Message))
            {
                errors.Add("message: es obligatorio.");
            }
            if (report.Evidence.Count == 0 ||
                report.Evidence.Any(item => string.IsNullOrWhiteSpace(item.Ref) || string.IsNullOrWhiteSpace(item.Text)))
            {
                errors.Add("evidence: aporte al menos un fragmento, cada uno con ref y text.");
            }
            var evaluated = Fingerprints(pages, sources, target.Vault.Name, name => name == target.Vault.Name ||
                vaults.FirstOrDefault(item => item.Vault.Name == name)?.Vault.RepositoryPath == target.Vault.RepositoryPath
                    ? Find(name) is { } same ? Tree(same.Vault, commit) : null
                    : Find(name) is { } other ? Tree(other.Vault, other.Commit) : null);
            errors.AddRange(evaluated.Where(item => item.Value is null).Select(item => item.Key.StartsWith("page ", StringComparison.Ordinal)
                ? $"pages: no existe la página '{item.Key[5..]}' en ese commit."
                : $"sources: no existe la fuente '{item.Key[7..]}' en ese commit."));

            var id = Id(report.Rule, target.Vault.Name, pages, sources);
            var finding = new LintFinding(id, report.Rule, rule?.Severity ?? "info", report.Message, commit, repository, target.Vault.Name)
            {
                Kind = LintFinding.Semantic, Pages = pages, Sources = sources.Length == 0 ? null : sources,
                Evidence = report.Evidence, Suggestion = report.Suggestion, DetectedAt = _clock.GetUtcNow()
            };
            if (JsonSerializer.Serialize(finding, LintJsonContext.Default.LintFinding).Length > MaxFindingCharacters)
            {
                errors.Add($"El hallazgo supera los {MaxFindingCharacters} caracteres: resuma el mensaje o la evidencia.");
            }
            if (errors.Count > 0)
            {
                rejected.Add(new(position, errors));
                continue;
            }

            var known = Read(connection, "WHERE id=$id", ("$id", id)).SingleOrDefault();
            if (known is { State: SemanticLintState.Discarded, Discarded: { } discarded } &&
                Same(discarded, Current(known.Finding, Find)))
            {
                stored.Add(new(id, "kept_discarded"));
                continue;
            }
            if (known is { State: SemanticLintState.Open, Finding.DetectedAt: { } detected })
            {
                finding = finding with { DetectedAt = detected };
            }
            Execute(connection, """
                INSERT INTO semantic_finding(id,vault,state,finding,evaluated) VALUES($id,$vault,'open',$finding,$evaluated)
                ON CONFLICT(id) DO UPDATE SET state='open',finding=excluded.finding,evaluated=excluded.evaluated,discarded=NULL
                """, ("$id", id), ("$vault", target.Vault.Name),
                ("$finding", JsonSerializer.Serialize(finding, LintJsonContext.Default.LintFinding)),
                ("$evaluated", JsonSerializer.Serialize(evaluated, LintJsonContext.Default.DictionaryStringString)));
            stored.Add(new(id, known is null ? "created" : "updated"));
        }
        transaction.Commit();
        return new(stored, rejected);

        VaultRevision? Find(string name) => name == target.Vault.Name ? target : vaults.FirstOrDefault(item => item.Vault.Name == name);
    }

    /// <summary>Hallazgos de los vaults dados, con su estado y su vigencia (LINT-029). Los de un vault que no está disponible no
    /// se ofrecen, como los deterministas.</summary>
    public IReadOnlyList<LintFinding> List(IReadOnlyList<VaultRevision> vaults)
    {
        using var connection = Open();
        return Read(connection, "").Where(item => vaults.Any(vault => vault.Vault.Name == item.Finding.Vault))
            .Select(item => Project(item, vaults))
            .OrderBy(item => item.Vault, StringComparer.Ordinal).ThenBy(item => item.Pages![0], StringComparer.Ordinal)
            .ThenBy(item => item.Rule, StringComparer.Ordinal).ThenBy(item => item.Id, StringComparer.Ordinal).ToArray();
    }

    public LintFinding? Find(string id, IReadOnlyList<VaultRevision> vaults)
    {
        using var connection = Open();
        return Read(connection, "WHERE id=$id", ("$id", id)).Select(item => Project(item, vaults)).SingleOrDefault();
    }

    /// <summary>Cambia el estado de un hallazgo (LINT-028). Quien llama decide si el actor puede hacerlo.</summary>
    /// <param name="from">Estado del que debe partir, o <c>null</c> si da igual.</param>
    /// <returns>El hallazgo actualizado, o <c>null</c> si no existe o no estaba en <paramref name="from"/>.</returns>
    public LintFinding? SetState(string id, string state, IReadOnlyList<VaultRevision> vaults, string? from = null)
    {
        using var connection = Open();
        using var transaction = connection.BeginTransaction();
        if (Read(connection, "WHERE id=$id", ("$id", id)).SingleOrDefault() is not { } known || from is not null && known.State != from)
        {
            return null;
        }
        var discarded = state == SemanticLintState.Discarded
            ? Current(known.Finding, name => vaults.FirstOrDefault(item => item.Vault.Name == name)) : null;
        Execute(connection, "UPDATE semantic_finding SET state=$state,discarded=$discarded WHERE id=$id", ("$state", state), ("$id", id),
            ("$discarded", discarded is null ? DBNull.Value
                : JsonSerializer.Serialize(discarded, LintJsonContext.Default.DictionaryStringString)));
        transaction.Commit();
        return Project(known with { State = state, Discarded = discarded }, vaults);
    }

    /// <summary>Cierra un lint semántico (LINT-026).</summary>
    /// <returns>Si cambió el commit de referencia del siguiente alcance por defecto, o <c>null</c> si el vault no existe en ese
    /// commit.</returns>
    public bool? Close(DiscoveredVault vault, string commit, string scope)
    {
        if (Tree(vault, commit) is null)
        {
            return null;
        }
        using var connection = Open();
        var updated = scope is SemanticLintScopes.Default or SemanticLintScopes.Vault &&
            LastClose(connection, vault.Name, reference: true)?.Commit != commit;
        Execute(connection, "INSERT INTO semantic_lint_close(vault,commit_id,scope,closed_at) VALUES($vault,$commit,$scope,$now)",
            ("$vault", vault.Name), ("$commit", commit), ("$scope", scope), ("$now", _clock.GetUtcNow().ToUnixTimeSeconds()));
        return updated;
    }

    /// <summary>Último lint semántico cerrado del vault, con cualquier alcance (LINT-035).</summary>
    public SemanticLintClosure? LastClose(string vault)
    {
        using var connection = Open();
        return LastClose(connection, vault, reference: false);
    }

    /// <summary>Alcance por defecto (LINT-023): lo cambiado desde el último cierre, sus vecinas a un salto y las páginas de las
    /// fuentes registradas desde entonces.</summary>
    public SemanticLintScope Scope(VaultRevision target, ReferenceGraph graph)
    {
        SemanticLintClosure? reference;
        using (var connection = Open())
        {
            reference = LastClose(connection, target.Vault.Name, reference: true);
        }
        var own = graph.Pages.Where(page => page.Vault == target.Vault.Name).OrderBy(page => page.Slug, StringComparer.Ordinal).ToArray();
        // Un commit de referencia que ya no está en el clon no permite saber qué ha cambiado.
        if (reference is null || Tree(target.Vault, reference.Commit) is not { } before)
        {
            return new(target.Commit, null, true, own.Select(page => new SemanticScopePage(page.Slug, "changed")).ToArray());
        }

        var current = Tree(target.Vault, target.Commit) ?? throw new IOException("No se pudo leer el vault en su revisión vigente.");
        var reasons = new Dictionary<ReferencePage, string>();
        // Se compara por ruta: una página renombrada o movida cuenta como modificada.
        foreach (var page in own.Where(page => before.Files.GetValueOrDefault(page.Path) != current.Files.GetValueOrDefault(page.Path)))
        {
            reasons.Add(page, "changed");
        }
        var pages = graph.Pages.ToDictionary(page => (page.Vault, page.Path));
        var neighbors = new List<ReferencePage>();
        foreach (var link in graph.References.Where(item => item.State is ReferenceState.Resolved or ReferenceState.MissingSection &&
                     item.Kind is ReferenceKind.Wikilink or ReferenceKind.BasedOn))
        {
            if (link.TargetPath is { } path && pages.TryGetValue((link.TargetVault, path), out var to))
            {
                if (reasons.ContainsKey(link.From))
                {
                    neighbors.Add(to);
                }
                if (reasons.ContainsKey(to))
                {
                    neighbors.Add(link.From);
                }
            }
        }
        var sources = current.Sources.Where(item => !before.Sources.ContainsKey(item.Key))
            .Select(item => new SourceReference(target.Vault.Name, item.Key)).ToHashSet();
        foreach (var evidence in graph.SourceEvidence.Where(item => item.SummaryOf is { } source && sources.Contains(source)))
        {
            if (graph.Pages.FirstOrDefault(page => page.Vault == evidence.Vault && page.Slug == evidence.PageSlug) is { } page)
            {
                reasons.TryAdd(page, "source");
            }
        }
        foreach (var page in neighbors)
        {
            reasons.TryAdd(page, "neighbor");
        }
        return new(target.Commit, reference.Commit, false, reasons
            .Select(item => new SemanticScopePage(item.Key.Vault == target.Vault.Name ? item.Key.Slug : $"{item.Key.Vault}:{item.Key.Slug}",
                item.Value))
            .OrderBy(item => item.Ref, StringComparer.Ordinal).ToArray());
    }

    private static string[] Normalize(IEnumerable<string> references, string vault) => references
        .Select(item => item.StartsWith(vault + ":", StringComparison.Ordinal) ? item[(vault.Length + 1)..] : item)
        .Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();

    // El elemento de la identidad es la lista ordenada de páginas y fuentes (LINT-006).
    private static string Id(string rule, string vault, string[] pages, string[] sources) => Convert.ToHexStringLower(
        SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new object[] { rule, vault, pages, sources }))))[..16];

    private Dictionary<string, string?> Current(LintFinding finding, Func<string, VaultRevision?> find) =>
        Fingerprints(finding.Pages ?? [], finding.Sources ?? [], finding.Vault!,
            name => find(name) is { } vault ? Tree(vault.Vault, vault.Commit) : null);

    /// <summary>Objeto de Git de cada página y fuente, o <c>null</c> si no existe.</summary>
    private static Dictionary<string, string?> Fingerprints(IEnumerable<string> pages, IEnumerable<string> sources, string vault,
        Func<string, ContentTree?> tree)
    {
        var result = new Dictionary<string, string?>(StringComparer.Ordinal);
        foreach (var page in pages)
        {
            result["page " + page] = PageNames.TrySplitReference(page, vault, out var name, out var slug)
                ? tree(name)?.Pages.GetValueOrDefault(slug) : null;
        }
        foreach (var source in sources)
        {
            result["source " + source] = PageNames.TrySplitReference(source, vault, out var name, out var key)
                ? tree(name)?.Sources.GetValueOrDefault(key) : null;
        }
        return result;
    }

    private static bool Same(Dictionary<string, string?> first, Dictionary<string, string?> second) =>
        first.Count == second.Count && first.All(item => second.TryGetValue(item.Key, out var value) && value == item.Value);

    private LintFinding Project(StoredFinding item, IReadOnlyList<VaultRevision> vaults) => item.Finding with
    {
        State = item.State,
        Outdated = item.State == SemanticLintState.Open &&
            !Same(item.Evaluated, Current(item.Finding, name => vaults.FirstOrDefault(vault => vault.Vault.Name == name)))
    };

    private ContentTree? Tree(DiscoveredVault vault, string commit)
    {
        var key = $"{vault.RepositoryPath}\n{vault.Name}\n{commit}";
        if (_trees.TryGetValue(key, out var known))
        {
            return known;
        }
        // Cada commit nuevo deja obsoleto el anterior: basta con no acumularlos.
        if (_trees.Count >= 64)
        {
            _trees.Clear();
        }
        return ContentTree.Read(vault, commit) is { } tree ? _trees[key] = tree : null;
    }

    private static SemanticLintClosure? LastClose(SqliteConnection connection, string vault, bool reference)
    {
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT commit_id,scope,closed_at FROM semantic_lint_close WHERE vault=$vault" +
            (reference ? " AND scope<>'custom'" : "") + " ORDER BY id DESC LIMIT 1";
        command.Parameters.AddWithValue("$vault", vault);
        using var reader = command.ExecuteReader();
        return reader.Read() ? new(vault, reader.GetString(0), reader.GetString(1), DateTimeOffset.FromUnixTimeSeconds(reader.GetInt64(2)))
            : null;
    }

    private static List<StoredFinding> Read(SqliteConnection connection, string where, params (string Name, object Value)[] parameters)
    {
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT state,finding,evaluated,discarded FROM semantic_finding " + where;
        foreach (var (name, value) in parameters)
        {
            command.Parameters.AddWithValue(name, value);
        }
        using var reader = command.ExecuteReader();
        var result = new List<StoredFinding>();
        while (reader.Read())
        {
            result.Add(new(reader.GetString(0),
                JsonSerializer.Deserialize(reader.GetString(1), LintJsonContext.Default.LintFinding)!,
                JsonSerializer.Deserialize(reader.GetString(2), LintJsonContext.Default.DictionaryStringString)!,
                reader.IsDBNull(3) ? null
                    : JsonSerializer.Deserialize(reader.GetString(3), LintJsonContext.Default.DictionaryStringString)));
        }
        return result;
    }

    private static void Execute(SqliteConnection connection, string sql, params (string Name, object Value)[] parameters)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        foreach (var (name, value) in parameters)
        {
            command.Parameters.AddWithValue(name, value);
        }
        command.ExecuteNonQuery();
    }

    private SqliteConnection Open()
    {
        var connection = new SqliteConnection(_connection);
        try
        {
            connection.Open();
            return connection;
        }
        catch
        {
            connection.Dispose();
            throw;
        }
    }

    private sealed record StoredFinding(string State, LintFinding Finding, Dictionary<string, string?> Evaluated,
        Dictionary<string, string?>? Discarded);

    /// <summary>Objetos de <c>wiki/</c> y <c>raw/</c> de un vault en un commit: por ruta, y las páginas y fuentes por nombre, sin
    /// las ambiguas.</summary>
    private sealed record ContentTree(IReadOnlyDictionary<string, string> Files, IReadOnlyDictionary<string, string> Pages,
        IReadOnlyDictionary<string, string> Sources)
    {
        internal static ContentTree? Read(DiscoveredVault vault, string commit)
        {
            if (commit.Length is not (40 or 64) || !commit.All(char.IsAsciiHexDigitLower))
            {
                return null;
            }
            string listing;
            try
            {
                var git = new SourceGit(vault.RepositoryPath);
                if (git.Text("cat-file", "-t", commit).Trim() != "commit" ||
                    git.Text("ls-tree", commit, "--", $"{vault.Name}/vault.yaml").Length == 0)
                {
                    return null;
                }
                listing = git.Text("ls-tree", "-rz", commit, "--", $"{vault.Name}/wiki", $"{vault.Name}/raw");
            }
            catch (SourceGitException)
            {
                return null;
            }
            var files = listing.Split('\0', StringSplitOptions.RemoveEmptyEntries).Select(entry =>
            {
                var tab = entry.IndexOf('\t', StringComparison.Ordinal);
                return (Path: entry[(tab + vault.Name.Length + 2)..], Oid: entry[..tab].Split(' ')[2]);
            }).ToDictionary(item => item.Path, item => item.Oid, StringComparer.Ordinal);
            return new(files,
                Named(files.Where(item => item.Key.StartsWith("wiki/", StringComparison.Ordinal) &&
                    item.Key.EndsWith(".md", StringComparison.Ordinal))),
                Named(files.Where(item => item.Key.StartsWith("raw/", StringComparison.Ordinal) && !SourcePaths.IsAsset(item.Key))));
        }

        private static Dictionary<string, string> Named(IEnumerable<KeyValuePair<string, string>> files) => files
            .GroupBy(item => Path.GetFileNameWithoutExtension(item.Key), StringComparer.Ordinal).Where(group => group.Count() == 1)
            .ToDictionary(group => group.Key, group => group.Single().Value, StringComparer.Ordinal);
    }
}
