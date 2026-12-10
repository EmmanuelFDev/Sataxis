using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Data.SqlClient;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Services;

/// <summary>Prueba de continuidad del objeto observado, independiente de la dirección configurada.</summary>
internal static class AccountIdentityContinuity
{
    internal const string UnverifiedMessage = "Cambió el origen de identificación y no se pudo confirmar el mismo repositorio y la misma Cuenta. Se conservó la identidad anterior; se requiere revisar explícitamente la vinculación antes de operar.";

    internal static bool RequiresRevalidation(AccountTechnicalConnection relation, string scope) =>
        !string.IsNullOrWhiteSpace(relation.ExternalAccountId)
        && !string.Equals(relation.ExternalScope, scope, StringComparison.Ordinal);

    // La revisión puede cambiar sin mover el objeto. Una coincidencia de nombre no alcanza.
    // La misma clave protege el reclamo de la cola y la última comprobación antes de revocar.
    internal static string? PhysicalObjectKey(AccountTechnicalConnection link, string? provider)
    {
        if (link.ResolutionStatus != AccountTechnicalConnectionResolutionStatuses.Verified
            || string.IsNullOrWhiteSpace(link.ExternalAccountId)) return null;
        var supported = provider switch
        {
            TechnicalConnectionTypes.ActiveDirectoryLdap => link.ExternalAccountIdType == "SID",
            TechnicalConnectionTypes.SqlServer => link.ExternalAccountIdType is "SqlDatabasePrincipal" or "SqlTableKey",
            _ => false
        };
        if (!supported || string.IsNullOrWhiteSpace(link.ResolutionEvidenceJson)) return null;
        var proof = ObjectProofRevision(link.ResolutionEvidenceJson, link.ExternalAccountIdType);
        if (proof is null) return null;
        return Hash(JsonSerializer.Serialize(new { link.TechnicalConnectionId, link.ExternalAccountIdType, link.ExternalAccountId, proof }));
    }

    // Sólo la prueba del objeto; fechas, ejecutor e historial son metadatos de observación.
    internal static string? ObjectProofRevision(string evidence, string? idType)
    {
        var proof = Proof(evidence);
        if (idType == "SID")
            return Guid.TryParse(Value(proof, "objectGuid"), out var guid) && guid != Guid.Empty
                ? guid.ToString("N") : null;
        if (idType == "SapClientUserName") return SapNaturalKey(proof);
        return Value(proof, "repositoryIdentity") is { Length: > 0 } repository
            && Value(proof, "sourceIdentity") is { Length: > 0 } source
                ? JsonSerializer.Serialize(new { repository, source }) : null;
    }

    // Forma canónica que los lectores externos comparan con una prueba obtenida ahora.
    internal static string? VerificationProof(string evidence, string? idType)
    {
        var proof = Proof(evidence);
        if (idType == "SID")
            return Guid.TryParse(Value(proof, "objectGuid"), out var guid) && guid != Guid.Empty
                ? JsonSerializer.Serialize(new { objectGuid = guid.ToString("D") }) : null;
        if (idType == "SapClientUserName") return SapNaturalKey(proof) is null ? null
            : JsonSerializer.Serialize(new { client = Value(proof, "client"), accountName = Value(proof, "accountName") });
        return Value(proof, "repositoryIdentity") is { Length: > 0 } repositoryIdentity
            && Value(proof, "sourceIdentity") is { Length: > 0 } sourceIdentity
                ? JsonSerializer.Serialize(new { repositoryIdentity, sourceIdentity }) : null;
    }

    internal static bool CanRevalidate(AccountTechnicalConnection relation, string externalId, string idType, string evidence)
    {
        if (string.IsNullOrWhiteSpace(externalId) || relation.ExternalAccountIdType != idType
            || !string.Equals(relation.ExternalAccountId, externalId, StringComparison.Ordinal)) return false;
        var previous = Proof(relation.ResolutionEvidenceJson);
        var current = Proof(evidence);
        if (idType == "SapClientUserName")
            // Conserva el nivel de clave natural de SAP; no acredita detección de recreación.
            return relation.ResolutionStatus == AccountTechnicalConnectionResolutionStatuses.NaturalKeyVerified
                && SapNaturalKey(previous) is { } key && key == externalId && key == SapNaturalKey(current);
        if (relation.ResolutionStatus != AccountTechnicalConnectionResolutionStatuses.Verified) return false;
        if (idType == "SID")
            return Guid.TryParse(Value(previous, "objectGuid"), out var oldGuid) && oldGuid != Guid.Empty
                && Guid.TryParse(Value(current, "objectGuid"), out var newGuid) && oldGuid == newGuid;
        return SameNonempty(previous, current, "repositoryIdentity")
            && SameNonempty(previous, current, "sourceIdentity");
    }

