using SATAxis.Application.Abstractions;
using System.Data;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Operations;

public sealed partial class AccessPolicyExceptionLifecycleService : IAccessPolicyExceptionLifecycleService
{
    private static readonly string[] ChangeOperations =
    {
        ExecutionOperationTypes.Grant,
        ExecutionOperationTypes.UpdateAttributes,
        ExecutionOperationTypes.ExtendValidity
    };

    private readonly SataxisDbContext _db;
    private readonly IAccessChangeTaskApplicationService _tasks;
    private readonly IAuditWriter? _audit;
    private readonly IResourcePermissionEvaluator? _permissions;

    public AccessPolicyExceptionLifecycleService(
        SataxisDbContext db,
        IAccessChangeTaskApplicationService tasks,
        IAuditWriter? audit = null,
        IResourcePermissionEvaluator? permissions = null
    )
    {
        _db = db;
        _tasks = tasks;
        _audit = audit;
        _permissions = permissions;
    }

    public Task<UseCaseResponse> SaveAsync(
        Guid? id,
        AccessPolicyException incoming,
        CancellationToken cancellationToken = default,
        string? operationReason = null
    ) => RequestChangeAsync(id, incoming, null, cancellationToken, operationReason);

    public Task<UseCaseResponse> RequestChangeAsync(
        Guid? id,
        AccessPolicyException incoming,
        AccessPolicyExceptionChangeContext? context = null,
        CancellationToken cancellationToken = default,
        string? operationReason = null
    ) => RequestChangeCoreAsync(id, incoming, context, null, cancellationToken, operationReason);

