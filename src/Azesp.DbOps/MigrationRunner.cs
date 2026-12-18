using Azesp.DbOps.Abstractions;
using System;
using System.Collections.Generic;
using System.Data;
using System.Linq;

namespace Azesp.DbOps;

/// <summary>
/// Applies ordered SQL migrations atomically against a connected ADO.NET database.
/// Each script runs in its own transaction; a failure rolls back only that script.
/// Checksum drift on a previously applied script is surfaced as <see cref="ScriptStatus.ChecksumMismatch"/>
/// and halts the deployment.
/// </summary>
public sealed class MigrationRunner : IMigrationRunner
{
    private readonly MigrationJournal _journal = new();

    /// <inheritdoc/>
    public DeploymentReport Plan(IReadOnlyList<MigrationScript> scripts, IDbConnection connection)
    {
        ArgumentNullException.ThrowIfNull(scripts);
        ArgumentNullException.ThrowIfNull(connection);
        ValidateScripts(scripts);

        var start = DateTimeOffset.UtcNow;
        var applied = _journal.LoadApplied(connection);
        var results = BuildPlan(scripts, applied, readOnly: true);
        return new DeploymentReport(
            Success: results.All(r => r.Status is not ScriptStatus.Failed and not ScriptStatus.ChecksumMismatch),
            ReadOnly: true,
            Scripts: results,
            StartedAt: start,
            CompletedAt: DateTimeOffset.UtcNow);
    }

    /// <inheritdoc/>
    public DeploymentReport Deploy(IReadOnlyList<MigrationScript> scripts, IDbConnection connection)
    {
        ArgumentNullException.ThrowIfNull(scripts);
        ArgumentNullException.ThrowIfNull(connection);
        ValidateScripts(scripts);

        var start = DateTimeOffset.UtcNow;
        var applied = _journal.LoadApplied(connection);
        var ordered = scripts.OrderBy(s => s.Order).ThenBy(s => s.Id).ToList();
        var results = new List<ScriptResult>();

        foreach (var script in ordered)
        {
            if (applied.TryGetValue(script.Id, out var existingChecksum))
            {
                if (!string.Equals(existingChecksum, script.Checksum, StringComparison.OrdinalIgnoreCase))
                {
                    results.Add(new ScriptResult(
                        script.Id, script.Order, script.Phase, script.Checksum,
                        ScriptStatus.ChecksumMismatch,
                        ErrorMessage: "Checksum drift: script was modified after initial application."));
                    return Fail(results, start, "Checksum mismatch halted deployment.");
                }
                results.Add(new ScriptResult(script.Id, script.Order, script.Phase, script.Checksum, ScriptStatus.Skipped));
                continue;
            }

            var scriptStart = DateTime.UtcNow;
            using var tx = connection.BeginTransaction();
            try
            {
                using var cmd = connection.CreateCommand();
                cmd.Transaction = tx;
                cmd.CommandText = script.Sql;
                cmd.ExecuteNonQuery();
                _journal.RecordApplied(connection, tx, script.Id, script.Checksum);
                tx.Commit();
                results.Add(new ScriptResult(
                    script.Id, script.Order, script.Phase, script.Checksum,
                    ScriptStatus.Applied,
                    Duration: DateTime.UtcNow - scriptStart));
            }
            catch (Exception ex)
            {
                tx.Rollback();
                results.Add(new ScriptResult(
                    script.Id, script.Order, script.Phase, script.Checksum,
                    ScriptStatus.Failed,
                    ErrorMessage: RedactMessage(ex.Message),
                    Duration: DateTime.UtcNow - scriptStart));
                return Fail(results, start, "Script execution failure halted deployment.");
            }
        }

        return new DeploymentReport(
            Success: true,
            ReadOnly: false,
            Scripts: results,
            StartedAt: start,
            CompletedAt: DateTimeOffset.UtcNow);
    }

    private static IReadOnlyList<ScriptResult> BuildPlan(
        IReadOnlyList<MigrationScript> scripts,
        IReadOnlyDictionary<string, string> applied,
        bool readOnly)
    {
        var results = new List<ScriptResult>();
        foreach (var script in scripts.OrderBy(s => s.Order).ThenBy(s => s.Id))
        {
            if (applied.TryGetValue(script.Id, out var existingChecksum))
            {
                var status = string.Equals(existingChecksum, script.Checksum, StringComparison.OrdinalIgnoreCase)
                    ? ScriptStatus.Skipped
                    : ScriptStatus.ChecksumMismatch;
                results.Add(new ScriptResult(script.Id, script.Order, script.Phase, script.Checksum, status,
                    status == ScriptStatus.ChecksumMismatch ? "Checksum drift detected in plan." : null));
            }
            else
            {
                results.Add(new ScriptResult(
                    script.Id, script.Order, script.Phase, script.Checksum,
                    readOnly ? ScriptStatus.Planned : ScriptStatus.Planned));
            }
        }
        return results;
    }

    private static DeploymentReport Fail(List<ScriptResult> results, DateTimeOffset start, string reason)
    {
        // Mark remaining scripts as not planned (they never ran)
        return new DeploymentReport(
            Success: false,
            ReadOnly: false,
            Scripts: results,
            StartedAt: start,
            CompletedAt: DateTimeOffset.UtcNow,
            FailureReason: reason);
    }

    private static void ValidateScripts(IReadOnlyList<MigrationScript> scripts)
    {
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var s in scripts)
        {
            if (string.IsNullOrWhiteSpace(s.Id))
                throw new ArgumentException("Migration script ID must not be empty.");
            if (string.IsNullOrWhiteSpace(s.Sql))
                throw new ArgumentException($"Migration script '{s.Id}' SQL must not be empty.");
            if (!ids.Add(s.Id))
                throw new ArgumentException($"Duplicate migration script ID: '{s.Id}'.");
        }
    }

    /// <summary>
    /// Removes connection strings, passwords and sensitive tokens from error messages.
    /// Does not guarantee perfect redaction; use for structured reports, not audit logs.
    /// </summary>
    private static string RedactMessage(string message)
    {
        if (string.IsNullOrEmpty(message)) return "[error]";
        // Redact common credential patterns
        var result = System.Text.RegularExpressions.Regex.Replace(
            message,
            @"(?i)(password|pwd|secret|token|key)\s*=\s*\S+",
            m => m.Groups[1].Value + "=[redacted]");
        // Redact connection string fragments
        result = System.Text.RegularExpressions.Regex.Replace(
            result,
            @"(?i)Data Source\s*=\s*[^;]+",
            "Data Source=[redacted]");
        return result;
    }
}
