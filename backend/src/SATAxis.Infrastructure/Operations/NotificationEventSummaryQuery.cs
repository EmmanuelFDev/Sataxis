using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Notifications;
using SATAxis.Application.Operations;
using SATAxis.Domain.Common;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Operations;

/// <summary>Proyecta información breve de fuentes autorizadas; no ejecuta operaciones ni reemplaza su historia.</summary>
internal sealed partial class NotificationEventSummaryQuery(SataxisDbContext db, IReadOnlyCollection<SysRole> roles)
{
    private readonly Dictionary<(string Type, long Id), PublicEntity?> resources = [];
    private readonly Dictionary<long, OrganizationUnitPosition?> positions = [];
    private readonly Dictionary<(Type Type, Guid Id), PublicEntity?> publicResources = [];
    private readonly Dictionary<(string Type, Guid Id), PublicEntity?> namedPublicResources = [];

    internal async Task<IReadOnlyDictionary<Guid, NotificationEventSummaryDto>> ReadAsync(
        IReadOnlyCollection<NotificationOccurrence> occurrences, CancellationToken ct)
    {
        var requestIds = occurrences.Where(x => x.SourceType == ModelChangeApprovalGate.RequestSource)
            .Select(x => x.SourceId).Distinct().ToArray();
        var requests = requestIds.Length == 0 ? new Dictionary<Guid, ModelChangeRequest>()
            : await db.ModelChangeRequests.AsNoTracking().Include(x => x.Snapshot)
                .Where(x => requestIds.Contains(x.PublicId)).ToDictionaryAsync(x => x.PublicId, ct);
        var executionIds = occurrences.Where(x => x.SourceType is "Model" or "Execution").Select(x => x.SourceId).Distinct().ToArray();
        var executions = await ExecutionQueueDependencyQuery.ReadCommitted(db).IgnoreQueryFilters().AsNoTracking()
            .Where(x => executionIds.Contains(x.PublicId)).ToDictionaryAsync(x => x.PublicId, ct);
        var organizationalIds = occurrences.Where(OrganizationalNoticeMetadata.IsOrganizational).Select(source => source.SourceId).Distinct().ToArray();
        var organizationalTasks = await ExecutionQueueDependencyQuery.ReadCommitted(db).IgnoreQueryFilters().AsNoTracking()
            .Where(task => organizationalIds.Contains(task.PublicId)).ToDictionaryAsync(task => task.PublicId, ct);
        var organizationalInternalIds = organizationalTasks.Values.Select(task => task.Id).ToArray();
        var organizationalCheckpoints = await db.AccessChangeEntitySnapshots.AsNoTracking()
            .Where(snapshot => organizationalInternalIds.Contains(snapshot.ExecutionQueueItemId))
            .Select(snapshot => new { snapshot.ExecutionQueueItemId, snapshot.ApplicationCheckpointJson })
            .ToDictionaryAsync(snapshot => snapshot.ExecutionQueueItemId, snapshot => snapshot.ApplicationCheckpointJson, ct);
        var internalIds = executions.Values.Select(x => x.Id).ToArray();
        var snapshots = await db.AccessChangeEntitySnapshots.AsNoTracking().Where(x => internalIds.Contains(x.ExecutionQueueItemId))
            .ToDictionaryAsync(x => x.ExecutionQueueItemId, ct);
        var accessIds = occurrences.Where(x => x.SourceType == "Access").Select(x => x.SourceId).Distinct().ToArray();
        var accesses = await db.AccessRemediationTasks.IgnoreQueryFilters().AsNoTracking().Where(x => accessIds.Contains(x.PublicId))
            .ToDictionaryAsync(x => x.PublicId, ct);
        var flowIds = occurrences.Where(x => x.ApprovalWorkflowId.HasValue).Select(x => x.ApprovalWorkflowId!.Value).Distinct().ToArray();
        var flows = await db.ApprovalWorkflows.AsNoTracking().Where(x => flowIds.Contains(x.PublicId))
            .ToDictionaryAsync(x => x.PublicId, ct);
        var result = new Dictionary<Guid, NotificationEventSummaryDto>();
        foreach (var source in occurrences)
        {
            NotificationEventSummaryDto? summary = null;
            if (CatalogModelNotice.IsCatalog(source) || CatalogControlNotice.IsRequestControl(source) || CatalogRequestAttentionNotice.IsNotice(source))
            {
                summary = CatalogModelNotice.Summary(source);
                if (source.ResourceId is { } resourceId)
                    summary = summary with { PrimaryResource = Link(await PublicResourceAsync(source.ResourceType, resourceId, ct)) };
            }
            else if (OrganizationalNoticeMetadata.IsOrganizational(source))
            {
                organizationalTasks.TryGetValue(source.SourceId, out var task);
                var captured = task is not null && organizationalCheckpoints.TryGetValue(task.Id, out var checkpointJson)
                    ? OrganizationalNoticeMetadata.ReadCheckpoint(checkpointJson) : null;
                summary = OrganizationalSummary(source, task, captured);
            }
            else if (source.SourceType == ModelChangeApprovalGate.RequestSource && requests.TryGetValue(source.SourceId, out var request))
            {
                flows.TryGetValue(source.ApprovalWorkflowId ?? Guid.Empty, out var flow);
                summary = await ModelAsync(source, ModelNoticeInput.FromRequest(request, request.Snapshot), flow, ct);
            }
            else if (executions.TryGetValue(source.SourceId, out var execution))
            {
                snapshots.TryGetValue(execution.Id, out var snapshot);
                flows.TryGetValue(source.ApprovalWorkflowId ?? Guid.Empty, out var flow);
                summary = await ModelAsync(source, ModelNoticeInput.FromJob(execution, snapshot), flow, ct);
            }
            else if (accesses.TryGetValue(source.SourceId, out var access)) summary = await AccessAsync(access, ct);
            else if (source.SourceType == "Connector")
            {
                var connector = await db.Connectors.IgnoreQueryFilters().AsNoTracking().SingleOrDefaultAsync(x => x.PublicId == source.SourceId, ct);
                if (connector is not null)
                {
                    var facts = new List<NotificationEventFactDto>();
                    if (source.EventKey.StartsWith("connectorrun:", StringComparison.Ordinal)) AddFact(facts, "Captura", source.Reference);
                    summary = new("Sincronizar Conector", connector.Name, facts, Link(connector));
                }
            }
            if (summary is not null && (!string.IsNullOrWhiteSpace(summary.Resource)
                || source is { Kind: "ProcessResult", SourceType: "Execution" }
                    && (summary.Operation != "Ejecutar proceso" || summary.Facts.Count > 0)))
                result[source.PublicId] = OrganizationalNoticeMetadata.IsOrganizational(source) ? summary : summary with { Outcome = Outcome(source) };
        }
        return result;
    }

