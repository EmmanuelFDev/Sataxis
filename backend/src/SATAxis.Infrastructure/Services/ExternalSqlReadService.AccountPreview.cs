using System.Data;
using System.Globalization;
using System.Data.Common;
using SATAxis.Application.AccountDiscovery;

namespace SATAxis.Infrastructure.Services;

public sealed partial class ExternalSqlReadService
{
    private static async Task<IReadOnlyList<EnumeratedAccountIdentity>?> ReadAccountPreviewAsync(
        DbConnection connection, IReadOnlyDictionary<string, string> configuration, CancellationToken cancellationToken)
    {
        // Un origen personalizado puede consultar accesos sin declarar enumeración de identidades.
        // En ese caso no inferir un total de usuarios a partir de sus permisos.
        if (First(configuration, "accountSource") == "Custom"
            && string.IsNullOrWhiteSpace(First(configuration, "accountEnumerationQuery"))) return null;

        await using var command = connection.CreateCommand();
        command.CommandText = BuildAccountEnumerationQuery(configuration);
        command.CommandTimeout = 30;
        if (command is System.Data.Odbc.OdbcCommand) ExternalSqlCommand.Bind(command, []);
        using var cancellation = ExternalSqlCommand.CancelOnRequest(command, cancellationToken);
        await using var reader = await ExternalSqlCommand.ExecuteReaderAsync(command,
            CommandBehavior.SequentialAccess | CommandBehavior.SingleResult, cancellationToken);
        if (reader.FieldCount is < 2 or > 3 || reader.GetName(0) != "ExternalAccountId" || reader.GetName(1) != "AccountName"
            || reader.FieldCount == 3 && reader.GetName(2) != "AccountKind")
            throw new InvalidOperationException("La muestra de Cuentas debe devolver ExternalAccountId, AccountName y, opcionalmente, AccountKind, en ese orden.");

        var sample = new List<EnumeratedAccountIdentity>(PreviewSampleSize);
        var ids = new HashSet<string>(StringComparer.Ordinal);
        while (sample.Count < PreviewSampleSize && await reader.ReadAsync(cancellationToken))
        {
            var id = reader.IsDBNull(0) ? "" : Convert.ToString(reader.GetValue(0), CultureInfo.InvariantCulture) ?? "";
            var name = reader.IsDBNull(1) ? "" : reader.GetString(1);
            var kind = reader.FieldCount == 3 && !reader.IsDBNull(2) ? reader.GetString(2) : "Account";
            if (string.IsNullOrWhiteSpace(id) || id.Length > 512 || string.IsNullOrWhiteSpace(name)
                || name.Length > AccountNamePolicyTemplate.MaximumValueLength || !ids.Add(id))
                throw new InvalidOperationException("La muestra de Cuentas devolvió una identidad inválida o un ID externo repetido.");
            if (kind is not ("Account" or "Group" or "System"))
                throw new InvalidOperationException("La muestra de Cuentas devolvió un tipo de identidad no admitido.");
            sample.Add(new EnumeratedAccountIdentity(id, name, kind));
        }
        cancellationToken.ThrowIfCancellationRequested();
        return sample;
    }
}