    private Task<UseCaseResponse> RequestChangeCoreAsync(
        Guid? id, AccessPolicyException incoming, AccessPolicyExceptionChangeContext? context,
        UpdateIntent? intent, CancellationToken cancellationToken, string? operationReason)
    {
        return ConsoleUpdateExecution.ExecuteAsync(_db, async ct =>
        {
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(_db, ct);
            var now = DateTimeOffset.UtcNow;
            var justification = incoming.Justification?.Trim() ?? string.Empty;
            if (justification.Length == 0)
            {
                return UseCaseResponse.BadRequest("La excepción de acceso requiere una justificación.");
            }
            if (justification.Length > OperationReasonRules.MaximumLength)
                return UseCaseResponse.BadRequest("La justificación de la excepción no puede superar los 4000 caracteres.");
            if (incoming.ExpiresAt <= now)
            {
                return UseCaseResponse.BadRequest("La fecha de vencimiento de la excepción debe ser futura.");
            }

            AccessPolicyException? entity;
            AccessPolicyException? previous = null;
            string operationType;
            if (id.HasValue)
            {
                entity = await _db.AccessPolicyExceptions.IgnoreQueryFilters()
                    .SingleOrDefaultAsync(x => x.PublicId == id.Value, ct);
                if (entity is null || entity.IsDeleted)
                {
                    return UseCaseResponse.NotFound("No se encontró la excepción de acceso.");
                }
                await _db.Entry(entity).ReloadAsync(ct);
                UpdateVersion.RequireMatch(Convert.ToBase64String(incoming.RowVersion), entity.RowVersion);
                if (await ValidateMutationAsync(id.Value, ct) is { } blocked)
                {
                    return blocked;
                }
                if (IsRevoked(entity.Status))
                {
                    return Conflict(entity.PublicId, null, null, "exception-already-revoked", "La excepción de acceso ya fue revocada y no puede modificarse.");
                }
                if (entity.ExpiresAt <= now)
                {
                    return Conflict(entity.PublicId, null, null, "exception-already-expired", "La excepción ya venció. Registre una nueva concesión en lugar de reactivarla.");
                }
                if (entity.CertificationCampaignId != incoming.CertificationCampaignId
                    || entity.CertificationItemId != incoming.CertificationItemId
                    || entity.AccessDeviationId != incoming.AccessDeviationId)
                {
                    return UseCaseResponse.Conflict("Una excepción vigente conserva su campaña, ítem y desvío originales. Revoque esa excepción y registre otra para cambiar el alcance.");
                }

                previous = AccessPolicyExceptionImpactService.Copy(entity);
                incoming.Justification = justification;
                intent ??= PartialUpdateContract<PutAccessPolicyExceptionRequest>.Describe(
                    Editable(entity), Editable(incoming), ConsoleUpdateExecution.Json);
                // Una remediación puede pedir efectos sobre su origen, aun sin cambiar estos atributos.
                if (intent.ChangedProperties.Count == 0 && context is null)
                    return UseCaseResponse.Ok(new { id = entity.PublicId, unchanged = true, rowVersion = entity.RowVersion });
                if (_audit is null)
                    throw new InvalidOperationException("La edición de excepciones requiere auditoría transaccional.");
                operationType = incoming.ExpiresAt > entity.ExpiresAt
                    ? ExecutionOperationTypes.ExtendValidity
                    : ExecutionOperationTypes.UpdateAttributes;
            }
            else
            {
                var duplicate = await FindCurrentForTargetAsync(incoming, now, ct);
                if (duplicate is not null)
                {
                    var duplicateTask = await PendingChangeTaskAsync(duplicate.Id, ct);
                    return Conflict(
                        duplicate.PublicId,
                        duplicateTask?.TaskId,
                        duplicateTask?.OperationType,
                        "exception-already-exists",
                        "Ya existe una excepción vigente o una solicitud pendiente para el mismo ítem o desvío. Modifique o prorrogue esa excepción.");
                }

                entity = new AccessPolicyException
                {
                    CertificationCampaignId = incoming.CertificationCampaignId,
                    CertificationItemId = incoming.CertificationItemId,
                    AccessDeviationId = incoming.AccessDeviationId,
                    Justification = justification,
                    ExpiresAt = incoming.ExpiresAt,
                    ApprovedBySysUserId = null,
                    Status = "PendingApproval"
                };
                _db.AccessPolicyExceptions.Add(entity);
                await _db.SaveChangesAsync(ct);
                operationType = ExecutionOperationTypes.Grant;
            }

            var normalizedContext = NormalizeContext(context);
            var operationTypes = previous is not null && operationType == ExecutionOperationTypes.ExtendValidity
                && !string.Equals(previous.Justification, justification, StringComparison.Ordinal)
                ? new[] { ExecutionOperationTypes.ExtendValidity, ExecutionOperationTypes.UpdateAttributes }
                : null;
            var required = context is null ? await CatalogResourcePermissions.RequireAsync(
                _permissions, nameof(AccessPolicyException), operationTypes ?? [operationType], ct) : null;
            var reasonRequirements = await OperationReasonPolicyResolver.ResolveAsync(_db,
                (operationTypes ?? [operationType]).Select(operation => new ModelChangePolicyScope(nameof(AccessPolicyException), operation)).ToArray(),
                operationType == ExecutionOperationTypes.Grant, ct);
            var reason = OperationReasonRules.NormalizeAndValidate(operationReason ?? (previous is null ? justification : null),
                reasonRequirements.EffectiveMode);
            var beforeJson = previous is null
                ? "{}"
                : JsonSerializer.Serialize(ChangeSnapshot(previous, normalizedContext));
            var after = new AccessPolicyExceptionChangeSnapshot(
                entity.PublicId,
                incoming.CertificationCampaignId,
                incoming.CertificationItemId,
                incoming.AccessDeviationId,
                justification,
                incoming.ExpiresAt,
                null,
                "Active",
                normalizedContext.Source,
                normalizedContext.AccessRemediationTaskIds,
                normalizedContext.AccessDeviationIds,
                normalizedContext.EvidenceReference)
            {
                BaseRowVersion = previous is null ? null : Convert.ToBase64String(incoming.RowVersion),
                UpdateIntent = intent
            };
            var requested = await _tasks.PrepareEntityAsync(
                new PrepareEntityAccessChangeTaskRequest(
                    ModelActionExecutionPolicies.AccessPolicyExceptionEntityType,
                    entity.Id,
                    ExecutionQueueTypes.OperationalCatalogLifecycle,
                    operationType,
                    OperationSummary(operationType),
                    reason,
                    beforeJson,
                    JsonSerializer.Serialize(after),
                    Array.Empty<long>(),
                    Execute: true,
                    DryRun: false,
                    Resources:
                    [
                        new AccessChangeExecutionResource(
                            $"access-policy-exception:{entity.PublicId:N}",
                            $"Excepción de acceso {entity.PublicId:D}")
                    ],
                    UpdateIntent: intent,
                    BaseRowVersion: after.BaseRowVersion,
                    OperationTypes: operationTypes,
                    RequiredResourcePermissionKeys: required),
                ct);
            if ((int)requested.Status >= 400 || requested.Value is not AccessChangeTaskDto task)
            {
                throw new InvalidOperationException(ReadMessage(requested.Value, "No se pudo registrar la solicitud gobernada de excepción de acceso."));
            }

            if (previous is null)
            {
                entity.Status = IsApproved(task.ResultJson) ? "PendingApplication" : "PendingApproval";
                entity.UpdatedAt = now;
                await _db.SaveChangesAsync(ct);
            }

            if (_audit is not null)
            {
                await _audit.WriteCapturedOperationReasonAsync(
                    operationType,
                    nameof(AccessPolicyException),
                    entity.PublicId,
                    oldValues: previous,
                    newValues: new { taskId = task.Id, operationType, after.ExpiresAt, after.Source, after.UpdateIntent, after.BaseRowVersion },
                    justification: reason ?? string.Empty,
                    required: reasonRequirements.EffectiveMode == OperationReasonMode.Required,
                    cancellationToken: ct,
                    module: "IAM",
                    category: "Riesgo",
                    message: "Se registró una solicitud gobernada de excepción; todavía no se otorgó autoridad de acceso.");
            }

            return UseCaseResponse.Created(new AccessPolicyExceptionChangeRequestResult(
                entity.PublicId,
                task.Id,
                operationType,
                task.Status,
                incoming.ExpiresAt));
        }, cancellationToken);
    }

