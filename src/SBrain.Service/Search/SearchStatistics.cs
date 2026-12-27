using System.Globalization;
using Microsoft.Data.Sqlite;

namespace SBrain.Service;

/// <summary>Búsquedas de un vault en la ventana de las estadísticas.</summary>
public sealed record SearchUsage(string Vault, long Total, long Empty);

/// <summary>Búsquedas por vault y día, sin el texto de las consultas (SRCH-027).</summary>
internal sealed class SearchStatistics
{
    internal const int WindowDays = 30;
    private readonly string _connection;
    private readonly TimeProvider _clock;

    internal SearchStatistics(string database, TimeProvider clock)
    {
        _clock = clock;
        _connection = new SqliteConnectionStringBuilder { DataSource = database, Pooling = false }.ToString();
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            CREATE TABLE IF NOT EXISTS search_stats(
                vault TEXT NOT NULL, day TEXT NOT NULL, total INTEGER NOT NULL, empty INTEGER NOT NULL, PRIMARY KEY(vault, day));
            """;
        command.ExecuteNonQuery();
    }

    /// <summary>Cuenta una búsqueda en cada vault consultado y olvida los días que salen de la ventana.</summary>
    /// <param name="empty">Si la búsqueda entera no devolvió ningún resultado.</param>
    internal void Record(IReadOnlyCollection<string> vaults, bool empty)
    {
        using var connection = Open();
        using var transaction = connection.BeginTransaction();
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO search_stats(vault, day, total, empty) VALUES($vault, $day, 1, $empty)
            ON CONFLICT(vault, day) DO UPDATE SET total = total + 1, empty = empty + excluded.empty;
            """;
        var vault = command.Parameters.Add("$vault", SqliteType.Text);
        command.Parameters.AddWithValue("$day", Day(0));
        command.Parameters.AddWithValue("$empty", empty ? 1 : 0);
        foreach (var name in vaults)
        {
            vault.Value = name;
            command.ExecuteNonQuery();
        }
        using var expired = connection.CreateCommand();
        expired.CommandText = "DELETE FROM search_stats WHERE day < $first;";
        expired.Parameters.AddWithValue("$first", Day(WindowDays - 1));
        expired.ExecuteNonQuery();
        transaction.Commit();
    }

    /// <summary>Totales por vault de los últimos 30 días, hoy incluido.</summary>
    internal IReadOnlyList<SearchUsage> Read()
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT vault, SUM(total), SUM(empty) FROM search_stats WHERE day >= $first GROUP BY vault ORDER BY vault;";
        command.Parameters.AddWithValue("$first", Day(WindowDays - 1));
        using var reader = command.ExecuteReader();
        var usage = new List<SearchUsage>();
        while (reader.Read())
        {
            usage.Add(new(reader.GetString(0), reader.GetInt64(1), reader.GetInt64(2)));
        }
        return usage;
    }

    private string Day(int ago) => _clock.GetUtcNow().AddDays(-ago).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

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
}
