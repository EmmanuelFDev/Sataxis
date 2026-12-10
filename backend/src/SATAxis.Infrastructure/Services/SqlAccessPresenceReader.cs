using System.Data.Common;

namespace SATAxis.Infrastructure.Services;

internal static class SqlAccessPresenceReader
{
    internal static async Task<(string RawValue, bool PermissionPresent)> ReadAsync(DbCommand command, string expectedReference, CancellationToken token)
    {
        using var cancellation = ExternalSqlCommand.CancelOnRequest(command, token);
        await using var reader = await ExternalSqlCommand.ExecuteReaderAsync(command, System.Data.CommandBehavior.Default, token);
        if (reader.FieldCount != 1 || !await reader.ReadAsync(token) || reader.IsDBNull(0))
            throw new InvalidOperationException("La consulta SQL debe devolver una fila y una columna con presencia o ausencia explícita.");
        var current = Convert.ToString(reader.GetValue(0))?.Trim() ?? string.Empty;
        if (await reader.ReadAsync(token) || await reader.NextResultAsync(token))
            throw new InvalidOperationException("La consulta SQL devolvió más de un resultado; no se pudo determinar el acceso sin ambigüedad.");
        var present = (!string.IsNullOrEmpty(expectedReference) && current.Equals(expectedReference, StringComparison.OrdinalIgnoreCase))
            || new[] { "1", "true", "active", "granted", "present" }.Contains(current, StringComparer.OrdinalIgnoreCase);
        if (!present && !new[] { "0", "false", "inactive", "revoked", "absent" }.Contains(current, StringComparer.OrdinalIgnoreCase))
            throw new InvalidOperationException("La consulta SQL no devolvió un estado de acceso reconocido; el resultado es desconocido.");
        token.ThrowIfCancellationRequested();
        return (current, present);
    }
}