    public async Task<UseCaseResponse> RevokeAsync(
        Guid id,
        string? reason,
        CancellationToken cancellationToken = default
    )
    {
        if (!await _db.AccessPolicyExceptions.AsNoTracking().IgnoreQueryFilters()
                .AnyAsync(x => x.PublicId == id && !x.IsDeleted, cancellationToken))
            return UseCaseResponse.NotFound("No se encontró la excepción de acceso.");
        var requirements = await OperationReasonPolicyResolver.ResolveAsync(_db,
            [new(nameof(AccessPolicyException), ExecutionOperationTypes.Revoke)], false, cancellationToken);
        reason = OperationReasonRules.NormalizeAndValidate(reason, requirements.EffectiveMode);
        var mode = await _tasks.ResolveActionExecutionModeAsync(
            ModelActionExecutionPolicies.AccessPolicyExceptionEntityType,
            ExecutionOperationTypes.Revoke,
            cancellationToken);
        return string.Equals(mode, ActionExecutionModes.Immediate, StringComparison.OrdinalIgnoreCase)
            ? await ApplyRevokeAsync(id, null, null, reason, cancellationToken, requirements)
            : await PrepareGovernedRevokeAsync(id, reason, cancellationToken, requirements);
    }

    public Task<UseCaseResponse> ApplyChangeByInternalIdAsync(
        long internalId,
        long executionQueueItemId,
        CancellationToken cancellationToken = default
    )
    {
        return ConsoleUpdateExecution.ExecuteAsync(_db, async ct =>
        {
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(_db, ct);
            var task = await ExecutionQueueDependencyQuery.ReadCommitted(_db).AsNoTracking()
                .SingleOrDefaultAsync(x => x.Id == executionQueueItemId, ct);
            if (task is null
                || task.IsDeleted
                || task.EntityId != internalId
                || !string.Equals(task.EntityType, ModelActionExecutionPolicies.AccessPolicyExceptionEntityType, StringComparison.OrdinalIgnoreCase)
                || !ChangeOperations.Contains(task.OperationType, StringComparer.OrdinalIgnoreCase))
            {
                return UseCaseResponse.Conflict("La tarea no corresponde a una concesión o modificación de esta excepción de acceso.");
            }
            if (!IsApproved(task.ResultJson))
            {
                return UseCaseResponse.Conflict("La solicitud de excepción todavía no completó sus aprobaciones.");
            }
            await ModelChangeApprovalGate.RequireAsync(_db, task.Id, ct);

            var snapshot = await _db.AccessChangeEntitySnapshots.IgnoreQueryFilters()
                .SingleOrDefaultAsync(x => x.ExecutionQueueItemId == task.Id && !x.IsDeleted, ct);
            var after = DeserializeSnapshot(snapshot?.AfterJson, "La tarea no conserva la excepción exacta aprobada.");
            var entity = await _db.AccessPolicyExceptions.IgnoreQueryFilters()
                .SingleOrDefaultAsync(x => x.Id == internalId, ct);
            if (entity is not null) await _db.Entry(entity).ReloadAsync(ct);
            if (entity is null || entity.IsDeleted || entity.PublicId != after.Id)
            {
                return UseCaseResponse.NotFound("No se encontró la excepción exacta de la solicitud aprobada.");
            }
            if (snapshot!.AppliedAt.HasValue)
                return UseCaseResponse.Ok(new { applied = false, id = entity.PublicId, taskId = task.PublicId, reason = "already-applied" });
            if (after.ExpiresAt <= DateTimeOffset.UtcNow)
            {
                return UseCaseResponse.Conflict("La vigencia aprobada venció antes de aplicarse. Registre una nueva solicitud con una fecha futura.");
            }
            AccessPolicyException? before = null;
            if (string.Equals(task.OperationType, ExecutionOperationTypes.Grant, StringComparison.OrdinalIgnoreCase))
            {
                if (!IsPendingGrant(entity.Status) || !MatchesProposedGrant(entity, after))
                {
                    return UseCaseResponse.Conflict("La propuesta de concesión cambió después de solicitar aprobación.");
                }
            }
            else
            {
                var expectedBefore = DeserializeSnapshot(snapshot?.BeforeJson, "La tarea no conserva el estado anterior de la excepción.");
                if (_audit is null)
                    throw new InvalidOperationException("La aplicación de una edición de excepciones requiere auditoría transaccional.");
                if (!HasValidUpdateMetadata(task, expectedBefore, after))
                    return UseCaseResponse.Conflict("La propuesta no conserva su versión original e intención exacta de actualización.");
                UpdateVersion.RequireMatch(after.BaseRowVersion, entity.RowVersion);
                if (!MatchesCurrentState(entity, expectedBefore))
                {
                    return UseCaseResponse.Conflict("La excepción cambió después de solicitar aprobación. Genere una nueva solicitud.");
                }
                before = AccessPolicyExceptionImpactService.Copy(entity);
            }

            var authorizationActorId = ReadLong(task.ResultJson, "approvedBySysUserId")
                ?? task.RequestedBySysUserId
                ?? task.CreatedBySysUserId;
            if (authorizationActorId is not > 0
                || !await _db.SysUsers.IgnoreQueryFilters().AnyAsync(x => x.Id == authorizationActorId && !x.IsDeleted, ct))
            {
                return UseCaseResponse.Conflict("La tarea aprobada no conserva un usuario autorizante identificable.");
            }
            var reasonContext = OperationReasonContextStorage.ReadReused(task.PayloadJson, task.PublicId)
                ?? throw new InvalidOperationException("La tarea no conserva la procedencia del Motivo de la excepción.");
            using var taskPayload = JsonDocument.Parse(task.PayloadJson);
            var operationReason = taskPayload.RootElement.TryGetProperty("reason", out var savedReason) && savedReason.ValueKind == JsonValueKind.String
                ? savedReason.GetString() ?? string.Empty : string.Empty;

            entity.CertificationCampaignId = after.CertificationCampaignId;
            entity.CertificationItemId = after.CertificationItemId;
            entity.AccessDeviationId = after.AccessDeviationId;
            entity.Justification = after.Justification;
            entity.ExpiresAt = after.ExpiresAt;
            entity.ApprovedBySysUserId = authorizationActorId;
            entity.Status = "Active";
            entity.UpdatedAt = DateTimeOffset.UtcNow;
            await ApplyOriginStateAsync(after, entity, ct);
            await _db.SaveChangesAsync(ct);
            var reconciliationTaskId = await new AccessPolicyExceptionImpactService(_db)
                .RegisterAsync(before, entity, ct, task.Id);

            if (_audit is not null)
            {
                await _audit.WriteOperationReasonAsync(
                    task.OperationType,
                    nameof(AccessPolicyException),
                    entity.PublicId,
                    before,
                    new { entity.Status, entity.ExpiresAt, taskId = task.PublicId, reconciliationTaskId, after.UpdateIntent, after.BaseRowVersion },
                    operationReason, reasonContext,
                    ct,
                    module: "IAM",
                    category: "Riesgo",
                    message: "El Worker aplicó la concesión o modificación exacta de la excepción aprobada.");
            }

            snapshot!.AppliedAt = DateTimeOffset.UtcNow;
            await _db.SaveChangesAsync(ct);

            var noticeOperations = new List<string> { task.OperationType };
            if (task.OperationType == ExecutionOperationTypes.ExtendValidity && before is not null && before.Justification != entity.Justification)
                noticeOperations.Add(ExecutionOperationTypes.UpdateAttributes);
            await AccessExceptionCatalogNotice.CaptureAsync(_db, entity, noticeOperations, task.Id, reconciliationTaskId, ct);

            return UseCaseResponse.Ok(new
            {
                applied = true,
                id = entity.PublicId,
                taskId = task.PublicId,
                operationType = task.OperationType,
                reconciliationTaskId
            });
        }, cancellationToken);
    }

