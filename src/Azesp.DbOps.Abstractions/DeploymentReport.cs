using System;
using System.Collections.Generic;
using System.Data;
using System.Linq;
namespace Azesp.DbOps.Abstractions;

/// <summary>Outcome of a single script within a deployment run.</summary>
public enum ScriptStatus { Planned, Applied, Skipped, Failed, ChecksumMismatch }

/// <summary>Result for one migration script in the deployment plan.</summary>
public sealed record ScriptResult(
    string Id,
    int Order,
    string Phase,
    string Checksum,
    ScriptStatus Status,
    string? ErrorMessage = null,
    TimeSpan? Duration = null);

/// <summary>
/// Full deployment report produced by <see cref="IMigrationRunner"/>.
/// All fields are safe to serialize; SQL text and credentials are never included.
/// </summary>
public sealed record DeploymentReport(
    bool Success,
    bool ReadOnly,
    IReadOnlyList<ScriptResult> Scripts,
    DateTimeOffset StartedAt,
    DateTimeOffset CompletedAt,
    string? FailureReason = null)
{
    public TimeSpan Duration => CompletedAt - StartedAt;
    public int AppliedCount => Scripts.Count(s => s.Status == ScriptStatus.Applied);
    public int SkippedCount => Scripts.Count(s => s.Status == ScriptStatus.Skipped);
    public int FailedCount => Scripts.Count(s => s.Status is ScriptStatus.Failed or ScriptStatus.ChecksumMismatch);
}
