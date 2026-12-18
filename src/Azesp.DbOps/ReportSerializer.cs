using Azesp.DbOps.Abstractions;
using System;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Azesp.DbOps;

/// <summary>
/// Serializes and deserializes <see cref="DeploymentReport"/> as redaction-safe JSON.
/// SQL text and credentials are never included in the output.
/// </summary>
public static class ReportSerializer
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) }
    };

    public static string Serialize(DeploymentReport report)
    {
        ArgumentNullException.ThrowIfNull(report);
        return JsonSerializer.Serialize(report, Options);
    }

    public static DeploymentReport Deserialize(string json)
    {
        ArgumentNullException.ThrowIfNull(json);
        return JsonSerializer.Deserialize<DeploymentReport>(json, Options)
            ?? throw new InvalidOperationException("Deserialized report was null.");
    }
}
