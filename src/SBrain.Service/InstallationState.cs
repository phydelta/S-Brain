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
                CREATE TABLE IF NOT EXISTS owner_password (
                    id INTEGER PRIMARY KEY CHECK(id = 1),
                    salt BLOB NOT NULL CHECK(length(salt) = 32),
                    hash BLOB NOT NULL CHECK(length(hash) = 32),
                    epoch INTEGER NOT NULL,
                    changed_at INTEGER NOT NULL
                );
                CREATE TABLE IF NOT EXISTS owner_login_events (
                    id INTEGER PRIMARY KEY AUTOINCREMENT,
                    occurred_at INTEGER NOT NULL,
                    address TEXT NOT NULL,
                    outcome TEXT NOT NULL CHECK(outcome IN ('ok','failed','blocked'))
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

    internal bool HasOwnerPassword()
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM owner_password WHERE id = 1;";
        return Convert.ToInt64(command.ExecuteScalar()) == 1;
    }

    internal long PasswordEpoch()
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT epoch FROM owner_password WHERE id = 1;";
        return command.ExecuteScalar() is long epoch ? epoch : 0;
    }

    internal void SetOwnerPassword(string password, DateTimeOffset now)
    {
        if (password.Length < 12)
        {
            throw new ArgumentException("La contraseña debe tener al menos 12 caracteres.");
        }
        var salt = RandomNumberGenerator.GetBytes(32);
        var hash = Rfc2898DeriveBytes.Pbkdf2(password, salt, 600_000, HashAlgorithmName.SHA256, 32);
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO owner_password(id, salt, hash, epoch, changed_at) VALUES(1, $salt, $hash,
                COALESCE((SELECT epoch + 1 FROM owner_password WHERE id = 1), 1), $changed)
            ON CONFLICT(id) DO UPDATE SET salt = excluded.salt, hash = excluded.hash,
                epoch = owner_password.epoch + 1, changed_at = excluded.changed_at;
            """;
        command.Parameters.AddWithValue("$salt", salt);
        command.Parameters.AddWithValue("$hash", hash);
        command.Parameters.AddWithValue("$changed", now.ToUnixTimeSeconds());
        command.ExecuteNonQuery();
        RecordOwnerLoginEvent("system", now, "ok");
    }

    internal bool AuthenticateOwner(string password, string address, DateTimeOffset now)
    {
        if (OwnerLoginBlocked(address, now))
        {
            RecordOwnerLoginEvent(address, now, "blocked");
            return false;
        }
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT salt, hash FROM owner_password WHERE id = 1;";
        var valid = false;
        using (var reader = command.ExecuteReader())
        {
            if (reader.Read())
            {
                var salt = reader.GetFieldValue<byte[]>(0);
                var expected = reader.GetFieldValue<byte[]>(1);
                var actual = Rfc2898DeriveBytes.Pbkdf2(password, salt, 600_000, HashAlgorithmName.SHA256, 32);
                valid = CryptographicOperations.FixedTimeEquals(expected, actual);
            }
        }
        RecordOwnerLoginEvent(address, now, valid ? "ok" : "failed");
        return valid;
    }

    internal bool OwnerLoginBlocked(string address, DateTimeOffset now)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT COUNT(*) FROM owner_login_events
            WHERE address = $address AND outcome = 'failed'
              AND occurred_at >= $since;
            """;
        command.Parameters.AddWithValue("$address", address);
        command.Parameters.AddWithValue("$since", now.AddMinutes(-15).ToUnixTimeSeconds());
        return Convert.ToInt64(command.ExecuteScalar()) >= 5;
    }

    private void RecordOwnerLoginEvent(string address, DateTimeOffset now, string outcome)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO owner_login_events(address, occurred_at, outcome)
            VALUES($address, $now, $outcome);
            """;
        command.Parameters.AddWithValue("$address", address);
        command.Parameters.AddWithValue("$now", now.ToUnixTimeSeconds());
        command.Parameters.AddWithValue("$outcome", outcome);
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
