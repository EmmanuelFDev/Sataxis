using System.Data;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Auth;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Common;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Operations;

public sealed partial class FormalOrganizationLifecycleService
    : IFormalOrganizationLifecycleService
{
    private readonly SataxisDbContext _db;
    private readonly IAuditWriter _audit;
    private readonly IRelationshipPublicBoundaryService _relationshipBoundary;
    private readonly IAccessChangeTaskApplicationService _tasks;
    private readonly IApplicationConnectorAccountRecipientAccessService? _personAccounts;
    private readonly IResourcePermissionEvaluator? _permissions;

    public FormalOrganizationLifecycleService(
        SataxisDbContext db,
        IAuditWriter audit,
        IRelationshipPublicBoundaryService relationshipBoundary,
        IAccessChangeTaskApplicationService tasks,
        IApplicationConnectorAccountRecipientAccessService? personAccounts = null,
        IResourcePermissionEvaluator? permissions = null
    )
    {
        _db = db;
        _audit = audit;
        _relationshipBoundary = relationshipBoundary;
        _tasks = tasks;
        _personAccounts = personAccounts;
        _permissions = permissions;
    }

    public Task<UseCaseResponse> DeleteOrganizationUnitAsync(
        Guid id,
        CancellationToken cancellationToken = default,
        string? operationReason = null
    )
    {
        return SataxisEfTransaction.ExecuteAsync(_db, async ct =>
        {
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(_db, ct);
            await CatalogResourcePermissions.RequireAsync(_permissions, nameof(OrganizationUnit), [ExecutionOperationTypes.Delete], ct);
            if (await _db.OrganizationUnits.IgnoreQueryFilters().AnyAsync(x => x.PublicId == id && !x.IsDeleted, ct))
            {
                var requirements = await OperationReasonPolicyResolver.ResolveAsync(_db,
                    [new(nameof(OrganizationUnit), ExecutionOperationTypes.Delete)], false, ct);
                operationReason = OperationReasonRules.NormalizeAndValidate(operationReason, requirements.EffectiveMode);
            }
            var mode = await _tasks.ResolveActionExecutionModeAsync(
                ModelActionExecutionPolicies.OrganizationUnitEntityType, ExecutionOperationTypes.Delete, ct);
            return string.Equals(mode, ActionExecutionModes.Immediate, StringComparison.OrdinalIgnoreCase)
                ? await ApplyDeleteOrganizationUnitAsync(id, null, null, ct, operationReason)
                : await PrepareGovernedOrganizationUnitDeleteAsync(id, operationReason, ct);
        }, cancellationToken, IsolationLevel.Serializable);
    }

    public Task<UseCaseResponse> ApplyDeleteOrganizationUnitByInternalIdAsync(
        long internalId,
        long executionQueueItemId,
        CancellationToken cancellationToken = default
    )
    {
        if (internalId <= 0 || executionQueueItemId <= 0)
        {
            return Task.FromResult(UseCaseResponse.BadRequest("La tarea gobernada no identifica la Unidad Organizativa que debe eliminar."));
        }
        return ApplyDeleteOrganizationUnitAsync(null, internalId, executionQueueItemId, cancellationToken);
    }

    public async Task<UseCaseResponse> ApplyOrganizationUnitStateChangeByInternalIdAsync(
        long internalId,
        string afterJson,
        long executionQueueItemId,
        CancellationToken cancellationToken = default
    )
    {
        if (internalId <= 0 || executionQueueItemId <= 0)
        {
            return UseCaseResponse.BadRequest("La tarea gobernada no identifica la Unidad Organizativa cuyo estado debe aplicar.");
        }

        using var document = JsonDocument.Parse(string.IsNullOrWhiteSpace(afterJson) ? "{}" : afterJson);
        if (document.RootElement.ValueKind != JsonValueKind.Object
            || !document.RootElement.TryGetProperty("Status", out var statusElement)
            || statusElement.ValueKind != JsonValueKind.String)
        {
            return UseCaseResponse.BadRequest("La propuesta de estado de la Unidad Organizativa no es válida.");
        }
        var requestedStatus = NormalizeOrganizationUnitStatus(statusElement.GetString());
        var expectedOperation = IsActiveOrganizationUnitStatus(requestedStatus)
            ? ExecutionOperationTypes.Activate
            : ExecutionOperationTypes.Deactivate;

        return await SataxisEfTransaction.ExecuteAsync(_db, async ct =>
        {
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(_db, ct);
            var unit = await _db.OrganizationUnits.IgnoreQueryFilters()
                .FirstOrDefaultAsync(x => x.Id == internalId && !x.IsDeleted, ct);
            if (unit is null)
            {
                return UseCaseResponse.NotFound("No se encontró la Unidad Organizativa que debe aplicar el Worker.");
            }
            await _db.Entry(unit).ReloadAsync(ct);
            var queueItem = await ExecutionQueueDependencyQuery.ReadCommitted(_db).AsNoTracking().IgnoreQueryFilters()
                .FirstOrDefaultAsync(x => x.Id == executionQueueItemId && !x.IsDeleted, ct);
            if (queueItem is null || queueItem.Status != ExecutionQueueStatuses.Running
                || queueItem.EntityId != unit.Id
                || !string.Equals(queueItem.EntityType, nameof(OrganizationUnit), StringComparison.Ordinal)
                || !string.Equals(queueItem.JobType, ExecutionQueueTypes.AccessModelReconciliation, StringComparison.Ordinal)
                || !string.Equals(queueItem.OperationType, expectedOperation, StringComparison.Ordinal))
            {
                return UseCaseResponse.Conflict("La tarea gobernada no corresponde al cambio de estado solicitado.");
            }
            await ModelChangeApprovalGate.RequireAsync(_db, executionQueueItemId, ct);
            var (checkpoint, proposal) = await GovernedUpdateCheckpoint.ReadAsync<OrganizationUnitUpdateSnapshot>(
                _db, executionQueueItemId, nameof(OrganizationUnit), unit.Id,
                OrganizationUnitUpdateSnapshot.ContractName, afterJson, ct, OrganizationUnitUpdateSnapshot.PublicPropertyName);
            if (checkpoint is null || proposal is null) throw new InvalidOperationException("La tarea no conserva la propuesta completa aprobada de la Unidad Organizativa.");
            if (checkpoint?.AppliedAt.HasValue == true)
            {
                ModelPopulationReconciliationCheckpointService.RequireAppliedScope(queueItem, checkpoint);
                return UseCaseResponse.Ok(new { applied = false, reason = "already-applied", executionQueueItemId });
            }
            if (proposal is not null)
            {
                GovernedUpdateCheckpoint.RequireOriginalVersion(unit.RowVersion, proposal.RowVersion);
                await GovernedProfileUpdateValidation.ValidateAsync(_db, unit.Id, proposal, ct);
            }
            if (proposal is null && string.Equals(unit.Status, requestedStatus, StringComparison.OrdinalIgnoreCase))
            {
                return UseCaseResponse.Ok(new { applied = false, reason = "already-applied", executionQueueItemId });
            }
            if (IsActiveOrganizationUnitStatus(unit.Status) == IsActiveOrganizationUnitStatus(requestedStatus))
            {
                return UseCaseResponse.Conflict("El estado actual de la Unidad Organizativa no coincide con la fotografía aprobada.");
            }

            var previousStatus = unit.Status;
            var previousResponsibleId = unit.ResponsiblePersonId;
            var populations = new ModelPopulationReconciliationCheckpointService(_db);
            var command = await populations.ReadCommandAsync(executionQueueItemId, nameof(OrganizationUnit), unit.Id, ct);
            await populations.ResolveAsync(command.Queue, command.Snapshot, ct);
            proposal?.ApplyTo(unit);
            unit.Status = requestedStatus;
            unit.UpdatedAt = DateTimeOffset.UtcNow;
            if (checkpoint is not null) checkpoint.AppliedAt = unit.UpdatedAt;
            await _db.SaveChangesAsync(ct);
            await WriteAuditAsync(
                expectedOperation,
                unit,
                checkpoint is null ? new { Status = previousStatus } : JsonSerializer.Deserialize<JsonElement>(checkpoint.BeforeJson),
                checkpoint is null ? new { Status = requestedStatus, ExecutionQueueItemId = executionQueueItemId } : proposal,
                "El Worker aplicó el cambio de estado aprobado de la Unidad Organizativa.",
                queueItem, ct);
            await FormalCatalogNotice.CaptureAsync(_db, unit, [expectedOperation],
                ModelPopulationReconciliationCheckpointService.RequireAppliedScope(command.Queue, command.Snapshot).PersonScopes.Keys.ToArray(),
                ct, executionQueueItemId, previousResponsibleId != unit.ResponsiblePersonId, previousResponsibleId);
            return UseCaseResponse.Ok(new { applied = true, executionQueueItemId });
        }, cancellationToken, IsolationLevel.Serializable);
    }

    private async Task<UseCaseResponse> PrepareGovernedOrganizationUnitDeleteAsync(
        Guid id,
        string? operationReason,
        CancellationToken cancellationToken
    )
    {
        return await SataxisEfTransaction.ExecuteAsync(_db, async ct =>
        {
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(_db, ct);
            var unit = await _db.OrganizationUnits.IgnoreQueryFilters()
                .FirstOrDefaultAsync(x => x.PublicId == id, ct);
            if (unit is null)
            {
                return UseCaseResponse.NotFound("No se encontró la Unidad Organizativa.");
            }
            if (unit.IsDeleted)
            {
                return UseCaseResponse.Ok(new { deleted = false, id = unit.PublicId, reason = "already-deleted" });
            }

            if (await GovernedCatalogCommand.PendingAsync(_db, nameof(OrganizationUnit), unit.Id, ct))
                return UseCaseResponse.Conflict("La Unidad tiene otro cambio pendiente; debe resolverse antes de eliminar.");

            var blockingResponse = await ValidateOrganizationUnitDeleteBlockersAsync(unit, ct);
            if (blockingResponse is not null)
            {
                return blockingResponse;
            }

            var before = Snapshot(unit);
            var after = before with { IsDeleted = true };
            var prepared = await _tasks.PrepareEntityAsync(
                new PrepareEntityAccessChangeTaskRequest(
                    ModelActionExecutionPolicies.OrganizationUnitEntityType,
                    unit.Id,
                    ExecutionQueueTypes.FormalOrganizationLifecycle,
                    ExecutionOperationTypes.Delete,
                    "Eliminar Unidad Organizativa",
                    operationReason,
                    JsonSerializer.Serialize(before),
                    JsonSerializer.Serialize(after),
                    Array.Empty<long>(),
                    Execute: true,
                    DryRun: false),
                ct);
            await CaptureDeletionAsync(unit, prepared, ct);
            return prepared;
        }, cancellationToken, IsolationLevel.Serializable);
    }

    private async Task<UseCaseResponse> ApplyDeleteOrganizationUnitAsync(
        Guid? publicId,
        long? internalId,
        long? executionQueueItemId,
        CancellationToken cancellationToken,
        string? operationReason = null
    )
    {
        return await SataxisEfTransaction.ExecuteAsync(_db, async ct =>
        {
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(_db, ct);
            var unit = publicId.HasValue
                ? await _db.OrganizationUnits.IgnoreQueryFilters()
                    .FirstOrDefaultAsync(x => x.PublicId == publicId.Value, ct)
                : await _db.OrganizationUnits.IgnoreQueryFilters()
                    .FirstOrDefaultAsync(x => x.Id == internalId!.Value, ct);
            if (unit is null)
            {
                return UseCaseResponse.NotFound("No se encontró la Unidad Organizativa.");
            }
            await _db.Entry(unit).ReloadAsync(ct);
            var blockingResponse = unit.IsDeleted ? null : await ValidateOrganizationUnitDeleteBlockersAsync(unit, ct);
            if (blockingResponse is not null)
            {
                return blockingResponse;
            }

            var oldValues = Snapshot(unit);
            var checkpoint = await ReadDeletionAsync(unit, executionQueueItemId, oldValues, oldValues with { IsDeleted = true }, ct);
            if (checkpoint?.Applied == true) return UseCaseResponse.Ok(new { deleted = false, id = unit.PublicId, executionQueueItemId, reason = "already-deleted" });
            if (await GovernedCatalogCommand.PendingAsync(_db, nameof(OrganizationUnit), unit.Id, ct, executionQueueItemId))
                return UseCaseResponse.Conflict("La Unidad tiene otro cambio pendiente que debe resolverse antes de eliminarla.");
            if (unit.IsDeleted)
                return UseCaseResponse.Ok(new { deleted = false, id = unit.PublicId, executionQueueItemId, reason = "already-deleted" });
            _db.OrganizationUnits.Remove(unit);
            await _db.SaveChangesAsync(ct);
            await WriteDeletionAuditAsync(unit, oldValues, new { snapshot = Snapshot(unit), executionQueueItemId },
                "Se eliminó lógicamente la Unidad Organizativa sin cambiar su estado, sus datos ni sus relaciones.",
                executionQueueItemId, operationReason, ct);
            if (checkpoint is not null) await checkpoint.CompleteAsync(_db, [], ct);
            await FormalCatalogNotice.CaptureAsync(_db, unit, [ExecutionOperationTypes.Delete], [], ct, executionQueueItemId);
            return UseCaseResponse.Ok(new { deleted = true, id = unit.PublicId, executionQueueItemId });
        }, cancellationToken, IsolationLevel.Serializable);
    }

    private async Task<UseCaseResponse?> ValidateOrganizationUnitDeleteBlockersAsync(
        OrganizationUnit unit,
        CancellationToken cancellationToken
    )
    {
        var blockers = new List<LifecycleBlocker>();
        if (await ExecutionQueueDependencyQuery.ReadCommitted(_db).AsNoTracking().IgnoreQueryFilters().AnyAsync(x => !x.IsDeleted
            && x.EntityType == nameof(OrganizationUnit) && x.EntityId == unit.Id
            && (x.OperationType != ExecutionOperationTypes.Delete || x.JobType != ExecutionQueueTypes.FormalOrganizationLifecycle)
            && (x.Status == ExecutionQueueStatuses.Paused || x.Status == ExecutionQueueStatuses.Scheduled || x.Status == ExecutionQueueStatuses.Queued
                || x.Status == ExecutionQueueStatuses.Retry || x.Status == ExecutionQueueStatuses.Running || x.Status == ExecutionQueueStatuses.Failed), cancellationToken))
            return UseCaseResponse.Conflict("La Unidad Organizativa tiene una propuesta pendiente; espere su resolución antes de eliminarla.");
        await AddBlockerAsync(blockers, nameof(OrganizationUnit), nameof(OrganizationUnit.ParentOrganizationUnitId),
            _db.OrganizationUnits.IgnoreQueryFilters().Where(x => !x.IsDeleted && x.ParentOrganizationUnitId == unit.Id).Select(x => x.Id), cancellationToken);
        await AddBlockerAsync(blockers, nameof(OrganizationUnitPosition), nameof(OrganizationUnitPosition.OrganizationUnitId),
            _db.OrganizationUnitPositions.IgnoreQueryFilters().Where(x => !x.IsDeleted && x.OrganizationUnitId == unit.Id).Select(x => x.Id), cancellationToken);
        await AddBlockerAsync(blockers, nameof(SecurityMatrix), nameof(SecurityMatrix.OrganizationUnitId),
            _db.SecurityMatrices.IgnoreQueryFilters().Where(x => !x.IsDeleted && x.OrganizationUnitId == unit.Id).Select(x => x.Id), cancellationToken);
        await AddBlockerAsync(blockers, nameof(SecurityMatrixRow), nameof(SecurityMatrixRow.OrganizationUnitId),
            SecurityMatrixRowLifecycleQuery.Operational(_db).Where(x => x.OrganizationUnitId == unit.Id).Select(x => x.Id), cancellationToken);
        await AddBlockerAsync(blockers, nameof(AgileTribe), nameof(AgileTribe.SponsorOrganizationUnitId),
            _db.AgileTribes.IgnoreQueryFilters().Where(x => !x.IsDeleted && x.SponsorOrganizationUnitId == unit.Id).Select(x => x.Id), cancellationToken);
        return blockers.Count == 0
            ? null
            : new UseCaseResponse(UseCaseHttpStatus.Conflict, new
            {
                code = "organization-unit-has-direct-dependencies",
                entity = nameof(OrganizationUnit),
                blockers,
                message = "La unidad organizativa tiene relaciones directas que deben resolverse antes de eliminarla."
            });
    }

    public Task<UseCaseResponse> DeletePositionAsync(
        Guid id,
        CancellationToken cancellationToken = default,
        string? operationReason = null
    )
    {
        return SataxisEfTransaction.ExecuteAsync(_db, async ct =>
        {
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(_db, ct);
            IReadOnlyList<string>? requiredPermissions = null;
            if (_permissions is not null)
            {
                requiredPermissions = [PositionPermissions.Read, PositionPermissions.Delete];
                await _permissions.RequireAsync(requiredPermissions, ct);
            }
            if (await _db.Positions.IgnoreQueryFilters().AnyAsync(x => x.PublicId == id && !x.IsDeleted, ct))
            {
                var requirements = await OperationReasonPolicyResolver.ResolveAsync(_db,
                    [new(nameof(Position), ExecutionOperationTypes.Delete)], false, ct);
                operationReason = OperationReasonRules.NormalizeAndValidate(operationReason, requirements.EffectiveMode);
            }
            var mode = await _tasks.ResolveActionExecutionModeAsync(ModelActionExecutionPolicies.PositionEntityType, ExecutionOperationTypes.Delete, ct);
            return string.Equals(mode, ActionExecutionModes.Immediate, StringComparison.OrdinalIgnoreCase)
                ? await ApplyDeletePositionAsync(id, null, null, ct, operationReason)
                : await PrepareGovernedPositionDeleteAsync(id, operationReason, requiredPermissions, ct);
        }, cancellationToken, IsolationLevel.Serializable);
    }

    public Task<UseCaseResponse> ApplyDeletePositionByInternalIdAsync(
        long internalId,
        long executionQueueItemId,
        CancellationToken cancellationToken = default
    )
    {
        if (internalId <= 0 || executionQueueItemId <= 0)
        {
            return Task.FromResult(UseCaseResponse.BadRequest("La tarea gobernada no identifica la posición laboral que debe eliminar."));
        }
        return ApplyDeletePositionAsync(null, internalId, executionQueueItemId, cancellationToken);
    }

    private async Task<UseCaseResponse> PrepareGovernedPositionDeleteAsync(
        Guid id,
        string? operationReason,
        IReadOnlyList<string>? requiredPermissions,
        CancellationToken cancellationToken
    )
    {
        return await SataxisEfTransaction.ExecuteAsync(_db, async ct =>
        {
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(_db, ct);
            var position = await _db.Positions.IgnoreQueryFilters()
                .FirstOrDefaultAsync(x => x.PublicId == id, ct);
            if (position is null)
            {
                return UseCaseResponse.NotFound("No se encontró la posición laboral.");
            }
            if (position.IsDeleted)
            {
                return UseCaseResponse.Ok(new { deleted = false, id = position.PublicId, reason = "already-deleted" });
            }

            if (await GovernedCatalogCommand.PendingAsync(_db, nameof(Position), position.Id, ct))
                return UseCaseResponse.Conflict("La Posición tiene otro cambio pendiente; debe resolverse antes de eliminar.");

            var blockingResponse = await ValidatePositionDeleteBlockersAsync(position, ct);
            if (blockingResponse is not null)
            {
                return blockingResponse;
            }

            var before = await CreatePositionDeleteSnapshotAsync(position, ct);
            var after = before with
            {
                IsDeleted = true,
                LaborRoles = before.LaborRoles
                    .Select(x => x with { IsDeleted = true })
                    .ToArray()
            };
            var prepared = await _tasks.PrepareEntityAsync(
                new PrepareEntityAccessChangeTaskRequest(
                    ModelActionExecutionPolicies.PositionEntityType,
                    position.Id,
                    ExecutionQueueTypes.FormalOrganizationLifecycle,
                    ExecutionOperationTypes.Delete,
                    "Eliminar posición laboral",
                    operationReason,
                    JsonSerializer.Serialize(before),
                    JsonSerializer.Serialize(after),
                    Array.Empty<long>(),
                    Execute: true,
                    DryRun: false,
                    RequiredResourcePermissionKeys: requiredPermissions),
                ct);
            await CaptureDeletionAsync(position, prepared, ct);
            return prepared;
        }, cancellationToken, IsolationLevel.Serializable);
    }

    private async Task<UseCaseResponse> ApplyDeletePositionAsync(
        Guid? publicId,
        long? internalId,
        long? executionQueueItemId,
        CancellationToken cancellationToken,
        string? operationReason = null
    )
    {
        return await SataxisEfTransaction.ExecuteAsync(_db, async ct =>
        {
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(_db, ct);
            var position = publicId.HasValue
                ? await _db.Positions.IgnoreQueryFilters()
                    .FirstOrDefaultAsync(x => x.PublicId == publicId.Value, ct)
                : await _db.Positions.IgnoreQueryFilters()
                    .FirstOrDefaultAsync(x => x.Id == internalId!.Value, ct);
            if (position is null)
            {
                return UseCaseResponse.NotFound("No se encontró la posición laboral.");
            }
            await _db.Entry(position).ReloadAsync(ct);
            if (position.IsDeleted && !executionQueueItemId.HasValue)
            {
                return UseCaseResponse.Ok(new { deleted = false, id = position.PublicId, executionQueueItemId, reason = "already-deleted" });
            }

            var blockingResponse = position.IsDeleted ? null : await ValidatePositionDeleteBlockersAsync(position, ct);
            if (blockingResponse is not null)
            {
                return blockingResponse;
            }

            var positionLaborRoles = await _db.PositionLaborRoles.IgnoreQueryFilters()
                .Where(x => x.PositionId == position.Id && !x.IsDeleted)
                .OrderBy(x => x.Id)
                .ToArrayAsync(ct);
            var oldValues = CreatePositionDeleteSnapshot(position, positionLaborRoles);
            var newValues = oldValues with
            {
                IsDeleted = true,
                LaborRoles = oldValues.LaborRoles
                    .Select(x => x with { IsDeleted = true })
                    .ToArray()
            };
            var checkpoint = await ReadDeletionAsync(position, executionQueueItemId, oldValues, newValues, ct);
            if (checkpoint?.Applied == true)
                return UseCaseResponse.Ok(new { deleted = false, id = position.PublicId, executionQueueItemId, reason = "already-applied" });
            if (await GovernedCatalogCommand.PendingAsync(_db, nameof(Position), position.Id, ct, executionQueueItemId))
                return UseCaseResponse.Conflict("La Posición tiene otro cambio pendiente que debe resolverse antes de eliminarla.");
            _db.PositionLaborRoles.RemoveRange(positionLaborRoles);
            _db.Positions.Remove(position);
            await _db.SaveChangesAsync(ct);
            await WriteDeletionAuditAsync(
                position,
                oldValues,
                new { snapshot = newValues, executionQueueItemId, deletedPositionLaborRoleCount = positionLaborRoles.Length },
                $"Se eliminó lógicamente la posición laboral y se eliminaron lógicamente {positionLaborRoles.Length} relaciones PositionLaborRole para conservar su historia.",
                executionQueueItemId, operationReason, ct);
            if (checkpoint is not null) await checkpoint.CompleteAsync(_db, [], ct);
            await FormalCatalogNotice.CaptureAsync(_db, position, [ExecutionOperationTypes.Delete], [], ct, executionQueueItemId);
            return UseCaseResponse.Ok(new
            {
                deleted = true,
                id = position.PublicId,
                executionQueueItemId,
                deletedPositionLaborRoleCount = positionLaborRoles.Length
            });
        }, cancellationToken, IsolationLevel.Serializable);
    }

    private async Task<UseCaseResponse?> ValidatePositionDeleteBlockersAsync(
        Position position,
        CancellationToken cancellationToken
    )
    {
        var blockers = new List<LifecycleBlocker>();
        await AddBlockerAsync(blockers, nameof(OrganizationUnitPosition), nameof(OrganizationUnitPosition.PositionId),
            _db.OrganizationUnitPositions.IgnoreQueryFilters().Where(x => !x.IsDeleted && x.PositionId == position.Id).Select(x => x.Id), cancellationToken);
        await AddBlockerAsync(blockers, nameof(SecurityMatrixRow), nameof(SecurityMatrixRow.PositionId),
            SecurityMatrixRowLifecycleQuery.Operational(_db).Where(x => x.PositionId == position.Id).Select(x => x.Id), cancellationToken);
        return blockers.Count == 0
            ? null
            : new UseCaseResponse(UseCaseHttpStatus.Conflict, new
            {
                code = "position-has-direct-dependencies",
                entity = nameof(Position),
                blockers,
                message = "La posición laboral tiene relaciones directas que deben resolverse antes de eliminarla."
            });
    }

    private async Task<PositionDeleteSnapshot> CreatePositionDeleteSnapshotAsync(
        Position position,
        CancellationToken cancellationToken
    )
    {
        var laborRoles = await _db.PositionLaborRoles.AsNoTracking().IgnoreQueryFilters()
            .Where(x => x.PositionId == position.Id && !x.IsDeleted)
            .OrderBy(x => x.Id)
            .ToArrayAsync(cancellationToken);
        return CreatePositionDeleteSnapshot(position, laborRoles);
    }

    public Task<UseCaseResponse> DeleteLaborRoleAsync(
        Guid id,
        CancellationToken cancellationToken = default,
        string? operationReason = null
    )
    {
        return SataxisEfTransaction.ExecuteAsync(_db, async ct =>
        {
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(_db, ct);
            await CatalogResourcePermissions.RequireAsync(_permissions, nameof(LaborRole), [ExecutionOperationTypes.Delete], ct);
            if (await _db.LaborRoles.IgnoreQueryFilters().AnyAsync(x => x.PublicId == id && !x.IsDeleted, ct))
            {
                var requirements = await OperationReasonPolicyResolver.ResolveAsync(_db,
                    [new(nameof(LaborRole), ExecutionOperationTypes.Delete)], false, ct);
                operationReason = OperationReasonRules.NormalizeAndValidate(operationReason, requirements.EffectiveMode);
            }
            var mode = await _tasks.ResolveActionExecutionModeAsync(
                ModelActionExecutionPolicies.LaborRoleEntityType, ExecutionOperationTypes.Delete, ct);
            return string.Equals(mode, ActionExecutionModes.Immediate, StringComparison.OrdinalIgnoreCase)
                ? await ApplyDeleteLaborRoleAsync(id, null, null, ct, operationReason)
                : await PrepareGovernedLaborRoleDeleteAsync(id, operationReason, ct);
        }, cancellationToken, IsolationLevel.Serializable);
    }

    public Task<UseCaseResponse> ApplyDeleteLaborRoleByInternalIdAsync(
        long internalId,
        long executionQueueItemId,
        CancellationToken cancellationToken = default
    )
    {
        if (internalId <= 0 || executionQueueItemId <= 0)
        {
            return Task.FromResult(UseCaseResponse.BadRequest("La tarea gobernada no identifica el Rol Laboral que debe eliminar."));
        }
        return ApplyDeleteLaborRoleAsync(null, internalId, executionQueueItemId, cancellationToken);
    }

    private async Task<UseCaseResponse> PrepareGovernedLaborRoleDeleteAsync(
        Guid id,
        string? operationReason,
        CancellationToken cancellationToken
    )
    {
        return await SataxisEfTransaction.ExecuteAsync(_db, async ct =>
        {
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(_db, ct);
            var laborRole = await _db.LaborRoles.IgnoreQueryFilters()
                .FirstOrDefaultAsync(x => x.PublicId == id, ct);
            if (laborRole is null)
            {
                return UseCaseResponse.NotFound("No se encontró el Rol Laboral.");
            }
            if (laborRole.IsDeleted)
            {
                return UseCaseResponse.Ok(new { deleted = false, id = laborRole.PublicId, reason = "already-deleted" });
            }

            if (await GovernedCatalogCommand.PendingAsync(_db, nameof(LaborRole), laborRole.Id, ct))
                return UseCaseResponse.Conflict("El Rol Laboral tiene otro cambio pendiente; debe resolverse antes de eliminar.");

            var blockingResponse = await ValidateLaborRoleDeleteBlockersAsync(laborRole, ct);
            if (blockingResponse is not null)
            {
                return blockingResponse;
            }

            var before = await CreateLaborRoleDeleteSnapshotAsync(laborRole, ct);
            var after = before with { IsDeleted = true };
            var prepared = await _tasks.PrepareEntityAsync(
                new PrepareEntityAccessChangeTaskRequest(
                    ModelActionExecutionPolicies.LaborRoleEntityType,
                    laborRole.Id,
                    ExecutionQueueTypes.FormalOrganizationLifecycle,
                    ExecutionOperationTypes.Delete,
                    "Eliminar Rol Laboral",
                    operationReason,
                    JsonSerializer.Serialize(before),
                    JsonSerializer.Serialize(after),
                    Array.Empty<long>(),
                    Execute: true,
                    DryRun: false),
                ct);
            await CaptureDeletionAsync(laborRole, prepared, ct);
            return prepared;
        }, cancellationToken, IsolationLevel.Serializable);
    }

    private async Task<UseCaseResponse> ApplyDeleteLaborRoleAsync(
        Guid? publicId,
        long? internalId,
        long? executionQueueItemId,
        CancellationToken cancellationToken,
        string? operationReason = null
    )
    {
        return await SataxisEfTransaction.ExecuteAsync(_db, async ct =>
        {
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(_db, ct);
            var laborRole = publicId.HasValue
                ? await _db.LaborRoles.IgnoreQueryFilters()
                    .FirstOrDefaultAsync(x => x.PublicId == publicId.Value, ct)
                : await _db.LaborRoles.IgnoreQueryFilters()
                    .FirstOrDefaultAsync(x => x.Id == internalId!.Value, ct);
            if (laborRole is null)
            {
                return UseCaseResponse.NotFound("No se encontró el Rol Laboral.");
            }
            await _db.Entry(laborRole).ReloadAsync(ct);
            if (laborRole.IsDeleted && !executionQueueItemId.HasValue)
            {
                return UseCaseResponse.Ok(new { deleted = false, id = laborRole.PublicId, executionQueueItemId, reason = "already-deleted" });
            }

            var blockingResponse = laborRole.IsDeleted ? null : await ValidateLaborRoleDeleteBlockersAsync(laborRole, ct);
            if (blockingResponse is not null)
            {
                return blockingResponse;
            }

            var oldValues = await CreateLaborRoleDeleteSnapshotAsync(laborRole, ct);
            var newValues = oldValues with { IsDeleted = true };
            var checkpoint = await ReadDeletionAsync(laborRole, executionQueueItemId, oldValues, newValues, ct);
            if (checkpoint?.Applied == true)
                return UseCaseResponse.Ok(new { deleted = false, id = laborRole.PublicId, executionQueueItemId, reason = "already-applied" });
            if (await GovernedCatalogCommand.PendingAsync(_db, nameof(LaborRole), laborRole.Id, ct, executionQueueItemId))
                return UseCaseResponse.Conflict("El Rol Laboral tiene otro cambio pendiente que debe resolverse antes de eliminarlo.");
            laborRole.IsDeleted = true;
            await _db.SaveChangesAsync(ct);
            await WriteDeletionAuditAsync(
                laborRole,
                oldValues,
                new { snapshot = newValues, executionQueueItemId },
                "Se eliminó lógicamente el Rol Laboral sin modificar su estado, sus atributos ni su composición técnica.",
                executionQueueItemId, operationReason, ct);
            if (checkpoint is not null) await checkpoint.CompleteAsync(_db, [], ct);
            await FormalCatalogNotice.CaptureAsync(_db, laborRole, [ExecutionOperationTypes.Delete], [], ct, executionQueueItemId);
            return UseCaseResponse.Ok(new { deleted = true, id = laborRole.PublicId, executionQueueItemId });
        }, cancellationToken, IsolationLevel.Serializable);
    }

    private async Task<UseCaseResponse?> ValidateLaborRoleDeleteBlockersAsync(
        LaborRole laborRole,
        CancellationToken cancellationToken
    )
    {
        var blockers = new List<LifecycleBlocker>();
        await AddBlockerAsync(blockers, nameof(PositionLaborRole), nameof(PositionLaborRole.LaborRoleId),
            _db.PositionLaborRoles.IgnoreQueryFilters().Where(x => !x.IsDeleted && x.LaborRoleId == laborRole.Id).Select(x => x.Id), cancellationToken);
        await AddBlockerAsync(blockers, nameof(OrganizationUnitPositionLaborRole), nameof(OrganizationUnitPositionLaborRole.LaborRoleId),
            _db.OrganizationUnitPositionLaborRoles.IgnoreQueryFilters().Where(x => !x.IsDeleted && x.LaborRoleId == laborRole.Id).Select(x => x.Id), cancellationToken);
        await AddBlockerAsync(blockers, nameof(PersonAdditionalLaborRoleAssignment), nameof(PersonAdditionalLaborRoleAssignment.LaborRoleId),
            _db.PersonAdditionalLaborRoleAssignments.IgnoreQueryFilters().Where(x => !x.IsDeleted && x.LaborRoleId == laborRole.Id).Select(x => x.Id), cancellationToken);
        await AddBlockerAsync(blockers, nameof(ExecutionQueueItem), nameof(ExecutionQueueItem.EntityId),
            ExecutionQueueDependencyQuery.ReadCommitted(_db).AsNoTracking().IgnoreQueryFilters().Where(x =>
                !x.IsDeleted
                && x.EntityType == ModelActionExecutionPolicies.LaborRoleEntityType
                && x.EntityId == laborRole.Id
                && x.JobType == ExecutionQueueTypes.LaborRoleModelApplication
                && (x.Status == ExecutionQueueStatuses.Paused
                    || x.Status == ExecutionQueueStatuses.Scheduled
                    || x.Status == ExecutionQueueStatuses.Queued
                    || x.Status == ExecutionQueueStatuses.Retry
                    || x.Status == ExecutionQueueStatuses.Running))
                .Select(x => x.Id), cancellationToken);
        return blockers.Count == 0
            ? null
            : new UseCaseResponse(UseCaseHttpStatus.Conflict, new
            {
                code = "labor-role-has-direct-dependencies",
                entity = nameof(LaborRole),
                blockers,
                message = "El Rol Laboral tiene relaciones o cambios pendientes que deben resolverse antes de eliminarlo."
            });
    }

    private async Task<LaborRoleDeleteSnapshot> CreateLaborRoleDeleteSnapshotAsync(
        LaborRole laborRole,
        CancellationToken cancellationToken
    )
    {
        var technicalRoleRequirements = await _db.LaborRoleTechnicalRoleRequirements
            .AsNoTracking()
            .IgnoreQueryFilters()
            .Where(x => x.LaborRoleId == laborRole.Id)
            .OrderBy(x => x.Id)
            .Select(x => new LaborRoleTechnicalRequirementDeleteSnapshot(
                nameof(LaborRoleTechnicalRoleRequirement),
                x.Id,
                x.TechnicalRoleId,
                x.IsDeleted))
            .ToArrayAsync(cancellationToken);
        var technicalPermissionRequirements = await _db.LaborRoleTechnicalPermissionRequirements
            .AsNoTracking()
            .IgnoreQueryFilters()
            .Where(x => x.LaborRoleId == laborRole.Id)
            .OrderBy(x => x.Id)
            .Select(x => new LaborRoleTechnicalRequirementDeleteSnapshot(
                nameof(LaborRoleTechnicalPermissionRequirement),
                x.Id,
                x.TechnicalPermissionId,
                x.IsDeleted))
            .ToArrayAsync(cancellationToken);
        return new LaborRoleDeleteSnapshot(
            laborRole.PublicId,
            laborRole.Code,
            laborRole.Name,
            laborRole.Description,
            laborRole.Criticality,
            laborRole.Status,
            laborRole.IsDeleted,
            laborRole.DeletedAt,
            laborRole.DeletedBySysUserId,
            technicalRoleRequirements.Concat(technicalPermissionRequirements).ToArray());
    }

    public async Task<UseCaseResponse> ReadPersonLifecycleImpactAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var person = await _db.Persons.AsNoTracking().SingleOrDefaultAsync(x => x.PublicId == id, cancellationToken);
        if (person is null) return UseCaseResponse.NotFound("No se encontró la Identidad.");
        var user = await _db.SysUsers.AsNoTracking().SingleOrDefaultAsync(x => x.PersonId == person.Id, cancellationToken);
        var assignments = await PersonLifecycleImpact.ReadAssignmentsAsync(_db, person, cancellationToken);
        var accounts = await _db.Accounts.AsNoTracking().Where(x => x.PersonId == person.Id).Select(x => x.Status).ToArrayAsync(cancellationToken);
        var blocked = user is { IsActive: true } ? await ApprovalContinuityPersistence.ReadUnavailableImpactAsync(_db, user.Id, cancellationToken) : [];
        return UseCaseResponse.Ok(new
        {
            user = user is null ? null : new { user.Username, user.IsActive,
                restoresOnReturn = !user.IsActive && !PersonEmploymentStatuses.IsTerminated(person.EmploymentStatus)
                    && await PersonLinkedUserLifecycle.ShouldRestoreAsync(_db, user, person.PublicId, cancellationToken) },
            assignments = assignments.Count == 0 ? null : PersonLifecycleImpact.Describe(assignments),
            blocked,
            deletion = new PersonDeletionImpact(accounts.Length,
                accounts.Any(x => new[] { "Active", "Activo", "Enabled", "Habilitado", "Habilitada" }.Contains(x)))
        });
    }

    public Task<UseCaseResponse> DeletePersonAsync(
        Guid id,
        CancellationToken cancellationToken = default,
        string? operationReason = null,
        string? linkedUserAction = null,
        bool canManageLinkedUser = false,
        Guid? actor = null
    )
        => PrepareGovernedPersonDeleteAsync(id, operationReason, linkedUserAction, canManageLinkedUser, actor, cancellationToken);

    public Task<UseCaseResponse> ApplyDeletePersonByInternalIdAsync(
        long internalId,
        long executionQueueItemId,
        CancellationToken cancellationToken = default
    )
    {
        if (internalId <= 0 || executionQueueItemId <= 0)
        {
            return Task.FromResult(UseCaseResponse.BadRequest("La tarea gobernada no identifica la Identidad que debe eliminar."));
        }
        return ApplyDeletePersonAsync(null, internalId, executionQueueItemId, cancellationToken);
    }

    public async Task<UseCaseResponse> ApplyPersonStateChangeByInternalIdAsync(
        long internalId,
        string afterJson,
        long executionQueueItemId,
        CancellationToken cancellationToken = default
    )
    {
        if (internalId <= 0 || executionQueueItemId <= 0)
        {
            return UseCaseResponse.BadRequest("La tarea gobernada no identifica la Identidad cuyo estado debe aplicar.");
        }

        using var document = JsonDocument.Parse(string.IsNullOrWhiteSpace(afterJson) ? "{}" : afterJson);
        if (document.RootElement.ValueKind != JsonValueKind.Object
            || !document.RootElement.TryGetProperty("EmploymentStatus", out var statusElement)
            || statusElement.ValueKind != JsonValueKind.String
            || string.IsNullOrWhiteSpace(statusElement.GetString()))
        {
            return UseCaseResponse.BadRequest("La propuesta de estado de la Identidad no es válida.");
        }
        var requestedStatus = statusElement.GetString()!.Trim();
        var expectedOperation = IsActivePersonStatus(requestedStatus)
            ? ExecutionOperationTypes.Activate
            : ExecutionOperationTypes.Deactivate;

        return await SataxisEfTransaction.ExecuteAsync(_db, async ct =>
        {
            var person = await _db.Persons.IgnoreQueryFilters().Where(person => !person.CreationPending)
                .FirstOrDefaultAsync(x => x.Id == internalId && !x.IsDeleted, ct);
            if (person is null)
            {
                return UseCaseResponse.NotFound("No se encontró la Identidad que debe aplicar el Worker.");
            }
            var queueItem = await ExecutionQueueDependencyQuery.ReadCommitted(_db).AsNoTracking()
                .FirstOrDefaultAsync(x => x.Id == executionQueueItemId && !x.IsDeleted, ct);
            if (queueItem is null
                || queueItem.EntityId != person.Id
                || !string.Equals(queueItem.EntityType, nameof(Person), StringComparison.Ordinal)
                || !string.Equals(queueItem.OperationType, expectedOperation, StringComparison.Ordinal))
            {
                return UseCaseResponse.Conflict("La tarea gobernada no corresponde al cambio de estado solicitado de la Identidad.");
            }
            var (checkpoint, proposal) = await GovernedUpdateCheckpoint.ReadAsync<PersonUpdateSnapshot>(
                _db, executionQueueItemId, nameof(Person), person.Id, PersonUpdateSnapshot.ContractName, afterJson, ct);
            if (checkpoint?.AppliedAt.HasValue == true)
                return UseCaseResponse.Ok(new { applied = false, reason = "already-applied", executionQueueItemId });
            if (proposal is not null)
            {
                await PersonProfileModelCommand.RequireApprovalAsync(_db, executionQueueItemId, checkpoint!, proposal, ct);
                GovernedUpdateCheckpoint.RequireOriginalVersion(person.RowVersion, proposal.RowVersion);
                await GovernedProfileUpdateValidation.ValidateAsync(_db, person, proposal, ct);
            }
            if (proposal is null && string.Equals(person.EmploymentStatus, requestedStatus, StringComparison.OrdinalIgnoreCase))
            {
                return UseCaseResponse.Ok(new { applied = false, reason = "already-applied", executionQueueItemId });
            }
            if (IsActivePersonStatus(person.EmploymentStatus) == IsActivePersonStatus(requestedStatus))
            {
                return UseCaseResponse.Conflict("El estado actual de la Identidad no coincide con la fotografía aprobada.");
            }

            var previousStatus = person.EmploymentStatus;
            if (proposal is not null)
            {
                await PersonLinkedUserLifecycle.ApplyAsync(_db, _audit, person, PersonLinkedUserLifecycle.Read(queueItem.PayloadJson), ct);
                var linkedUserError = await SysUserIdentityProfileSynchronization.ApplyAsync(
                    _db, person.Id, proposal.Email, string.Join(' ', new[] { proposal.FirstName, proposal.LastName }.Where(x => !string.IsNullOrWhiteSpace(x))), ct);
                if (linkedUserError is not null) return UseCaseResponse.Conflict(linkedUserError);
            }
            proposal?.ApplyTo(person);
            person.EmploymentStatus = requestedStatus;
            person.UpdatedAt = DateTimeOffset.UtcNow;
            if (checkpoint is not null) checkpoint.AppliedAt = person.UpdatedAt;
            await _db.SaveChangesAsync(ct);
            await WriteAuditAsync(
                expectedOperation,
                person,
                checkpoint is null ? new { EmploymentStatus = previousStatus } : JsonSerializer.Deserialize<JsonElement>(checkpoint.BeforeJson),
                checkpoint is null ? new { EmploymentStatus = requestedStatus, ExecutionQueueItemId = executionQueueItemId } : proposal,
                "El Worker aplicó el cambio de estado aprobado de la Identidad sin restaurar asignaciones retiradas.",
                queueItem, ct);
            IReadOnlyList<string> noticeOperations = proposal is null ? [expectedOperation]
                : PersonProfileModelCommand.Operations(JsonSerializer.Deserialize<PersonUpdateSnapshot>(checkpoint!.BeforeJson)!, proposal);
            await FormalCatalogNotice.CaptureAsync(_db, person, noticeOperations, [person.Id], ct, executionQueueItemId);
            return UseCaseResponse.Ok(new { applied = true, executionQueueItemId });
        }, cancellationToken, IsolationLevel.Serializable);
    }

    private async Task<UseCaseResponse> PrepareGovernedPersonDeleteAsync(
        Guid id,
        string? operationReason,
        string? linkedUserAction,
        bool canManageLinkedUser,
        Guid? actor,
        CancellationToken cancellationToken
    )
    {
        return await SataxisEfTransaction.ExecuteAsync(_db, async ct =>
        {
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(_db, ct);
            var requiredPermissions = await CatalogResourcePermissions.RequireAsync(_permissions, nameof(Person), [ExecutionOperationTypes.Delete], ct);
            var person = await _db.Persons.IgnoreQueryFilters().Where(person => !person.CreationPending)
                .FirstOrDefaultAsync(x => x.PublicId == id, ct);
            if (person is null)
            {
                return UseCaseResponse.NotFound("No se encontró la Identidad.");
            }
            if (person.IsDeleted)
            {
                return UseCaseResponse.Ok(new { deleted = false, id = person.PublicId, reason = "already-deleted" });
            }
            if (await GovernedCatalogCommand.PendingAsync(_db, nameof(Person), person.Id, ct))
                return UseCaseResponse.Conflict("La Identidad tiene otro cambio pendiente que debe resolverse antes de eliminarla.");

            PersonLinkedUserLifecycle? linkedUser;
            try { linkedUser = await PersonLinkedUserLifecycle.PrepareAsync(_db, person, null, true, linkedUserAction, canManageLinkedUser, actor, ct, _permissions); }
            catch (System.ComponentModel.DataAnnotations.ValidationException error) { return UseCaseResponse.Conflict(error.Message); }
            var definition = await PersonDeletionDefinition.CaptureAsync(_db, person.Id, ct);
            var blockingResponse = await ValidatePersonDeleteBlockersAsync(person, ct, linkedUser?.UserId, includeAssignments: false);
            if (blockingResponse is not null)
            {
                return blockingResponse;
            }

            var scopes = definition.Scopes(linkedUser);
            var requirements = await OperationReasonPolicyResolver.ResolveAsync(_db, scopes, false, ct);
            string? reason;
            try { reason = OperationReasonRules.NormalizeAndValidate(operationReason, requirements.EffectiveMode); }
            catch (System.ComponentModel.DataAnnotations.ValidationException error) { return UseCaseResponse.BadRequest(error.Message); }

            var before = Snapshot(person);
            var after = before with { IsDeleted = true };
            var prepared = await _tasks.PrepareEntityAsync(
                new PrepareEntityAccessChangeTaskRequest(
                    ModelActionExecutionPolicies.PersonEntityType,
                    person.Id,
                    ExecutionQueueTypes.FormalOrganizationLifecycle,
                    ExecutionOperationTypes.Delete,
                    "Eliminar Identidad",
                    reason,
                    JsonSerializer.Serialize(before),
                    JsonSerializer.Serialize(after),
                    new[] { person.Id },
                    Execute: true,
                    DryRun: false, OperationTypes: scopes.Select(x => x.OperationType).Distinct().ToArray(),
                    PolicyScopes: scopes,
                    OperationVariant: PersonDeletionDefinition.Variant,
                    ModelDefinitionJson: JsonSerializer.Serialize(definition),
                    ApprovalTargetScopes: definition.Targets(),
                    LinkedUserCommandJson: linkedUser is null ? null : JsonSerializer.Serialize(linkedUser),
                    RequiredResourcePermissionKeys: _permissions is not null && linkedUser is not null
                        ? [.. requiredPermissions ?? [], .. linkedUser.RequiredPermissions()] : requiredPermissions),
                ct);
            await CaptureDeletionAsync(person, prepared, ct);
            if (prepared.Value is AccessChangeTaskDto task)
                await _audit.WriteCapturedOperationReasonAsync("RequestPersonDeletion", nameof(Person), person.PublicId,
                    before, new { After = after, TaskId = task.Id }, reason ?? string.Empty,
                    requirements.EffectiveMode == OperationReasonMode.Required, ct,
                    module: "IAM", category: "Identidades", message: "Se solicitó la eliminación de la Identidad.");
            return prepared;
        }, cancellationToken, IsolationLevel.Serializable);
    }

    private async Task<UseCaseResponse> ApplyDeletePersonAsync(
        Guid? publicId,
        long? internalId,
        long? executionQueueItemId,
        CancellationToken cancellationToken,
        string? operationReason = null
    )
    {
        return await SataxisEfTransaction.ExecuteAsync(_db, async ct =>
        {
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(_db, ct);
            var person = publicId.HasValue
                ? await _db.Persons.IgnoreQueryFilters().Where(person => !person.CreationPending)
                    .FirstOrDefaultAsync(x => x.PublicId == publicId.Value, ct)
                : await _db.Persons.IgnoreQueryFilters().Where(person => !person.CreationPending)
                    .FirstOrDefaultAsync(x => x.Id == internalId!.Value, ct);
            if (person is null)
            {
                return UseCaseResponse.NotFound("No se encontró la Identidad.");
            }
            await _db.Entry(person).ReloadAsync(ct);
            var oldValues = Snapshot(person);
            var newValues = oldValues with { IsDeleted = true };
            var payload = executionQueueItemId.HasValue ? await ExecutionQueueDependencyQuery.ReadCommitted(_db).AsNoTracking()
                .Where(x => x.Id == executionQueueItemId.Value).Select(x => x.PayloadJson).SingleAsync(ct) : null;
            var linkedUser = payload is not null ? PersonLinkedUserLifecycle.Read(payload) : null;
            var definition = payload is not null ? PersonDeletionDefinition.Read(payload) : null;
            var scopes = definition?.Scopes(linkedUser) ?? PersonProfileModelCommand.Scopes([ExecutionOperationTypes.Delete], linkedUser);
            var checkpoint = await ReadDeletionAsync(person, executionQueueItemId, oldValues, newValues, ct,
                scopes.Select(x => x.OperationType).Distinct().ToArray());
            if (definition is not null || linkedUser is not null) checkpoint!.RequirePolicyScopes(scopes);
            if (checkpoint?.Applied == true)
                return UseCaseResponse.Ok(new { Outcome = "Completed", deleted = false, id = person.PublicId, executionQueueItemId, reason = "already-applied" });
            if (person.IsDeleted && !executionQueueItemId.HasValue)
            {
                return UseCaseResponse.Ok(new { Outcome = "Completed", deleted = false, id = person.PublicId, executionQueueItemId, reason = "already-deleted" });
            }
            if (await GovernedCatalogCommand.PendingAsync(_db, nameof(Person), person.Id, ct, executionQueueItemId))
                return UseCaseResponse.Conflict("La Identidad tiene otro cambio pendiente que debe resolverse antes de eliminarla.");

            if (definition is not null)
            {
                if (definition.PersonId != person.Id || !executionQueueItemId.HasValue)
                    return UseCaseResponse.Conflict("La definición de eliminación no corresponde a esta Identidad.");
                var snapshot = await _db.AccessChangeEntitySnapshots.SingleAsync(x => x.ExecutionQueueItemId == executionQueueItemId && !x.IsDeleted, ct);
                var state = System.Text.Json.Nodes.JsonNode.Parse(snapshot.ApplicationCheckpointJson ?? "{}")!.AsObject();
                var started = state[PersonDeletionDefinition.CleanupKey]?.GetValue<bool>() == true;
                if (!started) await definition.RequireCurrentAsync(_db, ct);
                var accounts = definition.Accounts.Length == 0 ? new PersonDeletionAccountResult([], false)
                    : await (_personAccounts ?? throw new InvalidOperationException("El servicio de Cuentas es obligatorio para eliminar una Identidad con Cuentas."))
                        .RetirePersonDeletionAccountsByInternalIdAsync(person.Id, definition.Accounts.Select(x => x.Id).ToArray(), executionQueueItemId.Value, ct);
                if (!started)
                {
                    await PersonEmploymentTermination.ApplyCapturedAsync(_db, _audit, person, executionQueueItemId.Value, definition.AssignmentsJson, ct);
                    state[PersonDeletionDefinition.CleanupKey] = true;
                    snapshot.ApplicationCheckpointJson = state.ToJsonString();
                    await _db.SaveChangesAsync(ct);
                }
                if (accounts.RequiresAttention)
                    return UseCaseResponse.Conflict("La eliminación conserva sus retiros aplicados. Hay revocaciones que requieren atención; resuélvalas y reintente esta tarea.");
                if (accounts.PendingAccessTaskIds.Length > 0)
                    return UseCaseResponse.Accepted(new PersonDeletionProgress(PersonDeletionProgress.Waiting,
                        "Eliminación de Identidad en curso: esperando aprobaciones, ejecución y verificación de los retiros de Cuentas.", accounts.PendingAccessTaskIds));
                if (await _db.Accounts.IgnoreQueryFilters().AnyAsync(x => !x.IsDeleted && x.PersonId == person.Id, ct)
                    || await _db.ApplicationConnectorAccountRecipients.IgnoreQueryFilters().AnyAsync(x => !x.IsDeleted && x.PersonId == person.Id, ct))
                    return UseCaseResponse.Conflict("Todavía hay Cuentas o receptores sin retirar. Revise las tareas de la eliminación y reintente.");
            }
            var blockingResponse = await ValidatePersonDeleteBlockersAsync(person, ct, linkedUser?.UserId);
            if (blockingResponse is not null)
            {
                return blockingResponse;
            }

            if (!executionQueueItemId.HasValue)
            {
                var requirements = await OperationReasonPolicyResolver.ResolveAsync(_db,
                    [new(nameof(Person), ExecutionOperationTypes.Delete)], false, ct);
                try { operationReason = OperationReasonRules.NormalizeAndValidate(operationReason, requirements.EffectiveMode); }
                catch (System.ComponentModel.DataAnnotations.ValidationException error) { return UseCaseResponse.BadRequest(error.Message); }
            }

            await PersonLinkedUserLifecycle.ApplyAsync(_db, _audit, person, linkedUser, ct);
            person.IsDeleted = true;
            await _db.SaveChangesAsync(ct);
            await WriteDeletionAuditAsync(person, oldValues, new { snapshot = newValues, executionQueueItemId },
                "Se eliminó lógicamente la Identidad, conservando sus datos e historia y finalizando las dependencias incluidas en la propuesta.",
                executionQueueItemId, operationReason, ct);
            if (checkpoint is not null) await checkpoint.CompleteAsync(_db, [], ct);
            await FormalCatalogNotice.CaptureAsync(_db, person, [ExecutionOperationTypes.Delete], [], ct, executionQueueItemId);
            return UseCaseResponse.Ok(new { Outcome = "Completed", deleted = true, id = person.PublicId, executionQueueItemId });
        }, cancellationToken, IsolationLevel.Serializable);
    }

    private async Task<UseCaseResponse?> ValidatePersonDeleteBlockersAsync(
        Person person,
        CancellationToken cancellationToken,
        Guid? coordinatedUserId = null,
        bool includeAssignments = true
    )
    {
        var now = DateTimeOffset.UtcNow;
        var today = DateTime.UtcNow.Date;
        var activeStatuses = new[] { "Active", "Activo", "Enabled", "Habilitado", "Habilitada" };
        var closedAgileAssignmentStatuses = new[]
        {
            "Removed", "Retirado", "Revoked", "Revocado", "Cancelled", "Cancelado", "Expired", "Vencido"
        };
        var blockers = new List<LifecycleBlocker>();

        if (includeAssignments) {
        await AddBlockerAsync(blockers, "Account", "PersonId",
            _db.Accounts.IgnoreQueryFilters()
                .Where(x => !x.IsDeleted && x.PersonId == person.Id && activeStatuses.Contains(x.Status)
                    && (!x.ExpiresAt.HasValue || x.ExpiresAt > now))
                .Select(x => x.Id), cancellationToken);
        await AddBlockerAsync(blockers, nameof(ApplicationConnectorAccountRecipient), nameof(ApplicationConnectorAccountRecipient.PersonId),
            _db.ApplicationConnectorAccountRecipients.IgnoreQueryFilters()
                .Where(x => !x.IsDeleted && x.PersonId == person.Id && activeStatuses.Contains(x.Status))
                .Select(x => x.Id), cancellationToken);
        await AddBlockerAsync(blockers, nameof(PersonOrganizationalAssignment), nameof(PersonOrganizationalAssignment.PersonId),
            _db.PersonOrganizationalAssignments.IgnoreQueryFilters()
                .Where(x => !x.IsDeleted && x.PersonId == person.Id && (!x.ValidTo.HasValue || x.ValidTo > now))
                .Select(x => x.Id), cancellationToken);
        await AddBlockerAsync(blockers, nameof(PersonAdditionalLaborRoleAssignment), nameof(PersonAdditionalLaborRoleAssignment.PersonId),
            _db.PersonAdditionalLaborRoleAssignments.IgnoreQueryFilters()
                .Where(x => !x.IsDeleted && x.PersonId == person.Id && activeStatuses.Contains(x.Status)
                    && (!x.ValidTo.HasValue || x.ValidTo > now))
                .Select(x => x.Id), cancellationToken);
        await AddBlockerAsync(blockers, "PersonAgileRoleAssignment", "PersonId",
            _db.PersonAgileRoleAssignments.IgnoreQueryFilters()
                .Where(x => !x.IsDeleted && x.PersonId == person.Id
                    && !closedAgileAssignmentStatuses.Contains(x.Status)
                    && !x.RemovalCompletedAt.HasValue
                    && (!x.EndDate.HasValue || x.EndDate >= today))
                .Select(x => x.Id), cancellationToken);

        }
        await AddBlockerAsync(blockers, "SysUser", "PersonId",
            _db.SysUsers.IgnoreQueryFilters()
                .Where(x => !x.IsDeleted && x.PersonId == person.Id && x.IsActive && x.PublicId != coordinatedUserId)
                .Select(x => x.Id), cancellationToken);
        return blockers.Count == 0
            ? null
            : new UseCaseResponse(UseCaseHttpStatus.Conflict, new
            {
                code = "person-has-direct-dependencies",
                entity = nameof(Person),
                blockers,
                message = "La Identidad tiene relaciones directas vigentes que deben resolverse antes de eliminarla."
            });
    }

    public Task<UseCaseResponse> DeleteOrganizationUnitTypeAsync(
        Guid id,
        CancellationToken cancellationToken = default,
        string? operationReason = null
    )
    {
        if (LocalModelChangeCatalog.SubmissionKey(_tasks) is Guid key)
            return DeleteLocalOrganizationUnitTypeAsync(id, operationReason, key, cancellationToken);
        return SataxisEfTransaction.ExecuteAsync(_db, async ct =>
        {
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(_db, ct);
            await RequireOrganizationUnitTypeDeletionAsync(ct);
            if (await _db.OrganizationUnitTypes.IgnoreQueryFilters().AnyAsync(x => x.PublicId == id && !x.IsDeleted, ct))
            {
                var requirements = await OperationReasonPolicyResolver.ResolveAsync(_db,
                    [new(nameof(OrganizationUnitType), ExecutionOperationTypes.Delete)], false, ct);
                operationReason = OperationReasonRules.NormalizeAndValidate(operationReason, requirements.EffectiveMode);
            }
            var mode = await _tasks.ResolveActionExecutionModeAsync(
                ModelActionExecutionPolicies.OrganizationUnitTypeEntityType, ExecutionOperationTypes.Delete, ct);
            return string.Equals(mode, ActionExecutionModes.Immediate, StringComparison.OrdinalIgnoreCase)
                ? await ApplyDeleteOrganizationUnitTypeAsync(id, null, null, ct, operationReason)
                : await PrepareGovernedOrganizationUnitTypeDeleteAsync(id, operationReason, ct);
        }, cancellationToken, IsolationLevel.Serializable);
    }

    public Task<UseCaseResponse> ApplyDeleteOrganizationUnitTypeByInternalIdAsync(
        long internalId,
        long executionQueueItemId,
        CancellationToken cancellationToken = default
    )
    {
        if (internalId <= 0 || executionQueueItemId <= 0)
        {
            return Task.FromResult(UseCaseResponse.BadRequest("La tarea gobernada no identifica la Unidad Organizativa que debe eliminar."));
        }
        return ApplyDeleteOrganizationUnitTypeAsync(null, internalId, executionQueueItemId, cancellationToken);
    }

    internal async Task<UseCaseResponse> DeleteLocalOrganizationUnitTypeAsync(Guid id, string? operationReason, Guid submissionKey, CancellationToken ct)
    {
        var requirements = await OperationReasonPolicyResolver.ResolveAsync(_db,
            [new(nameof(OrganizationUnitType), ExecutionOperationTypes.Delete)], false, ct);
        var reason = OperationReasonRules.NormalizeAndValidate(operationReason, requirements.EffectiveMode);
        var result = await PrepareGovernedOrganizationUnitTypeDeleteAsync(id, reason, ct, submissionKey);
        return await ((AccessChangeTaskApplicationService)_tasks).FinishLocalDeletionAsync(result, ct);
    }

    internal Task<string> ApplyLocalOrganizationUnitTypeDeletionAsync(ModelChangeRequest request, CancellationToken ct)
        => LocalCatalogDeletion.ConfirmAsync<OrganizationUnitType>(_db, request,
            () => ApplyDeleteOrganizationUnitTypeAsync(null, request.EntityId, null, ct, local: request), ct);

    private async Task<UseCaseResponse> PrepareGovernedOrganizationUnitTypeDeleteAsync(
        Guid id,
        string? operationReason,
        CancellationToken cancellationToken,
        Guid? submissionKey = null
    )
    {
        return await SataxisEfTransaction.ExecuteAsync(_db, async ct =>
        {
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(_db, ct);
            var requiredPermissions = await RequireOrganizationUnitTypeDeletionAsync(ct);
            var type = await _db.OrganizationUnitTypes.IgnoreQueryFilters()
                .FirstOrDefaultAsync(x => x.PublicId == id, ct);
            if (type is null)
            {
                return UseCaseResponse.NotFound("No se encontró el OrganizationUnitType.");
            }
            if (type.IsDeleted)
            {
                return UseCaseResponse.Ok(new { deleted = false, id = type.PublicId, reason = "already-deleted" });
            }

            if (await GovernedCatalogCommand.PendingAsync(_db, nameof(OrganizationUnitType), type.Id, ct))
                return UseCaseResponse.Conflict("El Tipo de Unidad tiene otro cambio pendiente; debe resolverse antes de eliminar.");

            var blockingResponse = await ValidateOrganizationUnitTypeDeleteBlockersAsync(type, ct);
            if (blockingResponse is not null)
            {
                return blockingResponse;
            }

            var before = Snapshot(type);
            var after = before with { IsDeleted = true };
            var prepared = await LocalCatalogDeletion.PrepareAsync(_tasks, type, submissionKey,
                new PrepareEntityAccessChangeTaskRequest(
                    ModelActionExecutionPolicies.OrganizationUnitTypeEntityType,
                    type.Id,
                    ExecutionQueueTypes.FormalOrganizationLifecycle,
                    ExecutionOperationTypes.Delete,
                    "Eliminar tipo de Unidad Organizativa",
                    operationReason,
                    JsonSerializer.Serialize(before),
                    JsonSerializer.Serialize(after),
                    Array.Empty<long>(),
                    Execute: true,
                    DryRun: false,
                    OperationVariant: "CatalogDeletion",
                    RequiredResourcePermissionKeys: requiredPermissions),
                ct);
            if ((int)prepared.Status >= 400) return prepared;
            if (prepared.Value is not AccessChangeTaskDto task)
                throw new InvalidOperationException("No se pudo registrar la baja del Tipo de Unidad Organizativa.");
            if (submissionKey is null)
            {
                var taskId = await ExecutionQueueDependencyQuery.ReadCommitted(_db).AsNoTracking()
                    .Where(x => x.PublicId == task.Id).Select(x => x.Id).SingleAsync(ct);
                var checkpoint = await _db.AccessChangeEntitySnapshots.SingleAsync(x => x.ExecutionQueueItemId == taskId && !x.IsDeleted, ct);
                if (checkpoint.ApplicationCheckpointJson is null)
                    await GovernedCommandApplicationCheckpoint.CaptureAsync<OrganizationUnitType>(_db, taskId, type.Id, ct);
            }
            return prepared;
        }, cancellationToken, IsolationLevel.Serializable);
    }

    private async Task<IReadOnlyList<string>?> RequireOrganizationUnitTypeDeletionAsync(CancellationToken ct)
    {
        if (_permissions is null) return null;
        string[] keys = [OrganizationUnitTypePermissions.Read, OrganizationUnitTypePermissions.Delete];
        await _permissions.RequireAsync(keys, ct);
        return keys;
    }

    private async Task<UseCaseResponse> ApplyDeleteOrganizationUnitTypeAsync(
        Guid? publicId,
        long? internalId,
        long? executionQueueItemId,
        CancellationToken cancellationToken,
        string? operationReason = null,
        ModelChangeRequest? local = null
    )
    {
        return await SataxisEfTransaction.ExecuteAsync(_db, async ct =>
        {
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(_db, ct);
            var type = publicId.HasValue
                ? await _db.OrganizationUnitTypes.IgnoreQueryFilters()
                    .FirstOrDefaultAsync(x => x.PublicId == publicId.Value, ct)
                : await _db.OrganizationUnitTypes.IgnoreQueryFilters()
                    .FirstOrDefaultAsync(x => x.Id == internalId!.Value, ct);
            if (type is null)
            {
                return UseCaseResponse.NotFound("No se encontró el OrganizationUnitType.");
            }
            await _db.Entry(type).ReloadAsync(ct);
            var blockingResponse = type.IsDeleted ? null : await ValidateOrganizationUnitTypeDeleteBlockersAsync(type, ct);
            if (blockingResponse is not null)
            {
                return blockingResponse;
            }

            var oldValues = Snapshot(type);
            LocalCatalogDeletion.Require(local, type, oldValues, oldValues with { IsDeleted = true });
            var checkpoint = local is null ? await ReadDeletionAsync(type, executionQueueItemId, oldValues, oldValues with { IsDeleted = true }, ct) : null;
            if (checkpoint?.Applied == true) return UseCaseResponse.Ok(new { deleted = false, id = type.PublicId, executionQueueItemId, reason = "already-deleted" });
            if (await GovernedCatalogCommand.PendingAsync(_db, nameof(OrganizationUnitType), type.Id, ct, executionQueueItemId))
                return UseCaseResponse.Conflict("El Tipo de Unidad tiene otro cambio pendiente; debe resolverse antes de eliminarlo.");
            if (type.IsDeleted)
                return UseCaseResponse.Ok(new { deleted = false, id = type.PublicId, executionQueueItemId, reason = "already-deleted" });
            _db.OrganizationUnitTypes.Remove(type);
            await _db.SaveChangesAsync(ct);
            await WriteDeletionAuditAsync(type, oldValues, new { snapshot = Snapshot(type), executionQueueItemId },
                "Se eliminó lógicamente el tipo de unidad sin cambiar su estado, sus datos ni sus relaciones.",
                executionQueueItemId, operationReason, ct, local);
            if (checkpoint is not null) await checkpoint.CompleteAsync(_db, [], ct);
            await CatalogModelNotice.PublishAppliedAsync(_db, type, [ExecutionOperationTypes.Delete], ct, executionQueueItemId, request: local);
            return UseCaseResponse.Ok(new { deleted = true, id = type.PublicId, executionQueueItemId });
        }, cancellationToken, IsolationLevel.Serializable);
    }

    private async Task<UseCaseResponse?> ValidateOrganizationUnitTypeDeleteBlockersAsync(
        OrganizationUnitType type,
        CancellationToken cancellationToken
    )
    {
        var blockers = new List<LifecycleBlocker>();
        if (await ExecutionQueueDependencyQuery.ReadCommitted(_db).AsNoTracking().IgnoreQueryFilters().AnyAsync(x => !x.IsDeleted
                && x.EntityType == nameof(OrganizationUnitType) && x.EntityId == type.Id && x.OperationType != ExecutionOperationTypes.Delete
                && (x.Status == ExecutionQueueStatuses.Paused || x.Status == ExecutionQueueStatuses.Scheduled
                    || x.Status == ExecutionQueueStatuses.Queued || x.Status == ExecutionQueueStatuses.Retry
                    || x.Status == ExecutionQueueStatuses.Running || x.Status == ExecutionQueueStatuses.Failed), cancellationToken))
            return new(UseCaseHttpStatus.Conflict, new { message = "El Tipo de Unidad Organizativa tiene un cambio pendiente; espere su resolución antes de eliminarlo." });
        await AddBlockerAsync(blockers, nameof(OrganizationUnit), nameof(OrganizationUnit.OrganizationUnitTypeId),
            _db.OrganizationUnits.IgnoreQueryFilters()
                .Where(x => !x.IsDeleted && x.OrganizationUnitTypeId == type.Id)
                .Select(x => x.Id), cancellationToken);
        return blockers.Count == 0
            ? null
            : new UseCaseResponse(UseCaseHttpStatus.Conflict, new
            {
                code = "organization-unit-type-has-direct-dependencies",
                entity = nameof(OrganizationUnitType),
                blockers,
                message = "El tipo de unidad tiene Unidades Organizativas relacionadas que deben resolverse antes de eliminarlo."
            });
    }

    public Task<UseCaseResponse> DeleteBusinessProcessAsync(
        Guid id,
        CancellationToken cancellationToken = default,
        string? operationReason = null
    )
    {
        if (LocalModelChangeCatalog.SubmissionKey(_tasks) is Guid key)
            return DeleteLocalBusinessProcessAsync(id, operationReason, key, cancellationToken);
        return SataxisEfTransaction.ExecuteAsync(_db, async ct =>
        {
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(_db, ct);
            await CatalogResourcePermissions.RequireAsync(_permissions, nameof(BusinessProcess), [ExecutionOperationTypes.Delete], ct);
            if (await _db.BusinessProcesses.IgnoreQueryFilters().AnyAsync(x => x.PublicId == id && !x.IsDeleted, ct))
            {
                var requirements = await OperationReasonPolicyResolver.ResolveAsync(_db,
                    [new(nameof(BusinessProcess), ExecutionOperationTypes.Delete)], false, ct);
                operationReason = OperationReasonRules.NormalizeAndValidate(operationReason, requirements.EffectiveMode);
            }
            var mode = await _tasks.ResolveActionExecutionModeAsync(
                ModelActionExecutionPolicies.BusinessProcessEntityType, ExecutionOperationTypes.Delete, ct);
            return string.Equals(mode, ActionExecutionModes.Immediate, StringComparison.OrdinalIgnoreCase)
                ? await ApplyDeleteBusinessProcessAsync(id, null, null, ct, operationReason)
                : await PrepareGovernedBusinessProcessDeleteAsync(id, operationReason, ct);
        }, cancellationToken, IsolationLevel.Serializable);
    }

    public Task<UseCaseResponse> ApplyDeleteBusinessProcessByInternalIdAsync(
        long internalId,
        long executionQueueItemId,
        CancellationToken cancellationToken = default
    )
    {
        if (internalId <= 0 || executionQueueItemId <= 0)
        {
            return Task.FromResult(UseCaseResponse.BadRequest("La tarea gobernada no identifica el Proceso de Negocio que debe eliminar."));
        }
        return ApplyDeleteBusinessProcessAsync(null, internalId, executionQueueItemId, cancellationToken);
    }

    internal async Task<UseCaseResponse> DeleteLocalBusinessProcessAsync(Guid id, string? operationReason, Guid submissionKey, CancellationToken ct)
    {
        var requirements = await OperationReasonPolicyResolver.ResolveAsync(_db,
            [new(nameof(BusinessProcess), ExecutionOperationTypes.Delete)], false, ct);
        var reason = OperationReasonRules.NormalizeAndValidate(operationReason, requirements.EffectiveMode);
        var result = await PrepareGovernedBusinessProcessDeleteAsync(id, reason, ct, submissionKey);
        return await ((AccessChangeTaskApplicationService)_tasks).FinishLocalDeletionAsync(result, ct);
    }

    internal Task<string> ApplyLocalBusinessProcessDeletionAsync(ModelChangeRequest request, CancellationToken ct)
        => LocalCatalogDeletion.ConfirmAsync<BusinessProcess>(_db, request,
            () => ApplyDeleteBusinessProcessAsync(null, request.EntityId, null, ct, local: request), ct);

    private async Task<UseCaseResponse> PrepareGovernedBusinessProcessDeleteAsync(
        Guid id,
        string? operationReason,
        CancellationToken cancellationToken,
        Guid? submissionKey = null
    )
    {
        return await SataxisEfTransaction.ExecuteAsync(_db, async ct =>
        {
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(_db, ct);
            var requiredPermissions = await CatalogResourcePermissions.RequireAsync(_permissions, nameof(BusinessProcess),
                [ExecutionOperationTypes.Delete], ct);
            var process = await _db.BusinessProcesses.IgnoreQueryFilters()
                .FirstOrDefaultAsync(x => x.PublicId == id, ct);
            if (process is null)
            {
                return UseCaseResponse.NotFound("No se encontró el BusinessProcess.");
            }
            if (process.IsDeleted)
            {
                return UseCaseResponse.Ok(new { deleted = false, id = process.PublicId, reason = "already-deleted" });
            }

            if (await GovernedCatalogCommand.PendingAsync(_db, nameof(BusinessProcess), process.Id, ct))
                return UseCaseResponse.Conflict("El Proceso de Negocio tiene otro cambio pendiente; debe resolverse antes de eliminar.");

            var blockingResponse = await ValidateBusinessProcessDeleteBlockersAsync(process, ct);
            if (blockingResponse is not null)
            {
                return blockingResponse;
            }

            var before = Snapshot(process);
            var after = before with { IsDeleted = true };
            var prepared = await LocalCatalogDeletion.PrepareAsync(_tasks, process, submissionKey,
                new PrepareEntityAccessChangeTaskRequest(
                    ModelActionExecutionPolicies.BusinessProcessEntityType,
                    process.Id,
                    ExecutionQueueTypes.FormalOrganizationLifecycle,
                    ExecutionOperationTypes.Delete,
                    "Eliminar Proceso de Negocio",
                    operationReason,
                    JsonSerializer.Serialize(before),
                    JsonSerializer.Serialize(after),
                    Array.Empty<long>(),
                    Execute: true,
                    DryRun: false,
                    OperationVariant: "CatalogDeletion",
                    RequiredResourcePermissionKeys: requiredPermissions),
                ct);
            if ((int)prepared.Status >= 400) return prepared;
            if (prepared.Value is not AccessChangeTaskDto task)
                throw new InvalidOperationException("No se pudo registrar la baja del Proceso de Negocio.");
            if (submissionKey is null)
            {
                var taskId = await ExecutionQueueDependencyQuery.ReadCommitted(_db).AsNoTracking()
                    .Where(x => x.PublicId == task.Id).Select(x => x.Id).SingleAsync(ct);
                var checkpoint = await _db.AccessChangeEntitySnapshots.SingleAsync(x => x.ExecutionQueueItemId == taskId && !x.IsDeleted, ct);
                if (checkpoint.ApplicationCheckpointJson is null)
                    await GovernedCommandApplicationCheckpoint.CaptureAsync<BusinessProcess>(_db, taskId, process.Id, ct);
            }
            return prepared;
        }, cancellationToken, IsolationLevel.Serializable);
    }

    private async Task<UseCaseResponse> ApplyDeleteBusinessProcessAsync(
        Guid? publicId,
        long? internalId,
        long? executionQueueItemId,
        CancellationToken cancellationToken,
        string? operationReason = null,
        ModelChangeRequest? local = null
    )
    {
        return await SataxisEfTransaction.ExecuteAsync(_db, async ct =>
        {
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(_db, ct);
            var process = publicId.HasValue
                ? await _db.BusinessProcesses.IgnoreQueryFilters()
                    .FirstOrDefaultAsync(x => x.PublicId == publicId.Value, ct)
                : await _db.BusinessProcesses.IgnoreQueryFilters()
                    .FirstOrDefaultAsync(x => x.Id == internalId!.Value, ct);
            if (process is null)
            {
                return UseCaseResponse.NotFound("No se encontró el BusinessProcess.");
            }
            await _db.Entry(process).ReloadAsync(ct);
            var blockingResponse = process.IsDeleted ? null : await ValidateBusinessProcessDeleteBlockersAsync(process, ct);
            if (blockingResponse is not null)
            {
                return blockingResponse;
            }

            var oldValues = Snapshot(process);
            LocalCatalogDeletion.Require(local, process, oldValues, oldValues with { IsDeleted = true });
            var checkpoint = local is null ? await ReadDeletionAsync(process, executionQueueItemId, oldValues, oldValues with { IsDeleted = true }, ct) : null;
            if (checkpoint?.Applied == true) return UseCaseResponse.Ok(new { deleted = false, id = process.PublicId, executionQueueItemId, reason = "already-deleted" });
            if (await GovernedCatalogCommand.PendingAsync(_db, nameof(BusinessProcess), process.Id, ct, executionQueueItemId))
                return UseCaseResponse.Conflict("El Proceso de Negocio tiene otro cambio pendiente; debe resolverse antes de eliminarlo.");
            if (process.IsDeleted)
                return UseCaseResponse.Ok(new { deleted = false, id = process.PublicId, executionQueueItemId, reason = "already-deleted" });
            _db.BusinessProcesses.Remove(process);
            await _db.SaveChangesAsync(ct);
            await WriteDeletionAuditAsync(process, oldValues, new { snapshot = Snapshot(process), executionQueueItemId },
                "Se eliminó lógicamente el Proceso de Negocio sin cambiar su estado, sus datos ni sus relaciones.",
                executionQueueItemId, operationReason, ct, local);
            if (checkpoint is not null) await checkpoint.CompleteAsync(_db, [], ct);
            await CatalogModelNotice.PublishAppliedAsync(_db, process, [ExecutionOperationTypes.Delete], ct, executionQueueItemId, request: local);
            return UseCaseResponse.Ok(new { deleted = true, id = process.PublicId, executionQueueItemId });
        }, cancellationToken, IsolationLevel.Serializable);
    }

    private async Task<UseCaseResponse?> ValidateBusinessProcessDeleteBlockersAsync(
        BusinessProcess process,
        CancellationToken cancellationToken
    )
    {
        var blockers = new List<LifecycleBlocker>();
        if (await ExecutionQueueDependencyQuery.ReadCommitted(_db).AsNoTracking().IgnoreQueryFilters().AnyAsync(x => !x.IsDeleted
                && x.EntityType == nameof(BusinessProcess) && x.EntityId == process.Id && x.OperationType != ExecutionOperationTypes.Delete
                && (x.Status == ExecutionQueueStatuses.Paused || x.Status == ExecutionQueueStatuses.Scheduled
                    || x.Status == ExecutionQueueStatuses.Queued || x.Status == ExecutionQueueStatuses.Retry
                    || x.Status == ExecutionQueueStatuses.Running || x.Status == ExecutionQueueStatuses.Failed), cancellationToken))
            return new(UseCaseHttpStatus.Conflict, new { message = "El Proceso de Negocio tiene un cambio pendiente; espere su resolución antes de eliminarlo." });
        await AddBlockerAsync(
            blockers,
            nameof(AgileTribeBusinessProcess),
            nameof(AgileTribeBusinessProcess.BusinessProcessId),
            _db.AgileTribeBusinessProcesses.IgnoreQueryFilters()
                .Where(x => !x.IsDeleted && x.BusinessProcessId == process.Id)
                .Select(x => x.Id),
            cancellationToken);
        await AddBlockerAsync(
            blockers,
            nameof(BusinessApplicationBusinessProcess),
            nameof(BusinessApplicationBusinessProcess.BusinessProcessId),
            _db.BusinessApplicationBusinessProcesses.IgnoreQueryFilters()
                .Where(x => !x.IsDeleted && x.BusinessProcessId == process.Id)
                .Select(x => x.Id),
            cancellationToken);
        return blockers.Count == 0
            ? null
            : new UseCaseResponse(UseCaseHttpStatus.Conflict, new
            {
                code = "business-process-has-direct-dependencies",
                entity = nameof(BusinessProcess),
                blockers,
                message = "El Proceso de Negocio tiene Tribes o Aplicaciones relacionadas que deben resolverse antes de eliminarlo."
            });
    }

    public async Task<UseCaseResponse?> ValidateCostCenterAsync(
        CostCenter input,
        long? currentId = null,
        IReadOnlyCollection<long>? finalPersonIds = null,
        CancellationToken cancellationToken = default
    )
    {
        input.Code = input.Code.Trim();
        input.Name = input.Name.Trim();
        input.Status = input.Status.Trim();

        if (string.IsNullOrWhiteSpace(input.Code) || string.IsNullOrWhiteSpace(input.Name))
        {
            return UseCaseResponse.BadRequest("El código y el nombre del centro de costo son obligatorios.");
        }
        if (input.Status is not ("Active" or "Inactive"))
        {
            return UseCaseResponse.BadRequest("El estado del centro de costo debe ser Active o Inactive.");
        }
        if (input.CompanyId.HasValue && !await _db.Companies.AnyAsync(
                x => x.Id == input.CompanyId.Value && !x.IsDeleted,
                cancellationToken))
        {
            return UseCaseResponse.Conflict("La Empresa del centro de costo está eliminada o no existe.");
        }
        if (await _db.CostCenters.IgnoreQueryFilters().AnyAsync(
                x => !x.IsDeleted
                    && (!currentId.HasValue || x.Id != currentId.Value)
                    && x.CompanyId == input.CompanyId
                    && x.Code == input.Code,
                cancellationToken))
        {
            return UseCaseResponse.Conflict("Ya existe otro centro de costo vigente con el mismo código en el ámbito indicado.");
        }

        if (!currentId.HasValue)
        {
            return null;
        }

        var current = await _db.CostCenters.IgnoreQueryFilters()
            .AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == currentId.Value && !x.IsDeleted, cancellationToken);
        if (current is null)
        {
            return UseCaseResponse.NotFound("No se encontró el centro de costo.");
        }

        if (current.Status == "Active" && input.Status == "Inactive")
        {
            var activeStatuses = new[] { "Active", "Activo", "Enabled", "Habilitado", "Habilitada" };
            if (finalPersonIds is null)
            {
                if (await _db.Persons.IgnoreQueryFilters().AnyAsync(
                        x => !x.IsDeleted && x.CostCenterId == current.Id && activeStatuses.Contains(x.EmploymentStatus),
                        cancellationToken))
                {
                    return UseCaseResponse.Conflict("No se puede desactivar el centro de costo mientras existan Identidades activas relacionadas.");
                }
            }
            else if (finalPersonIds.Count > 0)
            {
                if (await _db.Persons.IgnoreQueryFilters().AnyAsync(
                        x => !x.IsDeleted && finalPersonIds.Contains(x.Id) && activeStatuses.Contains(x.EmploymentStatus),
                        cancellationToken))
                {
                    return UseCaseResponse.Conflict("No se puede desactivar el centro de costo mientras existan Identidades activas relacionadas.");
                }
            }
        }

        return null;
    }

    public async Task<UseCaseResponse?> ValidatePersonCostCenterAsync(
        long? companyId,
        long? costCenterId,
        CancellationToken cancellationToken = default
    )
    {
        return await FormalOrganizationValidation.ValidatePersonCostCenterAsync(
            _db,
            companyId,
            costCenterId,
            cancellationToken);
    }

    public Task<UseCaseResponse> DeleteCostCenterAsync(
        Guid id,
        CancellationToken cancellationToken = default,
        string? operationReason = null
    )
    {
        if (LocalModelChangeCatalog.SubmissionKey(_tasks) is Guid key)
            return DeleteLocalCostCenterAsync(id, operationReason, key, cancellationToken);
        return SataxisEfTransaction.ExecuteAsync(_db, async ct =>
        {
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(_db, ct);
            await CatalogResourcePermissions.RequireAsync(_permissions, nameof(CostCenter), [ExecutionOperationTypes.Delete], ct);
            if (await _db.CostCenters.IgnoreQueryFilters().AnyAsync(x => x.PublicId == id && !x.IsDeleted, ct))
            {
                var requirements = await OperationReasonPolicyResolver.ResolveAsync(_db,
                    [new(nameof(CostCenter), ExecutionOperationTypes.Delete)], false, ct);
                operationReason = OperationReasonRules.NormalizeAndValidate(operationReason, requirements.EffectiveMode);
            }
            var mode = await _tasks.ResolveActionExecutionModeAsync(
                ModelActionExecutionPolicies.CostCenterEntityType, ExecutionOperationTypes.Delete, ct);
            return string.Equals(mode, ActionExecutionModes.Immediate, StringComparison.OrdinalIgnoreCase)
                ? await ApplyDeleteCostCenterAsync(id, null, null, ct, operationReason)
                : await PrepareGovernedCostCenterDeleteAsync(id, operationReason, ct);
        }, cancellationToken, IsolationLevel.Serializable);
    }

    public Task<UseCaseResponse> ApplyDeleteCostCenterByInternalIdAsync(
        long internalId,
        long executionQueueItemId,
        CancellationToken cancellationToken = default
    )
    {
        if (internalId <= 0 || executionQueueItemId <= 0)
        {
            return Task.FromResult(UseCaseResponse.BadRequest("La tarea gobernada no identifica el centro de costo que debe eliminar."));
        }
        return ApplyDeleteCostCenterAsync(null, internalId, executionQueueItemId, cancellationToken);
    }

    internal async Task<UseCaseResponse> DeleteLocalCostCenterAsync(Guid id, string? operationReason, Guid submissionKey, CancellationToken ct)
    {
        var requirements = await OperationReasonPolicyResolver.ResolveAsync(_db,
            [new(nameof(CostCenter), ExecutionOperationTypes.Delete)], false, ct);
        var reason = OperationReasonRules.NormalizeAndValidate(operationReason, requirements.EffectiveMode);
        var result = await PrepareGovernedCostCenterDeleteAsync(id, reason, ct, submissionKey);
        return await ((AccessChangeTaskApplicationService)_tasks).FinishLocalDeletionAsync(result, ct);
    }

    internal Task<string> ApplyLocalCostCenterDeletionAsync(ModelChangeRequest request, CancellationToken ct)
        => LocalCatalogDeletion.ConfirmAsync<CostCenter>(_db, request,
            () => ApplyDeleteCostCenterAsync(null, request.EntityId, null, ct, local: request), ct);

    private async Task<UseCaseResponse> PrepareGovernedCostCenterDeleteAsync(
        Guid id,
        string? operationReason,
        CancellationToken cancellationToken,
        Guid? submissionKey = null
    )
    {
        return await SataxisEfTransaction.ExecuteAsync(_db, async ct =>
        {
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(_db, ct);
            var requiredPermissions = await CatalogResourcePermissions.RequireAsync(_permissions, nameof(CostCenter),
                [ExecutionOperationTypes.Delete], ct);
            var costCenter = await _db.CostCenters.IgnoreQueryFilters()
                .FirstOrDefaultAsync(x => x.PublicId == id, ct);
            if (costCenter is null)
            {
                return UseCaseResponse.NotFound("No se encontró el CostCenter.");
            }
            if (costCenter.IsDeleted)
            {
                return UseCaseResponse.Ok(new { deleted = false, id = costCenter.PublicId, reason = "already-deleted" });
            }

            if (await GovernedCatalogCommand.PendingAsync(_db, nameof(CostCenter), costCenter.Id, ct))
                return UseCaseResponse.Conflict("El Centro de Costo tiene otro cambio pendiente; debe resolverse antes de eliminar.");

            var blockingResponse = await ValidateCostCenterDeleteBlockersAsync(costCenter, ct);
            if (blockingResponse is not null)
            {
                return blockingResponse;
            }

            var before = Snapshot(costCenter);
            var after = before with { IsDeleted = true };
            var prepared = await LocalCatalogDeletion.PrepareAsync(_tasks, costCenter, submissionKey,
                new PrepareEntityAccessChangeTaskRequest(
                    ModelActionExecutionPolicies.CostCenterEntityType,
                    costCenter.Id,
                    ExecutionQueueTypes.FormalOrganizationLifecycle,
                    ExecutionOperationTypes.Delete,
                    "Eliminar Centro de Costo",
                    operationReason,
                    JsonSerializer.Serialize(before),
                    JsonSerializer.Serialize(after),
                    Array.Empty<long>(),
                    Execute: true,
                    DryRun: false,
                    OperationVariant: "CatalogDeletion",
                    RequiredResourcePermissionKeys: requiredPermissions),
                ct);
            if ((int)prepared.Status >= 400) return prepared;
            if (prepared.Value is not AccessChangeTaskDto task)
                throw new InvalidOperationException("No se pudo registrar la baja del Centro de Costo.");
            if (submissionKey is null)
            {
                var taskId = await ExecutionQueueDependencyQuery.ReadCommitted(_db).AsNoTracking()
                    .Where(x => x.PublicId == task.Id).Select(x => x.Id).SingleAsync(ct);
                var checkpoint = await _db.AccessChangeEntitySnapshots.SingleAsync(x => x.ExecutionQueueItemId == taskId && !x.IsDeleted, ct);
                if (checkpoint.ApplicationCheckpointJson is null)
                    await GovernedCommandApplicationCheckpoint.CaptureAsync<CostCenter>(_db, taskId, costCenter.Id, ct);
            }
            return prepared;
        }, cancellationToken, IsolationLevel.Serializable);
    }

    private async Task<UseCaseResponse> ApplyDeleteCostCenterAsync(
        Guid? publicId,
        long? internalId,
        long? executionQueueItemId,
        CancellationToken cancellationToken,
        string? operationReason = null,
        ModelChangeRequest? local = null
    )
    {
        return await SataxisEfTransaction.ExecuteAsync(_db, async ct =>
        {
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(_db, ct);
            var costCenter = publicId.HasValue
                ? await _db.CostCenters.IgnoreQueryFilters()
                    .FirstOrDefaultAsync(x => x.PublicId == publicId.Value, ct)
                : await _db.CostCenters.IgnoreQueryFilters()
                    .FirstOrDefaultAsync(x => x.Id == internalId!.Value, ct);
            if (costCenter is null)
            {
                return UseCaseResponse.NotFound("No se encontró el CostCenter.");
            }
            await _db.Entry(costCenter).ReloadAsync(ct);
            var blockingResponse = costCenter.IsDeleted ? null : await ValidateCostCenterDeleteBlockersAsync(costCenter, ct);
            if (blockingResponse is not null)
            {
                return blockingResponse;
            }

            var oldValues = Snapshot(costCenter);
            LocalCatalogDeletion.Require(local, costCenter, oldValues, oldValues with { IsDeleted = true });
            var checkpoint = local is null ? await ReadDeletionAsync(costCenter, executionQueueItemId, oldValues, oldValues with { IsDeleted = true }, ct) : null;
            if (checkpoint?.Applied == true) return UseCaseResponse.Ok(new { deleted = false, id = costCenter.PublicId, executionQueueItemId, reason = "already-deleted" });
            if (await GovernedCatalogCommand.PendingAsync(_db, nameof(CostCenter), costCenter.Id, ct, executionQueueItemId))
                return UseCaseResponse.Conflict("El Centro de Costo tiene otro cambio pendiente; debe resolverse antes de eliminarlo.");
            if (costCenter.IsDeleted)
                return UseCaseResponse.Ok(new { deleted = false, id = costCenter.PublicId, executionQueueItemId, reason = "already-deleted" });
            _db.CostCenters.Remove(costCenter);
            await _db.SaveChangesAsync(ct);
            await WriteDeletionAuditAsync(costCenter, oldValues, new { snapshot = Snapshot(costCenter), executionQueueItemId },
                "Se eliminó lógicamente el Centro de Costo sin cambiar su estado, sus datos ni sus relaciones.",
                executionQueueItemId, operationReason, ct, local);
            if (checkpoint is not null) await checkpoint.CompleteAsync(_db, [], ct);
            await CatalogModelNotice.PublishAppliedAsync(_db, costCenter, [ExecutionOperationTypes.Delete], ct, executionQueueItemId, request: local);
            return UseCaseResponse.Ok(new { deleted = true, id = costCenter.PublicId, executionQueueItemId });
        }, cancellationToken, IsolationLevel.Serializable);
    }

    private async Task<UseCaseResponse?> ValidateCostCenterDeleteBlockersAsync(
        CostCenter costCenter,
        CancellationToken cancellationToken
    )
    {
        var blockers = new List<LifecycleBlocker>();
        if (await ExecutionQueueDependencyQuery.ReadCommitted(_db).AsNoTracking().IgnoreQueryFilters().AnyAsync(x => !x.IsDeleted
                && x.EntityType == nameof(CostCenter) && x.EntityId == costCenter.Id && x.OperationType != ExecutionOperationTypes.Delete
                && (x.Status == ExecutionQueueStatuses.Paused || x.Status == ExecutionQueueStatuses.Scheduled
                    || x.Status == ExecutionQueueStatuses.Queued || x.Status == ExecutionQueueStatuses.Retry
                    || x.Status == ExecutionQueueStatuses.Running || x.Status == ExecutionQueueStatuses.Failed), cancellationToken))
            return new(UseCaseHttpStatus.Conflict, new { message = "El Centro de Costo tiene un cambio pendiente; espere su resolución antes de eliminarlo." });
        await AddBlockerAsync(blockers, nameof(Person), nameof(Person.CostCenterId),
            _db.Persons.IgnoreQueryFilters()
                .Where(x => !x.IsDeleted && x.CostCenterId == costCenter.Id)
                .Select(x => x.Id), cancellationToken);
        return blockers.Count == 0
            ? null
            : new UseCaseResponse(UseCaseHttpStatus.Conflict, new
            {
                code = "cost-center-has-direct-dependencies",
                entity = nameof(CostCenter),
                blockers,
                message = "El centro de costo tiene Person relacionadas que deben resolverse antes de eliminarlo."
            });
    }

    internal static async Task AddBlockerAsync(
        ICollection<LifecycleBlocker> blockers,
        string entity,
        string field,
        IQueryable<long> query,
        CancellationToken cancellationToken
    )
    {
        var count = await query.CountAsync(cancellationToken);
        if (count == 0)
        {
            return;
        }
        blockers.Add(new LifecycleBlocker(entity, field, count));
    }

    private Task WriteAuditAsync(
        string action,
        BaseEntity entity,
        object? oldValues,
        object? newValues,
        string message,
        ExecutionQueueItem queueItem,
        CancellationToken cancellationToken
    )
    {
        var appliedReason = OperationReasonContinuation.FromPayload(queueItem.PayloadJson, queueItem.PublicId)
            ?? throw new InvalidOperationException("La tarea de cambio de estado no conserva la procedencia de Motivo.");
        return _audit.WriteOperationReasonAsync(action, entity.GetType().Name, (entity as PublicEntity)?.PublicId,
            oldValues, newValues, appliedReason.Reason, appliedReason.Context, cancellationToken,
            module: "IAM", category: "Organización formal", message: message);
    }

    private async Task WriteDeletionAuditAsync(BaseEntity entity, object? oldValues, object? newValues, string message,
        long? taskId, string? operationReason, CancellationToken cancellationToken, ModelChangeRequest? local = null)
    {
        var entityType = entity.GetType().Name;
        var publicId = (entity as PublicEntity)?.PublicId;
        if (local is not null)
        {
            var inherited = ModelDefinitionApplication.FromRequest(local).OperationReason;
            await _audit.WriteOperationReasonAsync("Delete", entityType, publicId, oldValues, newValues,
                inherited.Reason, inherited.Context, cancellationToken,
                module: "IAM", category: "Organización formal", message: message);
            return;
        }
        if (!taskId.HasValue)
        {
            var requirements = await OperationReasonPolicyResolver.ResolveAsync(_db,
                [new(entityType, ExecutionOperationTypes.Delete)], false, cancellationToken);
            await _audit.WriteCapturedOperationReasonAsync("Delete", entityType, publicId, oldValues, newValues,
                operationReason ?? string.Empty, requirements.EffectiveMode == OperationReasonMode.Required,
                cancellationToken, module: "IAM", category: "Organización formal", message: message);
            return;
        }
        var item = await ExecutionQueueDependencyQuery.ReadCommitted(_db).AsNoTracking().Where(value => value.Id == taskId.Value)
            .Select(value => new { value.PublicId, value.PayloadJson }).SingleAsync(cancellationToken);
        var appliedReason = OperationReasonContinuation.FromPayload(item.PayloadJson, item.PublicId)
            ?? throw new InvalidOperationException("La tarea de baja no conserva la procedencia de Motivo.");
        await _audit.WriteOperationReasonAsync("Delete", entityType, publicId, oldValues, newValues,
            appliedReason.Reason, appliedReason.Context, cancellationToken,
            module: "IAM", category: "Organización formal", message: message);
    }

    private static OrganizationUnitDeleteSnapshot Snapshot(
        OrganizationUnit unit
    )
    {
        return new(
            unit.PublicId,
            unit.CompanyId,
            unit.OrganizationUnitTypeId,
            unit.ParentOrganizationUnitId,
            unit.ResponsiblePersonId,
            unit.Code,
            unit.Name,
            unit.Status,
            unit.Description,
            unit.IsDeleted,
            unit.DeletedAt,
            unit.DeletedBySysUserId);
    }

    private static bool IsActiveOrganizationUnitStatus(string? value)
    {
        return string.IsNullOrWhiteSpace(value)
               || value.Equals("Active", StringComparison.OrdinalIgnoreCase)
               || value.Equals("Enabled", StringComparison.OrdinalIgnoreCase)
               || value.Equals("Activo", StringComparison.OrdinalIgnoreCase)
               || value.Equals("Activa", StringComparison.OrdinalIgnoreCase);
    }

    private static string NormalizeOrganizationUnitStatus(string? value)
    {
        return IsActiveOrganizationUnitStatus(value) ? "Active" : "Inactive";
    }

    private static bool IsActivePersonStatus(string? value)
    {
        return string.IsNullOrWhiteSpace(value)
               || value.Equals("Active", StringComparison.OrdinalIgnoreCase)
               || value.Equals("Activo", StringComparison.OrdinalIgnoreCase);
    }

    private static PositionDeleteSnapshot CreatePositionDeleteSnapshot(
        Position position,
        IEnumerable<PositionLaborRole> laborRoles
    )
    {
        return new(
            position.PublicId,
            position.Code,
            position.Name,
            position.Description,
            position.Criticality,
            position.Status,
            position.IsDeleted,
            position.ResponsiblePersonId,
            laborRoles.Select(x => new PositionLaborRoleDeleteSnapshot(
                x.Id,
                x.LaborRoleId,
                x.Status,
                x.IsDeleted)).ToArray());
    }

    private static PersonDeleteSnapshot Snapshot(
        Person person
    )
    {
        return new(
            person.PublicId,
            person.EmployeeNumber,
            person.FirstName,
            person.LastName,
            person.Email,
            person.DocumentNumber,
            person.EmploymentType,
            person.EmploymentStatus,
            person.HireDate,
            person.TerminationDate,
            person.CompanyId,
            person.CostCenterId,
            person.Notes,
            person.IsDeleted,
            person.DeletedAt,
            person.DeletedBySysUserId);
    }

    private static OrganizationUnitTypeDeleteSnapshot Snapshot(
        OrganizationUnitType type
    )
    {
        return new(
            type.PublicId,
            type.CompanyId,
            type.Code,
            type.Name,
            type.Description,
            type.Status,
            type.IsDeleted,
            type.DeletedAt,
            type.DeletedBySysUserId);
    }

    private static CostCenterDeleteSnapshot Snapshot(
        CostCenter costCenter
    )
    {
        return new(
            costCenter.PublicId,
            costCenter.CompanyId,
            costCenter.Code,
            costCenter.Name,
            costCenter.Status,
            costCenter.IsDeleted,
            costCenter.DeletedAt,
            costCenter.DeletedBySysUserId);
    }

    private static BusinessProcessDeleteSnapshot Snapshot(
        BusinessProcess process
    )
    {
        return new(
            process.PublicId,
            process.CompanyId,
            process.Code,
            process.Name,
            process.Description,
            process.Status,
            process.IsDeleted,
            process.DeletedAt,
            process.DeletedBySysUserId);
    }

    internal sealed record LifecycleBlocker(
        string Entity,
        string Field,
        int Count,
        [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        string? Reference = null
    );
    private sealed record PersonDeleteSnapshot(
        Guid PublicId,
        string EmployeeNumber,
        string FirstName,
        string LastName,
        string Email,
        string? DocumentNumber,
        string EmploymentType,
        string EmploymentStatus,
        DateTimeOffset? HireDate,
        DateTimeOffset? TerminationDate,
        long? CompanyId,
        long? CostCenterId,
        string Notes,
        bool IsDeleted,
        DateTimeOffset? DeletedAt,
        long? DeletedBySysUserId
    );
    private sealed record OrganizationUnitDeleteSnapshot(
        Guid PublicId,
        long? CompanyId,
        long OrganizationUnitTypeId,
        long? ParentOrganizationUnitId,
        long? ResponsiblePersonId,
        string Code,
        string Name,
        string Status,
        string Description,
        bool IsDeleted,
        DateTimeOffset? DeletedAt,
        long? DeletedBySysUserId
    );
    private sealed record PositionDeleteSnapshot(
        Guid PublicId,
        string Code,
        string Name,
        string Description,
        string Criticality,
        string Status,
        bool IsDeleted,
        long? ResponsiblePersonId,
        IReadOnlyList<PositionLaborRoleDeleteSnapshot> LaborRoles
    );
    private sealed record PositionLaborRoleDeleteSnapshot(
        long Id,
        long LaborRoleId,
        string Status,
        bool IsDeleted
    );
    private sealed record LaborRoleDeleteSnapshot(
        Guid PublicId,
        string Code,
        string Name,
        string Description,
        string Criticality,
        string Status,
        bool IsDeleted,
        DateTimeOffset? DeletedAt,
        long? DeletedBySysUserId,
        IReadOnlyList<LaborRoleTechnicalRequirementDeleteSnapshot> TechnicalRequirements
    );
    private sealed record LaborRoleTechnicalRequirementDeleteSnapshot(
        string Entity,
        long Id,
        long TechnicalAccessId,
        bool IsDeleted
    );
    private sealed record OrganizationUnitTypeDeleteSnapshot(
        Guid PublicId,
        long? CompanyId,
        string Code,
        string Name,
        string Description,
        string Status,
        bool IsDeleted,
        DateTimeOffset? DeletedAt,
        long? DeletedBySysUserId
    );
    private sealed record CostCenterDeleteSnapshot(
        Guid PublicId,
        long? CompanyId,
        string Code,
        string Name,
        string Status,
        bool IsDeleted,
        DateTimeOffset? DeletedAt,
        long? DeletedBySysUserId
    );
    private sealed record BusinessProcessDeleteSnapshot(
        Guid PublicId,
        long? CompanyId,
        string Code,
        string Name,
        string Description,
        string Status,
        bool IsDeleted,
        DateTimeOffset? DeletedAt,
        long? DeletedBySysUserId
    );
}