    public Task<UseCaseResponse> ApplyRevokeByInternalIdAsync(
        long internalId,
        long executionQueueItemId,
        CancellationToken cancellationToken = default
    ) => ApplyRevokeAsync(null, internalId, executionQueueItemId, null, cancellationToken);

    public async Task<UseCaseResponse?> ValidateMutationAsync(
        Guid id,
        CancellationToken cancellationToken = default
    )
    {
        var exception = await _db.AccessPolicyExceptions.AsNoTracking().IgnoreQueryFilters()
            .Where(x => x.PublicId == id && !x.IsDeleted)
            .Select(x => new { x.Id, x.Status })
            .SingleOrDefaultAsync(cancellationToken);
        if (exception is null)
        {
            return null;
        }
        if (IsRevoked(exception.Status))
        {
            return Conflict(id, null, null, "exception-already-revoked", "La excepción de acceso ya fue revocada y no puede modificarse.");
        }

        var pending = await PendingChangeTaskAsync(exception.Id, cancellationToken);
        return pending is null
            ? null
            : Conflict(
                id,
                pending.TaskId,
                pending.OperationType,
                "entity-change-pending",
                "La excepción de acceso tiene una operación pendiente y no puede modificarse.");
    }

    private async Task<UseCaseResponse> PrepareGovernedRevokeAsync(
        Guid id,
        string? reason,
        CancellationToken cancellationToken,
        OperationReasonRequirements requirements
    )
    {
        return await SataxisEfTransaction.ExecuteAsync(_db, async ct =>
        {
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(_db, ct);
            var exception = await _db.AccessPolicyExceptions.IgnoreQueryFilters()
                .SingleOrDefaultAsync(x => x.PublicId == id, ct);
            if (exception is null || exception.IsDeleted)
            {
                return UseCaseResponse.NotFound("No se encontró la excepción de acceso.");
            }
            if (IsRevoked(exception.Status))
            {
                return UseCaseResponse.Ok(new { revoked = false, id = exception.PublicId, reason = "already-revoked" });
            }
            if (exception.ExpiresAt <= DateTimeOffset.UtcNow)
            {
                return Conflict(exception.PublicId, null, null, "exception-already-expired", "La excepción de acceso ya venció automáticamente y no necesita revocarse.");
            }

            var pending = await PendingChangeTaskAsync(exception.Id, ct);
            if (pending is not null)
            {
                return Conflict(exception.PublicId, pending.TaskId, pending.OperationType, "entity-change-pending", "La excepción de acceso ya tiene una operación pendiente.");
            }

            var normalizedReason = reason;
            var before = RevocationSnapshot(exception, null);
            var after = before with { Status = "Revoked", RevocationReason = normalizedReason };
            var prepared = await _tasks.PrepareEntityAsync(
                new PrepareEntityAccessChangeTaskRequest(
                    ModelActionExecutionPolicies.AccessPolicyExceptionEntityType,
                    exception.Id,
                    ExecutionQueueTypes.OperationalCatalogLifecycle,
                    ExecutionOperationTypes.Revoke,
                    "Revocar excepción de acceso",
                    normalizedReason,
                    JsonSerializer.Serialize(before),
                    JsonSerializer.Serialize(after),
                    Array.Empty<long>(),
                    Execute: true,
                    DryRun: false),
                ct);
            if (prepared.Value is AccessChangeTaskDto task)
            {
                var taskId = await ExecutionQueueDependencyQuery.ReadCommitted(_db).AsNoTracking()
                    .Where(x => x.PublicId == task.Id).Select(x => x.Id).SingleAsync(ct);
                await GovernedCommandApplicationCheckpoint.CaptureAsync<AccessPolicyException>(_db, taskId, exception.Id, ct);
                if (_audit is not null)
                    await _audit.WriteCapturedOperationReasonAsync("RequestAccessPolicyExceptionRevocation", nameof(AccessPolicyException),
                        exception.PublicId, before, after, normalizedReason ?? string.Empty,
                        requirements.EffectiveMode == OperationReasonMode.Required, ct, module: "IAM", category: "Riesgo");
            }
            return prepared;
        }, cancellationToken, IsolationLevel.Serializable);
    }

