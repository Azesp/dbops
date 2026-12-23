using System.Data;
using System.Diagnostics;
using System.Text.RegularExpressions;
using Azesp.DbOps.Abstractions;

namespace Azesp.DbOps;

public sealed class MigrationRunner(JournalDialect dialect = JournalDialect.PostgreSql) : IMigrationRunner
{
    private readonly MigrationJournal _journal = new(dialect);

    public DeploymentReport Plan(IReadOnlyList<MigrationScript> scripts, IDbConnection connection) =>
        Run(scripts, connection, true);

    public DeploymentReport Deploy(IReadOnlyList<MigrationScript> scripts, IDbConnection connection) =>
        Run(scripts, connection, false);

    private DeploymentReport Run(IReadOnlyList<MigrationScript> scripts, IDbConnection connection, bool readOnly)
    {
        ArgumentNullException.ThrowIfNull(scripts);
        ArgumentNullException.ThrowIfNull(connection);
        var started = DateTimeOffset.UtcNow;
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var script in scripts)
        {
            if (script is null || !Identifier(script.Id) || !Identifier(script.Phase)
                || string.IsNullOrWhiteSpace(script.Sql) || !ids.Add(script.Id))
                throw new ArgumentException("Invalid migration metadata, SQL or duplicate identifier.");
        }

        var ordered = scripts.OrderBy(s => s.Order).ThenBy(s => s.Id, StringComparer.Ordinal).ToArray();
        var results = new List<ScriptResult>();
        DeploymentReport Finish(string? error = null) =>
            new(error is null, readOnly, results, started, DateTimeOffset.UtcNow, error);
        IReadOnlyDictionary<string, string> history;
        try
        {
            history = _journal.LoadApplied(connection);
        }
        catch (Exception)
        {
            return Finish("Migration history unavailable.");
        }

        foreach (var script in ordered)
        {
            var status = !history.TryGetValue(script.Id, out var checksum) ? ScriptStatus.Planned
                : string.Equals(checksum, script.Checksum, StringComparison.OrdinalIgnoreCase)
                    ? ScriptStatus.Skipped : ScriptStatus.ChecksumMismatch;
            results.Add(new(script.Id, script.Order, script.Phase, script.Checksum, status,
                status == ScriptStatus.ChecksumMismatch ? "Checksum drift." : null));
        }
        if (results.Any(r => r.Status == ScriptStatus.ChecksumMismatch))
            return Finish("Checksum mismatch halted deployment.");
        if (readOnly)
            return Finish();

        for (int i = 0; i < ordered.Length; i++)
        {
            if (results[i].Status == ScriptStatus.Skipped)
                continue;
            var timer = Stopwatch.StartNew();
            var item = ordered[i];
            IDbTransaction? transaction = null;
            string? failure = null;
            bool committed = false;
            try
            {
                transaction = connection.BeginTransaction();
                using (var command = connection.CreateCommand())
                {
                    command.Transaction = transaction;
                    command.CommandText = item.Sql;
                    command.ExecuteNonQuery();
                }
                _journal.RecordApplied(connection, transaction, item.Id, item.Checksum);
                transaction.Commit();
                committed = true;
            }
            catch (Exception)
            {
                failure = "Migration failed.";
                try { transaction?.Rollback(); }
                catch (Exception) { failure = "Migration failed. Rollback failed. Verify database state."; }
            }
            finally
            {
                try { transaction?.Dispose(); }
                catch (Exception) { failure = (failure ?? "Committed.") + " Transaction cleanup failed."; }
            }
            results[i] = results[i] with
            {
                Status = committed ? ScriptStatus.Applied : ScriptStatus.Failed,
                Duration = timer.Elapsed,
                ErrorMessage = failure
            };
            if (failure is not null)
                return Finish(failure);
        }
        return Finish();
    }

    private static bool Identifier(string? text) => text is { Length: > 0 and <= 128 }
        && Regex.IsMatch(text, @"\A[A-Za-z0-9_.-]+\z");
}
