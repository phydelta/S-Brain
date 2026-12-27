using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace SBrain.Vault;

internal sealed record SyncState(string Upstream, string? Published = null, string? PushInFlight = null,
    VaultSyncPhase Phase = VaultSyncPhase.Ok, DateTimeOffset? LastSuccess = null, DateTimeOffset? NextAttempt = null,
    string? Error = null, int Failures = 0, string? LastBundle = null);

internal sealed record SyncTransition(string Old, string New, SyncState State,
    IReadOnlyDictionary<string, string> Remaps, IReadOnlyList<VaultSyncConflict> Conflicts,
    VaultSyncReceipt? Receipt = null, VaultProposalDecision? Decision = null);

/// <summary>Resultado durable de una escritura con <c>request_id</c> (MCP-018). Se guarda en la misma transacción
/// SQLite que cierra el movimiento de la rama o que registra el conflicto.</summary>
internal sealed record VaultSyncReceipt(string Key, VaultSyncWriteOutcome Outcome, string Revision, string? Conflict,
    string? Payload, DateTimeOffset Created, string? Proposal = null);

internal sealed class VaultSyncStore
{
    private readonly string _connection;
    private readonly string _id;

    internal VaultSyncStore(string databasePath, string clone, VaultSyncOptions options)
    {
        _id = options.Id;
        _connection = new SqliteConnectionStringBuilder { DataSource = databasePath, Pooling = false }.ToString();
        Proposals = new(databasePath);
        using var connection = Open();
        Execute(connection, """
            CREATE TABLE IF NOT EXISTS vault_sync_state (
                repository TEXT PRIMARY KEY, remote TEXT NOT NULL, branch TEXT NOT NULL,
                clone TEXT NOT NULL UNIQUE, state TEXT NOT NULL, transition TEXT
            );
            CREATE TABLE IF NOT EXISTS vault_sync_remap (
                repository TEXT NOT NULL, old TEXT NOT NULL, new TEXT NOT NULL,
                PRIMARY KEY (repository, old)
            );
            CREATE TABLE IF NOT EXISTS vault_sync_conflict (
                repository TEXT NOT NULL, id TEXT NOT NULL, created TEXT NOT NULL,
                batch TEXT, sequence INTEGER NOT NULL, opened INTEGER NOT NULL, value TEXT NOT NULL,
                PRIMARY KEY (repository, id)
            );
            CREATE TABLE IF NOT EXISTS vault_sync_receipt (
                repository TEXT NOT NULL, key TEXT NOT NULL, created TEXT NOT NULL, value TEXT NOT NULL,
                PRIMARY KEY (repository, key)
            );
            """);
        var target = Scalar(connection, "SELECT remote || '/' || branch FROM vault_sync_state WHERE repository=$repo");
        if (target is not null && target != $"{options.Remote}/{options.Branch}")
        {
            throw new InvalidOperationException("El estado de sincronización pertenece a otra rama o remoto.");
        }

        var boundClone = Scalar(connection, "SELECT clone FROM vault_sync_state WHERE repository=$repo");
        if (boundClone is not null && !string.Equals(boundClone, clone, VaultSyncGit.PathComparison))
        {
            throw new InvalidOperationException("Ya hay un clon vinculado al estado del repositorio.");
        }
    }

    internal VaultProposalStore Proposals { get; }

    /// <summary>Clones con estado en la base, estén o no en la configuración actual.</summary>
    internal static IReadOnlyList<(string Id, string Branch, string Clone)> Registered(string databasePath)
    {
        using var connection = new SqliteConnection(
            new SqliteConnectionStringBuilder { DataSource = databasePath, Pooling = false }.ToString());
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT 1 FROM sqlite_schema WHERE type = 'table' AND name = 'vault_sync_state'";
        if (command.ExecuteScalar() is null)
        {
            return [];
        }
        command.CommandText = "SELECT repository, branch, clone FROM vault_sync_state ORDER BY repository";
        using var reader = command.ExecuteReader();
        var clones = new List<(string, string, string)>();
        while (reader.Read())
        {
            clones.Add((reader.GetString(0), reader.GetString(1), reader.GetString(2)));
        }
        return clones;
    }

    internal SyncState? Read()
    {
        using var connection = Open();
        return Deserialize<SyncState>(Scalar(connection, "SELECT state FROM vault_sync_state WHERE repository=$repo"));
    }

    internal void Initialize(SyncState state, string clone, VaultSyncOptions options)
    {
        using var connection = Open();
        Execute(connection, """
            INSERT INTO vault_sync_state (repository, remote, branch, clone, state)
            VALUES ($repo, $remote, $branch, $clone, $state)
            """, ("$state", JsonSerializer.Serialize(state)), ("$remote", options.Remote), ("$branch", options.Branch), ("$clone", clone));
    }