    private async Task<UseCaseResponse> ApplyRevokeAsync(
        Guid? publicId,
        long? internalId,
        long? executionQueueItemId,
        string? reason,
        CancellationToken cancellationToken,
        OperationReasonRequirements? requirements = null
    )
    {
        return await SataxisEfTransaction.ExecuteAsync(_db, async ct =>
        {
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(_db, ct);
            var exception = publicId.HasValue
                ? await _db.AccessPolicyExceptions.IgnoreQueryFilters().SingleOrDefaultAsync(x => x.PublicId == publicId.Value, ct)
                : await _db.AccessPolicyExceptions.IgnoreQueryFilters().SingleOrDefaultAsync(x => x.Id == internalId!.Value, ct);
            if (exception is null || exception.IsDeleted)
            {
                return UseCaseResponse.NotFound("No se encontró la excepción de acceso.");
            }
            await _db.Entry(exception).ReloadAsync(ct);
            if (IsRevoked(exception.Status) && !executionQueueItemId.HasValue)
            {
                return UseCaseResponse.Ok(new { revoked = false, id = exception.PublicId, executionQueueItemId, reason = "already-revoked" });
            }
            if (!executionQueueItemId.HasValue && exception.ExpiresAt <= DateTimeOffset.UtcNow)
            {
                return Conflict(exception.PublicId, null, null, "exception-already-expired", "La excepción de acceso ya venció automáticamente y no necesita revocarse.");
            }

            AccessPolicyExceptionChangeSnapshot? approvedRevocation = null;
            GovernedCommandApplicationCheckpoint? application = null;
            OperationReasonContext? reasonContext = null;
            if (executionQueueItemId.HasValue)
            {
                var task = await ExecutionQueueDependencyQuery.ReadCommitted(_db).AsNoTracking()
                    .SingleOrDefaultAsync(x => x.Id == executionQueueItemId.Value, ct);
                if (task is null
                    || task.EntityId != exception.Id
                    || !string.Equals(task.EntityType, ModelActionExecutionPolicies.AccessPolicyExceptionEntityType, StringComparison.OrdinalIgnoreCase)
                    || !string.Equals(task.OperationType, ExecutionOperationTypes.Revoke, StringComparison.OrdinalIgnoreCase))
                {
                    return UseCaseResponse.Conflict("La tarea no corresponde a la revocación de esta excepción de acceso.");
                }
                if (!IsApproved(task.ResultJson))
                {
                    return UseCaseResponse.Conflict("La revocación de la excepción todavía no completó sus aprobaciones.");
                }

                var snapshot = await _db.AccessChangeEntitySnapshots.IgnoreQueryFilters().AsNoTracking()
                    .SingleOrDefaultAsync(x => x.ExecutionQueueItemId == task.Id && !x.IsDeleted, ct);
                var expectedBefore = DeserializeSnapshot(snapshot?.BeforeJson, "La tarea no conserva el estado anterior de la excepción.");
                approvedRevocation = DeserializeSnapshot(snapshot?.AfterJson, "La tarea no conserva la revocación exacta aprobada.");
                application = await GovernedCommandApplicationCheckpoint.ReadAsync(_db, task.Id,
                    nameof(AccessPolicyException), exception.Id, ExecutionQueueTypes.OperationalCatalogLifecycle,
                    snapshot!.AfterJson, [ExecutionOperationTypes.Revoke], ct);
                if (application.Applied)
                    return UseCaseResponse.Ok(new { revoked = false, id = exception.PublicId, executionQueueItemId, reason = "already-applied" });
                application.RequireVersion(exception.RowVersion);
                if (!MatchesCurrentState(exception, expectedBefore)
                    || approvedRevocation.Id != exception.PublicId
                    || !string.Equals(approvedRevocation.Status, "Revoked", StringComparison.OrdinalIgnoreCase))
                {
                    return UseCaseResponse.Conflict("La excepción cambió después de solicitar su revocación. Genere una nueva solicitud.");
                }
                reasonContext = OperationReasonContextStorage.ReadReused(task.PayloadJson, task.PublicId)
                    ?? throw new InvalidOperationException("La tarea no conserva la procedencia del Motivo de revocación.");
            }

            if (await GovernedCatalogCommand.PendingAsync(_db, nameof(AccessPolicyException), exception.Id, ct, executionQueueItemId))
                return UseCaseResponse.Conflict("La excepción tiene otro cambio pendiente que debe resolverse antes de revocarla.");
            var normalizedReason = executionQueueItemId.HasValue ? approvedRevocation!.RevocationReason : reason;
            var before = RevocationSnapshot(exception, null);
            var previous = AccessPolicyExceptionImpactService.Copy(exception);
            exception.Status = "Revoked";
            await _db.SaveChangesAsync(ct);
            var reconciliationTaskId = await new AccessPolicyExceptionImpactService(_db)
                .RegisterAsync(previous, exception, ct, executionQueueItemId);

            var applied = RevocationSnapshot(exception, normalizedReason);
            if (_audit is not null)
            {
                var after = new { snapshot = applied, executionQueueItemId };
                if (reasonContext is not null)
                    await _audit.WriteOperationReasonAsync("Revoke", nameof(AccessPolicyException), exception.PublicId,
                        before, after, normalizedReason ?? string.Empty, reasonContext, ct,
                        module: "IAM", category: "Riesgo",
                        message: "Se revocó la excepción de acceso sin eliminarla ni modificar sus relaciones históricas.");
                else
                    await _audit.WriteCapturedOperationReasonAsync("Revoke", nameof(AccessPolicyException), exception.PublicId,
                        before, after, normalizedReason ?? string.Empty, requirements?.EffectiveMode == OperationReasonMode.Required,
                        ct, module: "IAM", category: "Riesgo",
                        message: "Se revocó la excepción de acceso sin eliminarla ni modificar sus relaciones históricas.");
            }

            if (application is not null) await application.CompleteAsync(_db, [], ct);
            await AccessExceptionCatalogNotice.CaptureAsync(_db, exception, [ExecutionOperationTypes.Revoke], executionQueueItemId,
                reconciliationTaskId, ct, before, applied);
            return UseCaseResponse.Ok(new { revoked = true, id = exception.PublicId, executionQueueItemId, reconciliationTaskId });
        }, cancellationToken, IsolationLevel.Serializable);
    }

