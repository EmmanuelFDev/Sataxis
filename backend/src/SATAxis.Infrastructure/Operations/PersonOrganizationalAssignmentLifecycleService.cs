using System.Data;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Operations;

public sealed partial class PersonOrganizationalAssignmentLifecycleService
    : IPersonOrganizationalAssignmentLifecycleService
{
    private readonly SataxisDbContext _db;
    private readonly IAuditWriter _audit;
    private readonly IAccessChangeTaskApplicationService _tasks;
    private readonly TimeProvider _clock;
    private readonly ICurrentSysUserService? _currentSysUser;
    private readonly IResourcePermissionEvaluator? _permissions;

    public PersonOrganizationalAssignmentLifecycleService(
        SataxisDbContext db,
        IAuditWriter audit,
        IAccessChangeTaskApplicationService tasks,
        TimeProvider? clock = null,
        ICurrentSysUserService? currentSysUser = null,
        IResourcePermissionEvaluator? permissions = null
    )
    {
        _db = db;
        _audit = audit;
        _tasks = tasks;
        _clock = clock ?? TimeProvider.System;
        _currentSysUser = currentSysUser;
        _permissions = permissions;
    }

    private async Task<IReadOnlyList<string>?> RequireAssignmentChangePermissionsAsync(
        string operation, bool changesExclusions, CancellationToken ct)
    {
        if (_permissions is null || _currentSysUser?.SysUserPublicId is null) return null;
        var actions = changesExclusions ? new[] { operation, "ManageAccessExclusions" } : new[] { operation };
        return await CatalogResourcePermissions.RequireAsync(_permissions, nameof(Person), actions, ct);
    }

    public async Task<UseCaseResponse> CreateAsync(
        CreatePersonOrganizationalAssignmentRequest request,
        CancellationToken cancellationToken = default
    )
    {
        var validation = ValidatePeriod(request.ValidFrom, request.ValidTo);
        if (validation is not null)
        {
            return validation;
        }

        if (_db.PersonDefinitionExecution is null)
            return await PrepareAssignmentCreationAsync(request, cancellationToken);
        return await CreateAppliedAsync(request, null, cancellationToken);
    }

    private async Task<UseCaseResponse> CreateAppliedAsync(CreatePersonOrganizationalAssignmentRequest request,
        IReadOnlyList<AcceptedLogicalAccountDecision>? accountDecisions, CancellationToken cancellationToken)
    {
        return await SataxisEfTransaction.ExecuteAsync(_db, async _ =>
        {
        var personId = await _db.Persons.AsNoTracking().IgnoreQueryFilters()
            .Where(x => x.PublicId == request.PersonId && !x.IsDeleted && !x.CreationPending)
            .Select(x => (long?)x.Id)
            .FirstOrDefaultAsync(cancellationToken);
        var organizationUnitPositionId = await _db.OrganizationUnitPositions.AsNoTracking().IgnoreQueryFilters()
            .Where(x => x.PublicId == request.OrganizationUnitPositionId && !x.IsDeleted)
            .Select(x => (long?)x.Id)
            .FirstOrDefaultAsync(cancellationToken);
        if (!personId.HasValue || !organizationUnitPositionId.HasValue)
        {
            return UseCaseResponse.BadRequest("La Identidad o la combinación de unidad y posición no existe o no está disponible.");
        }

        if (_db.PersonDefinitionExecution is { } authority && authority.PersonId != personId.Value)
            throw new InvalidOperationException("La asignación no pertenece al guardado completo de Identidad.");
        var parentValidation = await ValidateParentsAsync(
            personId.Value,
            organizationUnitPositionId.Value,
            cancellationToken);
        if (parentValidation is not null)
        {
            return parentValidation;
        }

        await PersonFunctionPolicyPersistence.AcquirePersonAsync(_db, personId.Value, cancellationToken);
        if (await HasBlockingOverlapAsync(
                personId.Value,
                organizationUnitPositionId.Value,
                request.IsPrimary,
                request.ValidFrom,
                request.ValidTo,
                excludedId: null,
                cancellationToken))
        {
            return UseCaseResponse.Conflict(
                "La asignación se superpone con otra asignación de la misma combinación o con otra asignación principal.");
        }

        var assignment = new PersonOrganizationalAssignment
        {
            PersonId = personId.Value,
            OrganizationUnitPositionId = organizationUnitPositionId.Value,
            IsPrimary = request.IsPrimary,
            ValidFrom = request.ValidFrom,
            ValidTo = request.ValidTo,
            AssignmentSource = "Manual"
        };

        _db.PersonOrganizationalAssignments.Add(assignment);
        await _db.SaveChangesAsync(cancellationToken);
        if (request.Exclusions is { } exclusions)
            await PersonAccessExclusionService.ApplyInitialAsync(_db, await ExclusionContext.FormalAsync(_db,
                assignment.PersonId, assignment.OrganizationUnitPositionId, assignment.ValidFrom, assignment.Id, cancellationToken),
                exclusions, cancellationToken, _audit);
        ExecutionQueueItem? reconciliation = null;
        var now = _clock.GetUtcNow();
        if (_db.PersonDefinitionExecution is not { Applying: false }
            && (!assignment.ValidTo.HasValue || assignment.ValidTo > now))
        {
            if (_db.PersonDefinitionExecution is { } definition && definition.PersonId != assignment.PersonId)
                throw new InvalidOperationException("La asignación no pertenece al guardado completo de Identidad.");
            var scope = _db.PersonDefinitionExecution?.AccessScope
                ?? await new SATAxis.Infrastructure.Services.PolicyAccessReconciliationScopeService(_db)
                    .ForOrganizationalAssignmentAsync(assignment.PersonId, assignment.Id, cancellationToken);
            var reason = string.IsNullOrWhiteSpace(request.OperationReason) ? "Alta de asignación organizativa." : request.OperationReason;
            reconciliation = await PersonDefinitionContinuation.EnqueueAsync(_db, nameof(PersonOrganizationalAssignment),
                assignment.Id, assignment.PersonId, assignment.ValidFrom, scope with { ReconcileAccountSelection = true }, reason,
                _db.PersonDefinitionExecution?.TaskId, cancellationToken, accountDecisions: accountDecisions);
            await _db.SaveChangesAsync(cancellationToken);
        }
        await WriteAuditAsync("Create", assignment, null, Snapshot(assignment), "Se creó la asignación organizativa.", cancellationToken);
        return UseCaseResponse.Created(new
        {
            saved = true,
            id = assignment.PublicId,
            queued = reconciliation is not null,
            executionQueueItemId = reconciliation?.PublicId
        });
        }, cancellationToken, IsolationLevel.Serializable);
    }

    public async Task<UseCaseResponse> CloseAsync(
        Guid id,
        ClosePersonOrganizationalAssignmentRequest request,
        CancellationToken cancellationToken = default
    )
    {
        var reasonValidation = ValidateReason(request.Reason);
        if (reasonValidation is not null) return reasonValidation;
        var (reason, reasonError) = await ResolveSubmittedReasonAsync(request.Reason,
            new(nameof(PersonOrganizationalAssignment), ExecutionOperationTypes.Delete), cancellationToken);
        if (reasonError is not null) return reasonError;
        var mode = await _tasks.ResolveActionExecutionModeAsync(
            ModelActionExecutionPolicies.PersonOrganizationalAssignmentEntityType,
            ExecutionOperationTypes.Delete,
            cancellationToken);
        return string.Equals(mode, ActionExecutionModes.Immediate, StringComparison.OrdinalIgnoreCase)
            ? await ApplyCloseAsync(id, null, request.EffectiveAt, null, reason, cancellationToken)
            : await PrepareGovernedCloseAsync(id, request.EffectiveAt, reason, cancellationToken);
    }

    public Task<UseCaseResponse> ApplyCloseByInternalIdAsync(
        long internalId,
        DateTimeOffset effectiveAt,
        long executionQueueItemId,
        CancellationToken cancellationToken = default
    )
    {
        if (internalId <= 0 || executionQueueItemId <= 0)
        {
            return Task.FromResult(UseCaseResponse.BadRequest("La tarea gobernada no identifica la asignación organizativa que debe finalizar."));
        }
        return ApplyCloseAsync(null, internalId, effectiveAt, executionQueueItemId, null, cancellationToken);
    }

    private async Task<UseCaseResponse> PrepareGovernedCloseAsync(
        Guid id,
        DateTimeOffset effectiveAt,
        string reason,
        CancellationToken cancellationToken
    )
    {
        return await SataxisEfTransaction.ExecuteAsync(_db, async ct =>
        {
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(_db, ct);
            var assignment = await _db.PersonOrganizationalAssignments.IgnoreQueryFilters()
                .FirstOrDefaultAsync(x => x.PublicId == id && !x.IsDeleted, ct);
            if (assignment is null)
            {
                return UseCaseResponse.NotFound("No se encontró la asignación organizativa.");
            }
            await PersonFunctionPolicyPersistence.AcquirePersonAsync(_db, assignment.PersonId, ct);
            await _db.Entry(assignment).ReloadAsync(ct);
            var validation = await ValidateCloseAsync(assignment, effectiveAt, ct);
            if (validation is not null)
            {
                return validation;
            }
            if (await HasPendingDeletionAsync(assignment.Id, ct))
            {
                return UseCaseResponse.Conflict("La asignación organizativa ya tiene una baja pendiente.");
            }
            if (await HasPendingOrganizationalCommandAsync(assignment.Id, null, ct))
                return UseCaseResponse.Conflict("La asignación tiene una operación pendiente que debe resolverse primero.");
            var movementPlan = await ReadClosureMovementPlanAsync(assignment, ct);

            var before = Snapshot(assignment);
            var after = new
            {
                assignment.Id,
                assignment.PublicId,
                assignment.PersonId,
                assignment.OrganizationUnitPositionId,
                assignment.IsPrimary,
                assignment.ValidFrom,
                ValidTo = effectiveAt,
                assignment.AssignmentSource,
                assignment.SourceMatrixVersionId,
                ClosureReason = PersonOrganizationalAssignmentClosureReasons.ManualClosure,
                assignment.ContinuationOfAssignmentId,
                assignment.IsDeleted,
                assignment.CreatedAt,
                UpdatedAt = _clock.GetUtcNow(),
                assignment.RowVersion
            };
            return await _tasks.PrepareEntityAsync(
                new PrepareEntityAccessChangeTaskRequest(
                    ModelActionExecutionPolicies.PersonOrganizationalAssignmentEntityType,
                    assignment.Id,
                    ExecutionQueueTypes.FormalOrganizationLifecycle,
                    ExecutionOperationTypes.Delete,
                    "Finalizar asignación organizativa",
                    reason,
                    JsonSerializer.Serialize(before),
                    JsonSerializer.Serialize(after),
                    new[] { assignment.PersonId },
                    Execute: true,
                    DryRun: false,
                    ModelDefinitionJson: movementPlan is null ? null : JsonSerializer.Serialize(movementPlan),
                    BaseRowVersion: Convert.ToBase64String(assignment.RowVersion)),
                ct);
        }, cancellationToken, IsolationLevel.Serializable);
    }

    private async Task<UseCaseResponse> ApplyCloseAsync(
        Guid? publicId,
        long? internalId,
        DateTimeOffset effectiveAt,
        long? executionQueueItemId,
        string? reason,
        CancellationToken cancellationToken
    )
    {
        return await SataxisEfTransaction.ExecuteAsync(_db, async ct =>
        {
        // Igual que traslado y retorno: reservar el modelo antes de bloquear la
        // Persona o leer movimientos bajo Serializable. No invertir ese orden.
        await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(_db, ct);
        AccessChangeEntitySnapshot? checkpoint = null;
        if (executionQueueItemId.HasValue)
        {
            checkpoint = await GovernedLifecycleCheckpoint.ReadAsync(_db, executionQueueItemId.Value,
                nameof(PersonOrganizationalAssignment), internalId!.Value,
                ExecutionQueueTypes.FormalOrganizationLifecycle, null, ct);
            var before = JsonNode.Parse(checkpoint.BeforeJson)!.AsObject();
            var after = JsonNode.Parse(checkpoint.AfterJson)!.AsObject();
            if (after["ValidTo"]?.GetValue<DateTimeOffset>() != effectiveAt)
                throw new InvalidOperationException("La fecha de cierre no coincide con la propuesta aprobada.");
            before["ValidTo"] = JsonValue.Create(effectiveAt);
            before["ClosureReason"] = PersonOrganizationalAssignmentClosureReasons.ManualClosure;
            before["UpdatedAt"] = after["UpdatedAt"]?.DeepClone();
            GovernedModelUpdateIntent.RequireSameJson(checkpoint.AfterJson, before.ToJsonString());
            if (checkpoint.AppliedAt.HasValue)
                return UseCaseResponse.Ok(new { closed = false, executionQueueItemId, reason = "already-applied" });
            reason = await ReadGovernedReasonAsync(executionQueueItemId.Value, ct);
        }
        var assignment = publicId.HasValue
            ? await _db.PersonOrganizationalAssignments.IgnoreQueryFilters()
                .FirstOrDefaultAsync(x => x.PublicId == publicId.Value && !x.IsDeleted, ct)
            : await _db.PersonOrganizationalAssignments.IgnoreQueryFilters()
                .FirstOrDefaultAsync(x => x.Id == internalId!.Value && !x.IsDeleted, ct);
        if (assignment is null)
        {
            return UseCaseResponse.NotFound("No se encontró la asignación organizativa.");
        }
        await PersonFunctionPolicyPersistence.AcquirePersonAsync(_db, assignment.PersonId, ct);
        await _db.Entry(assignment).ReloadAsync(ct);
        await RequireOriginalAssignmentAsync(checkpoint, assignment, ct);
        var validation = await ValidateCloseAsync(assignment, effectiveAt, ct);
        if (validation is not null)
        {
            return validation;
        }

        if (await HasPendingOrganizationalCommandAsync(assignment.Id, executionQueueItemId, ct))
            return UseCaseResponse.Conflict("La asignación tiene una operación pendiente que debe resolverse primero.");
        var movementPlan = await ReadClosureMovementPlanAsync(assignment, ct);
        if (executionQueueItemId.HasValue)
        {
            var approvedPlan = await ReadPersistedClosureMovementPlanAsync(executionQueueItemId.Value, ct);
            if (approvedPlan != movementPlan)
                return UseCaseResponse.Conflict("El retorno cambió después de solicitar la finalización. Revise y solicite nuevamente el cambio.");
        }
        if (movementPlan is not null)
            await CancelReturnForClosureAsync(assignment, movementPlan, reason!, ct);

        var oldValues = Snapshot(assignment);
        assignment.ValidTo = effectiveAt;
        assignment.ClosureReason = PersonOrganizationalAssignmentClosureReasons.ManualClosure;
        assignment.UpdatedAt = _clock.GetUtcNow();
        await _db.SaveChangesAsync(ct);
        var reconciliation = await EnqueueAccessReconciliationAsync(
            assignment.PersonId,
            assignment.Id,
            effectiveAt,
            ExecutionOperationTypes.RemoveRelation,
            reason!,
            ct,
            parentQueueId: executionQueueItemId);
        PreserveClosureMovementPlan(reconciliation, movementPlan);
        await OrganizationalNoticeService.CaptureAsync(_db, reconciliation, "Close", assignment.Id,
            effectiveAt, ct, authorizingTaskId: executionQueueItemId, movementId: movementPlan?.MovementId, now: _clock.GetUtcNow(),
            description: movementPlan is null ? null : "La finalización cancela el retorno previsto.");
        await _db.SaveChangesAsync(ct);
        if (checkpoint is null)
        {
            // El cierre inmediato también necesita evidencia durable para cancelar su programación.
            _db.AccessChangeEntitySnapshots.Add(new AccessChangeEntitySnapshot
            {
                ExecutionQueueItemId = reconciliation.Id, EntityType = nameof(PersonOrganizationalAssignment),
                EntityId = assignment.Id, BeforeJson = JsonSerializer.Serialize(oldValues),
                AfterJson = JsonSerializer.Serialize(Snapshot(assignment)), AppliedAt = _clock.GetUtcNow(),
                Status = AccessChangeSnapshotStatuses.Applied
            });
            await _db.SaveChangesAsync(ct);
        }
        await WriteAuditAsync(
            "Close",
            assignment,
            oldValues,
            new { snapshot = Snapshot(assignment), executionQueueItemId, reason },
            "Se cerró anticipadamente la asignación organizativa.",
            ct);
        await GovernedLifecycleCheckpoint.MarkAppliedAsync(_db, checkpoint, ct);
        return UseCaseResponse.Ok(new
        {
            closed = true,
            id = assignment.PublicId,
            queued = true,
            executionQueueItemId,
            reconciliationExecutionQueueItemId = reconciliation.PublicId
        });
        }, cancellationToken, IsolationLevel.Serializable);
    }

    public async Task<UseCaseResponse> MakePrimaryAsync(
        Guid id,
        MakePrimaryPersonOrganizationalAssignmentRequest request,
        CancellationToken cancellationToken = default
    )
    {
        var reasonValidation = ValidateReason(request.Reason);
        if (reasonValidation is not null) return reasonValidation;
        var (reason, reasonError) = await ResolveSubmittedReasonAsync(request.Reason,
            new(nameof(Person), ExecutionOperationTypes.UpdatePrimaryOrganizationalPosition), cancellationToken);
        if (reasonError is not null) return reasonError;
        if (_db.PersonDefinitionExecution is null)
            return await PreparePrimaryChangeAsync(id, request, cancellationToken);
        return await SataxisEfTransaction.ExecuteAsync(_db, async _ =>
        {
        var target = await _db.PersonOrganizationalAssignments
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(x => x.PublicId == id && !x.IsDeleted, cancellationToken);
        if (target is null)
        {
            return UseCaseResponse.NotFound("No se encontró la asignación organizativa.");
        }
        if (_db.PersonDefinitionExecution is { } authority && authority.PersonId != target.PersonId)
            throw new InvalidOperationException("El cambio de principal no pertenece al guardado completo de la Identidad.");
        await PersonFunctionPolicyPersistence.AcquirePersonAsync(_db, target.PersonId, cancellationToken);
        if (await HasOpenMovementAsync(target.PersonId, cancellationToken))
            return UseCaseResponse.Conflict("Resuelva el movimiento primario antes de cambiar la Posición principal.");
        if (await HasPendingDeletionAsync(target.Id, cancellationToken))
        {
            return UseCaseResponse.Conflict("La asignación organizativa tiene una baja pendiente y no puede convertirse en principal.");
        }
        if (request.EffectiveAt <= target.ValidFrom
            || target.ValidTo.HasValue && request.EffectiveAt >= target.ValidTo.Value)
        {
            return UseCaseResponse.BadRequest(
                new PrimaryChangeOutsideAssignmentPeriodError(
                    "PRIMARY_CHANGE_OUTSIDE_ASSIGNMENT_PERIOD",
                    "effectiveAt",
                    "La fecha elegida está fuera del período de la asignación.",
                    request.EffectiveAt,
                    target.ValidFrom,
                    target.ValidTo,
                    "exclusive"));
        }
        if (target.IsPrimary)
        {
            return UseCaseResponse.Ok(new { changed = false, id = target.PublicId });
        }

        var currentPrimaries = await _db.PersonOrganizationalAssignments
            .IgnoreQueryFilters()
            .Where(x => !x.IsDeleted
                        && x.Id != target.Id
                        && x.PersonId == target.PersonId
                        && x.IsPrimary
                        && x.ValidFrom <= request.EffectiveAt
                        && (!x.ValidTo.HasValue || x.ValidTo > request.EffectiveAt))
            .ToListAsync(cancellationToken);
        if (currentPrimaries.Count > 1)
        {
            return UseCaseResponse.Conflict(
                "La identidad ya tiene más de una asignación principal efectiva; debe corregirse esa inconsistencia antes del cambio.");
        }

        var currentPrimary = currentPrimaries.SingleOrDefault();
        if (currentPrimary is not null && request.EffectiveAt <= currentPrimary.ValidFrom)
        {
            return UseCaseResponse.BadRequest(
                "El cambio coincide con ValidFrom de la asignación principal actual; corrija o cancele primero esa fila sin crear un período vacío.");
        }

        var targetPreviousValidTo = target.ValidTo;
        var targetUpperBound = targetPreviousValidTo ?? DateTimeOffset.MaxValue;
        var currentPrimaryId = currentPrimary?.Id;
        var overlapsAnotherPrimary = await _db.PersonOrganizationalAssignments
            .AsNoTracking()
            .IgnoreQueryFilters()
            .AnyAsync(x => !x.IsDeleted
                           && x.PersonId == target.PersonId
                           && x.IsPrimary
                           && x.Id != target.Id
                           && (!currentPrimaryId.HasValue || x.Id != currentPrimaryId.Value)
                           && x.ValidFrom < targetUpperBound
                           && (!x.ValidTo.HasValue || x.ValidTo > request.EffectiveAt),
                cancellationToken);
        if (overlapsAnotherPrimary)
        {
            return UseCaseResponse.Conflict(
                "El nuevo período principal se superpone con otra asignación principal programada.");
        }

        var hasAffectedAdditionalLaborRoles = await _db.PersonAdditionalLaborRoleAssignments
            .AsNoTracking()
            .IgnoreQueryFilters()
            .AnyAsync(x => !x.IsDeleted
                           && x.PersonOrganizationalAssignmentId.HasValue
                           && (x.PersonOrganizationalAssignmentId.Value == target.Id
                               || currentPrimaryId.HasValue
                               && x.PersonOrganizationalAssignmentId.Value == currentPrimaryId.Value)
                           && (!x.ValidTo.HasValue || x.ValidTo > request.EffectiveAt),
                cancellationToken);
        if (hasAffectedAdditionalLaborRoles)
        {
            return UseCaseResponse.Conflict(
                "El cambio afectaría PersonAdditionalLaborRoleAssignment vigentes o futuras; primero deben cerrarse o moverse mediante su propio proceso.");
        }

        var now = _clock.GetUtcNow();
        var oldTargetValues = Snapshot(target);
        var oldCurrentPrimaryValues = currentPrimary is null ? null : Snapshot(currentPrimary);

        target.ValidTo = request.EffectiveAt;
        target.ClosureReason = PersonOrganizationalAssignmentClosureReasons.PrimaryChange;
        target.UpdatedAt = now;

        DateTimeOffset? currentPrimaryPreviousValidTo = null;
        if (currentPrimary is not null)
        {
            currentPrimaryPreviousValidTo = currentPrimary.ValidTo;
            currentPrimary.ValidTo = request.EffectiveAt;
            currentPrimary.ClosureReason = PersonOrganizationalAssignmentClosureReasons.PrimaryChange;
            currentPrimary.UpdatedAt = now;
        }

        await _db.SaveChangesAsync(cancellationToken);

        var targetContinuation = CreateContinuation(target, request.EffectiveAt, isPrimary: true);
        targetContinuation.ValidTo = targetPreviousValidTo;
        _db.PersonOrganizationalAssignments.Add(targetContinuation);

        PersonOrganizationalAssignment? previousPrimaryContinuation = null;
        if (currentPrimary is not null)
        {
            previousPrimaryContinuation = CreateContinuation(currentPrimary, request.EffectiveAt, isPrimary: false);
            previousPrimaryContinuation.ValidTo = currentPrimaryPreviousValidTo;
            _db.PersonOrganizationalAssignments.Add(previousPrimaryContinuation);
        }

        await _db.SaveChangesAsync(cancellationToken);
        var reconciliation = _db.PersonDefinitionExecution is { Applying: false } ? null : await EnqueueAccessReconciliationAsync(
            target.PersonId,
            targetContinuation.Id,
            request.EffectiveAt,
            ExecutionOperationTypes.UpdateAttributes,
            reason,
            cancellationToken);
        if (reconciliation is not null) reconciliation.ParentExecutionQueueItemId = _db.PersonDefinitionExecution?.TaskId;
        if (reconciliation is not null)
            await OrganizationalNoticeService.CaptureAsync(_db, reconciliation, "Primary", targetContinuation.Id,
                request.EffectiveAt, cancellationToken, currentPrimary?.Id,
                _db.PersonDefinitionExecution?.TaskId, now: _clock.GetUtcNow());
        await _db.SaveChangesAsync(cancellationToken);
        await WriteAuditAsync(
            "ChangePrimary",
            target,
            oldTargetValues,
            new { closed = Snapshot(target), created = Snapshot(targetContinuation), reason },
            "Se convirtió la asignación organizativa en principal sin reescribir el período anterior.",
            cancellationToken);
        if (currentPrimary is not null && previousPrimaryContinuation is not null)
        {
            await WriteAuditAsync(
                "ChangePrimary",
                currentPrimary,
                oldCurrentPrimaryValues,
                new { closed = Snapshot(currentPrimary), created = Snapshot(previousPrimaryContinuation), reason },
                "La asignación organizativa dejó de ser principal sin reescribir el período anterior.",
                cancellationToken);
        }

        return UseCaseResponse.Ok(new
        {
            changed = true,
            primaryAssignmentId = targetContinuation.PublicId,
            previousPrimaryAssignmentId = previousPrimaryContinuation?.PublicId,
            queued = true,
            executionQueueItemId = reconciliation?.PublicId
        });
        }, cancellationToken, IsolationLevel.Serializable);
    }

    public async Task<UseCaseResponse> CancelFutureAsync(
        Guid id,
        OrganizationalAssignmentReasonRequest request,
        CancellationToken cancellationToken = default
    )
    {
        var required = await RequireAssignmentChangePermissionsAsync(
            ExecutionOperationTypes.CancelOrganizationalSchedule, false, cancellationToken);
        var reasonValidation = ValidateReason(request.Reason);
        if (reasonValidation is not null) return reasonValidation;
        var (reason, reasonError) = await ResolveSubmittedReasonAsync(request.Reason,
            new(nameof(PersonOrganizationalAssignment), ExecutionOperationTypes.Delete), cancellationToken);
        if (reasonError is not null) return reasonError;
        var mode = await _tasks.ResolveActionExecutionModeAsync(
            ModelActionExecutionPolicies.PersonOrganizationalAssignmentEntityType,
            ExecutionOperationTypes.Delete,
            cancellationToken);
        return string.Equals(mode, ActionExecutionModes.Immediate, StringComparison.OrdinalIgnoreCase)
            ? await ApplyCancelFutureAsync(id, null, null, reason, cancellationToken)
            : await PrepareGovernedCancelFutureAsync(id, reason, required, cancellationToken);
    }

    public Task<UseCaseResponse> ApplyCancelFutureByInternalIdAsync(
        long internalId,
        long executionQueueItemId,
        CancellationToken cancellationToken = default
    )
    {
        if (internalId <= 0 || executionQueueItemId <= 0)
        {
            return Task.FromResult(UseCaseResponse.BadRequest("La tarea gobernada no identifica la asignación futura que debe cancelar."));
        }
        return ApplyCancelFutureAsync(null, internalId, executionQueueItemId, null, cancellationToken);
    }

    private async Task<UseCaseResponse> PrepareGovernedCancelFutureAsync(
        Guid id,
        string reason,
        IReadOnlyList<string>? required,
        CancellationToken cancellationToken
    )
    {
        return await SataxisEfTransaction.ExecuteAsync(_db, async ct =>
        {
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(_db, ct);
            var assignment = await _db.PersonOrganizationalAssignments.AsNoTracking().IgnoreQueryFilters()
                .FirstOrDefaultAsync(x => x.PublicId == id && !x.IsDeleted, ct);
            if (assignment is null)
            {
                return UseCaseResponse.NotFound("No se encontró la asignación organizativa.");
            }
            var validation = await ValidateCancelFutureAsync(assignment, ct);
            if (validation is not null)
            {
                return validation;
            }
            if (await HasPendingDeletionAsync(assignment.Id, ct))
            {
                return UseCaseResponse.Conflict("La asignación organizativa ya tiene una baja pendiente.");
            }

            var before = Snapshot(assignment);
            return await _tasks.PrepareEntityAsync(
                new PrepareEntityAccessChangeTaskRequest(
                    ModelActionExecutionPolicies.PersonOrganizationalAssignmentEntityType,
                    assignment.Id,
                    ExecutionQueueTypes.FormalOrganizationLifecycle,
                    ExecutionOperationTypes.Delete,
                    "Cancelar asignación organizativa futura",
                    reason,
                    JsonSerializer.Serialize(before),
                    JsonSerializer.Serialize(before),
                    new[] { assignment.PersonId },
                    Execute: true,
                    DryRun: false,
                    OperationVariant: PersonOrganizationalAssignmentDeletionKinds.PhysicalFutureCancellation,
                    BaseRowVersion: Convert.ToBase64String(assignment.RowVersion),
                    RequiredResourcePermissionKeys: required),
                ct);
        }, cancellationToken, IsolationLevel.Serializable);
    }

    private async Task<UseCaseResponse> ApplyCancelFutureAsync(
        Guid? publicId,
        long? internalId,
        long? executionQueueItemId,
        string? reason,
        CancellationToken cancellationToken
    )
    {
        return await SataxisEfTransaction.ExecuteAsync(_db, async ct =>
        {
        await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(_db, ct);
        AccessChangeEntitySnapshot? checkpoint = null;
        if (executionQueueItemId.HasValue)
        {
            checkpoint = await GovernedLifecycleCheckpoint.ReadAsync(_db, executionQueueItemId.Value,
                nameof(PersonOrganizationalAssignment), internalId!.Value, ExecutionQueueTypes.FormalOrganizationLifecycle,
                PersonOrganizationalAssignmentDeletionKinds.PhysicalFutureCancellation, ct);
            GovernedModelUpdateIntent.RequireSameJson(checkpoint.BeforeJson, checkpoint.AfterJson);
            if (checkpoint.AppliedAt.HasValue)
                return UseCaseResponse.Ok(new { deleted = false, physical = true, executionQueueItemId, reason = "already-applied" });
            reason = await ReadGovernedReasonAsync(executionQueueItemId.Value, ct);
        }
        var assignment = publicId.HasValue
            ? await _db.PersonOrganizationalAssignments.AsNoTracking().IgnoreQueryFilters()
                .FirstOrDefaultAsync(x => x.PublicId == publicId.Value && !x.IsDeleted, ct)
            : await _db.PersonOrganizationalAssignments.AsNoTracking().IgnoreQueryFilters()
                .FirstOrDefaultAsync(x => x.Id == internalId!.Value && !x.IsDeleted, ct);
        if (assignment is null)
        {
            return UseCaseResponse.NotFound("No se encontró la asignación organizativa.");
        }
        await RequireOriginalAssignmentAsync(checkpoint, assignment, ct);
        var validation = await ValidateCancelFutureAsync(assignment, ct);
        if (validation is not null)
        {
            return validation;
        }

        var oldValues = Snapshot(assignment);
        await CancelPlanTransitionsAsync([assignment.Id], null, ct, entirePeriod: true);
        await Services.AccessExclusionRules.DiscardAsync(_db, [assignment.Id], agile: false, ct);
        if (executionQueueItemId.HasValue)
        {
            var cancellationTask = await _db.ExecutionQueueItems.SingleAsync(row => row.Id == executionQueueItemId.Value, ct);
            await OrganizationalNoticeService.CaptureAsync(_db, cancellationTask, "CancelAssignment", assignment.Id,
                _clock.GetUtcNow(), ct, now: _clock.GetUtcNow());
        }
        await _db.HardDeleteAsync<PersonOrganizationalAssignment>(new[] { assignment.Id }, ct);
        await WriteAuditAsync(
            "Delete",
            assignment,
            oldValues,
            new { reason, executionQueueItemId },
            "Se eliminó físicamente una asignación organizativa futura.",
            ct);
        await GovernedLifecycleCheckpoint.MarkAppliedAsync(_db, checkpoint, ct);
        return UseCaseResponse.Ok(new { deleted = true, physical = true, id = assignment.PublicId, executionQueueItemId });
        }, cancellationToken, IsolationLevel.Serializable);
    }

    private async Task<ExecutionQueueItem> EnqueueAccessReconciliationAsync(
        long personId,
        long assignmentId,
        DateTimeOffset effectiveAt,
        string operationType,
        string reason,
        CancellationToken cancellationToken,
        long? previousAssignmentId = null,
        long? parentQueueId = null
    )
    {
        var now = _clock.GetUtcNow();
        var availableAt = effectiveAt > now ? effectiveAt : now;
        // La reconciliación continúa un cambio ya aplicado; no abre otra decisión de gobierno.
        var result = new Dictionary<string, object?>();
        WorkerDispatchMetadata.WriteToResult(result, WorkerDispatchMetadata.Create(
            WorkerDispatchGroups.AccessModelChange,
            WorkerDispatchModes.AutomaticAfterApproval,
            WorkerDispatchStatuses.Queued,
            string.Empty,
            "Reconciliación automática de la vigencia de una asignación organizativa aplicada.",
            approvalCount: 0,
            requiredApprovalCount: 0,
            decidedAt: now));
        var task = new ExecutionQueueItem
        {
            QueueName = ExecutionQueueNames.IamAccess,
            JobType = ExecutionQueueTypes.AccessModelReconciliation,
            OperationType = operationType,
            Status = availableAt > now ? ExecutionQueueStatuses.Scheduled : ExecutionQueueStatuses.Queued,
            Priority = "High",
            PriorityWeight = 35,
            PayloadJson = JsonSerializer.Serialize(new
            {
                personIds = new[] { personId },
                operationType,
                execute = true,
                dryRun = false,
                reason,
                entityType = nameof(PersonOrganizationalAssignment),
                entityId = assignmentId,
                effectiveAt
            }),
            RequestSource = "SATAxis.FormalOrganizationLifecycle",
            EntityType = nameof(PersonOrganizationalAssignment),
            EntityId = assignmentId,
            ParentExecutionQueueItemId = parentQueueId,
            ResultJson = JsonSerializer.Serialize(result),
            CorrelationId = Guid.NewGuid().ToString("N"),
            AvailableAt = availableAt,
            MaxAttempts = 3,
            ProgressMessage = availableAt > now
                ? $"Cambio organizativo programado para {availableAt.UtcDateTime:yyyy-MM-dd HH:mm:ss} UTC."
                : "Cambio organizativo pendiente de reconciliación técnica."
        };
        task = await ExecutionQueueModelRegistration.RegisterNewAsync(
            _db,
            task,
            new[] { personId },
            declaredResources: null,
            baseSnapshotJson: "{}",
            cancellationToken);
        var parent = parentQueueId.HasValue ? await ExecutionQueueDependencyQuery.ReadCommitted(_db).AsNoTracking()
            .SingleAsync(x => x.Id == parentQueueId.Value && !x.IsDeleted, cancellationToken) : null;
        var inherited = PolicyAccessReconciliationCheckpoint.Read(parent?.ResultJson);
        if (parentQueueId.HasValue && inherited is null)
            throw new InvalidOperationException("La solicitud de cierre organizativo no conserva sus destinos; no puede ampliarse al ejecutarla.");
        if (inherited is not null)
        {
            if (inherited.EntityType != nameof(PersonOrganizationalAssignment) || inherited.EntityId != assignmentId
                || !inherited.PersonScopes.ContainsKey(personId))
                throw new InvalidOperationException("El cierre organizativo no corresponde al alcance de su solicitud.");
            task.ResultJson = new PolicyAccessReconciliationCheckpoint(task.EntityType, assignmentId,
                new Dictionary<long, PolicyAccessReconciliationScope> { [personId] = inherited.PersonScopes[personId] })
                .Write(task.ResultJson);
            await _db.SaveChangesAsync(cancellationToken);
        }
        else
            await new OrganizationalAssignmentReconciliationCheckpointService(_db)
                .CaptureAsync(task, personId, assignmentId, previousAssignmentId, cancellationToken);
        if (parent is not null) TemporalAccessDestinationBinding.Copy(parent, task, required: true);
        else await TemporalAccessDestinationBinding.CaptureAsync(_db, task, cancellationToken);
        await _db.SaveChangesAsync(cancellationToken);
        return task;
    }

    private async Task<UseCaseResponse?> ValidateCloseAsync(
        PersonOrganizationalAssignment assignment,
        DateTimeOffset effectiveAt,
        CancellationToken cancellationToken
    )
    {
        var movementPlan = await ReadClosureMovementPlanAsync(assignment, cancellationToken);
        if (await BelongsToMovementAsync(assignment.Id, cancellationToken)
            && (movementPlan is null || assignment.ValidFrom > _clock.GetUtcNow()))
            return UseCaseResponse.Conflict("La asignación pertenece a un movimiento. Cancele o compense el movimiento completo desde Identidad.");
        if (effectiveAt <= assignment.ValidFrom
            || assignment.ValidTo.HasValue && effectiveAt >= assignment.ValidTo.Value)
        {
            return UseCaseResponse.BadRequest("La fecha de cierre debe estar dentro del período vigente de la asignación.");
        }

        var blockingAdditionalAssignments = await _db.PersonAdditionalLaborRoleAssignments
            .AsNoTracking()
            .IgnoreQueryFilters()
            .Where(x => !x.IsDeleted
                        && x.PersonOrganizationalAssignmentId == assignment.Id
                        && (!x.ValidTo.HasValue || x.ValidTo > effectiveAt))
            .OrderBy(x => x.Id)
            .Select(x => x.PublicId)
            .ToListAsync(cancellationToken);
        return blockingAdditionalAssignments.Count == 0
            ? null
            : new UseCaseResponse(
                UseCaseHttpStatus.Conflict,
                new
                {
                    code = "person-organizational-assignment-has-effective-additional-labor-roles",
                    entity = nameof(PersonAdditionalLaborRoleAssignment),
                    field = nameof(PersonAdditionalLaborRoleAssignment.PersonOrganizationalAssignmentId),
                    count = blockingAdditionalAssignments.Count,
                    ids = blockingAdditionalAssignments,
                    message = "La asignación organizativa tiene Roles Laborales adicionales vigentes después de la fecha de cierre. Deben darse de baja primero."
                });
    }

    private async Task<UseCaseResponse?> ValidateCancelFutureAsync(
        PersonOrganizationalAssignment assignment,
        CancellationToken cancellationToken
    )
    {
        if (await BelongsToMovementAsync(assignment.Id, cancellationToken))
            return UseCaseResponse.Conflict("La asignación pertenece a un movimiento. Cancele el movimiento completo desde Identidad.");
        if (assignment.ValidFrom <= _clock.GetUtcNow())
        {
            return UseCaseResponse.Conflict("Sólo se puede cancelar físicamente una asignación futura que nunca comenzó.");
        }
        if (assignment.SourceMatrixVersionId.HasValue)
        {
            return UseCaseResponse.Conflict("La asignación tiene un origen de Matrix y no puede tratarse como una corrección manual sin efectos.");
        }
        if (await _db.PersonAdditionalLaborRoleAssignments.IgnoreQueryFilters()
                .AnyAsync(x => x.PersonOrganizationalAssignmentId == assignment.Id, cancellationToken))
        {
            return UseCaseResponse.Conflict("La asignación tiene PersonAdditionalLaborRoleAssignment relacionados y no puede eliminarse físicamente.");
        }
        return null;
    }

    private Task<bool> HasPendingDeletionAsync(
        long assignmentId,
        CancellationToken cancellationToken
    )
    {
        return ExecutionQueueDependencyQuery.ReadCommitted(_db).AsNoTracking()
            .AnyAsync(x => !x.IsDeleted
                           && x.EntityType == ModelActionExecutionPolicies.PersonOrganizationalAssignmentEntityType
                           && x.EntityId == assignmentId
                           && x.OperationType == ExecutionOperationTypes.Delete
                           && (x.Status == ExecutionQueueStatuses.Paused
                               || x.Status == ExecutionQueueStatuses.Scheduled
                               || x.Status == ExecutionQueueStatuses.Queued
                               || x.Status == ExecutionQueueStatuses.Retry
                               || x.Status == ExecutionQueueStatuses.Running),
                cancellationToken);
    }

    private PersonOrganizationalAssignment CreateContinuation(
        PersonOrganizationalAssignment source,
        DateTimeOffset validFrom,
        bool isPrimary
    )
    {
        return new()
        {
            PublicId = _db.PersonDefinitionExecution?.ContinuationIds?.GetValueOrDefault(source.PublicId) ?? Guid.NewGuid(),
            ContinuationOfAssignmentId = source.Id,
            PersonId = source.PersonId,
            OrganizationUnitPositionId = source.OrganizationUnitPositionId,
            IsPrimary = isPrimary,
            ValidFrom = validFrom,
            AssignmentSource = source.AssignmentSource,
            SourceMatrixVersionId = source.SourceMatrixVersionId
        };
    }

    private async Task<UseCaseResponse?> ValidateParentsAsync(
        long personId,
        long organizationUnitPositionId,
        CancellationToken cancellationToken
    )
    {
        if (!await _db.Persons.AsNoTracking().AnyAsync(x => x.Id == personId && !x.IsDeleted, cancellationToken))
        {
            return UseCaseResponse.BadRequest("La identidad no existe o está eliminada lógicamente.");
        }

        await PersonEmploymentTermination.RequireCanAssignAsync(_db, personId, cancellationToken);

        var pairIsEffective = await (
            from pair in _db.OrganizationUnitPositions.AsNoTracking()
            join unit in _db.OrganizationUnits.AsNoTracking() on pair.OrganizationUnitId equals unit.Id
            join position in _db.Positions.AsNoTracking() on pair.PositionId equals position.Id
            where pair.Id == organizationUnitPositionId
                  && !pair.IsDeleted && !unit.IsDeleted && !position.IsDeleted
            select pair.Id).AnyAsync(cancellationToken);
        return pairIsEffective
            ? null
            : UseCaseResponse.BadRequest("La combinación de unidad y posición no existe o no está disponible.");
    }

    private async Task<bool> HasBlockingOverlapAsync(
        long personId,
        long organizationUnitPositionId,
        bool isPrimary,
        DateTimeOffset validFrom,
        DateTimeOffset? validTo,
        long? excludedId,
        CancellationToken cancellationToken
    )
    {
        var upperBound = validTo ?? DateTimeOffset.MaxValue;
        return await _db.PersonOrganizationalAssignments.AsNoTracking().IgnoreQueryFilters()
            .AnyAsync(x => !x.IsDeleted
                           && x.PersonId == personId
                           && (!excludedId.HasValue || x.Id != excludedId.Value)
                           && x.ValidFrom < upperBound
                           && (!x.ValidTo.HasValue || x.ValidTo > validFrom)
                           && (x.OrganizationUnitPositionId == organizationUnitPositionId
                               || isPrimary && x.IsPrimary),
                cancellationToken);
    }

    private static UseCaseResponse? ValidatePeriod(
        DateTimeOffset validFrom,
        DateTimeOffset? validTo
    )
    {
        if (validFrom == default)
        {
            return UseCaseResponse.BadRequest("ValidFrom es obligatorio.");
        }
        if (validTo.HasValue && validTo.Value <= validFrom)
        {
            return UseCaseResponse.BadRequest("ValidTo debe ser posterior a ValidFrom.");
        }
        return null;
    }

    private Task WriteAuditAsync(
        string action,
        PersonOrganizationalAssignment assignment,
        object? oldValues,
        object? newValues,
        string message,
        CancellationToken cancellationToken
    )
    {
        return _audit.WriteAsync(
            action,
            nameof(PersonOrganizationalAssignment),
            assignment.PublicId,
            oldValues: oldValues,
            newValues: newValues,
            cancellationToken: cancellationToken,
            module: "IAM",
            category: "Organización formal",
            message: message);
    }

    private async Task RequireOriginalAssignmentAsync(AccessChangeEntitySnapshot? checkpoint,
        PersonOrganizationalAssignment assignment, CancellationToken cancellationToken)
    {
        if (checkpoint is null) return;
        var freshVersion = await _db.PersonOrganizationalAssignments.AsNoTracking()
            .Where(x => x.Id == assignment.Id).Select(x => x.RowVersion).SingleAsync(cancellationToken);
        GovernedLifecycleCheckpoint.RequireOriginalState(checkpoint, freshVersion, Snapshot(assignment));
    }

    private static object Snapshot(
        PersonOrganizationalAssignment assignment
    )
    {
        return new
        {
            assignment.Id,
            assignment.PublicId,
            assignment.PersonId,
            assignment.OrganizationUnitPositionId,
            assignment.IsPrimary,
            assignment.ValidFrom,
            assignment.ValidTo,
            assignment.AssignmentSource,
            assignment.SourceMatrixVersionId,
            assignment.ClosureReason,
            assignment.ContinuationOfAssignmentId,
            assignment.IsDeleted,
            assignment.CreatedAt,
            assignment.UpdatedAt,
            assignment.RowVersion
        };
    }
}
