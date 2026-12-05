using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace SBrain.Vault;

public sealed record VaultSearchTarget(VaultSearchIndex Index, string Commit);

public sealed record VaultSearchRequest(string Query, IReadOnlyCollection<string>? Vaults = null,
    IReadOnlyCollection<PageType>? Types = null, string? Folder = null, IReadOnlyCollection<string>? Tags = null,
    string? Language = null, int Limit = 50, int Offset = 0);

public sealed record VaultSearchHit(string Vault, string Path, string Slug, string? Title, string? Type, string? Summary,
    string Snippet);

public sealed record VaultSearchError(string Code, string Message, IReadOnlyDictionary<string, SearchIndexStatus>? Vaults = null);

public sealed record VaultSearchResult(IReadOnlyList<VaultSearchHit> Results, bool HasMore, VaultSearchError? Error = null);

public static class VaultSearch
{
    /// <summary>Busca solo en índices de los commits que el consumidor está sirviendo; nunca devuelve resultados parciales.</summary>
    public static VaultSearchResult Query(IEnumerable<VaultSearchTarget> installation, VaultSearchRequest request)
    {
        ArgumentNullException.ThrowIfNull(installation);
        ArgumentNullException.ThrowIfNull(request);
        var targets = installation.OrderBy(target => target.Index.Vault, StringComparer.Ordinal).ToArray();
        var known = targets.ToDictionary(target => target.Index.Vault, StringComparer.Ordinal);
        var selected = (request.Vaults ?? known.Keys).Distinct(StringComparer.Ordinal).ToArray();
        if (request.Query is null || request.Query.EnumerateRunes().Take(501).Count() is < 1 or > 500 ||
            request.Limit is < 1 or > 200 || request.Offset < 0 || request.Language is not (null or "es" or "en") ||
            request.Types?.Any(type => !Enum.IsDefined(type)) == true ||
            request.Tags?.Any(tag => tag is null || !PageNames.IsValid(tag, 50)) == true ||
            request.Folder is { } folder && (selected.Length != 1 || !IsFolder(folder)))
        {
            return Error("invalid-arguments", "La consulta, paginación o los filtros no son válidos.");
        }
        if (SearchText.Query(request.Query) is not { } query)
        {
            return Error("invalid-arguments", "La consulta no contiene términos que se puedan buscar.");
        }
        if (selected.Any(name => name is null || !known.ContainsKey(name)))
        {
            return Error("vault-not-found", "Uno o más vaults solicitados no están disponibles en la instalación.");
        }
        if (selected.Any(name => !SearchRevision.IsCommit(known[name].Commit)))
        {
            throw new ArgumentException("Cada vault debe identificar el commit que está sirviendo.", nameof(installation));
        }

        var ranked = new List<RankedHit>();
        var failed = new Dictionary<string, SearchIndexStatus>(StringComparer.Ordinal);
        foreach (var name in selected.Order(StringComparer.Ordinal))
        {
            var target = known[name];
            target.Index.Read(target.Commit, (connection, _) =>
            {
                ranked.AddRange(Find(connection, name, request, query));
                return true;
            }, status =>
            {
                failed.Add(name, status);
                return false;
            });
        }
        if (failed.Count > 0)
        {
            return new([], false, new("index-unavailable", "No hay un índice utilizable para todos los commits solicitados.", failed));
        }

        var page = ranked.OrderByDescending(hit => hit.Exact).ThenBy(hit => hit.Score)
            .ThenBy(hit => hit.Vault, StringComparer.Ordinal).ThenBy(hit => hit.Path, StringComparer.Ordinal)
            .Skip(request.Offset).Take(request.Limit + 1).ToArray();
        return new(page.Take(request.Limit).Select(hit => hit.Result(query)).ToArray(), page.Length > request.Limit);
    }

    private static IEnumerable<RankedHit> Find(SqliteConnection connection, string vault, VaultSearchRequest request,
        SearchExpression query)
    {
        connection.CreateCollation("path_ordinal", string.CompareOrdinal);
        using var command = connection.CreateCommand();
        var filters = new List<string>();
        if (request.Types is { Count: > 0 } types)
        {
            var names = types.Distinct().Select((type, i) =>
            {
                var name = $"$type{i}";
                command.Parameters.AddWithValue(name, type.ToString().ToLowerInvariant());
                return name;
            }).ToArray();
            filters.Add($"p.type IN ({string.Join(", ", names)})");
        }
        if (request.Folder is not null)
        {
            filters.Add("(p.folder = $folder OR instr(p.folder, $folder || '/') = 1)");
            command.Parameters.AddWithValue("$folder", request.Folder);
        }
        if (request.Tags is { Count: > 0 } tags)
        {
            filters.Add("""
                NOT EXISTS (SELECT 1 FROM json_each($tags) requested
                            WHERE requested.value NOT IN (SELECT value FROM json_each(p.tags)))
                """);
            command.Parameters.AddWithValue("$tags", JsonSerializer.Serialize(tags));
        }
        if (request.Language is not null)
        {
            filters.Add("p.lang = $lang");
            command.Parameters.AddWithValue("$lang", request.Language);
        }
        var sqlFilters = filters.Count > 0 ? " AND " + string.Join(" AND ", filters) : "";
        command.CommandText = $"""
            WITH candidates AS MATERIALIZED (
                SELECT p.id,
                       p.id IN (SELECT rowid FROM pages_fts WHERE pages_fts MATCH $exact) AS exact,
                       bm25(pages_fts, 12, 7, 7, 4, 2, 1, 6, 3.5, 3.5, 2, 1, 0.5) AS score
                FROM pages_fts JOIN pages p ON p.id = pages_fts.rowid
                WHERE pages_fts MATCH $all{sqlFilters}
                ORDER BY exact DESC, score, p.path COLLATE path_ordinal
                LIMIT $take
            )
            SELECT p.path, p.title, p.type, p.summary, p.lang, p.plain, c.exact, c.score
            FROM candidates c JOIN pages p ON p.id = c.id
            """;
        command.Parameters.AddWithValue("$exact", query.Exact);
        command.Parameters.AddWithValue("$all", query.All);
        command.Parameters.AddWithValue("$take", (long)request.Offset + request.Limit + 1);
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            var fields = JsonSerializer.Deserialize<string[]>(reader.GetString(5));
            if (fields is not { Length: 4 } || fields.Any(field => field is null))
            {
                throw new InvalidDataException("El índice contiene campos de fragmento no válidos.");
            }
            yield return new(vault, reader.GetString(0), reader.IsDBNull(1) ? null : reader.GetString(1),
                reader.IsDBNull(2) ? null : reader.GetString(2), reader.IsDBNull(3) ? null : reader.GetString(3),
                reader.GetString(4), fields, reader.GetBoolean(6), reader.GetDouble(7));
        }
    }

    private static bool IsFolder(string value)
    {
        var parts = value.Split('/');
        return parts[0] == "wiki" && parts.Skip(1).All(part => PageNames.IsValid(part));
    }

    private static VaultSearchResult Error(string code, string message) => new([], false, new(code, message));

    private sealed record RankedHit(string Vault, string Path, string? Title, string? Type, string? Summary, string Language,
        string[] Fields, bool Exact, double Score)
    {
        internal VaultSearchHit Result(SearchExpression query) =>
            new(Vault, Path, Path[(Path.LastIndexOf('/') + 1)..^3], Title, Type, Summary, SearchText.Snippet(Fields, query, Language));
    }
}