    private async Task ApplyOriginStateAsync(
        AccessPolicyExceptionChangeSnapshot snapshot,
        AccessPolicyException exception,
        CancellationToken cancellationToken
    )
    {
        var remediationIds = snapshot.AccessRemediationTaskIds.Where(x => x > 0).Distinct().ToArray();
        if (remediationIds.Length > 0)
        {
            var remediations = await _db.AccessRemediationTasks.IgnoreQueryFilters()
                .Where(x => remediationIds.Contains(x.Id) && !x.IsDeleted)
                .ToListAsync(cancellationToken);
            foreach (var remediation in remediations)
            {
                if (remediation.Status is not (AccessRemediationStatuses.Created
                    or AccessRemediationStatuses.PendingApproval
                    or AccessRemediationStatuses.Approved
                    or AccessRemediationStatuses.Failed))
                {
                    continue;
                }
                remediation.Status = AccessRemediationStatuses.Closed;
                remediation.ResultSummary = "Excepción temporal aprobada y aplicada.";
                remediation.Comment = exception.Justification;
                remediation.EvidenceReference = string.IsNullOrWhiteSpace(snapshot.EvidenceReference)
                    ? $"EXC-{remediation.TaskNumber}-{DateTimeOffset.UtcNow:yyyyMMddHHmmss}"
                    : snapshot.EvidenceReference;
                remediation.UpdatedAt = DateTimeOffset.UtcNow;
            }
        }

        var deviationIds = snapshot.AccessDeviationIds
            .Append(exception.AccessDeviationId ?? 0)
            .Where(x => x > 0)
            .Distinct()
            .ToArray();
        if (deviationIds.Length > 0)
        {
            var deviations = await _db.AccessDeviations.IgnoreQueryFilters()
                .Where(x => deviationIds.Contains(x.Id) && !x.IsDeleted)
                .ToListAsync(cancellationToken);
            foreach (var deviation in deviations)
            {
                deviation.Status = AccessDeviationStatuses.AcceptedRisk;
                deviation.ResolutionNotes = $"Excepción aprobada hasta {exception.ExpiresAt:yyyy-MM-dd}: {exception.Justification}";
                deviation.UpdatedAt = DateTimeOffset.UtcNow;
            }
        }
    }

