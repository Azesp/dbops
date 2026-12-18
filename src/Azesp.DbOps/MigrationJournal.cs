using Azesp.DbOps.Abstractions;
using System;
using System.Collections.Generic;
using System.Data;

namespace Azesp.DbOps;

/// <summary>
/// Manages the deployment journal table inside the target database.
/// Journal columns: id (text PK), applied_at (text), checksum (text).
/// Uses SQL-92 DDL; works with any ADO.NET provider that supports CREATE TABLE IF NOT EXISTS.
/// </summary>
internal sealed class MigrationJournal
{
    private const string TableName = "_dbops_history";

    private readonly string _createDdl =
        $"""
        CREATE TABLE IF NOT EXISTS {TableName} (
            id         TEXT    NOT NULL PRIMARY KEY,
            applied_at TEXT    NOT NULL,
            checksum   TEXT    NOT NULL
        )
        """;

    public void EnsureCreated(IDbConnection connection)
    {
        using var cmd = connection.CreateCommand();
        cmd.CommandText = _createDdl;
        cmd.ExecuteNonQuery();
    }

    public IReadOnlyDictionary<string, string> LoadApplied(IDbConnection connection)
    {
        EnsureCreated(connection);
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        using var cmd = connection.CreateCommand();
        cmd.CommandText = $"SELECT id, checksum FROM {TableName}";
        using var reader = cmd.ExecuteReader();
        var idIdx = reader.GetOrdinal("id");
        var checksumIdx = reader.GetOrdinal("checksum");
        while (reader.Read())
            result[reader.GetString(idIdx)] = reader.GetString(checksumIdx);
        return result;
    }

    public void RecordApplied(IDbConnection connection, IDbTransaction transaction, string id, string checksum)
    {
        using var cmd = connection.CreateCommand();
        cmd.Transaction = transaction;
        cmd.CommandText = $"INSERT INTO {TableName} (id, applied_at, checksum) VALUES (@id, @at, @cs)";
        AddParam(cmd, "@id", id);
        AddParam(cmd, "@at", DateTimeOffset.UtcNow.ToString("O"));
        AddParam(cmd, "@cs", checksum);
        cmd.ExecuteNonQuery();
    }

    private static void AddParam(IDbCommand cmd, string name, string value)
    {
        var p = cmd.CreateParameter();
        p.ParameterName = name;
        p.Value = value;
        cmd.Parameters.Add(p);
    }
}