    internal void Save(SyncState state)
    {
        using var connection = Open();
        Execute(connection, "UPDATE vault_sync_state SET state=$state WHERE repository=$repo",
            ("$state", JsonSerializer.Serialize(state)));
    }

    internal SyncTransition? Transition()
    {
        using var connection = Open();
        return Deserialize<SyncTransition>(Scalar(connection, "SELECT transition FROM vault_sync_state WHERE repository=$repo"));
    }

    /// <summary>Anota el movimiento antes de hacerlo. Si aprueba una propuesta, comprueba en la misma transacción que
    /// sigue abierta: desde aquí, <see cref="VaultProposalStore.Reject"/> ya no la rechaza.</summary>
    internal void Plan(SyncTransition transition)
    {
        using var connection = Open();
        using var transaction = connection.BeginTransaction();
        if (transition.Decision is { } decision && !VaultProposalStore.CanDecide(connection, transaction, decision.Id))
        {
            throw new InvalidOperationException("La propuesta ya estaba decidida.");
        }

        using var command = Command(connection, "UPDATE vault_sync_state SET transition=$change WHERE repository=$repo",
            ("$change", JsonSerializer.Serialize(transition)));
        command.Transaction = transaction;
        command.ExecuteNonQuery();
        transaction.Commit();
    }

    internal void Finish(SyncTransition change)
    {
        using var connection = Open();
        using var transaction = connection.BeginTransaction();
        using (var command = Command(connection,
            "UPDATE vault_sync_state SET state=$state, transition=NULL WHERE repository=$repo",
            ("$state", JsonSerializer.Serialize(change.State))))
        {
            command.Transaction = transaction;
            command.ExecuteNonQuery();
        }

        foreach (var (old, next) in change.Remaps)
        {
            using var command = Command(connection,
                "INSERT INTO vault_sync_remap (repository, old, new) VALUES ($repo, $old, $new)",
                ("$old", old), ("$new", next));
            command.Transaction = transaction;
            command.ExecuteNonQuery();
            VaultProposalStore.Remap(connection, transaction, _id, old, next);
        }

        foreach (var conflict in change.Conflicts)
        {
            PutConflict(connection, transaction, conflict);
        }

        if (change.Receipt is { } receipt)
        {
            PutReceipt(connection, transaction, receipt);
        }

        if (change.Decision is { } decision)
        {
            VaultProposalStore.Apply(connection, transaction, decision);
        }

        transaction.Commit();
    }

    /// <summary>Deja el estado de un clon perdido listo para el que lo sustituye.</summary>
    internal void Restore(SyncState state, IReadOnlyList<VaultSyncConflict> reopened, IReadOnlyList<string> lostReceipts,
        IReadOnlyList<string> lostApprovals)
    {
        using var connection = Open();
        using var transaction = connection.BeginTransaction();
        using (var command = Command(connection, "UPDATE vault_sync_state SET state=$state WHERE repository=$repo",
            ("$state", JsonSerializer.Serialize(state))))
        {
            command.Transaction = transaction;
            command.ExecuteNonQuery();
        }

        foreach (var conflict in reopened)
        {
            PutConflict(connection, transaction, conflict);
        }

        foreach (var proposal in lostApprovals)
        {
            VaultProposalStore.Reopen(connection, transaction, proposal);
        }

        foreach (var key in lostReceipts)
        {
            using var command = Command(connection,
                "DELETE FROM vault_sync_receipt WHERE repository=$repo AND key=$key", ("$key", key));
            command.Transaction = transaction;
            command.ExecuteNonQuery();
        }

        transaction.Commit();
    }

    internal IReadOnlyList<VaultSyncReceipt> Receipts()
    {
        using var connection = Open();
        using var command = Command(connection, "SELECT value FROM vault_sync_receipt WHERE repository=$repo");
        using var reader = command.ExecuteReader();
        var receipts = new List<VaultSyncReceipt>();
        while (reader.Read())
        {
            receipts.Add(Deserialize<VaultSyncReceipt>(reader.GetString(0))!);
        }

        return receipts;
    }

    internal VaultSyncReceipt? Receipt(string key, DateTimeOffset notBefore)
    {
        using var connection = Open();
        var receipt = Deserialize<VaultSyncReceipt>(Scalar(connection,
            "SELECT value FROM vault_sync_receipt WHERE repository=$repo AND key=$key", ("$key", key)));
        return receipt is not null && receipt.Created >= notBefore ? receipt : null;
    }