    private async Task<AccessPolicyException?> FindCurrentForTargetAsync(
        AccessPolicyException incoming,
        DateTimeOffset now,
        CancellationToken cancellationToken
    )
    {
        if (!incoming.CertificationItemId.HasValue && !incoming.AccessDeviationId.HasValue)
        {
            return null;
        }
        return await _db.AccessPolicyExceptions.IgnoreQueryFilters()
            .Where(x => !x.IsDeleted
                        && x.ExpiresAt > now
                        && (x.Status == "Active"
                            || x.Status == "Activo"
                            || x.Status == "Approved"
                            || x.Status == "PendingApproval"
                            || x.Status == "PendingApplication"
                            || x.Status == "Proposed")
                        && ((incoming.CertificationItemId.HasValue && x.CertificationItemId == incoming.CertificationItemId)
                            || (incoming.AccessDeviationId.HasValue && x.AccessDeviationId == incoming.AccessDeviationId)))
            .OrderByDescending(x => x.Id)
            .FirstOrDefaultAsync(cancellationToken);
    }

    private async Task<PendingExceptionTask?> PendingChangeTaskAsync(
        long exceptionId,
        CancellationToken cancellationToken
    )
    {
        var publicId = await _db.AccessPolicyExceptions.AsNoTracking().IgnoreQueryFilters()
            .Where(exception => exception.Id == exceptionId)
            .Select(exception => (Guid?)exception.PublicId)
            .SingleOrDefaultAsync(cancellationToken);
        if (!publicId.HasValue)
            return null;

        var operations = await GovernedOperationSummaryQuery.LatestByEntityAsync(
            _db,
            ModelActionExecutionPolicies.AccessPolicyExceptionEntityType,
            new Dictionary<long, Guid> { [exceptionId] = publicId.Value },
            cancellationToken);
        var active = operations.GetValueOrDefault(exceptionId)?.FirstOrDefault(operation =>
            operation.BlocksEntityOperations);
        return active is null
            ? null
            : new PendingExceptionTask(active.TaskId, active.OperationType);
    }

    private static NormalizedChangeContext NormalizeContext(AccessPolicyExceptionChangeContext? context)
    {
        return new(
            string.IsNullOrWhiteSpace(context?.Source) ? "Direct" : context.Source.Trim(),
            (context?.AccessRemediationTaskIds ?? Array.Empty<long>()).Where(x => x > 0).Distinct().Order().ToArray(),
            (context?.AccessDeviationIds ?? Array.Empty<long>()).Where(x => x > 0).Distinct().Order().ToArray(),
            string.IsNullOrWhiteSpace(context?.EvidenceReference) ? null : context.EvidenceReference.Trim());
    }

    private static AccessPolicyExceptionChangeSnapshot ChangeSnapshot(
        AccessPolicyException value,
        NormalizedChangeContext context
    ) => new(
        value.PublicId,
        value.CertificationCampaignId,
        value.CertificationItemId,
        value.AccessDeviationId,
        value.Justification,
        value.ExpiresAt,
        value.ApprovedBySysUserId,
        value.Status,
        context.Source,
        context.AccessRemediationTaskIds,
        context.AccessDeviationIds,
        context.EvidenceReference);

