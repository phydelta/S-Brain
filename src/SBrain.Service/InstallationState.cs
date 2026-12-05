using Microsoft.Data.Sqlite;
using System.Security.Cryptography;
using System.Text;

namespace SBrain.Service;

internal sealed class InstallationState : IDisposable
{
    private readonly FileStream _lease;
    private readonly string _connection;

    internal InstallationState(string directory)
    {
        Directory.CreateDirectory(directory);
        _lease = new FileStream(Path.Combine(directory, ".installation.lock"), FileMode.OpenOrCreate,
            FileAccess.ReadWrite, FileShare.None);
        try
        {
            Database = Path.Combine(directory, "state.db");
            _connection = new SqliteConnectionStringBuilder { DataSource = Database, Pooling = false }.ToString();
            using var connection = Open();
            using var command = connection.CreateCommand();
            command.CommandText = "PRAGMA quick_check;";
            if (command.ExecuteScalar() is not "ok")
            {
                throw new InvalidDataException("La comprobación de integridad de la base de estado SQLite falló.");
            }
            command.CommandText = """
                CREATE TABLE IF NOT EXISTS installation_versions (
                    component TEXT PRIMARY KEY, version TEXT NOT NULL
                );
                CREATE TABLE IF NOT EXISTS api_agents (
                    name TEXT PRIMARY KEY, hash BLOB NOT NULL UNIQUE CHECK(length(hash) = 32),
                    issued_at INTEGER NOT NULL, expires_at INTEGER, last_used_at INTEGER,
                    revoked INTEGER NOT NULL DEFAULT 0
                );
                """;
            command.ExecuteNonQuery();
        }
        catch
        {
            _lease.Dispose();
            throw;
        }
    }

    internal string Database { get; }

    internal string? ReadVersion(string component)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT version FROM installation_versions WHERE component = $component;";
        command.Parameters.AddWithValue("$component", component);
        return (string?)command.ExecuteScalar();
    }

    internal void WriteVersion(string component, string version)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO installation_versions(component, version) VALUES($component, $version)
            ON CONFLICT(component) DO UPDATE SET version = excluded.version;
            """;
        command.Parameters.AddWithValue("$component", component);
        command.Parameters.AddWithValue("$version", version);
        command.ExecuteNonQuery();
    }

    internal string? AuthenticateAgent(string token, DateTimeOffset now)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(token));
        using var connection = Open();
        using var query = connection.CreateCommand();
        query.CommandText = """
            SELECT name, hash FROM api_agents
            WHERE revoked = 0 AND (expires_at IS NULL OR expires_at > $now)
            """;
        query.Parameters.AddWithValue("$now", now.ToUnixTimeSeconds());
        string? name = null;
        using (var reader = query.ExecuteReader())
        {
            while (reader.Read())
            {
                if (CryptographicOperations.FixedTimeEquals(hash, reader.GetFieldValue<byte[]>(1)))
                {
                    name = reader.GetString(0);
                }
            }
        }
        if (name is null)
        {
            return null;
        }
        query.CommandText = """
            UPDATE api_agents SET last_used_at = $now
            WHERE name = $name AND hash = $hash AND revoked = 0 AND (expires_at IS NULL OR expires_at > $now)
            """;
        query.Parameters.AddWithValue("$name", name);
        query.Parameters.AddWithValue("$hash", hash);
        return query.ExecuteNonQuery() == 1 ? name : null;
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

    public void Dispose() => _lease.Dispose();
}
