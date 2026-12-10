using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Certification;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Operations;

public sealed partial class TechnicalConnectionConsoleApplicationService
{
    // El llamador mantiene SERIALIZABLE hasta guardar Conexión, Cuentas y auditoría.
    // Los rangos consultados impiden que se agregue trabajo entre validación y commit.
    private async Task<(UseCaseResponse? Blocked, Account[] Accounts)> ValidatePlatformChangeAsync(
        TechnicalConnection connection, long destinationPlatformId, long? applyingTaskId, CancellationToken token)
    {
        var bindings = await _db.AccountTechnicalConnections.IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && !x.Account!.IsDeleted && !x.Connector!.IsDeleted
                && x.TechnicalConnectionId == connection.Id)
            .Select(x => new { x.Id, x.AccountId }).ToArrayAsync(token);
        var accountIds = bindings.Select(x => x.AccountId).Distinct().ToArray();
        var accounts = await _db.Accounts.IgnoreQueryFilters()
            .Where(x => accountIds.Contains(x.Id)).ToArrayAsync(token);
        foreach (var account in accounts)
            await ConsoleUpdateExecution.RequireCurrentVersionAsync(_db.Entry(account), token);

        var incompatible = await _db.AccountTechnicalConnections.IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && accountIds.Contains(x.AccountId)
                && !x.Connector!.IsDeleted && !x.TechnicalConnection!.IsDeleted
                && x.TechnicalConnectionId != connection.Id
                && x.TechnicalConnection.TechnicalPlatformId != destinationPlatformId)
            .Select(x => new { x.Account!.Username, Connection = x.TechnicalConnection!.Name,
                ConnectionCode = x.TechnicalConnection.Code }).Distinct().ToArrayAsync(token);
        if (incompatible.Length > 0)
            return (UseCaseResponse.Conflict("No se puede cambiar la Plataforma: todos los Conectores de una Cuenta deben pertenecer a la misma Plataforma. "
                + string.Join("; ", incompatible.OrderBy(x => x.Username).ThenBy(x => x.Connection)
                    .Select(x => $"Cuenta «{x.Username}»: Conexión «{x.Connection}» ({x.ConnectionCode})")) + "."), []);

        var connectorIds = await _db.Connectors.IgnoreQueryFilters()
            .Where(x => x.TechnicalConnectionId == connection.Id).Select(x => x.Id).ToArrayAsync(token);
        var connectorPublicIds = await _db.Connectors.IgnoreQueryFilters()
            .Where(x => connectorIds.Contains(x.Id)).Select(x => x.PublicId).ToArrayAsync(token);
        var platformPublicIds = await _db.TechnicalPlatforms.IgnoreQueryFilters()
            .Where(x => x.Id == connection.TechnicalPlatformId || x.Id == destinationPlatformId)
            .Select(x => x.PublicId).ToArrayAsync(token);
        var blockers = new List<string>();
        var runs = await _db.ConnectorRuns.IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && x.TechnicalConnectionId == connection.Id
                && x.Status == ConnectorRunStatuses.Running)
            .Select(x => x.RunNumber).ToArrayAsync(token);
        blockers.AddRange(runs.Select(x => $"captura {x}"));
        var reconciliations = await _db.AccessReconciliationRuns.IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && (x.Status == "Pending" || x.Status == "Running")
                && ((x.ConnectorRunId.HasValue && x.ConnectorRun!.TechnicalConnectionId == connection.Id)
                    || (!x.ConnectorRunId.HasValue && (!x.SecurityMatrixId.HasValue
                        || !x.SecurityMatrix!.TechnicalPlatformId.HasValue
                        || x.SecurityMatrix.TechnicalPlatformId == connection.TechnicalPlatformId
                        || x.SecurityMatrix.TechnicalPlatformId == destinationPlatformId))))
            .Select(x => x.RunNumber).ToArrayAsync(token);
        blockers.AddRange(reconciliations.Select(x => $"reconciliación {x}"));

        // Failed y Executed aún pueden requerir reintento/verificación; cerrar o cancelar
        // ese trabajo es una decisión explícita, nunca consecuencia de reclasificar.
        var tasks = await _db.AccessRemediationTasks.IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && x.Status != AccessRemediationStatuses.Verified
                && x.Status != AccessRemediationStatuses.Closed && x.Status != AccessRemediationStatuses.Cancelled
                && x.Status != AccessRemediationStatuses.Rejected
                && ((x.ConnectorId.HasValue && connectorIds.Contains(x.ConnectorId.Value))
                    || (x.AccountId.HasValue && accountIds.Contains(x.AccountId.Value))
                    || (x.AccountTechnicalConnectionId.HasValue
                        && x.AccountTechnicalConnection!.TechnicalConnectionId == connection.Id)))
            .Select(x => x.TaskNumber).ToArrayAsync(token);
        blockers.AddRange(tasks.Select(x => $"tarea {x}"));

        var activeCertifications = await _db.CertificationCampaignRuns.IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && (x.Status == CertificationCampaignRunStatuses.Queued
                || x.Status == CertificationCampaignRunStatuses.Running
                || x.Status == CertificationCampaignRunStatuses.Paused
                || x.Status == CertificationCampaignRunStatuses.PendingVerification))
            .Select(x => new { x.RunNumber, x.ScopeSnapshotJson }).ToArrayAsync(token);
        foreach (var run in activeCertifications)
            if (PlatformScopeCanInclude(run.ScopeSnapshotJson, connection.TechnicalPlatformId, destinationPlatformId,
                connectorPublicIds, platformPublicIds))
                blockers.Add($"certificación {run.RunNumber}");

        await AddPlatformChangeQueueBlockersAsync(connection, destinationPlatformId, accounts,
            connectorIds, connectorPublicIds, platformPublicIds, bindings.Select(x => x.Id).ToArray(), blockers, applyingTaskId, token);
        return blockers.Count == 0 ? (null, accounts)
            : (UseCaseResponse.Conflict("No se puede cambiar la Plataforma mientras exista trabajo pendiente que depende de su contexto: "
                + string.Join("; ", blockers.Distinct()) + ". Finalice, cierre o cancele ese trabajo antes de volver a intentar."), []);
    }

    private async Task AddPlatformChangeQueueBlockersAsync(TechnicalConnection connection, long destinationPlatformId,
        Account[] accounts, long[] connectorIds, Guid[] connectorPublicIds, Guid[] platformPublicIds,
        long[] bindingIds, List<string> blockers, long? applyingTaskId, CancellationToken token)
    {
        // Al aplicar, la propia tarea aprobada ya está en ejecución y no puede bloquear el cambio que autoriza.
        var pending = await _db.ExecutionQueueItems.IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && x.Id != applyingTaskId && (x.Status == ExecutionQueueStatuses.Queued
                || x.Status == ExecutionQueueStatuses.Scheduled || x.Status == ExecutionQueueStatuses.Retry
                || x.Status == ExecutionQueueStatuses.Paused || x.Status == ExecutionQueueStatuses.Running
                || (x.Status == ExecutionQueueStatuses.Failed && x.AccessChangeEntitySnapshot != null
                    && !x.AccessChangeEntitySnapshot.IsDeleted
                    && x.AccessChangeEntitySnapshot.Status != AccessChangeSnapshotStatuses.Applied
                    && x.AccessChangeEntitySnapshot.Status != AccessChangeSnapshotStatuses.Cancelled
                    && x.AccessChangeEntitySnapshot.Status != AccessChangeSnapshotStatuses.Rejected
                    && x.AccessChangeEntitySnapshot.Status != AccessChangeSnapshotStatuses.Reverted)))
            .ToArrayAsync(token);
        if (pending.Length == 0) return;
        var entities = new Dictionary<string, HashSet<long>>(StringComparer.OrdinalIgnoreCase)
        {
            [nameof(TechnicalConnection)] = [connection.Id],
            [nameof(TechnicalPlatform)] = [connection.TechnicalPlatformId, destinationPlatformId],
            [nameof(Connector)] = connectorIds.ToHashSet(),
            [nameof(Account)] = accounts.Select(x => x.Id).ToHashSet(),
            [nameof(AccountTechnicalConnection)] = bindingIds.ToHashSet(),
            [nameof(Person)] = accounts.Where(x => x.PersonId.HasValue).Select(x => x.PersonId!.Value).ToHashSet(),
            [nameof(TechnicalRole)] = (await _db.TechnicalRoles.IgnoreQueryFilters()
                .Where(x => x.ConnectorId.HasValue && connectorIds.Contains(x.ConnectorId.Value)).Select(x => x.Id).ToArrayAsync(token)).ToHashSet(),
            [nameof(TechnicalPermission)] = (await _db.TechnicalPermissions.IgnoreQueryFilters()
                .Where(x => connectorIds.Contains(x.ConnectorId)).Select(x => x.Id).ToArrayAsync(token)).ToHashSet(),
            [nameof(TechnicalAccessResource)] = (await _db.TechnicalAccessResources.IgnoreQueryFilters()
                .Where(x => x.TechnicalConnectionId == connection.Id).Select(x => x.Id).ToArrayAsync(token)).ToHashSet()
        };
        var campaigns = await _db.CertificationCampaigns.IgnoreQueryFilters()
            .Where(x => !x.IsDeleted).Select(x => new { x.Id, x.ScopeJson }).ToArrayAsync(token);
        entities[nameof(CertificationCampaign)] = campaigns
            .Where(x => PlatformScopeCanInclude(x.ScopeJson, connection.TechnicalPlatformId, destinationPlatformId,
                connectorPublicIds, platformPublicIds))
            .Select(x => x.Id).ToHashSet();
        var pendingIds = pending.Select(x => x.Id).ToArray();
        var resources = await _db.ExecutionQueueItemResources.IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && pendingIds.Contains(x.ExecutionQueueItemId))
            .Select(x => new { x.ExecutionQueueItemId, x.ResourceKey }).ToArrayAsync(token);
        bool Matches(string type, long? id) => id.HasValue && entities.TryGetValue(type, out var ids) && ids.Contains(id.Value);
        bool MatchesResource(string key)
        {
            var parts = key.Split(':', StringSplitOptions.TrimEntries);
            if (parts.Length < 2) return false;
            long.TryParse(parts[^1], out var last);
            if (parts[0] == "model-entity" && parts.Length == 3) return Matches(parts[1], last);
            if (parts.Length == 3 && parts[0] == "account-technical-connection")
                return Matches(nameof(Connector), last) || (long.TryParse(parts[1], out var account) && Matches(nameof(Account), account));
            if (parts.Length == 3 && parts[0] == "technical-resource") return Matches(nameof(TechnicalAccessResource), last);
            var type = parts[0].ToLowerInvariant() switch
            {
                "person-access" => nameof(Person), "account" => nameof(Account),
                "accounttechnicalconnection" or "account-technical-connection" => nameof(AccountTechnicalConnection),
                "external-identity" or "technical-connection-resolution" => nameof(TechnicalConnection),
                "connector-resolution" or "certification-connector" => nameof(Connector),
                "certification-campaign" => nameof(CertificationCampaign), _ => ""
            };
            // external-identity incluye la identidad después del ID de Conexión.
            return long.TryParse(parts[1], out var id) && Matches(type, id);
        }
        foreach (var item in pending)
            if (Matches(item.EntityType, item.EntityId)
                || MatchesPendingPopulation(item, entities[nameof(Person)])
                || resources.Any(x => x.ExecutionQueueItemId == item.Id && MatchesResource(x.ResourceKey)))
                blockers.Add($"trabajo {item.PublicId} ({item.OperationType})");
    }

    private static bool MatchesPendingPopulation(ExecutionQueueItem item, HashSet<long> personIds)
    {
        // Estos padres todavía no reservan person-access: lo harán sus trabajos hijos.
        // La población aprobada ya está persistida en el contrato de la propuesta.
        if (!ExecutionQueueTypes.UsesPerPersonReconciliationChildren(item.JobType, item.EntityType)) return false;
        try
        {
            using var document = JsonDocument.Parse(item.PayloadJson);
            if (!document.RootElement.TryGetProperty("personIds", out var people)
                || people.ValueKind != JsonValueKind.Array) return true;
            return people.EnumerateArray().Any(x => x.TryGetInt64(out var id) && personIds.Contains(id));
        }
        catch (JsonException)
        {
            // Una propuesta sin alcance legible no demuestra independencia del contexto.
            return true;
        }
    }

    private static bool PlatformScopeCanInclude(string json, long original, long destination,
        Guid[] connectorIds, Guid[] platformIds)
    {
        // Antes de resolver un alcance multidimensional no hay exclusión demostrable.
        // No interpretar datos ausentes como prueba de que la Conexión queda afuera.
        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            if (root.TryGetProperty("connectorPlatformContexts", out var contexts) && contexts.ValueKind == JsonValueKind.Array)
                return contexts.EnumerateArray().Any(x => x.TryGetProperty("ConnectorId", out var connector)
                    && connector.TryGetGuid(out var id) && connectorIds.Contains(id));
            if (root.TryGetProperty("evidenceTechnicalPlatformIds", out var evidence) && evidence.ValueKind == JsonValueKind.Array)
            {
                var ids = evidence.EnumerateArray().Where(x => x.TryGetInt64(out _)).Select(x => x.GetInt64()).ToArray();
                return ids.Length == 0 || ids.Contains(original) || ids.Contains(destination);
            }
            if (root.TryGetProperty("scopeDefinition", out var definitionJson))
            {
                var definition = CertificationScopeDefinitionParser.Parse(definitionJson.GetRawText());
                var dimensions = definition.TechnicalSelection.Dimensions;
                if (!definition.TechnicalSelection.All && dimensions?.Count > 0
                    && dimensions.All(x => x.Type == CertificationTechnicalDimensionTypes.TechnicalPlatform))
                    return dimensions.Any(x => x.IncludedIds?.Any(id => platformIds.Contains(id)
                        && !(x.ExcludedIds?.Contains(id) ?? false)) == true);
                return true;
            }
            if (root.TryGetProperty("dimensions", out _)) return true;
            if (root.TryGetProperty("technicalPlatformIds", out var publicPlatforms) && publicPlatforms.ValueKind == JsonValueKind.Array)
            {
                var ids = publicPlatforms.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String
                    && Guid.TryParse(x.GetString(), out _)).Select(x => Guid.Parse(x.GetString()!)).ToArray();
                if (ids.Length > 0) return ids.Any(platformIds.Contains);
            }
            var scope = CertificationScope.Parse(json);
            return scope.TechnicalPlatformIds.Count == 0 || scope.TechnicalPlatformIds.Contains(original)
                || scope.TechnicalPlatformIds.Contains(destination);
        }
        catch (Exception error) when (error is JsonException or ArgumentException)
        {
            return true;
        }
    }
}
