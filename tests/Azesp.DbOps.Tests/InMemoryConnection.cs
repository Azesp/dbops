using System.Collections;
using System.Data;

namespace Azesp.DbOps.Tests;

/// <summary>
/// Minimal in-memory ADO.NET implementation used exclusively in unit tests.
/// Implements the IDbConnection / IDbCommand / IDataReader contract against
/// an in-process data store; not a production component.
/// </summary>
internal sealed class InMemoryConnection : IDbConnection
{
    public InMemoryDatabase Db { get; } = new();
    public string ConnectionString { get; set; } = "in-memory";
    public int ConnectionTimeout => 0;
    public string Database => "test";
    private bool _open;
    public ConnectionState State => _open ? ConnectionState.Open : ConnectionState.Closed;
    public void Open() => _open = true;
    public void Close() => _open = false;
    public void Dispose() => Close();
    public void ChangeDatabase(string databaseName) { }
    public IDbTransaction BeginTransaction() => new InMemoryTransaction(Db);
    public IDbTransaction BeginTransaction(IsolationLevel il) => BeginTransaction();
    public IDbCommand CreateCommand() => new InMemoryCommand(Db, null);
}

internal sealed class InMemoryTransaction : IDbTransaction
{
    private readonly InMemoryDatabase _db;
    private readonly List<(string table, Dictionary<string, string> row)> _pending = new();
    private bool _done;

    public InMemoryTransaction(InMemoryDatabase db) => _db = db;

    public IDbConnection? Connection => null;
    public IsolationLevel IsolationLevel => IsolationLevel.Serializable;

    internal void Stage(string table, Dictionary<string, string> row) => _pending.Add((table, row));

    public void Commit()
    {
        foreach (var (table, row) in _pending)
            _db.Insert(table, row);
        _done = true;
    }

    public void Rollback()
    {
        _pending.Clear();
        _done = true;
    }

    public void Dispose()
    {
        if (!_done) Rollback();
    }
}

internal sealed class InMemoryCommand : IDbCommand
{
    private readonly InMemoryDatabase _db;
    private readonly List<IDataParameter> _params = new();
    private InMemoryTransaction? _tx;

    public InMemoryCommand(InMemoryDatabase db, InMemoryTransaction? tx)
    {
        _db = db;
        _tx = tx;
    }

    public string CommandText { get; set; } = "";
    public int CommandTimeout { get; set; }
    public CommandType CommandType { get; set; } = CommandType.Text;
    public IDbConnection? Connection { get; set; }
    public UpdateRowSource UpdatedRowSource { get; set; }

    public IDbTransaction? Transaction
    {
        get => _tx;
        set => _tx = value as InMemoryTransaction;
    }

    public IDataParameterCollection Parameters => new DataParameterList(_params);

    public void Cancel() { }
    public void Prepare() { }
    public void Dispose() { }
    public IDataParameter CreateParameter() => new DataParam();

    public int ExecuteNonQuery()
    {
        var sql = CommandText.Trim();

        if (sql.StartsWith("CREATE TABLE IF NOT EXISTS", StringComparison.OrdinalIgnoreCase))
        {
            var after = sql["CREATE TABLE IF NOT EXISTS".Length..].Trim();
            var name = after.Split(' ', '(')[0].Trim();
            _db.EnsureTable(name);
            return 0;
        }

        if (sql.StartsWith("INSERT INTO", StringComparison.OrdinalIgnoreCase))
        {
            var row = ParseInsertRow(sql);
            if (_tx != null)
                _tx.Stage(row.table, row.columns);
            else
                _db.Insert(row.table, row.columns);
            return 1;
        }

        // Synthetic SQL from migration scripts
        if (_db.FailNextScript)
        {
            _db.FailNextScript = false;
            throw new InvalidOperationException("Injected script failure for testing.");
        }

        return 0;
    }

    public IDataReader ExecuteReader()
    {
        var sql = CommandText.Trim();
        if (sql.StartsWith("SELECT", StringComparison.OrdinalIgnoreCase))
        {
            var fromIdx = sql.IndexOf("FROM", StringComparison.OrdinalIgnoreCase);
            if (fromIdx >= 0)
            {
                var after = sql[(fromIdx + 4)..].Trim();
                var tableName = after.Split(' ')[0].Trim();
                return new TableReader(_db.GetRows(tableName));
            }
        }
        return new TableReader(Array.Empty<Dictionary<string, string>>());
    }

    public object? ExecuteScalar() => null;

    private (string table, Dictionary<string, string> columns) ParseInsertRow(string sql)
    {
        // INSERT INTO table (c1, c2, c3) VALUES (@p1, @p2, @p3)
        var afterInto = sql[sql.IndexOf("INTO", StringComparison.OrdinalIgnoreCase) + 4..].Trim();
        var tableEnd = afterInto.IndexOf('(');
        var table = afterInto[..tableEnd].Trim();
        var colsStart = tableEnd + 1;
        var colsEnd = afterInto.IndexOf(')');
        var cols = afterInto[colsStart..colsEnd].Split(',').Select(c => c.Trim()).ToArray();
        var valIdx = afterInto.IndexOf("VALUES", StringComparison.OrdinalIgnoreCase);
        var vStart = afterInto.IndexOf('(', valIdx) + 1;
        var vEnd = afterInto.IndexOf(')', vStart);
        var vals = afterInto[vStart..vEnd].Split(',').Select(v => v.Trim()).ToArray();
        var row = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < cols.Length; i++)
        {
            var pname = vals[i];
            var param = _params.FirstOrDefault(p => p.ParameterName == pname);
            row[cols[i]] = param?.Value?.ToString() ?? "";
        }
        return (table, row);
    }
}