    private async Task<NotificationEventSummaryDto> AccessAsync(AccessRemediationTask task, CancellationToken ct)
    {
        var names = ChangeReferenceNames.Read(task.ChangeReferenceNamesJson);
        var person = await ResourceAsync(nameof(Person), task.PersonId, ct);
        var account = await ResourceAsync(nameof(Account), task.AccountId, ct);
        var right = task.TechnicalRoleId.HasValue ? await ResourceAsync(nameof(TechnicalRole), task.TechnicalRoleId, ct)
            : await ResourceAsync(nameof(TechnicalPermission), task.TechnicalPermissionId, ct);
        var accountName = names.Find<Account>(task.AccountId)?.Name ?? "";
        var rightName = names.Find<TechnicalRole>(task.TechnicalRoleId)?.Name
            ?? names.Find<TechnicalPermission>(task.TechnicalPermissionId)?.Name ?? "";
        var facts = new List<NotificationEventFactDto>();
        AddFact(facts, "Cuenta", accountName);
        AddFact(facts, "Acceso", rightName);
        AddFact(facts, "Destino", string.Join(" · ", new[]
        {
            names.Find<BusinessApplication>(task.BusinessApplicationId)?.Name,
            names.Find<Connector>(task.ConnectorId)?.Name
        }.Where(x => !string.IsNullOrWhiteSpace(x)).Distinct()));
        var resource = names.Find<Person>(task.PersonId)?.Name ?? (accountName.Length > 0 ? accountName : rightName);
        return new(AccessTaskOperationLabels.Access(task.RemediationType), resource.Length > 0 ? resource : task.RecommendedAction,
            facts, Link(person ?? account ?? right));
    }

    internal static NotificationContextDto EnrichContext(NotificationContextDto context, NotificationEventSummaryDto summary)
        => context with
        {
            Operation = string.IsNullOrWhiteSpace(context.Operation) || context.Operation == "Ejecutar proceso"
                ? summary.Operation : context.Operation,
            Resource = summary.Resource, Event = summary
        };

    private async Task<PublicEntity?> ResourceAsync(string type, long? id, CancellationToken ct)
    {
        if (!id.HasValue || id <= 0) return null;
        var key = (type, id.Value);
        if (!resources.TryGetValue(key, out var resource))
        {
            resource = await NotificationResourceState.FindAsync(db, type, id, ct);
            resources[key] = resource;
        }
        return resource;
    }

