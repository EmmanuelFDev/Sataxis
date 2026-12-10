using SATAxis.Infrastructure.Operations.ModelDefinitions;
using System.Data;
using SATAxis.Application.Common;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Auth;
using SATAxis.Application.Batch;
using SATAxis.Application.Operations;
using SATAxis.Application.Positions;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Services;

public sealed partial class PositionLaborRoleModelService : IPositionLaborRoleModelService
{
    private static readonly string[] PendingStatuses =
    [
        ExecutionQueueStatuses.Paused,
        ExecutionQueueStatuses.Scheduled,
        ExecutionQueueStatuses.Queued,
        ExecutionQueueStatuses.Retry,
        ExecutionQueueStatuses.Running,
        ExecutionQueueStatuses.Failed
    ];

    private readonly SataxisDbContext _db;
    private readonly IAuditWriter _audit;
    private readonly IAccessChangeTaskApplicationService _tasks;
    private readonly IAccessImpactPopulationQuery _population;
    private readonly IResourcePermissionEvaluator? _permissions;

    public PositionLaborRoleModelService(
        SataxisDbContext db,
        IAuditWriter audit,
        IAccessChangeTaskApplicationService tasks,
        IAccessImpactPopulationQuery population,
        IFormalOrganizationRelationshipLifecycleService relationships,
        IResourcePermissionEvaluator? permissions = null
    )
    {
        _db = db;
        _audit = audit;
        _tasks = tasks;
        _population = population;
        _permissions = permissions;
        _ = relationships;
    }

