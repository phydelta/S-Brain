using Microsoft.Data.Sqlite;
using System.Security.Cryptography;
using System.Text;

namespace SBrain.Service;

internal sealed class InstallationState : IDisposable
{
    private readonly FileStream? _lease;
    private readonly string _connection;

    internal InstallationState(string directory) : this(directory, exclusive: true)
    {
    }

    /// <summary>Abre la base sin reservar el volumen (ARQ-012), para una orden de administración con el servicio en marcha.</summary>
    internal static InstallationState OpenShared(string directory) => new(directory, exclusive: false);

    private InstallationState(string directory, bool exclusive)
    {
        Directory.CreateDirectory(directory);
        _lease = exclusive
            ? new FileStream(Path.Combine(directory, ".installation.lock"), FileMode.OpenOrCreate,
                FileAccess.ReadWrite, FileShare.None)
            : null;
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
                CREATE TABLE IF NOT EXISTS backup_runs (
                    id INTEGER PRIMARY KEY AUTOINCREMENT,
                    ran_at INTEGER NOT NULL,
                    path TEXT,
                    outcome TEXT NOT NULL CHECK(outcome IN ('ok','failed'))
                );
                CREATE TABLE IF NOT EXISTS retired_repositories (
                    repository TEXT PRIMARY KEY, bundle TEXT, conflicts INTEGER NOT NULL, retired_at INTEGER NOT NULL
                );
                """;
            command.ExecuteNonQuery();
        }
        catch
        {
            _lease?.Dispose();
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

    /// <summary>El nombre del token pasa al autor y a los <i>trailers</i> de los commits (SYNC-040): solo letras, cifras,
    /// espacios y <c>. _ -</c>, y una letra o cifra al principio y al final.</summary>
    internal static bool IsValidAgentName(string name) =>
        name.Length is >= 1 and <= 64 && char.IsLetterOrDigit(name[0]) && char.IsLetterOrDigit(name[^1]) &&
        name.All(character => char.IsLetterOrDigit(character) || character is ' ' or '.' or '_' or '-');

    /// <summary>Emite un token y devuelve su valor, o <c>null</c> si el nombre ya se usó, aunque esté revocado.</summary>
    internal string? IssueAgent(string name, int? expiryDays, DateTimeOffset now)
    {
        if (!IsValidAgentName(name))
        {
            throw new ArgumentException("El nombre del token no es válido.", nameof(name));
        }
        var token = "sbk_" + Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(token));
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO api_agents(name, hash, issued_at, expires_at)
            VALUES($name, $hash, $issued, $expires) ON CONFLICT(name) DO NOTHING;
            """;
        command.Parameters.AddWithValue("$name", name);
        command.Parameters.AddWithValue("$hash", hash);
        command.Parameters.AddWithValue("$issued", now.ToUnixTimeSeconds());
        command.Parameters.AddWithValue("$expires",
            expiryDays is null ? DBNull.Value : now.AddDays(expiryDays.Value).ToUnixTimeSeconds());
        return command.ExecuteNonQuery() == 1 ? token : null;
    }

