using System.Collections;
using System.Data;
using System.Diagnostics.CodeAnalysis;
using System.Text.RegularExpressions;

namespace Azesp.DbOps.Tests;

internal sealed class InMemoryDatabase
{
    public DataSet State { get; set; } = new();
    public bool RejectHistory { get; set; }
    public bool FailRollback { get; set; }
    public bool FailCommit { get; set; }
    public int Rollbacks { get; set; }
}

internal sealed class InMemoryConnection(InMemoryDatabase database) : IDbConnection
{
    public InMemoryDatabase Db { get; } = database;
    [AllowNull] public string ConnectionString { get; set; } = "in-memory";
    public int ConnectionTimeout => 0;
    public string Database => "fixture";
    public ConnectionState State { get; private set; }
    public void Open() => State = ConnectionState.Open;
    public void Close() => State = ConnectionState.Closed;
    public void Dispose() => Close();
    public void ChangeDatabase(string databaseName) => throw new NotSupportedException();
    public IDbTransaction BeginTransaction() => new MemoryTransaction(this);
    public IDbTransaction BeginTransaction(IsolationLevel il) => BeginTransaction();
    public IDbCommand CreateCommand() => new MemoryCommand(this);
}

internal sealed class MemoryTransaction(InMemoryConnection owner) : IDbTransaction
{
    public IDbConnection Connection => owner;
    public IsolationLevel IsolationLevel => IsolationLevel.Serializable;
    public DataSet Pending { get; } = owner.Db.State.Copy();
    public void Commit()
    {
        if (owner.Db.FailCommit) throw new DataException("Password=commit-marker");
        owner.Db.State = Pending;
    }
    public void Rollback()
    {
        owner.Db.Rollbacks++;
        if (owner.Db.FailRollback) throw new DataException("Token=rollback-marker");
    }
    public void Dispose() { }
}

internal sealed class MemoryCommand(InMemoryConnection owner) : IDbCommand
{
    private const string Journal = "_dbops_history";
    [AllowNull] public string CommandText { get; set; } = "";
    public int CommandTimeout { get; set; }
    public CommandType CommandType { get; set; } = CommandType.Text;
    public IDbConnection? Connection { get; set; } = owner;
    public IDbTransaction? Transaction { get; set; }
    public UpdateRowSource UpdatedRowSource { get; set; }
    public IDataParameterCollection Parameters { get; } = new DataParameterList();
    public IDbDataParameter CreateParameter() => new DataParam();
    public void Cancel() { }
    public void Prepare() { }
    public void Dispose() { }

    public object? ExecuteScalar() => owner.Db.State.Tables.Contains(Journal) ? 1 : DBNull.Value;
    public IDataReader ExecuteReader() => ExecuteReader(CommandBehavior.Default);
    public IDataReader ExecuteReader(CommandBehavior behavior) =>
        owner.Db.State.Tables[Journal]!.CreateDataReader();

    private object? Parameter(string name) => ((IDataParameter)Parameters[name]).Value;

    public int ExecuteNonQuery()
    {
        if (Transaction is not MemoryTransaction transaction || transaction.Connection != owner)
            throw new InvalidOperationException("Transaction required.");
        var state = transaction.Pending;
        var statement = Regex.Replace(CommandText.Trim(), @"\s+", " ");
        if (statement.StartsWith("CREATE TABLE IF NOT EXISTS _dbops_history ", StringComparison.Ordinal)
            || statement.StartsWith("IF OBJECT_ID(N'dbo._dbops_history'", StringComparison.Ordinal))
        {
            if (!state.Tables.Contains(Journal))
            {
                var table = state.Tables.Add(Journal);
                table.PrimaryKey = [table.Columns.Add("id")];
                table.Columns.Add("checksum");
                table.Columns.Add("applied_at");
            }
            return 0;
        }
        if (statement.StartsWith("INSERT INTO _dbops_history ", StringComparison.Ordinal)
            || statement.StartsWith("INSERT INTO dbo._dbops_history ", StringComparison.Ordinal))
        {
            if (owner.Db.RejectHistory) throw new DataException("Password=history-marker");
            state.Tables[Journal]!.Rows.Add(Parameter("@id"), Parameter("@cs"), Parameter("@at"));
            return 1;
        }
        foreach (string sql in statement.Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            if (sql == "CREATE TABLE catalog (id TEXT PRIMARY KEY)")
            {
                var table = state.Tables.Add("catalog");
                table.PrimaryKey = [table.Columns.Add("id")];
            }
            else if (sql == "INSERT INTO catalog (id) VALUES ('a')")
                state.Tables["catalog"]!.Rows.Add("a");
            else if (sql == "CREATE TABLE products ( key bigint PRIMARY KEY, public_id uuid UNIQUE NOT NULL, name varchar(128) NOT NULL )")
            {
                var table = state.Tables.Add("products");
                table.PrimaryKey = [table.Columns.Add("key", typeof(long))];
                table.Columns.Add("public_id", typeof(Guid)).Unique = true;
                table.Columns.Add("name");
            }
            else if (Regex.Match(sql, @"^INSERT INTO products \(key, public_id, name\) VALUES \(1, '([a-f0-9-]{36})', '([a-zA-Z]+)'\)$") is { Success: true } match)
                state.Tables["products"]!.Rows.Add(1L, Guid.Parse(match.Groups[1].Value), match.Groups[2].Value);
            else
                throw new DataException("Authorization: Bearer script-marker");
        }
        return 1;
    }
}

internal sealed class DataParam : IDbDataParameter
{
    public DbType DbType { get; set; }
    public ParameterDirection Direction { get; set; } = ParameterDirection.Input;
    public bool IsNullable => false;
    [AllowNull] public string ParameterName { get; set; } = "";
    [AllowNull] public string SourceColumn { get; set; } = "";
    public DataRowVersion SourceVersion { get; set; }
    public object? Value { get; set; }
    public byte Precision { get; set; }
    public byte Scale { get; set; }
    public int Size { get; set; }
}

internal sealed class DataParameterList : ArrayList, IDataParameterCollection
{
    public object this[string name]
    {
        get => this[IndexOf(name)]!;
        set => this[IndexOf(name)] = value;
    }
    public bool Contains(string name) => IndexOf(name) >= 0;
    public int IndexOf(string name)
    {
        for (int i = 0; i < Count; i++)
            if (this[i] is IDataParameter p && p.ParameterName == name) return i;
        return -1;
    }
    public void RemoveAt(string name) => RemoveAt(IndexOf(name));
}
