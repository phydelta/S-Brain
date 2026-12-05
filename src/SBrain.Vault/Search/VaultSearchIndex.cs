using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace SBrain.Vault;

public enum SearchIndexAvailability { Current, Outdated, Unavailable }

public sealed record SearchIndexStatus(SearchIndexAvailability Availability, string? IndexedCommit, string? Error = null);
public sealed record SearchIndexUpdate(SearchIndexStatus Status, bool Rebuilt = false, int UpdatedPages = 0,
    int RemovedPages = 0);

/// <summary>Índice derivado de un vault. El servicio conserva una instancia por vault y le pasa commits confirmados.</summary>
public sealed class VaultSearchIndex
{
    private const int FormatVersion = 1;
    private readonly DiscoveredVault _vault;
    private readonly SearchRevision _revision;
    private readonly Lock _writer = new();
    private readonly Lock _access = new();
    private volatile bool _repair;

    public VaultSearchIndex(DiscoveredVault vault)
    {
        ArgumentNullException.ThrowIfNull(vault);
        if (!PageNames.IsValid(vault.Name, 64) ||
            !string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(vault.FolderPath)),
                Path.Combine(Path.TrimEndingDirectorySeparator(Path.GetFullPath(vault.RepositoryPath)), vault.Name),
                OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
        {
            throw new ArgumentException("El vault debe ser una carpeta válida directamente bajo su repositorio.", nameof(vault));
        }
        _vault = vault;
        _revision = new(vault);
    }

    public string Vault => _vault.Name;

    /// <summary>Publica el índice del commit indicado. Un fallo no cambia el commit del último índice utilizable.</summary>
    public SearchIndexUpdate Update(string commit, bool rebuild = false)
    {
        if (!SearchRevision.IsCommit(commit))
        {
            throw new ArgumentException("Se requiere un identificador completo de commit de Git.", nameof(commit));
        }

        lock (_writer)
        {
            Metadata? previous = null;
            try
            {
                var path = DatabasePath();
                _revision.ProtectDerivedFiles("search.db", commit);
                var language = _revision.Language(commit);
                previous = _repair ? null : ReadExisting(path);
                if (!rebuild && previous?.Commit == commit)
                {
                    return new(Current(commit));
                }

                if (!rebuild && previous is not null && _revision.IsAncestor(previous.Commit, commit))
                {
                    var changes = _revision.Changes(previous.Commit, commit);
                    lock (_access)
                    {
                        using var connection = Open(path, SqliteOpenMode.ReadWrite);
                        if (language != previous.Language)
                        {
                            using var inherited = Command(connection, "SELECT path FROM pages WHERE inherits_language = 1");
                            using var reader = inherited.ExecuteReader();
                            while (reader.Read())
                            {
                                changes.Add(reader.GetString(0));
                            }
                        }
                        var (updated, removed) = Populate(connection, commit, language, changes);
                        return new(Current(commit), UpdatedPages: updated, RemovedPages: removed);
                    }
                }

                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                var tempName = $"search-{Guid.NewGuid():N}.tmp.db";
                _revision.ProtectDerivedFiles(tempName, commit);
                var temporary = Path.Combine(Path.GetDirectoryName(path)!, tempName);
                try
                {
                    int added;
                    using (var connection = Open(temporary, SqliteOpenMode.ReadWriteCreate))
                    {
                        using var create = Command(connection, Schema);
                        create.ExecuteNonQuery();
                        (added, _) = Populate(connection, commit, language, null);
                    }
                    lock (_access)
                    {
                        File.Move(temporary, path, overwrite: true);
                        _repair = false;
                    }
                    return new(Current(commit), Rebuilt: true, UpdatedPages: added);
                }
                finally
                {
                    File.Delete(temporary);
                }
            }
            catch (Exception error) when (IsStorageError(error))
            {
                return new(new(SearchIndexAvailability.Unavailable, previous?.Commit, error.Message));
            }
        }
    }

    public SearchIndexStatus GetStatus(string commit) => Read(commit, (_, metadata) => Current(metadata.Commit),
        status => status);

    internal T Read<T>(string commit, Func<SqliteConnection, Metadata, T> read, Func<SearchIndexStatus, T> unavailable)
    {
        lock (_access)
        {
            try
            {
                if (_repair)
                {
                    return unavailable(new(SearchIndexAvailability.Unavailable, null, "El índice requiere reconstrucción."));
                }
                using var connection = Open(DatabasePath(), SqliteOpenMode.ReadOnly);
                var metadata = ReadMetadata(connection);
                if (metadata is null)
                {
                    return unavailable(new(SearchIndexAvailability.Unavailable, null, "El formato del índice no es válido."));
                }
                if (metadata.Commit != commit)
                {
                    return unavailable(new(SearchIndexAvailability.Outdated, metadata.Commit, "El índice no refleja el commit solicitado."));
                }
                return read(connection, metadata);
            }
            catch (Exception error) when (IsStorageError(error))
            {
                if (error is SqliteException { SqliteErrorCode: 1 or 11 or 26 })
                {
                    _repair = true;
                }
                return unavailable(new(SearchIndexAvailability.Unavailable, null, error.Message));
            }
        }
    }

