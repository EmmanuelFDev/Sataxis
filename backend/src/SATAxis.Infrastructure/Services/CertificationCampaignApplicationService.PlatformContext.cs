using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Connectors;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Services;

public sealed partial class CertificationCampaignApplicationService
{
    private async Task<CertificationExecutionScope> FreezeConnectorPlatformContextsAsync(
        CertificationExecutionScope scope, CancellationToken token)
    {
        var root = JsonNode.Parse(scope.SnapshotJson)?.AsObject() ?? new JsonObject();
        // Un reintento conserva exactamente el mapa de la ejecución original.
        if (root.ContainsKey("connectorPlatformContexts")) return scope;
        var platforms = scope.EvidenceScope.TechnicalPlatformIds;
        var applications = scope.EvidenceScope.BusinessApplicationIds;
        var connectors = scope.EvidenceConnectorIds;
        var query = _db.Connectors.IgnoreQueryFilters().AsNoTracking()
            .Where(x => !x.IsDeleted
                && (platforms.Count == 0 || platforms.Contains(x.TechnicalConnection.TechnicalPlatformId))
                && (applications.Count == 0 || _db.BusinessApplicationConnectors.IgnoreQueryFilters()
                    .Any(link => !link.IsDeleted && link.ConnectorId == x.Id && applications.Contains(link.BusinessApplicationId))));
        if (connectors is not null) query = query.Where(x => connectors.Contains(x.PublicId));
        var contexts = await query
            .Select(x => new ConnectorPlatformContext(x.PublicId, x.TechnicalConnection.TechnicalPlatform!.PublicId))
            .ToArrayAsync(token);
        root["connectorPlatformContexts"] = JsonSerializer.SerializeToNode(contexts);
        return scope with { SnapshotJson = root.ToJsonString() };
    }

    private async Task RequireUnchangedRetryPlatformsAsync(CertificationCampaignRun run, CancellationToken token)
    {
        var sources = Deserialize<List<CertificationEvidenceSourceResult>>(run.EvidenceSourcesJson) ?? [];
        var connectorIds = sources.Select(x => x.ConnectorId).ToHashSet();
        var current = await _db.Connectors.IgnoreQueryFilters().AsNoTracking().Where(x => connectorIds.Contains(x.PublicId))
            .Select(x => new { x.PublicId, Platform = x.TechnicalConnection.TechnicalPlatform!.PublicId })
            .ToDictionaryAsync(x => x.PublicId, x => x.Platform, token);
        using var scope = JsonDocument.Parse(run.ScopeSnapshotJson);
        if (scope.RootElement.TryGetProperty("connectorPlatformContexts", out var value))
        {
            var contexts = value.Deserialize<ConnectorPlatformContext[]>() ?? [];
            if (contexts.Any(x => connectorIds.Contains(x.ConnectorId)
                && current.TryGetValue(x.ConnectorId, out var platform) && platform != x.TechnicalPlatformId))
                throw PlatformRetryConflict();
        }
        // También valida las fuentes con captura propia, sin derivar su pasado de la Conexión.
        var runIds = sources.Where(x => x.RunId.HasValue).Select(x => x.RunId!.Value).ToArray();
        if (await _db.ConnectorRuns.IgnoreQueryFilters().AsNoTracking()
            .AnyAsync(x => runIds.Contains(x.PublicId)
                && x.TechnicalPlatformId != x.TechnicalConnection!.TechnicalPlatformId, token))
            throw PlatformRetryConflict();
    }

    private static InvalidOperationException PlatformRetryConflict() => new(
        "Una Conexión cambió de Plataforma desde esta certificación. Inicie una nueva evaluación completa; la ejecución anterior y su evidencia se conservarán sin cambios.");

    private sealed record ConnectorPlatformContext(Guid ConnectorId, Guid TechnicalPlatformId);
}