    private static AccessPolicyExceptionChangeSnapshot DeserializeSnapshot(string? json, string error)
    {
        try
        {
            return JsonSerializer.Deserialize<AccessPolicyExceptionChangeSnapshot>(json ?? string.Empty,
                       new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
                   ?? throw new InvalidOperationException(error);
        }
        catch (JsonException exception)
        {
            throw new InvalidOperationException(error, exception);
        }
    }

    private static bool MatchesCurrentState(AccessPolicyException entity, AccessPolicyExceptionChangeSnapshot snapshot)
        => entity.PublicId == snapshot.Id
           && entity.CertificationCampaignId == snapshot.CertificationCampaignId
           && entity.CertificationItemId == snapshot.CertificationItemId
           && entity.AccessDeviationId == snapshot.AccessDeviationId
           && entity.Justification == snapshot.Justification
           && entity.ExpiresAt == snapshot.ExpiresAt
           && entity.ApprovedBySysUserId == snapshot.ApprovedBySysUserId
           && string.Equals(entity.Status, snapshot.Status, StringComparison.OrdinalIgnoreCase);

    private static bool MatchesDesiredState(AccessPolicyException entity, AccessPolicyExceptionChangeSnapshot snapshot)
        => entity.PublicId == snapshot.Id
           && entity.CertificationCampaignId == snapshot.CertificationCampaignId
           && entity.CertificationItemId == snapshot.CertificationItemId
           && entity.AccessDeviationId == snapshot.AccessDeviationId
           && entity.Justification == snapshot.Justification
           && entity.ExpiresAt == snapshot.ExpiresAt
           && entity.ApprovedBySysUserId.HasValue
           && string.Equals(entity.Status, "Active", StringComparison.OrdinalIgnoreCase);

    private static bool MatchesProposedGrant(AccessPolicyException entity, AccessPolicyExceptionChangeSnapshot snapshot)
        => entity.PublicId == snapshot.Id
           && entity.CertificationCampaignId == snapshot.CertificationCampaignId
           && entity.CertificationItemId == snapshot.CertificationItemId
           && entity.AccessDeviationId == snapshot.AccessDeviationId
           && entity.Justification == snapshot.Justification
           && entity.ExpiresAt == snapshot.ExpiresAt
           && !entity.ApprovedBySysUserId.HasValue;

    private static bool IsPendingGrant(string status)
        => status is "PendingApproval" or "PendingApplication" or "Proposed";

    private static bool IsApproved(string resultJson)
    {
        try
        {
            using var result = JsonDocument.Parse(string.IsNullOrWhiteSpace(resultJson) ? "{}" : resultJson);
            return result.RootElement.TryGetProperty("approved", out var approved)
                   && approved.ValueKind == JsonValueKind.True;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static long? ReadLong(string json, string propertyName)
    {
        try
        {
            using var document = JsonDocument.Parse(string.IsNullOrWhiteSpace(json) ? "{}" : json);
            return document.RootElement.TryGetProperty(propertyName, out var value)
                   && value.ValueKind == JsonValueKind.Number
                   && value.TryGetInt64(out var parsed)
                ? parsed
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string ReadMessage(object? value, string fallback)
    {
        if (value is null)
        {
            return fallback;
        }
        try
        {
            using var document = JsonDocument.Parse(JsonSerializer.Serialize(value));
            foreach (var name in new[] { "message", "error" })
            {
                if (document.RootElement.TryGetProperty(name, out var property)
                    && property.ValueKind == JsonValueKind.String
                    && !string.IsNullOrWhiteSpace(property.GetString()))
                {
                    return property.GetString()!;
                }
            }
        }
        catch (JsonException)
        {
        }
        return fallback;
    }

    private static string OperationSummary(string operationType) => operationType switch
    {
        ExecutionOperationTypes.Grant => "Conceder excepción de acceso",
        ExecutionOperationTypes.ExtendValidity => "Prorrogar excepción de acceso",
        _ => "Modificar excepción de acceso"
    };

    private static bool IsRevoked(string status)
        => string.Equals(status, "Revoked", StringComparison.OrdinalIgnoreCase)
           || string.Equals(status, "Revocada", StringComparison.OrdinalIgnoreCase);

    private static UseCaseResponse Conflict(
        Guid id,
        Guid? taskId,
        string? operationType,
        string code,
        string message
    ) => new(UseCaseHttpStatus.Conflict, new
    {
        code,
        entity = ModelActionExecutionPolicies.AccessPolicyExceptionEntityType,
        id,
        taskId,
        operationType,
        revocationTaskId = string.Equals(operationType, ExecutionOperationTypes.Revoke, StringComparison.OrdinalIgnoreCase)
            ? taskId
            : null,
        message
    });

    private static AccessPolicyExceptionChangeSnapshot RevocationSnapshot(
        AccessPolicyException exception,
        string? revocationReason
    ) => new(
        exception.PublicId,
        exception.CertificationCampaignId,
        exception.CertificationItemId,
        exception.AccessDeviationId,
        exception.Justification,
        exception.ExpiresAt,
        exception.ApprovedBySysUserId,
        exception.Status,
        "Revoke",
        Array.Empty<long>(),
        Array.Empty<long>(),
        null,
        revocationReason);

    private sealed record PendingExceptionTask(Guid TaskId, string OperationType);

    private sealed record NormalizedChangeContext(
        string Source,
        IReadOnlyList<long> AccessRemediationTaskIds,
        IReadOnlyList<long> AccessDeviationIds,
        string? EvidenceReference
    );

}
