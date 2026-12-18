using System;
using System.Security.Cryptography;
using System.Text;
namespace Azesp.DbOps.Abstractions;

/// <summary>
/// An immutable, ordered SQL script that the migration runner can apply.
/// </summary>
/// <param name="Id">Stable identifier; must be unique within a deployment set.</param>
/// <param name="Order">Zero-based execution order; ties resolved by Id.</param>
/// <param name="Sql">SQL text to execute. Must not be null or empty.</param>
/// <param name="Phase">Optional phase tag for grouping (e.g. "ddl", "seed", "validation").</param>
public sealed record MigrationScript(
    string Id,
    int Order,
    string Sql,
    string Phase = "migration")
{
    /// <summary>SHA-256 hex checksum of the UTF-8 SQL text.</summary>
    public string Checksum { get; } = ComputeChecksum(Sql);

    private static string ComputeChecksum(string sql)
    {
        ArgumentNullException.ThrowIfNull(sql);
        var bytes = System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(sql));
        return Convert.ToHexString(bytes).ToLowerInvariant();
    }
}