    private async Task<T?> PublicResourceAsync<T>(JsonElement root, string property, CancellationToken ct) where T : PublicEntity
    {
        if (!Guid.TryParse(Text(root, property), out var id)) return null;
        var key = (typeof(T), id);
        if (!publicResources.TryGetValue(key, out var entity))
        {
            entity = await db.Set<T>().IgnoreQueryFilters().AsNoTracking().SingleOrDefaultAsync(x => x.PublicId == id, ct);
            publicResources[key] = entity;
        }
        return entity as T;
    }

    private async Task<PublicEntity?> PublicResourceAsync(string type, Guid id, CancellationToken ct)
    {
        var key = (type, id);
        if (!namedPublicResources.TryGetValue(key, out var entity))
        {
            entity = await NotificationResourceState.FindPublicAsync(db, type, id, ct);
            namedPublicResources[key] = entity;
        }
        return entity;
    }

    private NotificationResourceLinkDto? Link(PublicEntity? resource)
    {
        if (resource is null || !NotificationResourceState.CanNavigate(db, resource)) return null;
        var target = NotificationResourceLinkQuery.CatalogTarget(resource.GetType().Name);
        return target is not null && NotificationAccessPolicy.CanView(roles, target.Value.Module)
            ? new(target.Value.Kind, resource.PublicId, $"{target.Value.Label}: {Name(resource)}") : null;
    }

    private static string Name(PublicEntity? entity) => entity is null ? "" : ExecutionQueueWaitingResourceReferenceResolver.DisplayName(entity);
    private static string Outcome(NotificationOccurrence source) => source.Kind switch
    {
        "ApprovalPending" => "Pendiente de aprobación",
        "ApprovalResolved" => source.Severity == "Success" ? "Flujo aprobado; ejecución por separado" : "Flujo rechazado",
        "ConnectorFailure" => "Fallo técnico en la operación",
        "ConnectorRecovery" => "Se comprobó la recuperación",
        "AccessExecutionResult" => source.Severity == "Error" ? "Ejecución con error" : "Ejecución registrada; verificación por separado",
        "AccessVerificationResult" => source.Severity switch
        {
            "Error" => "Verificación con error", "Warning" => "Verificación con observaciones", _ => "Verificación registrada"
        },
        "ProcessResult" when SATAxis.Application.Notifications.NotificationEventTitles.IsCancelled(source.Title) => "Cancelado",
        "ProcessResult" => source.Severity switch
        {
            "Success" => "Finalizado correctamente", "Error" => "Finalizado con error",
            "Warning" => "Finalizado con advertencias", _ => "Resultado registrado"
        },
        _ => ""
    };
    private static void AddFact(List<NotificationEventFactDto> facts, string label, string value)
    {
        if (!string.IsNullOrWhiteSpace(value) && facts.All(x => x.Label != label)) facts.Add(new(label, value));
    }
    private static void AddPositiveCount(List<NotificationEventFactDto> facts, string label, int count)
    {
        if (count > 0) AddFact(facts, label, count.ToString(CultureInfo.InvariantCulture));
    }
    private static void AddPositiveCount(List<NotificationEventFactDto> facts, string label, JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.Array)
            AddPositiveCount(facts, label, value.GetArrayLength());
        else if (value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var numeric))
            AddPositiveCount(facts, label, numeric);
        else if (value.ValueKind == JsonValueKind.String
                 && int.TryParse(value.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed))
            AddPositiveCount(facts, label, parsed);
    }
    private static void AddDate(List<NotificationEventFactDto> facts, string label, JsonElement definition, string field)
    {
        var text = Text(definition, field);
        if (DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var value))
            AddDate(facts, label, value);
    }

    private static void AddDate(List<NotificationEventFactDto> facts, string label, DateTimeOffset? value)
    {
        if (value.HasValue) facts.Add(new(label, value.Value.ToString("O", CultureInfo.InvariantCulture), "DateTime"));
    }
    private static string Text(JsonElement root, string property) => ModelChangeReviewProjection.Text(ModelChangeReviewProjection.Property(root, property));
    private static long? Id(JsonElement root, string property) => ModelChangeReviewProjection.Property(root, property) is var value
        && value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out var id) && id > 0 ? id : null;
    private static JsonDocument Parse(string? json)
    {
        try { return JsonDocument.Parse(string.IsNullOrWhiteSpace(json) ? "{}" : json); }
        catch (JsonException) { return JsonDocument.Parse("{}"); }
    }
}