    private void PutReceipt(SqliteConnection connection, SqliteTransaction transaction, VaultSyncReceipt receipt)
    {
        using (var purge = Command(connection, "DELETE FROM vault_sync_receipt WHERE repository=$repo AND created<$cutoff",
            ("$cutoff", receipt.Created.AddHours(-24).UtcDateTime.ToString("O"))))
        {
            purge.Transaction = transaction;
            purge.ExecuteNonQuery();
        }

        using var command = Command(connection, """
            INSERT INTO vault_sync_receipt (repository,key,created,value) VALUES ($repo,$key,$created,$value)
            ON CONFLICT(repository,key) DO UPDATE SET created=excluded.created,value=excluded.value
            """, ("$key", receipt.Key), ("$created", receipt.Created.UtcDateTime.ToString("O")),
            ("$value", JsonSerializer.Serialize(receipt)));
        command.Transaction = transaction;
        command.ExecuteNonQuery();
    }

    internal string ResolveRemap(string revision)
    {
        using var connection = Open();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        while (seen.Add(revision))
        {
            var next = Scalar(connection, "SELECT new FROM vault_sync_remap WHERE repository=$repo AND old=$old", ("$old", revision));
            if (next is null)
            {
                return revision;
            }

            revision = next;
        }

        throw new IOException("La correspondencia de revisiones contiene un ciclo.");
    }

    internal VaultSyncConflict? Conflict(string id)
    {
        using var connection = Open();
        return Deserialize<VaultSyncConflict>(Scalar(connection,
            "SELECT value FROM vault_sync_conflict WHERE repository=$repo AND id=$id", ("$id", id)));
    }

    internal IReadOnlyList<string> ConflictIds(bool onlyOpen)
    {
        using var connection = Open();
        using var command = Command(connection, """
            SELECT id FROM vault_sync_conflict WHERE repository=$repo AND ($open=0 OR opened=1)
            ORDER BY created, COALESCE(batch,id), sequence, id
            """, ("$open", onlyOpen ? 1 : 0));
        using var reader = command.ExecuteReader();
        var ids = new List<string>();
        while (reader.Read())
        {
            ids.Add(reader.GetString(0));
        }

        return ids;
    }

    internal void Save(VaultSyncConflict conflict, VaultSyncReceipt? receipt = null, VaultProposalDecision? decision = null)
    {
        using var connection = Open();
        using var transaction = connection.BeginTransaction();
        PutConflict(connection, transaction, conflict);
        if (receipt is not null)
        {
            PutReceipt(connection, transaction, receipt);
        }

        if (decision is not null)
        {
            VaultProposalStore.Apply(connection, transaction, decision);
        }

        transaction.Commit();
    }

    internal void Save(VaultProposal proposal, VaultOperationRequest request, VaultSyncReceipt? receipt)
    {
        using var connection = Open();
        using var transaction = connection.BeginTransaction();
        VaultProposalStore.Insert(connection, transaction, proposal, request);
        if (receipt is not null)
        {
            PutReceipt(connection, transaction, receipt);
        }

        transaction.Commit();
    }

    private void PutConflict(SqliteConnection connection, SqliteTransaction? transaction, VaultSyncConflict conflict)
    {
        using var command = Command(connection, """
            INSERT INTO vault_sync_conflict (repository,id,created,batch,sequence,opened,value)
            VALUES ($repo,$id,$created,$batch,$sequence,$open,$value)
            ON CONFLICT(repository,id) DO UPDATE SET opened=excluded.opened,value=excluded.value
            """, ("$id", conflict.Id), ("$created", conflict.Created.UtcDateTime.ToString("O")),
            ("$batch", conflict.Batch), ("$sequence", conflict.Sequence), ("$open", conflict.Resolution is null ? 1 : 0),
            ("$value", JsonSerializer.Serialize(conflict)));
        command.Transaction = transaction;
        command.ExecuteNonQuery();
    }

    private SqliteConnection Open()
    {
        var connection = new SqliteConnection(_connection);
        connection.Open();
        return connection;
    }

    private SqliteCommand Command(SqliteConnection connection, string sql, params (string Key, object? Value)[] parameters)
    {
        var command = connection.CreateCommand();
        command.CommandText = sql;
        if (sql.Contains("$repo", StringComparison.Ordinal))
        {
            command.Parameters.AddWithValue("$repo", _id);
        }

        foreach (var (key, value) in parameters)
        {
            command.Parameters.AddWithValue(key, value ?? DBNull.Value);
        }

        return command;
    }

    private string? Scalar(SqliteConnection connection, string sql, params (string Key, object? Value)[] parameters)
    {
        using var command = Command(connection, sql, parameters);
        return command.ExecuteScalar() as string;
    }

    private void Execute(SqliteConnection connection, string sql, params (string Key, object? Value)[] parameters)
    {
        using var command = Command(connection, sql, parameters);
        command.ExecuteNonQuery();
    }

    private static T? Deserialize<T>(string? value) where T : class =>
        value is null ? null : JsonSerializer.Deserialize<T>(value) ??
            throw new IOException("No se pudo leer el estado de sincronización guardado.");
}
