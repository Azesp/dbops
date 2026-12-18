using System.Collections.Generic;
using System.Data;
namespace Azesp.DbOps.Abstractions;

/// <summary>
/// Applies ordered SQL migrations to a connected ADO.NET database and returns a deployment report.
/// Implementations must be safe for single-threaded sequential use; callers own connection lifetime.
/// </summary>
public interface IMigrationRunner
{
    /// <summary>
    /// Plans and applies pending migrations.
    /// Returns a report regardless of outcome; never swallows a fatal exception silently.
    /// </summary>
    DeploymentReport Deploy(IReadOnlyList<MigrationScript> scripts, System.Data.IDbConnection connection);

    /// <summary>
    /// Plans migrations without executing any DDL/DML.
    /// Returns a read-only plan. Never modifies the database or history journal.
    /// </summary>
    DeploymentReport Plan(IReadOnlyList<MigrationScript> scripts, System.Data.IDbConnection connection);
}
