using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace SBrain.Vault;

/// <summary>
/// Almacén de propuestas en la base del estado (PERM-012). Se puede leer sin el clon del repositorio, porque las
/// propuestas de un vault no disponible se siguen mostrando (PERM-025). Los cambios de estado que acompañan a un commit
/// o a un conflicto los guarda <see cref="VaultSyncStore"/> en su transacción.
/// </summary>
public sealed class VaultProposalStore
{
    private const string Columns = "id,repository,state,decided,rejection_reason,commit_id,conflict,value";
    private readonly string _connection;

    public VaultProposalStore(string databasePath)
    {
        _connection = new SqliteConnectionStringBuilder { DataSource = databasePath, Pooling = false }.ToString();
        using var connection = Open();
        EnsureSchema(connection);
    }

    /// <summary>Todas las propuestas, de la más antigua a la más reciente (UI-051).</summary>
    public IReadOnlyList<VaultProposal> List()
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = $"SELECT {Columns} FROM vault_proposal ORDER BY created, rowid";
        using var reader = command.ExecuteReader();
        var proposals = new List<VaultProposal>();
        while (reader.Read())
        {
            proposals.Add(Read(reader));
        }

        return proposals;
    }

    /// <param name="vault">Solo las de ese vault; <c>null</c>, las de toda la instalación.</param>
    public int CountPending(string? vault = null)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM vault_proposal WHERE state='pending' AND ($vault IS NULL OR json_extract(value,'$.Vault')=$vault)";
        command.Parameters.AddWithValue("$vault", (object?)vault ?? DBNull.Value);
        return Convert.ToInt32(command.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture);
    }

    public VaultProposal? Find(string id)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = $"SELECT {Columns} FROM vault_proposal WHERE id=$id";
        command.Parameters.AddWithValue("$id", id);
        using var reader = command.ExecuteReader();
        return reader.Read() ? Read(reader) : null;
    }

    /// <summary>La petición completa, con sus ficheros.</summary>
    public VaultOperationRequest? Request(string id)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT request FROM vault_proposal WHERE id=$id";
        command.Parameters.AddWithValue("$id", id);
        if (command.ExecuteScalar() is not string json)
        {
            return null;
        }

        var changes = new List<VaultChange>();
        command.CommandText = "SELECT action,path,content FROM vault_proposal_file WHERE proposal=$id ORDER BY position";
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            changes.Add(new(Enum.Parse<VaultChangeAction>(reader.GetString(0)), reader.GetString(1),
                reader.GetFieldValue<byte[]>(2)));
        }

        return JsonSerializer.Deserialize<VaultOperationRequest>(json)! with { Changes = changes };
    }

    /// <summary>Rechaza una propuesta abierta y cierra su conflicto sin commit (PERM-024, SYNC-033).</summary>
    /// <returns>Falso si ya estaba decidida.</returns>
    /// <remarks>Si el repositorio tiene escritor, se llama desde su turno: <see cref="VaultSynchronization.RejectProposalAsync"/>.</remarks>
    public bool Reject(string id, string? reason, DateTimeOffset at)
    {
        reason = string.IsNullOrWhiteSpace(reason) ? null : reason.ReplaceLineEndings("\n").Trim();
        if (reason?.EnumerateRunes().Count() > VaultProposal.MaxRejectionReason)
        {
            throw new ArgumentException($"El motivo admite hasta {VaultProposal.MaxRejectionReason} caracteres.", nameof(reason));
        }

        using var connection = Open();
        using var transaction = connection.BeginTransaction();
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT 1 FROM sqlite_master WHERE type='table' AND name='vault_sync_state'";
        if (command.ExecuteScalar() is not null)
        {
            command.CommandText = """
                SELECT 1 FROM vault_sync_state s JOIN vault_proposal p ON p.repository=s.repository
                WHERE p.id=$id AND json_extract(s.transition,'$.Decision.Id')=$id
                """;
            command.Parameters.AddWithValue("$id", id);
            if (command.ExecuteScalar() is not null)
            {
                throw new IOException("La propuesta se está aprobando: espere a que termine.");
            }
            command.Parameters.Clear();
        }

        command.CommandText = """
            UPDATE vault_proposal SET state='rejected', decided=$at, rejection_reason=$reason
            WHERE id=$id AND state IN ('pending','conflict')
            """;
        command.Parameters.AddWithValue("$id", id);
        command.Parameters.AddWithValue("$at", at.UtcDateTime.ToString("O"));
        command.Parameters.AddWithValue("$reason", (object?)reason ?? DBNull.Value);
        if (command.ExecuteNonQuery() == 0)
        {
            return false;
        }

        command.CommandText = "SELECT repository,conflict FROM vault_proposal WHERE id=$id AND conflict IS NOT NULL";
        (string Repository, string Conflict)? link = null;
        using (var reader = command.ExecuteReader())
        {
            if (reader.Read())
            {
                link = (reader.GetString(0), reader.GetString(1));
            }
        }

        if (link is { } found)
        {
            command.CommandText = "SELECT value FROM vault_sync_conflict WHERE repository=$repo AND id=$conflict AND opened=1";
            command.Parameters.AddWithValue("$repo", found.Repository);
            command.Parameters.AddWithValue("$conflict", found.Conflict);
            if (command.ExecuteScalar() is string json)
            {
                var conflict = JsonSerializer.Deserialize<VaultSyncConflict>(json)! with { Resolution = new(at, null, []) };
                command.CommandText = "UPDATE vault_sync_conflict SET opened=0,value=$value WHERE repository=$repo AND id=$conflict";
                command.Parameters.AddWithValue("$value", JsonSerializer.Serialize(conflict));
                command.ExecuteNonQuery();
            }
        }

        transaction.Commit();
        return true;
    }

    internal static void EnsureSchema(SqliteConnection connection)
    {
        using var command = connection.CreateCommand();
        command.CommandText = """
            CREATE TABLE IF NOT EXISTS vault_proposal (
                id TEXT PRIMARY KEY, repository TEXT NOT NULL, created TEXT NOT NULL,
                state TEXT NOT NULL CHECK(state IN ('pending','conflict','approved','rejected')),
                decided TEXT, rejection_reason TEXT, commit_id TEXT, conflict TEXT,
                value TEXT NOT NULL, request TEXT NOT NULL
            );
            CREATE TABLE IF NOT EXISTS vault_proposal_file (
                proposal TEXT NOT NULL, position INTEGER NOT NULL, action TEXT NOT NULL, path TEXT NOT NULL,
                content BLOB NOT NULL, PRIMARY KEY (proposal, position)
            );
            """;
        command.ExecuteNonQuery();
    }

    internal static void Insert(SqliteConnection connection, SqliteTransaction transaction, VaultProposal proposal,
        VaultOperationRequest request)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            INSERT INTO vault_proposal (id,repository,created,state,value,request)
            VALUES ($id,$repo,$created,'pending',$value,$request)
            """;
        command.Parameters.AddWithValue("$id", proposal.Id);
        command.Parameters.AddWithValue("$repo", proposal.Repository);
        command.Parameters.AddWithValue("$created", proposal.CreatedAt.UtcDateTime.ToString("O"));
        command.Parameters.AddWithValue("$value", JsonSerializer.Serialize(proposal));
        command.Parameters.AddWithValue("$request", JsonSerializer.Serialize(request));
        command.ExecuteNonQuery();
        for (var position = 0; position < request.Changes.Count; position++)
        {
            var change = request.Changes[position];
            using var file = connection.CreateCommand();
            file.Transaction = transaction;
            file.CommandText = """
                INSERT INTO vault_proposal_file (proposal,position,action,path,content)
                VALUES ($id,$position,$action,$path,$content)
                """;
            file.Parameters.AddWithValue("$id", proposal.Id);
            file.Parameters.AddWithValue("$position", position);
            file.Parameters.AddWithValue("$action", change.Action.ToString());
            file.Parameters.AddWithValue("$path", change.Path);
            file.Parameters.AddWithValue("$content", change.Content);
            file.ExecuteNonQuery();
        }
    }

    /// <summary>Aplica una transición de PERM-016. Repetirla tras una interrupción no cambia nada.</summary>
    internal static void Apply(SqliteConnection connection, SqliteTransaction transaction, VaultProposalDecision decision)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            UPDATE vault_proposal SET state=$state, decided=$decided, commit_id=$commit,
                conflict=COALESCE($conflict, conflict)
            WHERE id=$id AND state IN ('pending','conflict')
            """;
        command.Parameters.AddWithValue("$id", decision.Id);
        command.Parameters.AddWithValue("$state", Name(decision.State));
        command.Parameters.AddWithValue("$decided", decision.State == VaultProposalState.Conflict
            ? DBNull.Value : decision.At.UtcDateTime.ToString("O"));
        command.Parameters.AddWithValue("$commit", (object?)decision.Commit ?? DBNull.Value);
        command.Parameters.AddWithValue("$conflict", (object?)decision.Conflict ?? DBNull.Value);
        command.ExecuteNonQuery();
    }

    /// <summary>Si la propuesta admite una decisión. Una que no está en la base no la impide: el commit puede venir de
    /// otra instalación.</summary>
    internal static bool CanDecide(SqliteConnection connection, SqliteTransaction transaction, string id)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT state FROM vault_proposal WHERE id=$id";
        command.Parameters.AddWithValue("$id", id);
        return command.ExecuteScalar() is null or "pending" or "conflict";
    }

    internal static void Remap(SqliteConnection connection, SqliteTransaction transaction, string repository, string old,
        string next)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "UPDATE vault_proposal SET commit_id=$new WHERE repository=$repo AND commit_id=$old";
        command.Parameters.AddWithValue("$repo", repository);
        command.Parameters.AddWithValue("$old", old);
        command.Parameters.AddWithValue("$new", next);
        command.ExecuteNonQuery();
    }

    /// <summary>Vuelve a abrir una propuesta cuyo commit de aprobación se perdió con el clon (NFR-035).</summary>
    internal static void Reopen(SqliteConnection connection, SqliteTransaction transaction, string id)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            UPDATE vault_proposal SET state=CASE WHEN conflict IS NULL THEN 'pending' ELSE 'conflict' END,
                decided=NULL, commit_id=NULL WHERE id=$id AND state='approved'
            """;
        command.Parameters.AddWithValue("$id", id);
        command.ExecuteNonQuery();
    }

    private static string Name(VaultProposalState state) => state.ToString().ToLowerInvariant();

    private static VaultProposal Read(SqliteDataReader reader) =>
        JsonSerializer.Deserialize<VaultProposal>(reader.GetString(7))! with
        {
            State = Enum.Parse<VaultProposalState>(reader.GetString(2), ignoreCase: true),
            DecidedAt = Text(reader, 3) is { } decided ? DateTimeOffset.Parse(decided,
                System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.RoundtripKind) : null,
            RejectionReason = Text(reader, 4),
            Commit = Text(reader, 5),
            Conflict = Text(reader, 6)
        };

    private static string? Text(SqliteDataReader reader, int column) =>
        reader.IsDBNull(column) ? null : reader.GetString(column);

    private SqliteConnection Open()
    {
        var connection = new SqliteConnection(_connection);
        connection.Open();
        return connection;
    }
}