internal sealed class InMemoryDatabase
{
    private readonly Dictionary<string, List<Dictionary<string, string>>> _tables
        = new(StringComparer.OrdinalIgnoreCase);

    public bool FailNextScript { get; set; }

    public void EnsureTable(string name)
    {
        if (!_tables.ContainsKey(name))
            _tables[name] = new();
    }

    public void Insert(string table, Dictionary<string, string> row)
    {
        EnsureTable(table);
        _tables[table].Add(row);
    }

    public IReadOnlyList<Dictionary<string, string>> GetRows(string table) =>
        _tables.TryGetValue(table, out var rows) ? rows : Array.Empty<Dictionary<string, string>>();
}

internal sealed class TableReader : IDataReader
{
    private readonly IReadOnlyList<Dictionary<string, string>> _rows;
    private int _index = -1;

    public TableReader(IReadOnlyList<Dictionary<string, string>> rows) => _rows = rows;

    public bool Read() => ++_index < _rows.Count;
    public string GetString(int i) => _rows[_index].Values.ElementAt(i);
    public bool IsClosed => false;
    public int Depth => 0;
    public int RecordsAffected => -1;
    public int FieldCount => _rows.Count > 0 ? _rows[0].Count : 0;
    public void Close() { }
    public void Dispose() { }
    public bool NextResult() => false;
    public object GetValue(int i) => GetString(i);
    public string GetName(int i) => _rows[_index].Keys.ElementAt(i);
    public int GetOrdinal(string name) => _rows[_index].Keys.ToList().IndexOf(name);
    public Type GetFieldType(int i) => typeof(string);
    public string GetDataTypeName(int i) => "TEXT";
    public bool GetBoolean(int i) => bool.Parse(GetString(i));
    public byte GetByte(int i) => byte.Parse(GetString(i));
    public long GetBytes(int i, long fo, byte[]? b, int bo, int l) => 0;
    public char GetChar(int i) => GetString(i)[0];
    public long GetChars(int i, long fo, char[]? b, int bo, int l) => 0;
    public DateTime GetDateTime(int i) => DateTime.Parse(GetString(i));
    public decimal GetDecimal(int i) => decimal.Parse(GetString(i));
    public double GetDouble(int i) => double.Parse(GetString(i));
    public float GetFloat(int i) => float.Parse(GetString(i));
    public Guid GetGuid(int i) => Guid.Parse(GetString(i));
    public short GetInt16(int i) => short.Parse(GetString(i));
    public int GetInt32(int i) => int.Parse(GetString(i));
    public long GetInt64(int i) => long.Parse(GetString(i));
    public int GetValues(object[] values) => 0;
    public bool IsDBNull(int i) => string.IsNullOrEmpty(GetString(i));
    public object this[int i] => GetValue(i);
    public object this[string name] => _rows[_index][name];
    public DataTable? GetSchemaTable() => null;
}

internal sealed class DataParam : IDataParameter
{
    public DbType DbType { get; set; }
    public ParameterDirection Direction { get; set; } = ParameterDirection.Input;
    public bool IsNullable => false;
    public string ParameterName { get; set; } = "";
    public string SourceColumn { get; set; } = "";
    public DataRowVersion SourceVersion { get; set; }
    public object? Value { get; set; }
}

internal sealed class DataParameterList : IDataParameterCollection
{
    private readonly List<IDataParameter> _list;
    public DataParameterList(List<IDataParameter> list) => _list = list;

    public object? this[string parameterName]
    {
        get => _list.FirstOrDefault(p => p.ParameterName == parameterName);
        set { var i = IndexOf(parameterName); if (i >= 0 && value != null) _list[i] = (IDataParameter)value; }
    }
    public object? this[int index] { get => _list[index]; set { if (value != null) _list[index] = (IDataParameter)value; } }

    public bool Contains(string parameterName) => _list.Any(p => p.ParameterName == parameterName);
    public int IndexOf(string parameterName) => _list.FindIndex(p => p.ParameterName == parameterName);
    public void RemoveAt(string parameterName) { var i = IndexOf(parameterName); if (i >= 0) _list.RemoveAt(i); }
    public int Add(object? value) { _list.Add((IDataParameter)value!); return _list.Count - 1; }
    public void Clear() => _list.Clear();
    public bool Contains(object? value) => value is IDataParameter p && _list.Contains(p);
    public int Count => _list.Count;
    public bool IsFixedSize => false;
    public bool IsReadOnly => false;
    public bool IsSynchronized => false;
    public object SyncRoot => _list;
    public void CopyTo(Array array, int index) => ((IList)_list).CopyTo(array, index);
    public IEnumerator GetEnumerator() => _list.GetEnumerator();
    public int IndexOf(object? value) => value is IDataParameter p ? _list.IndexOf(p) : -1;
    public void Insert(int index, object? value) { if (value != null) _list.Insert(index, (IDataParameter)value); }
    public void Remove(object? value) { if (value is IDataParameter p) _list.Remove(p); }
    public void RemoveAt(int index) => _list.RemoveAt(index);
}
