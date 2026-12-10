using System.Data;
using System.Text.Json;
using SATAxis.Application.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Batch;
using SATAxis.Application.LaborRoles;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Services;

public sealed class LaborRoleModelService : ILaborRoleModelService
{
    private readonly SataxisDbContext _db;
    private readonly ITechnicalAccessCatalogService _catalog;
    private readonly IAuditWriter _audit;
    private readonly IAccessChangeTaskApplicationService _tasks;
    private readonly IAccessImpactPopulationQuery _population;
    private readonly IResourcePermissionEvaluator? _permissions;

    public LaborRoleModelService(
        SataxisDbContext db,
        ITechnicalAccessCatalogService catalog,
        IAuditWriter audit,
        IAccessChangeTaskApplicationService tasks,
        IAccessImpactPopulationQuery population,
        IFormalOrganizationRelationshipLifecycleService relationships,
        IResourcePermissionEvaluator? permissions = null
    )
    {
        _db = db;
        _catalog = catalog;
        _audit = audit;
        _tasks = tasks;
        _population = population;
        _permissions = permissions;
        _ = relationships;
    }

    public async Task<LaborRoleModelReadModel?> GetAsync(
        Guid laborRoleId,
        CancellationToken cancellationToken = default
    )
    {
        var role = await _db.LaborRoles.AsNoTracking().IgnoreQueryFilters()
            .FirstOrDefaultAsync(x => x.PublicId == laborRoleId && !x.IsDeleted, cancellationToken);
        if (role is null)
        {
            return null;
        }

        var technicalRoleRequirements = await _db.LaborRoleTechnicalRoleRequirements.AsNoTracking().IgnoreQueryFilters()
            .Where(x => x.LaborRoleId == role.Id && !x.IsDeleted)
            .Select(x => new { x.Id, x.TechnicalRoleId })
            .ToListAsync(cancellationToken);
        var technicalPermissionRequirements = await _db.LaborRoleTechnicalPermissionRequirements.AsNoTracking().IgnoreQueryFilters()
            .Where(x => x.LaborRoleId == role.Id && !x.IsDeleted)
            .Select(x => new { x.Id, x.TechnicalPermissionId })
            .ToListAsync(cancellationToken);

        var technicalRoleIds = technicalRoleRequirements.Select(x => x.TechnicalRoleId).Distinct().OrderBy(x => x).ToArray();
        var permissionIds = technicalPermissionRequirements.Select(x => x.TechnicalPermissionId).Distinct().OrderBy(x => x).ToArray();

        var technicalRoles = await _catalog.GetTechnicalRolesByInternalIdsAsync(technicalRoleIds, cancellationToken);
        var technicalPermissions = await _catalog.GetTechnicalPermissionsByInternalIdsAsync(permissionIds, cancellationToken);
        var pendingModelTask = await (
                from task in ExecutionQueueDependencyQuery.ReadCommitted(_db).BlockingModelOperations().AsNoTracking().IgnoreQueryFilters()
                join snapshot in _db.AccessChangeEntitySnapshots.AsNoTracking()
                    on task.Id equals snapshot.ExecutionQueueItemId
                where !task.IsDeleted
                      && !snapshot.IsDeleted
                      && task.EntityType == ModelActionExecutionPolicies.LaborRoleEntityType
                      && task.EntityId == role.Id
                      && task.JobType == ExecutionQueueTypes.LaborRoleModelApplication
                      && (task.Status == ExecutionQueueStatuses.Paused
                          || task.Status == ExecutionQueueStatuses.Scheduled
                          || task.Status == ExecutionQueueStatuses.Queued
                          || task.Status == ExecutionQueueStatuses.Retry
                          || task.Status == ExecutionQueueStatuses.Running
                          || task.Status == ExecutionQueueStatuses.Failed)
                orderby task.Id descending
                select new { task.PublicId, task.OperationType, snapshot.BeforeJson, snapshot.AfterJson })
            .FirstOrDefaultAsync(cancellationToken);
        var proposedRoleIds = pendingModelTask is not null
                              && (pendingModelTask.OperationType is ExecutionOperationTypes.Create
                                  or ExecutionOperationTypes.UpdateAttributes
                                  or ExecutionOperationTypes.ChangeTechnicalComposition
                                  or ExecutionOperationTypes.Activate
                                  or ExecutionOperationTypes.Deactivate)
            ? ReadPublicIds(pendingModelTask.AfterJson, "TechnicalRoleIds")
            : Array.Empty<Guid>();
        var proposedPermissionIds = pendingModelTask is not null
                                    && (pendingModelTask.OperationType is ExecutionOperationTypes.Create
                                        or ExecutionOperationTypes.UpdateAttributes
                                        or ExecutionOperationTypes.ChangeTechnicalComposition
                                        or ExecutionOperationTypes.Activate
                                        or ExecutionOperationTypes.Deactivate)
            ? ReadPublicIds(pendingModelTask.AfterJson, "TechnicalPermissionIds")
            : Array.Empty<Guid>();
        if (pendingModelTask is not null && IsEmptySnapshot(pendingModelTask.BeforeJson))
        {
            role.Code = ReadString(pendingModelTask.AfterJson, "Code", role.Code);
            role.Name = ReadString(pendingModelTask.AfterJson, "Name", role.Name);
            role.Description = ReadString(pendingModelTask.AfterJson, "Description", role.Description);
            role.Criticality = ReadString(pendingModelTask.AfterJson, "Criticality", role.Criticality);
            technicalRoles = await _catalog.GetTechnicalRolesByPublicIdsAsync(proposedRoleIds, cancellationToken, includeInactive: true);
            technicalPermissions = await _catalog.GetTechnicalPermissionsByPublicIdsAsync(proposedPermissionIds, cancellationToken, includeInactive: true);
        }
        var pendingRolePublicIds = pendingModelTask is null
            ? Array.Empty<Guid>()
            : technicalRoles.Select(x => x.Id).Except(proposedRoleIds).ToArray();
        var pendingPermissionPublicIds = pendingModelTask is null
            ? Array.Empty<Guid>()
            : technicalPermissions.Select(x => x.Id).Except(proposedPermissionIds).ToArray();
        var deletionTaskId = await ExecutionQueueDependencyQuery.ReadCommitted(_db).BlockingModelOperations().AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted
                        && x.EntityType == ModelActionExecutionPolicies.LaborRoleEntityType
                        && x.EntityId == role.Id
                        && x.OperationType == ExecutionOperationTypes.Delete
                        && (x.Status == ExecutionQueueStatuses.Paused
                            || x.Status == ExecutionQueueStatuses.Scheduled
                            || x.Status == ExecutionQueueStatuses.Queued
                            || x.Status == ExecutionQueueStatuses.Retry
                            || x.Status == ExecutionQueueStatuses.Running
                            || x.Status == ExecutionQueueStatuses.Failed))
            .OrderByDescending(x => x.Id)
            .Select(x => (Guid?)x.PublicId)
            .FirstOrDefaultAsync(cancellationToken);
        var governedOperations = await GovernedOperationSummaryQuery.LatestByEntityAsync(
            _db,
            ModelActionExecutionPolicies.LaborRoleEntityType,
            new Dictionary<long, Guid> { [role.Id] = role.PublicId },
            cancellationToken);
        var pendingOperations = await EntityPendingOperationSummaryQuery.VisibleAsync(
            _db, nameof(LaborRole), new Dictionary<long, Guid> { [role.Id] = role.PublicId }, governedOperations, cancellationToken);
        return ToReadModel(
            role,
            technicalRoles,
            technicalPermissions,
            deletionTaskId,
            pendingModelTask?.PublicId,
            pendingRolePublicIds,
            pendingPermissionPublicIds,
            governedOperations.GetValueOrDefault(role.Id)
                ?? Array.Empty<GovernedOperationSummaryDto>()) with
        { PendingOperations = pendingOperations.GetValueOrDefault(role.Id) ?? [] };
    }

    public async Task<LaborRoleModelReadModel> SaveAsync(
        Guid? laborRoleId,
        SaveLaborRoleModelRequest request,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(request);
        var code = Required(request.Code, "Código", nameof(LaborRole.Code));
        var name = Required(request.Name, "Nombre", nameof(LaborRole.Name));
        var roleIds = NormalizeIds(request.TechnicalRoleIds);
        var permissionIds = NormalizeIds(request.TechnicalPermissionIds);
        LaborRole savedRole = null!;
        var submissionKey = LocalModelChangeCatalog.SubmissionKey(_tasks);
        AccessChangeTaskDto? local = null;
        await SataxisEfTransaction.ExecuteAsync(_db, async ct =>
        {
            // Serializar la comprobación y el registro sin retener lecturas de la cola del Worker.
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(_db, ct);
            var previousModel = laborRoleId.HasValue
                ? await GetAsync(laborRoleId.Value, ct)
                : null;
            var creating = previousModel is null || previousModel.Status == "Pending";
            var proposedStatus = string.IsNullOrWhiteSpace(request.Status) ? "Active" : request.Status.Trim();
            var proposedIsActive = IsActive(proposedStatus);
            IReadOnlyList<string>? requiredPermissions = null;
            if (creating)
                requiredPermissions = await CatalogResourcePermissions.RequireAsync(_permissions, nameof(LaborRole),
                    roleIds.Length > 0 || permissionIds.Length > 0
                        ? [ExecutionOperationTypes.Create, ExecutionOperationTypes.ChangeTechnicalComposition]
                        : [ExecutionOperationTypes.Create], ct);
            var requestedTechnicalRoles = await _catalog.GetTechnicalRolesByPublicIdsAsync(roleIds, ct, includeInactive: true);
            var newRoleIds = roleIds.Except(previousModel?.TechnicalRoles.Select(item => item.Id) ?? []).ToArray();
            var rolesRequiringActiveScope = proposedIsActive && previousModel is not null && IsActive(previousModel.Status)
                ? newRoleIds : proposedIsActive ? roleIds : [];
            var activeRoles = await _catalog.GetTechnicalRolesByPublicIdsAsync(rolesRequiringActiveScope, ct);
            if (requestedTechnicalRoles.Count != roleIds.Length || activeRoles.Count != rolesRequiringActiveScope.Length)
            {
                throw new InvalidOperationException("Uno o más roles técnicos seleccionados ya no están disponibles o no tienen una aplicación y un conector activos y compatibles.");
            }
            var requestedTechnicalPermissions = await _catalog.GetTechnicalPermissionsByPublicIdsAsync(permissionIds, ct, includeInactive: true);
            var newPermissionIds = permissionIds.Except(previousModel?.TechnicalPermissions.Select(item => item.Id) ?? []).ToArray();
            var permissionsRequiringActiveScope = proposedIsActive && previousModel is not null && IsActive(previousModel.Status)
                ? newPermissionIds : proposedIsActive ? permissionIds : [];
            var activePermissions = await _catalog.GetTechnicalPermissionsByPublicIdsAsync(permissionsRequiringActiveScope, ct);
            if (requestedTechnicalPermissions.Count != permissionIds.Length || activePermissions.Count != permissionsRequiringActiveScope.Length)
            {
                throw new InvalidOperationException("Uno o más permisos técnicos seleccionados ya no están disponibles o no tienen una aplicación y un conector activos y compatibles.");
            }

            if (laborRoleId.HasValue)
            {
                savedRole = await _db.LaborRoles.IgnoreQueryFilters()
                    .FirstOrDefaultAsync(x => x.PublicId == laborRoleId.Value && !x.IsDeleted, ct)
                    ?? throw new InvalidOperationException("No se encontró el rol laboral seleccionado.");
                var deletionPending = await ExecutionQueueDependencyQuery.ReadCommitted(_db).BlockingModelOperations().AsNoTracking().IgnoreQueryFilters()
                    .AnyAsync(x => !x.IsDeleted
                                   && x.EntityType == ModelActionExecutionPolicies.LaborRoleEntityType
                                   && x.EntityId == savedRole.Id
                                   && x.OperationType == ExecutionOperationTypes.Delete
                                   && (x.Status == ExecutionQueueStatuses.Paused
                                       || x.Status == ExecutionQueueStatuses.Scheduled
                                       || x.Status == ExecutionQueueStatuses.Queued
                                       || x.Status == ExecutionQueueStatuses.Retry
                                       || x.Status == ExecutionQueueStatuses.Running
                                       || x.Status == ExecutionQueueStatuses.Failed), ct);
                if (deletionPending)
                {
                    throw new InvalidOperationException("El Rol Laboral tiene una eliminación pendiente y no puede modificarse.");
                }
                var modelChangePending = await ExecutionQueueDependencyQuery.ReadCommitted(_db).BlockingModelOperations().AsNoTracking().IgnoreQueryFilters()
                    .AnyAsync(x => !x.IsDeleted
                                   && x.EntityType == ModelActionExecutionPolicies.LaborRoleEntityType
                                   && x.EntityId == savedRole.Id
                                   && x.JobType == ExecutionQueueTypes.LaborRoleModelApplication
                                   && (x.Status == ExecutionQueueStatuses.Paused
                                       || x.Status == ExecutionQueueStatuses.Scheduled
                                       || x.Status == ExecutionQueueStatuses.Queued
                                       || x.Status == ExecutionQueueStatuses.Retry
                                       || x.Status == ExecutionQueueStatuses.Running
                                       || x.Status == ExecutionQueueStatuses.Failed), ct);
                if (modelChangePending)
                {
                    throw new InvalidOperationException("El Rol Laboral tiene un cambio pendiente y no puede modificarse hasta que finalice.");
                }
                var expectedVersion = UpdateVersion.RequireMatch(request.RowVersion, Convert.FromBase64String(previousModel!.RowVersion));
                UpdateVersion.RequireMatch(request.RowVersion, savedRole.RowVersion);
                _db.Entry(savedRole).Property(role => role.RowVersion).OriginalValue = expectedVersion;
            }
            var duplicate = await _db.LaborRoles.IgnoreQueryFilters()
                .AnyAsync(
                    x => !x.IsDeleted
                        && x.Code == code
                        && (!laborRoleId.HasValue || x.PublicId != laborRoleId.Value),
                    ct);
            if (duplicate)
            {
                throw new InvalidOperationException("Ya existe un rol laboral con el mismo código.");
            }

            if (!laborRoleId.HasValue)
            {
                savedRole = new LaborRole
                {
                    Code = code,
                    Name = name,
                    Description = request.Description?.Trim() ?? string.Empty,
                    Criticality = NormalizeLevel(request.Criticality),
                    Status = "Pending",
                    UpdatedAt = DateTimeOffset.UtcNow
                };
                _db.LaborRoles.Add(savedRole);
                await _db.SaveChangesAsync(ct);
            }

            var proposedModel = new LaborRoleModelReadModel(
                savedRole.PublicId,
                code,
                name,
                request.Description?.Trim() ?? string.Empty,
                NormalizeLevel(request.Criticality),
                proposedStatus,
                savedRole.RowVersion is { Length: > 0 } ? Convert.ToBase64String(savedRole.RowVersion) : string.Empty,
                requestedTechnicalRoles,
                requestedTechnicalPermissions,
                false,
                null,
                false,
                null,
                Array.Empty<Guid>(),
                Array.Empty<Guid>(),
                Array.Empty<GovernedOperationSummaryDto>(),
                savedRole.Id);
            var intent = creating ? null : PartialUpdateContract<PutLaborRoleModelRequest>.Describe(
                PutLaborRoleModelRequest.From(previousModel!), PutLaborRoleModelRequest.From(proposedModel),
                new JsonSerializerOptions(JsonSerializerDefaults.Web), request.RequestedProperties);
            IReadOnlyList<string> requestedOperations = creating ? [ExecutionOperationTypes.Create]
                : ModelChangeOperations.ForUpdate(intent, proposedModel.Status,
                    nameof(PutLaborRoleModelRequest.TechnicalRoleIds), nameof(PutLaborRoleModelRequest.TechnicalPermissionIds));
            if (!creating)
                requiredPermissions = await CatalogResourcePermissions.RequireAsync(_permissions, nameof(LaborRole), requestedOperations, ct);
            if (intent is { ChangedProperties.Count: 0 }) return;
            if (submissionKey is Guid key && LocalDescriptiveModelChange.Matches(nameof(LaborRole), intent))
            {
                local = await LocalDescriptiveModelChange.PrepareLaborRoleAsync(_db, _tasks, _audit, savedRole,
                    proposedModel.Code, proposedModel.Name, proposedModel.Description, proposedModel.Criticality,
                    intent!, request.Reason, key, ct, requiredPermissions);
                return;
            }
            var technicalCompositionChanged = previousModel is not null
                && (!previousModel.TechnicalRoles.Select(x => x.Id).ToHashSet().SetEquals(roleIds)
                    || !previousModel.TechnicalPermissions.Select(x => x.Id).ToHashSet().SetEquals(permissionIds));
            if (previousModel is null)
            {
                technicalCompositionChanged = roleIds.Length > 0 || permissionIds.Length > 0;
            }

            var statusChanged = previousModel is not null
                && !string.Equals(previousModel.Status.Trim(), proposedModel.Status.Trim(), StringComparison.OrdinalIgnoreCase);

            var population = technicalCompositionChanged || statusChanged
                ? await _population.GetForLaborRoleByInternalIdAsync(savedRole.Id, ct)
                : null;
            var operationType = creating
                ? ExecutionOperationTypes.Create
                : statusChanged
                    ? ResolveStatusOperation(previousModel!.Status, proposedModel.Status)
                    : technicalCompositionChanged
                        ? ExecutionOperationTypes.ChangeTechnicalComposition
                        : ExecutionOperationTypes.UpdateAttributes;
            var task = await _tasks.PrepareEntityAsync(
                new PrepareEntityAccessChangeTaskRequest(
                    "LaborRole",
                    savedRole.Id,
                    ExecutionQueueTypes.LaborRoleModelApplication,
                    operationType,
                    $"Aplicar modelo de acceso del Rol Laboral '{name}'",
                    request.Reason,
                    AccessChangeSnapshotJson.Serialize(creating ? null : previousModel),
                    AccessChangeSnapshotJson.Serialize(proposedModel),
                    population?.PersonIds ?? Array.Empty<long>(),
                    AddedRoles: requestedTechnicalRoles
                        .Where(x => previousModel is null || previousModel.TechnicalRoles.All(previous => previous.Id != x.Id))
                        .Select(ToChangeItem)
                        .ToArray(),
                    RemovedRoles: previousModel?.TechnicalRoles
                        .Where(x => roleIds.All(id => id != x.Id))
                        .Select(ToChangeItem)
                        .ToArray(),
                    AddedPermissions: requestedTechnicalPermissions
                        .Where(x => previousModel is null || previousModel.TechnicalPermissions.All(previous => previous.Id != x.Id))
                        .Select(ToChangeItem)
                        .ToArray(),
                    RemovedPermissions: previousModel?.TechnicalPermissions
                        .Where(x => permissionIds.All(id => id != x.Id))
                        .Select(ToChangeItem)
                        .ToArray(),
                    Execute: true,
                    DryRun: false,
                    UpdateIntent: intent,
                    BaseRowVersion: creating ? null : request.RowVersion,
                    OperationTypes: creating ? null : requestedOperations, RequiredResourcePermissionKeys: requiredPermissions),
                ct);
            if (task.Status is not (UseCaseHttpStatus.Created or UseCaseHttpStatus.Ok))
            {
                throw new InvalidOperationException("No se pudo generar la tarea gobernada del Rol Laboral.");
            }
            if (creating)
            {
                var taskPublicId = (task.Value as AccessChangeTaskDto)?.Id
                    ?? throw new InvalidOperationException("El alta del Rol Laboral no conserva su tarea gobernada.");
                var taskId = await ExecutionQueueDependencyQuery.ReadCommitted(_db).AsNoTracking()
                    .Where(x => x.PublicId == taskPublicId).Select(x => x.Id).SingleAsync(ct);
                await GovernedCommandApplicationCheckpoint.CaptureAsync<LaborRole>(_db, taskId, savedRole.Id, ct);
            }

            var reasonRequirements = await OperationReasonPolicyResolver.ResolveAsync(_db,
                requestedOperations.Select(operation => new ModelChangePolicyScope(nameof(LaborRole), operation)).ToArray(), false, ct);
            await _audit.WriteCapturedChangeAsync(
                creating ? "RequestLaborRoleCreation" : "RequestLaborRoleModelChange",
                nameof(LaborRole),
                savedRole.PublicId,
                before: previousModel,
                after: proposedModel,
                context: new { Intent = intent },
                justification: request.Reason?.Trim() ?? string.Empty,
                required: reasonRequirements.EffectiveMode == OperationReasonMode.Required,
                cancellationToken: ct,
                module: "Organización formal",
                category: "Modelo de acceso",
                severity: "Information",
                eventType: "LaborRoleModelChangeRequested",
                message: "Se solicitó un cambio único del Rol Laboral y su composición técnica.");
        }, cancellationToken, IsolationLevel.Serializable);

        if (local is { ApplicationStatus: ModelChangeRequestStatuses.Accepted })
            local = await LocalDescriptiveModelChange.CompleteAsync(_db, _tasks, _audit, local, cancellationToken);
        var result = (await GetAsync(savedRole.PublicId, cancellationToken))!;
        return local is null ? result : result with { GovernedTask = local };
    }

    private static LaborRoleModelReadModel ToReadModel(
        LaborRole role,
        IReadOnlyList<TechnicalAccessCatalogItem> technicalRoles,
        IReadOnlyList<TechnicalAccessCatalogItem> technicalPermissions,
        Guid? deletionTaskId,
        Guid? modelChangeTaskId,
        IReadOnlyList<Guid> pendingRoleRemovalIds,
        IReadOnlyList<Guid> pendingPermissionRemovalIds,
        IReadOnlyList<GovernedOperationSummaryDto> governedOperations
    )
    {
        return new(
            role.PublicId,
            role.Code,
            role.Name,
            role.Description,
            role.Criticality,
            role.Status,
            role.RowVersion is { Length: > 0 } ? Convert.ToBase64String(role.RowVersion) : string.Empty,
            technicalRoles,
            technicalPermissions,
            deletionTaskId.HasValue,
            deletionTaskId,
            modelChangeTaskId.HasValue,
            modelChangeTaskId,
            pendingRoleRemovalIds,
            pendingPermissionRemovalIds,
            governedOperations,
            role.Id);
    }

    private static string ResolveStatusOperation(string previousStatus, string resultingStatus)
    {
        var wasActive = IsActive(previousStatus);
        var willBeActive = IsActive(resultingStatus);
        if (wasActive == willBeActive) return ExecutionOperationTypes.ChangeTechnicalComposition;
        return willBeActive ? ExecutionOperationTypes.Activate : ExecutionOperationTypes.Deactivate;
    }

    private static AccessChangeItem ToChangeItem(
        TechnicalAccessCatalogItem item
    )
    {
        return new(item.Id, item.Code, item.Name, item.TechnicalPlatformName ?? item.ApplicationName ?? string.Empty);
    }

    private static Guid[] ReadPublicIds(
        string? json,
        string propertyName
    )
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return Array.Empty<Guid>();
        }
        using var document = JsonDocument.Parse(json);
        if (!TryGetProperty(document.RootElement, propertyName, out var values) || values.ValueKind != JsonValueKind.Array)
        {
            return Array.Empty<Guid>();
        }
        var result = new HashSet<Guid>();
        foreach (var item in values.EnumerateArray())
        {
            if (item.ValueKind == JsonValueKind.String && Guid.TryParse(item.GetString(), out var directId))
            {
                result.Add(directId);
            }
            else if (item.ValueKind == JsonValueKind.Object
                     && TryGetProperty(item, "Id", out var id)
                     && id.ValueKind == JsonValueKind.String
                     && Guid.TryParse(id.GetString(), out var objectId))
            {
                result.Add(objectId);
            }
        }
        return result.ToArray();
    }

    private static string ReadString(
        string? json,
        string propertyName,
        string fallback
    )
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return fallback;
        }
        using var document = JsonDocument.Parse(json);
        return TryGetProperty(document.RootElement, propertyName, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() ?? fallback
            : fallback;
    }

    private static bool IsEmptySnapshot(
        string? json
    )
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return true;
        }
        using var document = JsonDocument.Parse(json);
        return document.RootElement.ValueKind == JsonValueKind.Null
               || document.RootElement.ValueKind == JsonValueKind.Object
               && !document.RootElement.EnumerateObject().Any();
    }

    private static bool TryGetProperty(
        JsonElement element,
        string name,
        out JsonElement value
    )
    {
        if (element.TryGetProperty(name, out value))
        {
            return true;
        }
        var camelName = char.ToLowerInvariant(name[0]) + name[1..];
        return element.TryGetProperty(camelName, out value);
    }

    private static Guid[] NormalizeIds(
        IReadOnlyList<Guid>? ids
    )
    {
        return (ids ?? Array.Empty<Guid>()).Where(id => id != Guid.Empty).Distinct().ToArray();
    }

    private string Required(
        string? value,
        string label,
        string propertyName
    )
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new InvalidOperationException($"{label} es obligatorio.");
        }
        var normalized = value.Trim();
        var property = _db.Model.FindEntityType(typeof(LaborRole))!.FindProperty(propertyName)!;
        var maximumLength = property.GetMaxLength()
            ?? (property.GetTypeMapping() as RelationalTypeMapping)?.Size;
        if (maximumLength is > 0 && normalized.Length > maximumLength.Value)
        {
            throw new InvalidOperationException($"{label} no puede superar los {maximumLength.Value} caracteres.");
        }
        return normalized;
    }

    private static string NormalizeLevel(
        string? value
    )
    {
        return string.IsNullOrWhiteSpace(value) ? "Medium" : value.Trim();
    }

    private static bool IsActive(
        string? status
    )
    {
        return string.IsNullOrWhiteSpace(status)
           || string.Equals(status, "Active", StringComparison.OrdinalIgnoreCase)
           || string.Equals(status, "Activo", StringComparison.OrdinalIgnoreCase);
    }
}
