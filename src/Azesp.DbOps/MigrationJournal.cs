using System.Data;

namespace Azesp.DbOps;

public enum JournalDialect { PostgreSql, SqlServer }

internal sealed class MigrationJournal(JournalDialect dialect)
{
    public IReadOnlyDictionary<string, string> LoadApplied(IDbConnection connection)
    {
        using var query = connection.CreateCommand();
        query.CommandText = dialect == JournalDialect.SqlServer
            ? "SELECT OBJECT_ID(N'dbo._dbops_history', N'U')"
            : "SELECT to_regclass('_dbops_history')";
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        if (query.ExecuteScalar() is null or DBNull)
            return result;
        query.CommandText = dialect == JournalDialect.SqlServer
            ? "SELECT id, checksum FROM dbo._dbops_history"
            : "SELECT id, checksum FROM _dbops_history";
        using var reader = query.ExecuteReader();
        while (reader.Read())
            result.Add(reader.GetString(0), reader.GetString(1));
        return result;
    }

    public void RecordApplied(IDbConnection connection, IDbTransaction transaction, string id, string checksum)
    {
        using var cmd = connection.CreateCommand();
        cmd.Transaction = transaction;
        cmd.CommandText = dialect == JournalDialect.SqlServer
            ? "IF OBJECT_ID(N'dbo._dbops_history', N'U') IS NULL CREATE TABLE dbo._dbops_history (id NVARCHAR(256) PRIMARY KEY, applied_at VARCHAR(40) NOT NULL, checksum CHAR(64) NOT NULL)"
            : "CREATE TABLE IF NOT EXISTS _dbops_history (id TEXT PRIMARY KEY, applied_at TEXT NOT NULL, checksum TEXT NOT NULL)";
        cmd.ExecuteNonQuery();
        cmd.CommandText = dialect == JournalDialect.SqlServer
            ? "INSERT INTO dbo._dbops_history (id, applied_at, checksum) VALUES (@id, @at, @cs)"
            : "INSERT INTO _dbops_history (id, applied_at, checksum) VALUES (@id, @at, @cs)";
        AddParam(cmd, "@id", id);
        AddParam(cmd, "@at", DateTimeOffset.UtcNow.ToString("O"));
        AddParam(cmd, "@cs", checksum);
        if (cmd.ExecuteNonQuery() != 1)
            throw new DataException("Journal insert failed.");
    }

    private static void AddParam(IDbCommand cmd, string name, string value)
    {
        var parameter = cmd.CreateParameter();
        parameter.ParameterName = name;
        parameter.Value = value;
        cmd.Parameters.Add(parameter);
    }
}
