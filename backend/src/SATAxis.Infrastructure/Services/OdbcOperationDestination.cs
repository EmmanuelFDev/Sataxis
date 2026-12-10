using System.Data.Odbc;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Configuration;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Infrastructure.Services;

internal static class OdbcOperationDestination
{
    internal const string SnapshotProperty = "OdbcDestinationFingerprint";
    internal const string PayloadKey = "odbcAuthorizedDestination";
    internal const string MismatchMessage =
        "El destino efectivo ODBC no coincide con el autorizado en la tarea. Prepare una nueva solicitud para usar el destino actual.";

    internal static async Task<(string Json, string Hash)> FreezeAsync(
        SataxisDbContext db,
        IConfigurationSecretProtector? secrets,
        Connector connector,
        (string Json, string Hash) snapshot,
        CancellationToken cancellationToken)
    {
        if (connector.TechnicalConnection.Type != TechnicalConnectionTypes.GenericOdbc)
            return snapshot;

        if (secrets is null)
            throw new InvalidOperationException("Configure la cadena protegida para preparar la operación ODBC.");

        var storedSecrets = await db.TechnicalConnectionParameters.AsNoTracking().IgnoreQueryFilters()
            .Where(parameter => parameter.TechnicalConnectionId == connector.TechnicalConnectionId
                && !parameter.IsDeleted && parameter.IsSensitive
                && (parameter.Key == OdbcConnectorTransport.ConnectionStringKey || parameter.Key == OdbcConnectorTransport.PasswordKey))
            .Select(parameter => new { parameter.Key, parameter.Value })
            .ToListAsync(cancellationToken);
        var configuration = AccountIdentitySourceConfiguration.Read(connector.TechnicalConnection.ConfigurationJson)
            .Where(pair => OdbcConnectorTransport.IsDefinitionProperty(pair.Key))
            .ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.OrdinalIgnoreCase);
        foreach (var parameter in storedSecrets) configuration[parameter.Key] = secrets.Unprotect(parameter.Value);

        try
        {
            await using var connection = OdbcConnectorTransport.CreateConnection(configuration);
            await ExternalSqlCommand.OpenAsync(connection, cancellationToken);
            var destination = OdbcConnectorTransport.ReadDestination(connection);
            if (!string.IsNullOrWhiteSpace(destination))
                return WithFingerprint(snapshot, Fingerprint(destination));
        }
        catch (OdbcException)
        {
            throw new InvalidOperationException("No se pudo comprobar el destino ODBC al preparar la operación. Revise la conexión, el controlador y el acceso al destino.");
        }

        throw new InvalidOperationException("El controlador no informó el servidor y la base ODBC. Revise el destino de la conexión antes de preparar la operación.");
    }

    internal static (string Json, string Hash) Preserve(
        string previousSnapshot,
        (string Json, string Hash) currentSnapshot)
    {
        var fingerprint = ReadFingerprint(previousSnapshot);
        return fingerprint is null ? currentSnapshot : WithFingerprint(currentSnapshot, fingerprint);
    }

    internal static string? ReadFingerprint(string snapshot)
    {
        if (string.IsNullOrWhiteSpace(snapshot))
            return null;
        try
        {
            using var document = JsonDocument.Parse(snapshot);
            return document.RootElement.ValueKind == JsonValueKind.Object
                && document.RootElement.TryGetProperty(SnapshotProperty, out var property)
                && property.ValueKind == JsonValueKind.String
                ? property.GetString()
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    internal static void ApplyToPayload(Connector connector, AccessRemediationTask task, IDictionary<string, string> payload)
    {
        if (connector.TechnicalConnection.Type == TechnicalConnectionTypes.GenericOdbc)
            payload[PayloadKey] = ReadFingerprint(task.EffectiveOperationSnapshotJson) ?? string.Empty;
    }

    internal static string Fingerprint(string destination)
        => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(destination)));

    internal static bool Matches(string destination, string? authorizedFingerprint)
        => !string.IsNullOrWhiteSpace(destination) && Fingerprint(destination) == authorizedFingerprint;

    private static (string Json, string Hash) WithFingerprint((string Json, string Hash) snapshot, string fingerprint)
    {
        var document = JsonNode.Parse(snapshot.Json)!.AsObject();
        document[SnapshotProperty] = fingerprint;
        var json = document.ToJsonString();
        return (json, Fingerprint(json));
    }
}