    internal static SqliteCommand Command(SqliteConnection connection, string sql, SqliteTransaction? transaction = null)
    {
        var command = connection.CreateCommand();
        command.CommandText = sql;
        command.Transaction = transaction;
        return command;
    }

    private string DatabasePath()
    {
        VaultFiles.SafePath(_vault.FolderPath, ".kb/search.db-journal");
        VaultFiles.SafePath(_vault.FolderPath, ".kb/search.db-wal");
        VaultFiles.SafePath(_vault.FolderPath, ".kb/search.db-shm");
        return VaultFiles.SafePath(_vault.FolderPath, ".kb/search.db");
    }

    private static SqliteConnection Open(string path, SqliteOpenMode mode)
    {
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = path, Mode = mode, Pooling = false, DefaultTimeout = 2
        }.ToString());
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

    private Metadata? ReadExisting(string path)
    {
        if (!File.Exists(path))
        {
            return null;
        }
        lock (_access)
        {
            try
            {
                using var connection = Open(path, SqliteOpenMode.ReadOnly);
                var metadata = ReadMetadata(connection);
                using var check = Command(connection, "PRAGMA quick_check(1)");
                if (metadata is null || check.ExecuteScalar() is not "ok")
                {
                    return null;
                }
                using var validate = Command(connection, "SELECT p.path FROM pages p JOIN pages_fts f ON p.id = f.rowid LIMIT 1");
                validate.ExecuteScalar();
                return metadata;
            }
            catch (SqliteException error) when (error.SqliteErrorCode is 1 or 11 or 26)
            {
                return null;
            }
        }
    }

    private Metadata? ReadMetadata(SqliteConnection connection)
    {
        using var command = Command(connection, "SELECT format, analyzer, commit_id, vault, language FROM meta");
        using var reader = command.ExecuteReader();
        if (!reader.Read() || reader.GetValue(0) is not long format || format != FormatVersion ||
            reader.GetValue(1) is not long analyzer || analyzer != SearchText.AnalyzerVersion ||
            reader.GetValue(2) is not string commit || !SearchRevision.IsCommit(commit) ||
            reader.GetValue(3) is not string vault || vault != Vault ||
            reader.GetValue(4) is not string language || language is not ("en" or "es") || reader.Read())
        {
            return null;
        }
        return new(commit, language);
    }

    private (int Updated, int Removed) Populate(SqliteConnection connection, string commit, string language,
        HashSet<string>? changes)
    {
        using var transaction = connection.BeginTransaction();
        using var deleteFts = Command(connection,
            "DELETE FROM pages_fts WHERE rowid = (SELECT id FROM pages WHERE path = $path)", transaction);
        using var delete = Command(connection, "DELETE FROM pages WHERE path = $path", transaction);
        var removed = new HashSet<string>(StringComparer.Ordinal);
        var updated = 0;
        if (changes is not null)
        {
            var pathParameter = delete.Parameters.Add("$path", SqliteType.Text);
            var ftsPath = deleteFts.Parameters.Add("$path", SqliteType.Text);
            foreach (var path in changes)
            {
                pathParameter.Value = path;
                ftsPath.Value = path;
                deleteFts.ExecuteNonQuery();
                if (delete.ExecuteNonQuery() > 0)
                {
                    removed.Add(path);
                }
            }
        }

        using var pageInsert = Command(connection, """
            INSERT INTO pages(path, type, title, summary, folder, tags, lang, inherits_language, plain)
            VALUES ($path, $type, $title, $summary, $folder, $tags, $lang, $inherits, $plain) RETURNING id
            """, transaction);
        using var ftsInsert = Command(connection, """
            INSERT INTO pages_fts(rowid, title, summary, tags, headings, body, diagrams,
                r_title, r_summary, r_tags, r_headings, r_body, r_diagrams)
            VALUES ($rowid, $f0, $f1, $f2, $f3, $f4, $f5, $r0, $r1, $r2, $r3, $r4, $r5)
            """, transaction);
        foreach (var name in new[] { "$path", "$type", "$title", "$summary", "$folder", "$tags", "$lang", "$inherits", "$plain" })
        {
            pageInsert.Parameters.Add(name, name == "$inherits" ? SqliteType.Integer : SqliteType.Text);
        }
        ftsInsert.Parameters.Add("$rowid", SqliteType.Integer);
        for (var i = 0; i < 6; i++)
        {
            ftsInsert.Parameters.Add($"$f{i}", SqliteType.Text);
            ftsInsert.Parameters.Add($"$r{i}", SqliteType.Text);
        }

        var stemmers = new[] { SearchText.StemmerFor("es"), SearchText.StemmerFor("en") };
        _revision.Read(commit, changes, (path, markdown) =>
        {
            var document = PageDocument.Parse(path, markdown, Vault);
            var metadata = document.Diagnostics.Count == 0 ? document.Frontmatter : null;
            var lang = metadata?.Language ?? language;
            var title = metadata?.Title;
            var summary = metadata?.Summary;
            var plainSummary = summary is null ? "" : SearchText.Extract(ReferenceMarkdown.Parse(summary), allInBody: true).Body;
            var tags = metadata?.Tags ?? [];
            var (body, headings, diagrams) = metadata is null
                ? SearchText.Extract(ReferenceMarkdown.Parse(markdown), allInBody: true)
                : SearchText.Extract(document.ReferenceBody);
            string[] fields = metadata is null
                ? ["", "", "", "", markdown, ""]
                : [title ?? "", plainSummary, string.Join(' ', tags), headings, body, diagrams];
            pageInsert.Parameters["$path"].Value = path;
            pageInsert.Parameters["$type"].Value = (object?)metadata?.Type?.ToString().ToLowerInvariant() ?? DBNull.Value;
            pageInsert.Parameters["$title"].Value = (object?)title ?? DBNull.Value;
            pageInsert.Parameters["$summary"].Value = (object?)summary ?? DBNull.Value;
            pageInsert.Parameters["$folder"].Value = path[..path.LastIndexOf('/')];
            pageInsert.Parameters["$tags"].Value = JsonSerializer.Serialize(tags);
            pageInsert.Parameters["$lang"].Value = lang;
            pageInsert.Parameters["$inherits"].Value = metadata?.Language is null ? 1 : 0;
            pageInsert.Parameters["$plain"].Value = JsonSerializer.Serialize(new[] { plainSummary, headings, body, diagrams });
            ftsInsert.Parameters["$rowid"].Value = pageInsert.ExecuteScalar()!;
            var stemmer = stemmers[lang == "es" ? 0 : 1];
            for (var i = 0; i < fields.Length; i++)
            {
                var (exact, roots) = SearchText.Analyze(fields[i], lang, stemmer);
                ftsInsert.Parameters[$"$f{i}"].Value = exact;
                ftsInsert.Parameters[$"$r{i}"].Value = roots;
            }
            ftsInsert.ExecuteNonQuery();
            removed.Remove(path);
            updated++;
        });

        using var meta = Command(connection, """
            DELETE FROM meta;
            INSERT INTO meta(format, analyzer, commit_id, vault, language) VALUES ($format, $analyzer, $commit, $vault, $lang);
            """, transaction);
        meta.Parameters.AddWithValue("$format", FormatVersion);
        meta.Parameters.AddWithValue("$analyzer", SearchText.AnalyzerVersion);
        meta.Parameters.AddWithValue("$commit", commit);
        meta.Parameters.AddWithValue("$vault", Vault);
        meta.Parameters.AddWithValue("$lang", language);
        meta.ExecuteNonQuery();
        transaction.Commit();
        return (updated, removed.Count);
    }

    private static SearchIndexStatus Current(string commit) => new(SearchIndexAvailability.Current, commit);

    private static bool IsStorageError(Exception error) =>
        error is IOException or UnauthorizedAccessException or SqliteException or JsonException;

    internal sealed record Metadata(string Commit, string Language);

    private const string Schema = """
        CREATE TABLE meta(format INTEGER NOT NULL, analyzer INTEGER NOT NULL, commit_id TEXT NOT NULL,
                          vault TEXT NOT NULL, language TEXT NOT NULL);
        CREATE TABLE pages(id INTEGER PRIMARY KEY, path TEXT NOT NULL UNIQUE, type TEXT, title TEXT, summary TEXT,
                           folder TEXT NOT NULL, tags TEXT NOT NULL, lang TEXT NOT NULL,
                           inherits_language INTEGER NOT NULL, plain TEXT NOT NULL);
        CREATE VIRTUAL TABLE pages_fts USING fts5(title, summary, tags, headings, body, diagrams,
            r_title, r_summary, r_tags, r_headings, r_body, r_diagrams,
            content='', contentless_delete=1, tokenize='unicode61 remove_diacritics 2');
        """;
}
