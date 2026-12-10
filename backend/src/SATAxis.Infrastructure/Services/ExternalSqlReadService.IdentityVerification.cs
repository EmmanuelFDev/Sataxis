using System.Data;
using System.Globalization;
using Microsoft.Data.SqlClient;
using SATAxis.Application.AccountDiscovery;

namespace SATAxis.Infrastructure.Services;

public sealed partial class ExternalSqlReadService
{
    private async Task<bool> VerifyEnumeratedIdentityCoreAsync(IReadOnlyDictionary<string, string> configuration,
        string lookupById, string expectedIdType, EnumeratedAccountIdentity identity, CancellationToken cancellationToken)
    {
        ValidateReadOnlyQuery(lookupById);
        await using var connection = CreateConnection(configuration);
        await ExternalSqlCommand.OpenAsync(connection, cancellationToken);
        if (identity.ContinuityEvidenceJson != "{}"
            && (connection is not SqlConnection sql
                || identity.ContinuityEvidenceJson != await AccountIdentityContinuity.ReadSqlProofAsync(sql, configuration, cancellationToken)))
            return false;
        await using var command = connection.CreateCommand();
        command.CommandText = lookupById;
        command.CommandTimeout = 30;
        ExternalSqlCommand.Bind(command, [new("@ExternalAccountId", SqlDbType.NVarChar, identity.ExternalId, 512)]);
        using var cancellation = ExternalSqlCommand.CancelOnRequest(command, cancellationToken);
        await using var reader = await ExternalSqlCommand.ExecuteReaderAsync(command, CommandBehavior.Default, cancellationToken);
        if (!await reader.ReadAsync(cancellationToken)) return false;
        var id = Convert.ToString(reader["ExternalAccountId"], CultureInfo.InvariantCulture);
        var name = Convert.ToString(reader["ResolvedAccountName"], CultureInfo.InvariantCulture);
        var idType = ReadString(reader, "ExternalAccountIdType") ?? expectedIdType;
        return id == identity.ExternalId && name == identity.Name && idType == expectedIdType
            && !await reader.ReadAsync(cancellationToken) && !await reader.NextResultAsync(cancellationToken)
            && !cancellationToken.IsCancellationRequested;
    }
}