    internal IReadOnlyList<ApiAgentStatus> ListAgents()
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT name, issued_at, expires_at, last_used_at, revoked
            FROM api_agents ORDER BY name;
            """;
        var result = new List<ApiAgentStatus>();
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            result.Add(new(
                reader.GetString(0),
                reader.GetInt64(1),
                reader.IsDBNull(2) ? null : reader.GetInt64(2),
                reader.IsDBNull(3) ? null : reader.GetInt64(3),
                reader.GetInt64(4) != 0));
        }
        return result;
    }

    internal bool RevokeAgent(string name)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "UPDATE api_agents SET revoked = 1 WHERE name = $name;";
        command.Parameters.AddWithValue("$name", name);
        return command.ExecuteNonQuery() == 1;
    }

    internal string CreateBackup(string directory, DateTimeOffset now, int keep)
    {
        Directory.CreateDirectory(directory);
        var finalName = $"state-{now:yyyyMMdd-HHmmss}.sqlite3";
        var finalPath = Path.Combine(directory, finalName);
        var temporaryPath = finalPath + ".partial";
        if (File.Exists(finalPath) || File.Exists(temporaryPath))
        {
            throw new IOException($"Ya existe una copia con el nombre '{finalName}'.");
        }
        try
        {
            using var source = Open();
            using var destination = new SqliteConnection(
                new SqliteConnectionStringBuilder { DataSource = temporaryPath, Pooling = false }.ToString());
            destination.Open();
            source.BackupDatabase(destination);
            using var check = destination.CreateCommand();
            check.CommandText = "PRAGMA quick_check;";
            if (check.ExecuteScalar() is not "ok")
            {
                throw new IOException("La copia SQLite no superó la comprobación de integridad.");
            }
            destination.Close();
            File.Move(temporaryPath, finalPath);
        }
        catch
        {
            if (File.Exists(temporaryPath))
            {
                File.Delete(temporaryPath);
            }
            throw;
        }
        var copies = Directory.GetFiles(directory, "state-*.sqlite3")
            .OrderByDescending(path => path, StringComparer.Ordinal).ToArray();
        if (copies.Length > keep)
        {
            foreach (var old in copies.Skip(keep))
            {
                File.Delete(old);
            }
        }
        return finalPath;
    }

    internal void RecordBackup(DateTimeOffset now, string? path, bool success)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO backup_runs(ran_at, path, outcome)
            VALUES($ran, $path, $outcome);
            """;
        command.Parameters.AddWithValue("$ran", now.ToUnixTimeSeconds());
        command.Parameters.AddWithValue("$path", path is null ? DBNull.Value : path);
        command.Parameters.AddWithValue("$outcome", success ? "ok" : "failed");
        command.ExecuteNonQuery();
    }

    internal BackupStatus LastBackup()
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT ran_at, path, outcome FROM backup_runs
            ORDER BY ran_at DESC, id DESC LIMIT 1;
            """;
        using var reader = command.ExecuteReader();
        return reader.Read()
            ? new(reader.GetInt64(0), reader.IsDBNull(1) ? null : reader.GetString(1), reader.GetString(2) == "ok")
            : new(null, null, null);
    }

    /// <summary>Anota que un repositorio retirado ya se ha revisado (REPO-012), con el bundle de sus commits sin
    /// publicar, si los tenía, y sus conflictos abiertos.</summary>
    internal void RecordRetired(string repository, string? bundle, int conflicts, DateTimeOffset now)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT OR REPLACE INTO retired_repositories(repository, bundle, conflicts, retired_at)
            VALUES($repository, $bundle, $conflicts, $now);
            """;
        command.Parameters.AddWithValue("$repository", repository);
        command.Parameters.AddWithValue("$bundle", bundle is null ? DBNull.Value : bundle);
        command.Parameters.AddWithValue("$conflicts", conflicts);
        command.Parameters.AddWithValue("$now", now.ToUnixTimeSeconds());
        command.ExecuteNonQuery();
    }

    internal void ForgetRetired(string repository)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM retired_repositories WHERE repository = $repository;";
        command.Parameters.AddWithValue("$repository", repository);
        command.ExecuteNonQuery();
    }

    /// <summary>Repositorios retirados ya revisados, por identificador.</summary>
    internal IReadOnlyDictionary<string, RetiredSignal> Retired()
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT repository, bundle, conflicts FROM retired_repositories;";
        using var reader = command.ExecuteReader();
        var retired = new Dictionary<string, RetiredSignal>(StringComparer.Ordinal);
        while (reader.Read())
        {
            retired.Add(reader.GetString(0),
                new(reader.GetString(0), reader.IsDBNull(1) ? null : reader.GetString(1), reader.GetInt32(2)));
        }
        return retired;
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

    public void Dispose() => _lease?.Dispose();
}

internal sealed record ApiAgentStatus(string Name, long IssuedAt, long? ExpiresAt, long? LastUsedAt, bool Revoked);
internal sealed record BackupStatus(long? RanAt, string? Path, bool? Success);