    private static string? SapNaturalKey(JsonObject proof)
    {
        var client = Value(proof, "client");
        var name = Value(proof, "accountName");
        return client is { Length: 3 } && client.All(char.IsAsciiDigit)
            && !string.IsNullOrWhiteSpace(name) && name == name.Trim().ToUpperInvariant()
            ? client + ":" + name : null;
    }

    internal static string PreserveEvidence(AccountTechnicalConnection relation, string evidence, string scope)
    {
        var current = Parse(evidence);
        var previous = Parse(relation.ResolutionEvidenceJson);
        var history = previous["maintenanceHistory"]?.DeepClone() as JsonArray ?? new JsonArray();
        if (RequiresRevalidation(relation, scope))
        {
            previous.Remove("maintenanceHistory");
            history.Add(new JsonObject
            {
                ["externalScope"] = relation.ExternalScope, ["externalAccountId"] = relation.ExternalAccountId,
                ["externalAccountIdType"] = relation.ExternalAccountIdType,
                ["observedAccountName"] = relation.ObservedAccountName,
                ["revalidatedAt"] = DateTimeOffset.UtcNow.ToString("O"), ["evidence"] = previous
            });
        }
        if (history.Count > 0) current["maintenanceHistory"] = history;
        return current.ToJsonString();
    }

    internal static async Task<string> ReadSqlProofAsync(SqlConnection connection,
        IReadOnlyDictionary<string, string> configuration, CancellationToken cancellationToken)
    {
        string Read(string key, string fallback = "") => configuration.TryGetValue(key, out var value)
            && !string.IsNullOrWhiteSpace(value) ? value.Trim() : fallback;
        var source = Read("accountSource", "Native");
        // Una consulta personalizada puede leer otra base, un linked server o transformar IDs.
        // La identidad de la conexión no acredita el repositorio efectivo de esa consulta.
        if (source is not ("Native" or "SqlTable")) return "{}";
        await using var command = new SqlCommand("""
            SELECT CONVERT(nvarchar(128), SERVERPROPERTY('ServerName')), DB_NAME(), CONVERT(int, DB_ID()), database_guid,
                (SELECT CONCAT(t.object_id, N':', CONVERT(varchar(33), t.create_date, 126))
                 FROM sys.tables t JOIN sys.schemas s ON s.schema_id = t.schema_id
                 WHERE s.name = @schema AND t.name = @table)
            FROM sys.database_recovery_status WHERE database_id = DB_ID();
            """, connection) { CommandTimeout = 5 };
        command.Parameters.AddWithValue("@schema", Read("accountTableSchema", "dbo"));
        command.Parameters.AddWithValue("@table", Read("accountTable"));
        try
        {
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            if (!await reader.ReadAsync(cancellationToken) || reader.IsDBNull(0) || reader.IsDBNull(3)
                || source == "SqlTable" && reader.IsDBNull(4)) return "{}";
            var repository = JsonSerializer.Serialize(new { Server = reader.GetString(0), Database = reader.GetString(1),
                DatabaseId = reader.GetInt32(2), DatabaseGuid = reader.GetGuid(3) });
            var sourceIdentity = source == "Native" ? source : JsonSerializer.Serialize(new { source,
                Schema = Read("accountTableSchema", "dbo"), Table = Read("accountTable"),
                Id = Read("accountIdColumn", "Id"), Name = Read("accountNameColumn", "UserName"), Object = reader.GetString(4) });
            return JsonSerializer.Serialize(new { repositoryIdentity = Hash(repository), sourceIdentity = Hash(sourceIdentity) });
        }
        catch (SqlException ex) when (ex.Number is 229 or 297 or 300)
        {
            // Sin visibilidad de metadatos se puede leer, pero no acreditar continuidad entre destinos.
            return "{}";
        }
    }

    private static string Hash(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
    private static JsonObject Parse(string json)
    {
        try { return JsonNode.Parse(json) as JsonObject ?? new JsonObject(); }
        catch (JsonException) { return new JsonObject(); }
    }
    private static JsonObject Proof(string json)
    {
        var root = Parse(json);
        return root["continuity"] as JsonObject ?? root;
    }
    private static string? Value(JsonObject proof, string key) => proof[key] is JsonValue value
        && value.TryGetValue<string>(out var text) ? text : null;
    private static bool SameNonempty(JsonObject previous, JsonObject current, string key) =>
        Value(previous, key) is { Length: > 0 } value && value == Value(current, key);
}