    public async Task<PositionLaborRoleModelReadModel?> GetAsync(
        Guid positionId,
        CancellationToken cancellationToken = default
    )
    {
        var position = await _db.Positions.AsNoTracking().IgnoreQueryFilters().Include(x => x.ResponsiblePerson)
            .FirstOrDefaultAsync(x => x.PublicId == positionId && !x.IsDeleted, cancellationToken);
        if (position is null)
        {
            return null;
        }

        var rawRoleRows = await (
                from link in _db.PositionLaborRoles.AsNoTracking().IgnoreQueryFilters()
                join role in _db.LaborRoles.AsNoTracking().IgnoreQueryFilters().Where(role => !role.IsDeleted)
                    on link.LaborRoleId equals role.Id
                where link.PositionId == position.Id
                      && !link.IsDeleted
                      && (link.Status == "Active" || link.Status == "Activo" || link.Status == "")
                orderby link.Id
                select new
                {
                    LinkId = link.Id,
                    LinkPublicId = link.PublicId,
                    RoleId = role.PublicId,
                    role.Code,
                    role.Name,
                    Secondary = role.Criticality,
                    role.Description,
                    role.Status
                })
            .ToListAsync(cancellationToken);
        var relationshipRows = await _db.PositionLaborRoles.AsNoTracking().IgnoreQueryFilters()
            .Where(link => link.PositionId == position.Id && !link.IsDeleted)
            .Select(link => new { link.Id, link.PublicId })
            .ToArrayAsync(cancellationToken);
        var linkIds = relationshipRows.Select(x => x.Id).ToArray();
        var relationshipGovernedOperations = await GovernedOperationSummaryQuery.LatestByEntityAsync(
            _db,
            ModelActionExecutionPolicies.PositionLaborRoleEntityType,
            relationshipRows.ToDictionary(link => link.Id, link => link.PublicId),
            cancellationToken);
        var pendingRows = await ExecutionQueueDependencyQuery.ReadCommitted(_db).BlockingModelOperations().AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted
                        && x.EntityType == ModelActionExecutionPolicies.PositionLaborRoleEntityType
                        && x.EntityId.HasValue
                        && linkIds.Contains(x.EntityId.Value)
                        && x.OperationType == ExecutionOperationTypes.Delete
                        && PendingStatuses.Contains(x.Status))
            .OrderByDescending(x => x.Id)
            .Select(x => new { EntityId = x.EntityId!.Value, x.PublicId })
            .ToListAsync(cancellationToken);
        var pendingByLinkId = pendingRows
            .GroupBy(x => x.EntityId)
            .ToDictionary(x => x.Key, x => x.First().PublicId);
        var roles = rawRoleRows
            .Select(row => new PositionLaborRoleLookupItem(
                row.RoleId,
                row.LinkPublicId,
                row.Code,
                row.Name,
                row.Secondary,
                row.Description,
                row.Status,
                "LaborRole",
                pendingByLinkId.ContainsKey(row.LinkId),
                pendingByLinkId.GetValueOrDefault(row.LinkId),
                relationshipGovernedOperations.GetValueOrDefault(row.LinkId)
                    ?? Array.Empty<GovernedOperationSummaryDto>()))
            .GroupBy(x => x.Id)
            .Select(group => group.First())
            .ToArray();
        var population = await _population.GetForPositionByInternalIdAsync(position.Id, cancellationToken);
        var pendingModelTasks = await ExecutionQueueDependencyQuery.ReadCommitted(_db).BlockingModelOperations().AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted
                        && x.EntityType == ModelActionExecutionPolicies.PositionEntityType
                        && x.EntityId == position.Id
                        && x.JobType == ExecutionQueueTypes.PositionModelApplication
                        && x.OperationType != ExecutionOperationTypes.Delete
                        && PendingStatuses.Contains(x.Status))
            .OrderByDescending(x => x.Id)
            .Select(x => x.PublicId)
            .ToArrayAsync(cancellationToken);
        var positionGovernedOperations = await GovernedOperationSummaryQuery.LatestByEntityAsync(
            _db,
            ModelActionExecutionPolicies.PositionEntityType,
            new Dictionary<long, Guid> { [position.Id] = position.PublicId },
            cancellationToken);
        var pendingOperations = await EntityPendingOperationSummaryQuery.VisibleAsync(
            _db, nameof(Position), new Dictionary<long, Guid> { [position.Id] = position.PublicId }, positionGovernedOperations, cancellationToken);
        var pendingRelationshipChanges = relationshipGovernedOperations.Values
            .SelectMany(operations => operations)
            .Count(operation => operation.IsPending
                                || operation.PresentationState == "Failed");

        return new PositionLaborRoleModelReadModel(
            position.PublicId,
            position.Code,
            position.Name,
            position.Description,
            position.Criticality,
            position.Status,
            position.RowVersion is { Length: > 0 } ? Convert.ToBase64String(position.RowVersion) : string.Empty,
            roles,
            population?.PersonIds.Count ?? 0,
            pendingModelTasks.Length + pendingRelationshipChanges,
            positionGovernedOperations.GetValueOrDefault(position.Id)
                ?? Array.Empty<GovernedOperationSummaryDto>(),
            relationshipGovernedOperations.Values
                .SelectMany(operations => operations)
                .OrderByDescending(operation => operation.RequestedAt)
                .ToArray(),
            position.Id,
            pendingModelTasks.FirstOrDefault() == Guid.Empty ? null : pendingModelTasks.First())
        {
            ResponsiblePersonId = position.ResponsiblePerson?.PublicId,
            ResponsiblePersonName = position.ResponsiblePerson?.FullName,
            PendingOperations = pendingOperations.GetValueOrDefault(position.Id) ?? []
        };
    }

    public async Task<PositionLaborRoleModelReadModel> SaveAsync(
        Guid? positionId,
        SavePositionLaborRoleModelRequest request,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(request);
        var normalized = Normalize(request);
        var savedId = Guid.Empty;
        var submissionKey = LocalModelChangeCatalog.SubmissionKey(_tasks);
        AccessChangeTaskDto? local = null;

        await SataxisEfTransaction.ExecuteAsync(_db, async ct =>
        {
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(_db, ct);
            var currentModel = positionId.HasValue ? await GetAsync(positionId.Value, ct) : null;
            if (positionId.HasValue && currentModel is null)
                throw new InvalidOperationException("No se encontró la posición laboral seleccionada.");
            var creating = currentModel is null || currentModel.Status == "Pending";

            var target = ProposedPositionSnapshot(positionId ?? Guid.Empty, normalized);
            var source = creating ? null : new PositionLaborRoleModelSnapshot(currentModel!.Id, currentModel.Code,
                currentModel.Name, currentModel.Description, currentModel.Criticality, currentModel.Status,
                currentModel.LaborRoles.Select(role => role.Id).ToArray(), currentModel.ResponsiblePersonId);
            var classifiedIntent = creating ? null : DescribePositionUpdate(currentModel!, normalized);
            var policyScopes = PositionPolicyScopes(source, target, classifiedIntent);
            var requiredPermissions = await RequirePositionPermissionsAsync(policyScopes, target, creating, ct);
            await ValidatePositionDefinitionAsync(normalized, currentModel, ct);

            Position position;
            PositionLaborRoleModelSnapshot? beforeSnapshot = null;
            UpdateIntent? intent = null;
            if (positionId.HasValue)
            {
                position = await _db.Positions.IgnoreQueryFilters()
                    .FirstAsync(x => x.PublicId == positionId.Value && !x.IsDeleted, ct);
                await ValidateProposalRegistrationAsync(position.Id, currentModel!, normalized.RowVersion, ct);
                var expectedVersion = UpdateVersion.RequireMatch(normalized.RowVersion, position.RowVersion);
                _db.Entry(position).Property(x => x.RowVersion).OriginalValue = expectedVersion;
                if (!creating)
                {
                    beforeSnapshot = Snapshot(position, currentModel!.LaborRoles.Select(x => x.Id), currentModel.ResponsiblePersonId);
                    intent = classifiedIntent;
                }
                savedId = position.PublicId;
                if (intent is { ChangedProperties.Count: 0 }) return;
            }
            else
            {
                position = new Position
                {
                    Code = normalized.Code,
                    Name = normalized.Name,
                    Description = normalized.Description ?? string.Empty,
                    Criticality = normalized.Criticality ?? "Medium",
                    Status = "Pending",
                    UpdatedAt = DateTimeOffset.UtcNow
                };
                _db.Positions.Add(position);
                await _db.SaveChangesAsync(ct);
                savedId = position.PublicId;
            }

            var afterSnapshot = ProposedPositionSnapshot(position.PublicId, normalized);
            var accessChanged = beforeSnapshot is null
                || !string.Equals(beforeSnapshot.Status, afterSnapshot.Status, StringComparison.OrdinalIgnoreCase)
                || !beforeSnapshot.LaborRoleIds.ToHashSet().SetEquals(afterSnapshot.LaborRoleIds);
            var population = accessChanged
                ? await _population.GetForPositionChangeByInternalIdAsync(position.Id, ct)
                : null;
            if (policyScopes.Count == 0)
                throw new InvalidOperationException("La propuesta de la Posición no contiene cambios aplicables.");
            var reasonRequirements = await OperationReasonPolicyResolver.ResolveAsync(_db, policyScopes, false, ct);
            var reason = OperationReasonRules.NormalizeAndValidate(normalized.Reason, reasonRequirements.EffectiveMode);
            if (submissionKey is Guid key && LocalDescriptiveModelChange.Matches(nameof(Position), intent))
            {
                local = await LocalDescriptiveModelChange.PreparePositionAsync(_db, _tasks, _audit, position,
                    normalized.Code, normalized.Name, normalized.Description, normalized.Criticality ?? "Medium",
                    normalized.ResponsiblePersonId, intent!, reason, key, ct, requiredPermissions);
                return;
            }
            var registration = await _tasks.PrepareEntityAsync(
                new PrepareEntityAccessChangeTaskRequest(
                    ModelActionExecutionPolicies.PositionEntityType,
                    position.Id,
                    ExecutionQueueTypes.PositionModelApplication,
                    policyScopes[0].OperationType,
                    $"Aplicar propuesta de la Posición Laboral '{normalized.Name}'",
                    reason,
                    beforeSnapshot is null ? "{}" : AccessChangeSnapshotJson.Serialize(beforeSnapshot),
                    AccessChangeSnapshotJson.Serialize(afterSnapshot),
                    population?.PersonIds ?? [],
                    Execute: true,
                    DryRun: false,
                    OperationVariant: FormalOrganizationModelProposalVariants.Position,
                    ModelDefinitionJson: JsonSerializer.Serialize(PositionDefinition.From(normalized)),
                    UpdateIntent: intent,
                    BaseRowVersion: creating ? null : normalized.RowVersion,
                    OperationTypes: policyScopes.Select(x => x.OperationType).Distinct().ToArray(),
                    PolicyScopes: policyScopes,
                    RequiredResourcePermissionKeys: requiredPermissions),
                ct);
            var prepared = GovernedCatalogCommand.RequireTask(
                registration, "No se pudo registrar la propuesta de la Posición Laboral; se revirtieron los cambios.");
            if (creating)
            {
                var taskId = await ExecutionQueueDependencyQuery.ReadCommitted(_db).AsNoTracking()
                    .Where(x => x.PublicId == prepared.Id).Select(x => x.Id).SingleAsync(ct);
                await GovernedCommandApplicationCheckpoint.CaptureAsync<Position>(_db, taskId, position.Id, ct);
            }

            await _audit.WriteCapturedChangeAsync(
                creating ? "ProposePositionCreate" : "ProposePositionLaborRoleModel",
                nameof(Position),
                position.PublicId,
                beforeSnapshot,
                afterSnapshot,
                new { Intent = intent },
                justification: reason ?? string.Empty,
                required: reasonRequirements.EffectiveMode == OperationReasonMode.Required,
                cancellationToken: ct,
                module: "Organización formal",
                category: "Modelo de acceso",
                severity: "Information",
                eventType: "PositionLaborRoleModelProposed",
                message: !creating
                    ? "Propuesta registrada; los atributos, el estado y la composición efectivos se conservan hasta su aplicación gobernada."
                    : "Alta registrada como borrador inerte; la Posición será efectiva sólo cuando el Worker aplique la propuesta.");
        }, cancellationToken, IsolationLevel.Serializable);

        if (local is { ApplicationStatus: ModelChangeRequestStatuses.Accepted })
            local = await LocalDescriptiveModelChange.CompleteAsync(_db, _tasks, _audit, local, cancellationToken);
        var result = await GetAsync(savedId, cancellationToken)
            ?? throw new InvalidOperationException("La posición se guardó, pero no pudo recuperarse.");
        return local is null ? result : result with { GovernedTask = local };
    }

    public async Task<IReadOnlyList<long>> ApplyProposedModelByInternalTaskIdAsync(
        long executionQueueItemId,
        CancellationToken cancellationToken = default
    )
    {
        return await SataxisEfTransaction.ExecuteAsync<IReadOnlyList<long>>(_db, async ct =>
        {
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(_db, ct);
            var task = await ExecutionQueueDependencyQuery.ReadCommitted(_db).AsNoTracking().IgnoreQueryFilters()
                .SingleAsync(x => x.Id == executionQueueItemId && !x.IsDeleted, ct);
            if (task.Status != ExecutionQueueStatuses.Running || task.EntityId is not > 0
                || task.EntityType != nameof(Position) || task.JobType != ExecutionQueueTypes.PositionModelApplication
                || task.OperationType is not (ExecutionOperationTypes.Create
                    or ExecutionOperationTypes.UpdateAttributes
                    or ExecutionOperationTypes.Activate
                    or ExecutionOperationTypes.Deactivate
                    or ExecutionOperationTypes.AddLaborRole
                    or ExecutionOperationTypes.RemoveLaborRole))
                throw new InvalidOperationException("Sólo una tarea en ejecución puede aplicar la propuesta de Posición Laboral.");

            using var payload = JsonDocument.Parse(task.PayloadJson);
            if (payload.RootElement.TryGetProperty("operationVariant", out var reconciliationVariant)
                && reconciliationVariant.GetString() == FormalOrganizationModelProposalVariants.PositionReconciliation)
                return await ConfirmPositionReconciliationAsync(task, ct);
            if (!payload.RootElement.TryGetProperty("operationVariant", out var variant)
                || variant.GetString() != FormalOrganizationModelProposalVariants.Position)
                throw new InvalidOperationException("La tarea no contiene una propuesta reconocida de Posición Laboral.");

            var populations = new ModelPopulationReconciliationCheckpointService(_db);
            var command = await populations.ReadCommandAsync(task.Id, nameof(Position), task.EntityId.Value, ct);
            var snapshot = command.Snapshot;
            var update = GovernedModelUpdateIntent.Require<PutPositionLaborRoleModelRequest>(
                task, snapshot, payload.RootElement, "reason");

            var definitionJson = payload.RootElement.GetProperty("modelDefinitionJson").GetString()
                ?? throw new InvalidOperationException("Falta la definición aprobada de la Posición Laboral.");
            var request = GovernedModelDefinitionJson.Read<PositionDefinition>(definitionJson, "La definición aprobada de la Posición Laboral no es válida.").ToRequest(update.Version);
            var normalized = Normalize(request);
            var position = await _db.Positions.IgnoreQueryFilters()
                .SingleOrDefaultAsync(x => x.Id == task.EntityId.Value && !x.IsDeleted, ct)
                ?? throw new InvalidOperationException("La Posición Laboral de la propuesta ya no está disponible.");
            await _db.Entry(position).ReloadAsync(ct);
            var approved = new PositionLaborRoleModelSnapshot(position.PublicId, normalized.Code, normalized.Name,
                normalized.Description ?? string.Empty, normalized.Criticality ?? "Medium", normalized.Status ?? "Active",
                normalized.LaborRoleIds!, normalized.ResponsiblePersonId);
            GovernedModelUpdateIntent.RequireSameJson(AccessChangeSnapshotJson.Serialize(approved), snapshot.AfterJson);
            if (update.Version is not null && normalized.RowVersion != update.Version)
                throw new InvalidOperationException("La definición de Posición no conserva la versión base aprobada.");
            if (snapshot.AppliedAt.HasValue)
                return ModelPopulationReconciliationCheckpointService.RequireAppliedScope(task, snapshot).PersonScopes.Keys.Order().ToArray();
            var original = IsEmptyObject(snapshot.BeforeJson) ? null
                : JsonSerializer.Deserialize<PositionLaborRoleModelSnapshot>(snapshot.BeforeJson);
            var policyScopes = PositionPolicyScopes(original, approved, update.Intent);
            ModelChangeOperations.RequireCoverage(payload.RootElement,
                policyScopes.Select(x => x.OperationType).Distinct().ToArray(), task.OperationType);
            var declared = ModelChangeApprovalRequirements.Read(payload.RootElement);
            var expected = payload.RootElement.TryGetProperty("businessPolicyScopes", out _)
                ? ModelBusinessActionScopes.Resolve(policyScopes, payload.RootElement) : policyScopes;
            if (!declared.Select(x => x.FlowKey).ToHashSet(StringComparer.Ordinal).SetEquals(expected.Select(x => x.Key)))
                throw new InvalidOperationException("Las aprobaciones no cubren todas las operaciones de la Posición y sus Roles Laborales.");
            await ModelChangeApprovalGate.RequireAsync(_db, task.Id, ct);
            var currentRolePublicIds = await ConfiguredRolePublicIdsAsync(position.Id, ct);
            var currentResponsible = position.ResponsiblePersonId is long responsibleId
                ? await _db.Persons.IgnoreQueryFilters().Where(x => x.Id == responsibleId).Select(x => (Guid?)x.PublicId).SingleAsync(ct)
                : null;
            var currentSnapshot = Snapshot(position, currentRolePublicIds, currentResponsible);
            if (!IsEmptyObject(snapshot.BeforeJson))
            {
                UpdateVersion.RequireMatch(update.Version, position.RowVersion);
                ValidateUnchangedModel(snapshot.BeforeJson, currentSnapshot);
            }
            else if (task.OperationType != ExecutionOperationTypes.Create
                     || !string.Equals(position.Status, "Pending", StringComparison.OrdinalIgnoreCase)
                     || currentRolePublicIds.Count != 0)
            {
                throw new DbUpdateConcurrencyException(
                    "El borrador de la Posición cambió antes de aplicar su alta; no se sobrescribió el estado vigente.");
            }
            if (update.Version is null)
            {
                var creation = await GovernedCommandApplicationCheckpoint.ReadAsync(_db, task.Id, nameof(Position), position.Id,
                    ExecutionQueueTypes.PositionModelApplication, snapshot.AfterJson, [ExecutionOperationTypes.Create], ct);
                creation.RequireOperations(policyScopes.Select(x => x.OperationType).Distinct().ToArray());
                creation.RequireVersion(position.RowVersion);
            }

            var duplicate = await _db.Positions.IgnoreQueryFilters().AnyAsync(
                x => !x.IsDeleted && x.Id != position.Id && x.Code == normalized.Code,
                ct);
            if (duplicate)
                throw new InvalidOperationException("Ya existe una posición activa con el mismo código.");
            var validRoles = await _db.LaborRoles.AsNoTracking().IgnoreQueryFilters()
                .Where(x => normalized.LaborRoleIds!.Contains(x.PublicId) && !x.IsDeleted)
                .Select(x => new { x.Id, x.PublicId, x.Status })
                .ToArrayAsync(ct);
            if (validRoles.Length != normalized.LaborRoleIds!.Count
                || validRoles.Any(x => !currentRolePublicIds.Contains(x.PublicId) && x.Status != LaborRoleQueries.OperationalStatus))
                throw new InvalidOperationException("Uno o más Roles Laborales aprobados ya no existen o no están activos.");

            var nextResponsibleId = await ResolveResponsibleAsync(normalized.ResponsiblePersonId, currentResponsible, ct);
            var previousResponsibleId = position.ResponsiblePersonId;
            await populations.ResolveAsync(task, snapshot, ct);
            position.Code = normalized.Code;
            position.Name = normalized.Name;
            position.Description = normalized.Description ?? string.Empty;
            position.Criticality = normalized.Criticality ?? "Medium";
            position.Status = normalized.Status ?? "Active";
            position.ResponsiblePersonId = nextResponsibleId;
            position.UpdatedAt = DateTimeOffset.UtcNow;
            await _db.SaveChangesAsync(ct);
            if (update.Version is null || update.Intent?.ChangedProperties.Contains("laborRoleIds") == true)
                await SyncPositionLaborRolesAsync(position.Id, validRoles.Select(x => x.Id).ToArray(), ct);

            var effectiveSnapshot = Snapshot(position, normalized.LaborRoleIds, normalized.ResponsiblePersonId);
            snapshot.EffectiveSnapshotHash = ExecutionQueueModelRegistration.ComputeCanonicalJsonHash(
                AccessChangeSnapshotJson.Serialize(effectiveSnapshot));
            snapshot.AppliedAt = DateTimeOffset.UtcNow;
            await _db.SaveChangesAsync(ct);
            var appliedReason = OperationReasonContinuation.FromPayload(task.PayloadJson, task.PublicId)
                ?? throw new InvalidOperationException("La tarea de Posición no conserva la procedencia de Motivo.");
            await _audit.WriteOperationReasonAsync(
                task.OperationType == ExecutionOperationTypes.Create ? "ApplyPositionCreate" : "ApplyPositionLaborRoleModel",
                nameof(Position),
                position.PublicId,
                JsonNode.Parse(snapshot.BeforeJson),
                new
                {
                    Profile = effectiveSnapshot,
                    Intent = update.Intent
                },
                appliedReason.Reason, appliedReason.Context, ct,
                module: "Organización formal",
                category: "Modelo de acceso",
                severity: "Information",
                eventType: "PositionLaborRoleModelApplied",
                message: "El Worker aplicó la propuesta aprobada de la Posición Laboral; la reconciliación conserva el alcance fijado por la solicitud.");
            var people = ModelPopulationReconciliationCheckpointService.RequireAppliedScope(task, snapshot).PersonScopes.Keys.Order().ToArray();
            await FormalCatalogNotice.CaptureAsync(_db, position, policyScopes.Select(scope => scope.OperationType), people, ct, task.Id,
                original is not null && previousResponsibleId != nextResponsibleId, previousResponsibleId,
                factTitle: update.Intent?.ChangedProperties.SequenceEqual(["responsiblePersonId"]) == true
                    ? "Responsable de la " + SATAxis.Application.Notifications.NotificationEventTitles.Named("Posición", position.Name) + " cambiado" : null);
            return people;
        }, cancellationToken, IsolationLevel.Serializable);
    }

    private async Task ValidatePositionDefinitionAsync(SavePositionLaborRoleModelRequest definition,
        PositionLaborRoleModelReadModel? current, CancellationToken ct)
    {
        if (await _db.Positions.IgnoreQueryFilters().AnyAsync(x => !x.IsDeleted && x.Code == definition.Code
            && (current == null || x.PublicId != current.Id), ct))
            throw new InvalidOperationException("Ya existe una posición activa con el mismo código.");

        await ResolveResponsibleAsync(definition.ResponsiblePersonId, current?.ResponsiblePersonId, ct);
        var addedRoles = definition.LaborRoleIds!.Except(current?.LaborRoles.Select(x => x.Id) ?? []).ToArray();
        if (await _db.LaborRoles.AsNoTracking().IgnoreQueryFilters().OperationallyEffective()
            .CountAsync(x => addedRoles.Contains(x.PublicId), ct) != addedRoles.Length)
            throw new InvalidOperationException("Uno o más Roles Laborales no existen o no están activos.");
    }

    private async Task ValidateProposalRegistrationAsync(
        long positionId,
        PositionLaborRoleModelReadModel current,
        string? requestedRowVersion,
        CancellationToken cancellationToken
    )
    {
        var pending = await FormalPositionModelPendingQuery.AnyAsync(_db, [positionId], null, cancellationToken);
        if (pending)
            throw new InvalidOperationException("La Posición ya tiene una propuesta, reconciliación o eliminación pendiente. Resolver esa tarea antes de registrar otro cambio.");
        UpdateVersion.RequireMatch(requestedRowVersion, Convert.FromBase64String(current.RowVersion));
    }

    private async Task<IReadOnlyList<Guid>> ConfiguredRolePublicIdsAsync(long positionId, CancellationToken cancellationToken)
    {
        return await (from link in _db.PositionLaborRoles.AsNoTracking().IgnoreQueryFilters()
                      join role in _db.LaborRoles.AsNoTracking().IgnoreQueryFilters().Where(role => !role.IsDeleted)
                          on link.LaborRoleId equals role.Id
                      where link.PositionId == positionId
                            && !link.IsDeleted
                            && (link.Status == "Active" || link.Status == "Activo" || link.Status == "")
                      orderby role.PublicId
                      select role.PublicId)
            .Distinct()
            .ToArrayAsync(cancellationToken);
    }

    private async Task SyncPositionLaborRolesAsync(
        long positionId,
        IReadOnlyCollection<long> desiredRoleIds,
        CancellationToken cancellationToken
    )
    {
        var existing = await _db.PositionLaborRoles.IgnoreQueryFilters()
            .Where(x => x.PositionId == positionId && !x.IsDeleted)
            .OrderBy(x => x.Id)
            .ToArrayAsync(cancellationToken);
        var retained = new Dictionary<long, PositionLaborRole>();
        var removeIds = new List<long>();
        foreach (var group in existing.GroupBy(x => x.LaborRoleId))
        {
            var keep = group.First();
            if (!desiredRoleIds.Contains(group.Key))
            {
                removeIds.AddRange(group.Select(x => x.Id));
                continue;
            }
            retained[group.Key] = keep;
            removeIds.AddRange(group.Skip(1).Select(x => x.Id));
            keep.Status = "Active";
            keep.UpdatedAt = DateTimeOffset.UtcNow;
        }
        _db.PositionLaborRoles.RemoveRange(existing.Where(x => removeIds.Contains(x.Id)));
        foreach (var roleId in desiredRoleIds.Where(id => !retained.ContainsKey(id)))
        {
            _db.PositionLaborRoles.Add(new PositionLaborRole
            {
                PositionId = positionId,
                LaborRoleId = roleId,
                Status = "Active"
            });
        }
        await _db.SaveChangesAsync(cancellationToken);
    }

    private static PositionLaborRoleModelSnapshot Snapshot(
        Position position,
        IEnumerable<Guid> roleIds,
        Guid? responsiblePersonId
    )
    {
        return new PositionLaborRoleModelSnapshot(
            position.PublicId,
            position.Code,
            position.Name,
            position.Description,
            position.Criticality,
            position.Status,
            roleIds.Where(x => x != Guid.Empty).Distinct().Order().ToArray(),
            responsiblePersonId);
    }

    private Task<long?> ResolveResponsibleAsync(Guid? requested, Guid? current, CancellationToken ct)
        => ResolveResponsibleAsync(_db, requested, current, ct);

    internal static async Task<long?> ResolveResponsibleAsync(SataxisDbContext db, Guid? requested, Guid? current, CancellationToken ct)
    {
        if (!requested.HasValue) return null;
        var personId = await db.Persons.AsNoTracking().IgnoreQueryFilters()
            .Where(x => x.PublicId == requested && !x.IsDeleted && !x.CreationPending
                && (requested == current || x.EmploymentStatus == "Active"))
            .Select(x => (long?)x.Id).SingleOrDefaultAsync(ct);
        return personId ?? throw new System.ComponentModel.DataAnnotations.ValidationException(
            "La Identidad seleccionada como responsable de la Posición no está disponible.");
    }

    private static SavePositionLaborRoleModelRequest Normalize(SavePositionLaborRoleModelRequest request)
    {
        var code = (request.Code ?? string.Empty).Trim();
        var name = (request.Name ?? string.Empty).Trim();
        if (code.Length == 0)
            throw new InvalidOperationException("El código de la posición es obligatorio.");
        if (name.Length == 0)
            throw new InvalidOperationException("El nombre de la posición es obligatorio.");
        if (code.Length > 64)
            throw new InvalidOperationException("El código no puede superar 64 caracteres.");
        if (name.Length > 180)
            throw new InvalidOperationException("El nombre no puede superar 180 caracteres.");

        var sourceRoleIds = request.LaborRoleIds ?? Array.Empty<Guid>();
        var roleIds = sourceRoleIds.Where(x => x != Guid.Empty).Distinct().Order().ToArray();
        if (roleIds.Length > 500)
            throw new InvalidOperationException("Una posición no puede recibir más de 500 Roles Laborales en una sola operación.");
        var status = Clean(request.Status, "Active");
        if (status is not ("Active" or "Inactive"))
            throw new InvalidOperationException("El estado de la Posición Laboral debe ser Activa o Inactiva.");
        return request with
        {
            Code = code,
            Name = name,
            Description = (request.Description ?? string.Empty).Trim(),
            Criticality = Clean(request.Criticality, "Medium"),
            Status = status,
            LaborRoleIds = roleIds,
            Reason = string.IsNullOrWhiteSpace(request.Reason) ? null : request.Reason.Trim()
        };
    }

    private static void ValidateUnchangedModel(string beforeJson, PositionLaborRoleModelSnapshot current)
    {
        if (!JsonNode.DeepEquals(JsonNode.Parse(beforeJson), JsonNode.Parse(AccessChangeSnapshotJson.Serialize(current))))
            throw new DbUpdateConcurrencyException(
                "El estado o la composición de la Posición cambió desde la propuesta. Revisar el conflicto antes de aplicar; no se sobrescribió el modelo vigente.");
    }

    private static bool IsEmptyObject(string json)
    {
        using var document = JsonDocument.Parse(string.IsNullOrWhiteSpace(json) ? "{}" : json);
        return document.RootElement.ValueKind == JsonValueKind.Object
               && !document.RootElement.EnumerateObject().Any();
    }

    private static string Clean(string? value, string fallback)
    {
        return string.IsNullOrWhiteSpace(value) ? fallback : value.Trim();
    }

    private static IReadOnlyList<ModelChangePolicyScope> PositionPolicyScopes(
        PositionLaborRoleModelSnapshot? before, PositionLaborRoleModelSnapshot after, UpdateIntent? intent)
    {
        if (before is null) return [new(nameof(Position), ExecutionOperationTypes.Create)];
        var result = ModelChangeOperations.ForUpdate(intent, after.Status, "laborRoleIds")
            .Where(operation => operation != ExecutionOperationTypes.ChangeTechnicalComposition)
            .Select(operation => new ModelChangePolicyScope(nameof(Position), operation)).ToList();
        if (after.LaborRoleIds.Except(before.LaborRoleIds).Any())
            result.Add(new(nameof(Position), ExecutionOperationTypes.AddLaborRole));
        if (before.LaborRoleIds.Except(after.LaborRoleIds).Any())
            result.Add(new(nameof(Position), ExecutionOperationTypes.RemoveLaborRole));
        var primary = ResolveStatusOperation(before.Status, after.Status);
        return result.OrderBy(scope => scope.EntityType == nameof(Position) && scope.OperationType == primary ? 0 : 1).ToArray();
    }

    private async Task<IReadOnlyList<string>?> RequirePositionPermissionsAsync(IEnumerable<ModelChangePolicyScope> scopes,
        PositionLaborRoleModelSnapshot target, bool creating, CancellationToken ct)
    {
        if (_permissions is null) return null;
        var keys = scopes.Select(scope => ResourcePermissionCatalog.Key(scope.EntityType, scope.OperationType))
            .Append(PositionPermissions.Read);
        if (creating && target.LaborRoleIds.Count > 0)
            keys = keys.Append(PositionPermissions.AddLaborRole);
        var required = keys.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
        await _permissions.RequireAsync(required, ct);
        return required;
    }

    private static string ResolveStatusOperation(string previousStatus, string resultingStatus)
    {
        var wasActive = string.Equals(previousStatus, "Active", StringComparison.OrdinalIgnoreCase);
        var willBeActive = string.Equals(resultingStatus, "Active", StringComparison.OrdinalIgnoreCase);
        if (wasActive == willBeActive) return ExecutionOperationTypes.UpdateAttributes;
        return willBeActive ? ExecutionOperationTypes.Activate : ExecutionOperationTypes.Deactivate;
    }
}
