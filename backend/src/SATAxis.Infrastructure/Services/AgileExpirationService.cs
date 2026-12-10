using System.Data;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Common;
using SATAxis.Application.Configuration;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Services;

public sealed partial class AgileExpirationService : IAgileExpirationService
{
    private const string ParameterPrefix = "AgileExpirationPolicy:";
    private const string ParameterGroup = "AgileExpiration";
    private static readonly string[] SourceTypes =
    {
        "AgileTribe",
        "AgileSquad",
        "AgileRole",
        "AgileStructureRoleConfiguration",
        "PersonAgileRoleAssignment"
    };

    private readonly SataxisDbContext _db;
    private readonly IAuditWriter? _audit;
    private readonly IResourcePermissionEvaluator? _permissions;
    private readonly ICurrentSysUserService? _current;
    private readonly IAccessChangeTaskApplicationService? _modelTasks;

    public AgileExpirationService(
        SataxisDbContext db, IAuditWriter? audit = null, IAccessChangeTaskApplicationService? modelTasks = null,
        IResourcePermissionEvaluator? permissions = null, ICurrentSysUserService? current = null
    )
    {
        _db = db;
        _audit = audit;
        _modelTasks = modelTasks;
        _permissions = permissions;
        _current = current;
    }

    public async Task<IReadOnlyList<AgileExpirationPolicyDto>> GetPoliciesAsync(
        CancellationToken cancellationToken = default
    )
    {
        var stored = await _db.SystemParameters.IgnoreQueryFilters().AsNoTracking()
            .Where(x => !x.IsDeleted && x.Key.StartsWith(ParameterPrefix))
            .OrderBy(x => x.Key)
            .ToListAsync(cancellationToken);
        var policies = new List<AgileExpirationPolicyDto>();
        foreach (var sourceType in SourceTypes)
        {
            var key = PolicyKey(sourceType, null);
            var parameter = stored.FirstOrDefault(x => x.Key == key);
            var policy = ParsePolicy(parameter?.Value);
            policies.Add(PolicyDto(sourceType, null, null, policy, parameter));
        }

        foreach (var parameter in stored.Where(x => TryParseOverrideKey(x.Key, out _, out _)))
        {
            TryParseOverrideKey(parameter.Key, out var sourceType, out var internalSourceId);
            var policy = ParsePolicy(parameter.Value);
            var sourceId = await ResolveSourcePublicIdAsync(sourceType, internalSourceId, cancellationToken);
            var sourceName = await ResolveSourceNameAsync(sourceType, internalSourceId, cancellationToken);
            policies.Add(PolicyDto(sourceType, sourceId, sourceName, policy, parameter) with { IsOverride = true });
        }

        return policies;
    }


    public Task<UseCaseResponse> RemoveOverrideAsync(
        string sourceType,
        Guid sourceId,
        CancellationToken cancellationToken = default
    )
        => SataxisEfTransaction.ExecuteAsync(_db, async ct =>
    {
        var normalized = NormalizeSourceType(sourceType);
        if (normalized is null || sourceId == Guid.Empty)
        {
            return UseCaseResponse.BadRequest("La excepción de vencimiento no es válida.");
        }
        var internalSourceId = await ResolveSourceInternalIdAsync(normalized, sourceId, true, ct);
        if (!internalSourceId.HasValue)
        {
            return UseCaseResponse.NotFound("No se encontró la excepción de vencimiento.");
        }
        var key = PolicyKey(normalized, internalSourceId.Value);
        var parameter = await _db.SystemParameters.IgnoreQueryFilters()
            .FirstOrDefaultAsync(x => x.Key == key && !x.IsDeleted, ct);
        if (parameter is null)
        {
            return UseCaseResponse.NotFound("No se encontró la excepción de vencimiento.");
        }
        var before = PolicyDto(normalized, sourceId, await ResolveSourceNameAsync(normalized, internalSourceId.Value, ct),
            ParsePolicy(parameter.Value), parameter);
        parameter.IsDeleted = true;
        parameter.DeletedAt = DateTimeOffset.UtcNow;
        parameter.UpdatedAt = DateTimeOffset.UtcNow;
        await _db.SaveChangesAsync(ct);
        if (_audit is not null)
            await _audit.WriteAsync("Delete", "AgileExpirationPolicy", sourceId,
                oldValues: before,
                cancellationToken: ct, module: "Gobierno de cambios", category: "Configuración",
                message: "Se retiró la excepción de vencimiento Agile.");
        return UseCaseResponse.NoContent();
    }, cancellationToken, IsolationLevel.Serializable);

    public Task<UseCaseResponse> ExtendAsync(Guid taskId, ExtendAgileExpirationRequest request,
        CancellationToken cancellationToken = default) => RequestExtensionAsync(taskId, request, cancellationToken);
    public Task<UseCaseResponse> AcknowledgeAsync(
        Guid taskId,
        CancellationToken cancellationToken = default
    )
        => SataxisEfTransaction.ExecuteAsync(_db, async ct =>
    {
        var task = await _db.ExecutionQueueItems.IgnoreQueryFilters()
            .FirstOrDefaultAsync(x => x.PublicId == taskId && !x.IsDeleted, ct);
        if (task is null || !task.EntityType.StartsWith("AgileExpiration:", StringComparison.OrdinalIgnoreCase))
        {
            return UseCaseResponse.NotFound("No se encontró la tarea de vencimiento Agile.");
        }
        var acknowledgementBlock = AcknowledgementBlockReason(task);
        if (acknowledgementBlock.Length > 0)
        {
            return UseCaseResponse.Conflict(acknowledgementBlock);
        }
        var result = ParseObject(task.ResultJson);
        result["acknowledged"] = true;
        result["acknowledgedAt"] = DateTimeOffset.UtcNow;
        task.ResultJson = JsonSerializer.Serialize(result);
        task.UpdatedAt = DateTimeOffset.UtcNow;
        await _db.SaveChangesAsync(ct);
        if (_audit is not null)
            await _audit.WriteAsync("AcknowledgeExpiration", nameof(ExecutionQueueItem), task.PublicId,
                newValues: new { acknowledged = true }, cancellationToken: ct,
                module: "Gobierno de cambios", category: "Vencimientos Agile",
                message: "Se confirmó un vencimiento Agile.");
        return UseCaseResponse.Ok(new { taskId = task.PublicId, acknowledged = true });
    }, cancellationToken, IsolationLevel.Serializable);

    public Task<int> DiscoverDueAsync(
        DateTimeOffset now,
        CancellationToken cancellationToken = default
    ) => SataxisEfTransaction.ExecuteAsync(_db, async ct =>
    {
        await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(_db, ct);
        return await DiscoverUnderRegistrationAsync(now, ct);
    }, cancellationToken, IsolationLevel.Serializable);

    private async Task<int> DiscoverUnderRegistrationAsync(DateTimeOffset now, CancellationToken cancellationToken)
    {
        var policies = await LoadPoliciesAsync(cancellationToken);
        var candidates = await LoadCandidatesAsync(cancellationToken);
        var activations = await ReadIndependentStartsAsync(candidates.Activations, cancellationToken);
        var currentTasks = activations
            .Select(x => ($"AgileActivation:{x.SourceType}:{x.ActivationAt.UtcDateTime.Ticks}", x.SourceId))
            .Concat(candidates.Expirations.Select(x => ($"AgileExpiration:{x.SourceType}:{x.ExpirationAt.UtcDateTime.Ticks}", x.SourceId)))
            .ToHashSet();
        // El mantenimiento temporal sólo retira propuestas propias cuya fuente o fecha dejó de existir.
        var pendingTemporalTasks = await ExecutionQueueDependencyQuery.ReadCommitted(_db).AsTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && (x.RequestSource == "SATAxis.AgileExpiration" || x.RequestSource == "SATAxis.AgileValidity") && x.Attempts == 0
                && (x.EntityType.StartsWith("AgileExpiration:") || x.EntityType.StartsWith("AgileActivation:"))
                && (x.Status == ExecutionQueueStatuses.Scheduled || x.Status == ExecutionQueueStatuses.Queued
                    || x.Status == ExecutionQueueStatuses.Paused || x.Status == ExecutionQueueStatuses.Retry))
            .ToListAsync(cancellationToken);
        var changed = 0;
        var obsolete = pendingTemporalTasks.Where(x => !x.EntityId.HasValue || !currentTasks.Contains((x.EntityType, x.EntityId.Value))).ToArray();
        if (obsolete.Length > 0)
        {
            await AssignmentPlanTaskCancellation.CancelAsync(_db, obsolete, now, cancellationToken,
                "Programación cancelada porque cambió la vigencia o se retiró su fuente Agile.");
            changed += obsolete.Length;
        }
        foreach (var futureWindow in activations.Where(x => x.ActivationAt > now).Chunk(128))
        {
            var ids = futureWindow.Select(candidate => candidate.SourceId).Distinct().ToArray();
            var types = futureWindow.Select(StartAuthorizationType).Distinct().ToArray();
            var registered = await ExecutionQueueDependencyQuery.ReadCommitted(_db).AsNoTracking()
                .Where(item => !item.IsDeleted && item.EntityId.HasValue && ids.Contains(item.EntityId.Value)
                    && types.Contains(item.EntityType) && item.RequestSource == "SATAxis.AgileValidityAuthorization")
                .Select(item => new { item.EntityType, SourceId = item.EntityId!.Value }).Distinct().ToArrayAsync(cancellationToken);
            var registeredKeys = registered.Select(item => (item.EntityType, item.SourceId)).ToHashSet();
            foreach (var future in futureWindow)
                if (!registeredKeys.Contains((StartAuthorizationType(future), future.SourceId))
                    && await RegisterAuthorizedStartAsync(future, now, cancellationToken)) changed++;
        }
        var dueActivations = activations.Where(x => x.ActivationAt <= now)
            .OrderBy(x => x.ActivationAt).ToArray();
        var dueExpirations = candidates.Expirations
            .Where(x => x.ExpirationAt <= now.AddDays(ResolvePolicy(policies, x.SourceType, x.SourceId).NoticeDays))
            .OrderBy(x => x.ExpirationAt).ToArray();
        var sourceIds = dueActivations.Select(x => x.SourceId)
            .Concat(dueExpirations.Select(x => x.SourceId)).Distinct().ToArray();
        var existingBySource = new Dictionary<(string EntityType, long SourceId), ExecutionQueueItem>();
        if (sourceIds.Length > 0)
        {
            var sourceTypes = dueActivations.Select(ActivationType)
                .Concat(dueExpirations.Select(x => $"AgileExpiration:{x.SourceType}:{x.ExpirationAt.UtcTicks}"))
                .Distinct().ToArray();
            var existingQuery = ExecutionQueueDependencyQuery.ReadCommitted(_db).AsNoTracking().IgnoreQueryFilters()
                .Where(x => !x.IsDeleted && x.EntityId.HasValue && sourceIds.Contains(x.EntityId.Value)
                    && sourceTypes.Contains(x.EntityType)
                    && (x.RequestSource == "SATAxis.AgileValidity" && x.EntityType.StartsWith("AgileActivation:")
                        || x.RequestSource == "SATAxis.AgileExpiration" && x.EntityType.StartsWith("AgileExpiration:")));
            var latestIds = existingQuery.GroupBy(x => new { x.EntityType, x.EntityId }).Select(group => group.Max(x => x.Id));
            // Las tareas ya ejecutadas sólo deciden si corresponde actuar. No
            // transferir sus payloads y checkpoints completos en cada sondeo.
            var metadata = await existingQuery.Where(x => latestIds.Contains(x.Id)).Select(x => new ExecutionQueueItem
            {
                Id = x.Id, EntityType = x.EntityType, EntityId = x.EntityId, Status = x.Status,
                Attempts = x.Attempts, ParentExecutionQueueItemId = x.ParentExecutionQueueItemId
            }).ToArrayAsync(cancellationToken);
            var mutableIds = metadata.Where(x => x.EntityType.StartsWith("AgileExpiration:", StringComparison.Ordinal)
                && x.Attempts == 0 && x.Status is not (ExecutionQueueStatuses.Completed or ExecutionQueueStatuses.Failed
                    or ExecutionQueueStatuses.Running or ExecutionQueueStatuses.Retry
                    or ExecutionQueueStatuses.Cancelled or ExecutionQueueStatuses.Rejected)).Select(x => x.Id).ToArray();
            var mutable = mutableIds.Length == 0 ? new Dictionary<long, ExecutionQueueItem>()
                : await ExecutionQueueDependencyQuery.ReadCommitted(_db).AsTracking().IgnoreQueryFilters()
                    .Where(x => mutableIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, cancellationToken);
            foreach (var item in metadata)
                existingBySource[(item.EntityType, item.EntityId!.Value)] = mutable.GetValueOrDefault(item.Id) ?? item;
        }
        foreach (var candidate in dueActivations)
        {
            if (await EnsureActivationTaskAsync(candidate, existingBySource, now, cancellationToken))
            {
                changed++;
            }
        }
        // Agrupar asignaciones con el mismo instante evita recalcular las mismas
        // configuraciones y destinos una vez por Persona, en cada sondeo.
        for (var offset = 0; offset < dueExpirations.Length;)
        {
            var first = dueExpirations[offset];
            var window = first.SourceType == nameof(PersonAgileRoleAssignment)
                ? dueExpirations.Skip(offset).Take(128).TakeWhile(candidate => candidate.SourceType == first.SourceType
                    && candidate.ExpirationAt == first.ExpirationAt).ToArray()
                : new[] { first };
            IReadOnlyDictionary<long, IReadOnlyDictionary<long, PolicyAccessReconciliationScope>>? scopes = null;
            var refreshIds = window.Where(candidate => candidate.SourceType == nameof(PersonAgileRoleAssignment)
                    && (!existingBySource.TryGetValue(($"AgileExpiration:{candidate.SourceType}:{candidate.ExpirationAt.UtcTicks}", candidate.SourceId), out var existing)
                        || existing.Attempts == 0 && existing.Status is not (ExecutionQueueStatuses.Completed or ExecutionQueueStatuses.Failed
                            or ExecutionQueueStatuses.Running or ExecutionQueueStatuses.Retry or ExecutionQueueStatuses.Cancelled or ExecutionQueueStatuses.Rejected)))
                .Select(candidate => candidate.SourceId).ToArray();
            try
            {
                if (refreshIds.Length > 0)
                    scopes = await ReadAssignmentExpirationScopesAsync(refreshIds, first.ExpirationAt, cancellationToken);
            }
            catch (Exception error) when (error is InvalidOperationException or JsonException)
            {
                // Conservar el tratamiento individual de una programación inválida:
                // una fila fallida no debe suprimir el resto de la ventana.
            }
            foreach (var candidate in window)
            {
                var policy = ResolvePolicy(policies, candidate.SourceType, candidate.SourceId);
                if (await EnsureTaskAsync(candidate, policy, existingBySource, now, cancellationToken,
                        preparedScopes: scopes?.GetValueOrDefault(candidate.SourceId))) changed++;
            }
            offset += window.Length;
        }
        if (changed > 0)
        {
            await _db.SaveChangesAsync(cancellationToken);
        }
        return changed;
    }

    private static string ActivationType(ActivationCandidate candidate)
        => $"AgileActivation:{candidate.SourceType}:{candidate.ActivationAt.UtcTicks}";

    private async Task<bool> EnsureActivationTaskAsync(
        ActivationCandidate candidate,
        IDictionary<(string EntityType, long SourceId), ExecutionQueueItem> existingBySource,
        DateTimeOffset now,
        CancellationToken cancellationToken,
        ExecutionQueueItem? accountApproval = null
    )
    {
        var entityType = ActivationType(candidate);
        existingBySource.TryGetValue((entityType, candidate.SourceId), out var existing);
        if (existing is not null && (existing.Attempts > 0
            || existing.Status is not (ExecutionQueueStatuses.Cancelled or ExecutionQueueStatuses.Rejected))) return false;
        var authorization = await ExecutionQueueDependencyQuery.ReadCommitted(_db).AsNoTracking()
            .Where(x => !x.IsDeleted && x.EntityId == candidate.SourceId && x.EntityType == StartAuthorizationType(candidate)
                && x.RequestSource == "SATAxis.AgileValidityAuthorization" && x.Status == ExecutionQueueStatuses.Completed)
            .OrderByDescending(x => x.Id).FirstOrDefaultAsync(cancellationToken);
        // Sólo otra programación explícitamente aprobada puede sustituir un inicio cancelado sin intentos.
        if (existing is not null && (authorization is null || authorization.CreatedAt >= candidate.ActivationAt
            || existing.ParentExecutionQueueItemId == authorization.Id
            || !ReadScheduleAuthorization(authorization.PayloadJson).HasValue)) return false;

        var registered = await SataxisEfTransaction.ExecuteAsync(_db, async _ =>
        {
        var scopes = await ReadValidityScopesAsync(candidate.SourceType, candidate.SourceId, candidate.ActivationAt,
            starting: true, cancellationToken);
        if (accountApproval is not null)
            scopes = LimitAccountActivationScopes(scopes, accountApproval.ResultJson);
        var personIds = scopes.Keys.Order().ToArray();
        var logicalAccountDecisions = accountApproval is not null
            ? AgileAssignmentAccountChoices.Read(accountApproval)!.Decisions
            : await ReadActivationAccountDecisionsAsync(candidate, cancellationToken);
        var payload = JsonSerializer.Serialize(new
        {
            action = "Inicio de vigencia de fuente Agile",
            logicalAccountDecisions,
            accountApprovalId = accountApproval?.Id,
            operationType = ExecutionOperationTypes.Activate,
            entityType = "AgileActivation",
            entityId = candidate.SourceId,
            sourceType = candidate.SourceType,
            sourceName = candidate.SourceName,
            activationAt = candidate.ActivationAt,
            personIds,
            affectedPersons = personIds.Length,
            execute = true,
            dryRun = false,
            reason = $"Inicio de vigencia de {GetSourceTypeLabel(candidate.SourceType)} {candidate.SourceName}"
        });
        var task = new ExecutionQueueItem
        {
            QueueName = "iam-access",
            JobType = ExecutionQueueTypes.AccessModelReconciliation,
            OperationType = ExecutionOperationTypes.Activate,
            Status = candidate.ActivationAt > now ? ExecutionQueueStatuses.Scheduled : ExecutionQueueStatuses.Queued,
            Priority = "High",
            PriorityWeight = 35,
            PayloadJson = payload,
            RequestSource = "SATAxis.AgileValidity",
            RequestedBySysUserId = accountApproval?.RequestedBySysUserId ?? authorization?.RequestedBySysUserId,
            EntityType = entityType,
            EntityId = candidate.SourceId,
            CorrelationId = Guid.NewGuid().ToString("N"),
            AvailableAt = candidate.ActivationAt > now ? candidate.ActivationAt : now,
            MaxAttempts = 3,
            ProgressMessage = $"Inicio de vigencia Agile del {candidate.ActivationAt.UtcDateTime:yyyy-MM-dd HH:mm:ss} UTC; pendiente de reconciliación.",
            ResultJson = new PolicyAccessReconciliationCheckpoint(entityType, candidate.SourceId, scopes).Write(JsonSerializer.Serialize(new
            {
                approved = true,
                approvedAt = now,
                acknowledged = false
            }))
        };
        task = await ExecutionQueueModelRegistration.RegisterNewAsync(
            _db,
            task,
            personIds,
            declaredResources: null,
            baseSnapshotJson: "{}",
            cancellationToken);
        if (authorization is not null)
        {
            task.ParentExecutionQueueItemId = authorization.Id;
        }
        // El comprobante autoriza la transición. Cada acceso resultante conserva su propia política.
        if (accountApproval is null)
            await TemporalAccessDestinationBinding.CaptureAsync(_db, task, cancellationToken);
        else
        {
            TemporalAccessDestinationBinding.Copy(accountApproval, task, required: true);
            await ScheduledLogicalAccountPreparation.EnqueueAsync(_db, task, logicalAccountDecisions, cancellationToken, accountApproval.Id);
        }
        return task;
        }, cancellationToken, IsolationLevel.ReadCommitted);
        existingBySource[(entityType, candidate.SourceId)] = registered;
        return true;
    }

    private async Task<bool> EnsureTaskAsync(
        ExpirationCandidate candidate,
        StoredPolicy policy,
        DateTimeOffset now,
        CancellationToken cancellationToken, Guid? authorizingTaskPublicId = null)
    {
        var entityType = $"AgileExpiration:{candidate.SourceType}:{candidate.ExpirationAt.UtcDateTime.Ticks}";
        var existing = await ExecutionQueueDependencyQuery.ReadCommitted(_db).AsTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && x.EntityType == entityType && x.EntityId == candidate.SourceId)
            .OrderByDescending(x => x.Id).FirstOrDefaultAsync(cancellationToken);
        var existingBySource = new Dictionary<(string EntityType, long SourceId), ExecutionQueueItem>();
        if (existing is not null) existingBySource[(entityType, candidate.SourceId)] = existing;
        return await EnsureTaskAsync(candidate, policy, existingBySource, now, cancellationToken, authorizingTaskPublicId);
    }

    private async Task<bool> EnsureTaskAsync(
        ExpirationCandidate candidate,
        StoredPolicy policy,
        IDictionary<(string EntityType, long SourceId), ExecutionQueueItem> existingBySource,
        DateTimeOffset now,
        CancellationToken cancellationToken, Guid? authorizingTaskPublicId = null,
        IReadOnlyDictionary<long, PolicyAccessReconciliationScope>? preparedScopes = null
    )
    {
        var entityType = $"AgileExpiration:{candidate.SourceType}:{candidate.ExpirationAt.UtcDateTime.Ticks}";
        existingBySource.TryGetValue((entityType, candidate.SourceId), out var existing);
        if (existing is not null && (existing.Attempts > 0
            || existing.Status is ExecutionQueueStatuses.Completed or ExecutionQueueStatuses.Failed
                or ExecutionQueueStatuses.Running or ExecutionQueueStatuses.Retry
            || !authorizingTaskPublicId.HasValue && existing.Status is (ExecutionQueueStatuses.Cancelled or ExecutionQueueStatuses.Rejected)))
            return false;
        var previousAuthorization = ReadScheduleAuthorization(existing?.PayloadJson);
        // Restaurar una fecha mediante otro cambio aprobado crea otra programación.
        // Redescubrirla, reintentar el mismo cambio o mantener un fallo no la reemplaza.
        if (existing is { Attempts: 0, Status: ExecutionQueueStatuses.Cancelled or ExecutionQueueStatuses.Rejected }
            && authorizingTaskPublicId.HasValue && authorizingTaskPublicId != previousAuthorization)
            existing = null;
        // La vigencia efectiva ya fue autorizada al definir la fuente. Alcanzar su fin
        // no es una nueva intención de cambio ni puede extenderla por falta de un voto.
        IReadOnlyDictionary<long, PolicyAccessReconciliationScope> scopes;
        try
        {
            scopes = preparedScopes ?? await ReadValidityScopesAsync(candidate.SourceType, candidate.SourceId, candidate.ExpirationAt,
                starting: false, cancellationToken);
        }
        catch (Exception error) when (existing is not null && error is (InvalidOperationException or JsonException))
        {
            // La primera toma vuelve a resolver este alcance y puede registrar el fallo en su propia tarea.
            return false;
        }
        candidate = candidate with { PersonIds = scopes.Keys.Order().ToArray() };
        var payload = BuildPayload(candidate, policy, existing is null ? authorizingTaskPublicId : previousAuthorization);
        if (existing is not null)
        {
            if (existing.Attempts > 0 || existing.Status is ExecutionQueueStatuses.Completed or ExecutionQueueStatuses.Cancelled
                or ExecutionQueueStatuses.Rejected or ExecutionQueueStatuses.Failed or ExecutionQueueStatuses.Running or ExecutionQueueStatuses.Retry)
            {
                return false;
            }
            bool changed;
            try
            {
                changed = await RefreshValidityPopulationAsync(existing, candidate.SourceId, scopes, cancellationToken);
            }
            catch (Exception error) when (error is InvalidOperationException or JsonException)
            {
                // La primera toma vuelve a resolver este alcance y puede registrar el fallo en su propia tarea.
                return false;
            }
            changed |= existing.PayloadJson != payload;
            existing.PayloadJson = payload;
            // La orden operativa pertenece al control de la cola. El descubrimiento
            // sólo resuelve pausas de gobierno; no puede retirar una pausa o cancelación solicitada.
            if (existing.PauseRequested || existing.CancelRequested)
            {
                if (changed) existing.UpdatedAt = now;
                return changed;
            }
            if (existing.Status == ExecutionQueueStatuses.Paused)
            {
                existing.Status = candidate.ExpirationAt > now ? ExecutionQueueStatuses.Scheduled : ExecutionQueueStatuses.Queued;
                existing.AvailableAt = candidate.ExpirationAt > now ? candidate.ExpirationAt : now;
                existing.PausedAt = null;
                existing.PauseReason = string.Empty;
                changed = true;
            }
            if (changed) existing.UpdatedAt = now;
            return changed;
        }

        var registered = await SataxisEfTransaction.ExecuteAsync(_db, async _ =>
        {
        var availableAt = candidate.ExpirationAt > now ? candidate.ExpirationAt : now;
        var status = availableAt > now ? ExecutionQueueStatuses.Scheduled : ExecutionQueueStatuses.Queued;
        var resultJson = new PolicyAccessReconciliationCheckpoint(entityType, candidate.SourceId, scopes).Write(JsonSerializer.Serialize(new
        {
            approved = true,
            approvedAt = now,
            approvalCount = 0,
            requiredApprovalCount = 0,
            acknowledged = false
        }));
        var task = new ExecutionQueueItem
        {
            QueueName = "iam-access",
            JobType = ExecutionQueueTypes.AccessModelReconciliation,
            OperationType = ExecutionOperationTypes.Expire,
            Status = status,
            Priority = "High",
            PriorityWeight = 35,
            PayloadJson = payload,
            RequestSource = "SATAxis.AgileExpiration",
            RequestedBySysUserId = authorizingTaskPublicId.HasValue
                ? await ExecutionQueueDependencyQuery.ReadCommitted(_db).AsNoTracking()
                    .Where(x => x.PublicId == authorizingTaskPublicId.Value).Select(x => x.RequestedBySysUserId).SingleAsync(cancellationToken)
                : null,
            EntityType = entityType,
            EntityId = candidate.SourceId,
            CorrelationId = Guid.NewGuid().ToString("N"),
            AvailableAt = availableAt,
            MaxAttempts = 3,
            ProgressMessage = $"Vencimiento autorizado programado para {candidate.ExpirationAt.UtcDateTime:yyyy-MM-dd HH:mm:ss} UTC.",
            ResultJson = resultJson
        };
        task = await ExecutionQueueModelRegistration.RegisterNewAsync(
            _db,
            task,
            candidate.PersonIds,
            declaredResources: null,
            baseSnapshotJson: "{}",
            cancellationToken);
        await TemporalAccessDestinationBinding.CaptureAsync(_db, task, cancellationToken);
        return task;
        }, cancellationToken, IsolationLevel.ReadCommitted);
        existingBySource[(entityType, candidate.SourceId)] = registered;
        return true;
    }

    private static string BuildPayload(
        ExpirationCandidate candidate,
        StoredPolicy policy, Guid? authorizingTaskPublicId = null
    )
    {
        return JsonSerializer.Serialize(new
        {
            action = "Vencimiento de fuente Agile",
            operationType = ExecutionOperationTypes.Expire,
            entityType = "AgileExpiration",
            entityId = candidate.SourceId,
            sourceType = candidate.SourceType,
            sourceName = candidate.SourceName,
            expirationPolicy = policy.Policy,
            expirationAt = candidate.ExpirationAt,
            graceUntil = candidate.ExpirationAt,
            authorizationSource = "EffectiveValidity",
            authorizingTaskPublicId,
            actionGovernancePolicyId = (Guid?)null,
            approvalLevels = Array.Empty<ApprovalLevelDefinition>(),
            actionExecutionMode = ActionExecutionModes.Governed,
            requiredApprovalCount = 0,
            allowRequesterSelfApproval = false,
            requiresJustification = false,
            requiresAcknowledgement = policy.Policy.Equals(AgileExpirationPolicies.AutomaticWithAcknowledgement, StringComparison.OrdinalIgnoreCase),
            personIds = candidate.PersonIds,
            affectedPersons = candidate.PersonIds.Count,
            execute = true,
            dryRun = false,
            reason = $"Vencimiento de {GetSourceTypeLabel(candidate.SourceType)} {candidate.SourceName}"
        });
    }

    private async Task<ValidityCandidates> LoadCandidatesAsync(
        CancellationToken cancellationToken
    )
    {
        var tribes = await _db.AgileTribes.IgnoreQueryFilters().AsNoTracking()
            .Where(x => !x.IsDeleted)
            .Select(x => new { x.Id, x.Name, x.StartDate, x.EndDate, x.Status, x.CreatedAt }).ToListAsync(cancellationToken);
        var squads = await _db.AgileSquads.IgnoreQueryFilters().AsNoTracking()
            .Where(x => !x.IsDeleted)
            .Select(x => new { x.Id, x.Name, x.StartDate, x.EndDate, x.Status, x.CreatedAt })
            .ToListAsync(cancellationToken);
        var roles = await _db.AgileRoles.IgnoreQueryFilters().AsNoTracking()
            .Where(x => !x.IsDeleted)
            .Select(x => new { x.Id, x.Name, x.ValidFrom, x.ValidTo, x.Status, x.CreatedAt }).ToListAsync(cancellationToken);
        var containerRoles = await _db.AgileStructureRoleConfigurations.IgnoreQueryFilters().AsNoTracking()
            .Where(x => !x.IsDeleted)
            .Select(x => new { x.Id, x.StructureType, x.StructureId, x.AgileRoleId, x.ValidFrom, x.ValidTo, x.Status, x.CreatedAt })
            .ToListAsync(cancellationToken);

        var assignments = await _db.PersonAgileRoleAssignments.IgnoreQueryFilters().AsNoTracking()
            .Where(x => !x.IsDeleted && (x.StartDate.HasValue || x.EndDate.HasValue))
            .Select(x => new { x.Id, x.StartDate, x.EndDate, x.PersonDisplayName, x.Status, x.CreatedAt })
            .ToListAsync(cancellationToken);
        var expirations = new List<ExpirationCandidate>();
        var activations = new List<ActivationCandidate>();

        foreach (var row in tribes.Where(x => IsActiveModelStatus(x.Status)))
        {
            AddValidityCandidates(activations, expirations, "AgileTribe", row.Id, row.Name, row.StartDate, row.EndDate, row.CreatedAt);
        }

        foreach (var row in squads.Where(x => IsActiveModelStatus(x.Status)))
        {
            AddValidityCandidates(activations, expirations, "AgileSquad", row.Id, row.Name, row.StartDate, row.EndDate, row.CreatedAt);
        }

        foreach (var row in roles.Where(x => IsActiveModelStatus(x.Status)))
        {
            AddValidityCandidates(activations, expirations, "AgileRole", row.Id, row.Name, row.ValidFrom, row.ValidTo, row.CreatedAt);
        }

        var roleNames = roles.ToDictionary(x => x.Id, x => x.Name);
        var tribeNames = tribes.ToDictionary(x => x.Id, x => x.Name);
        var squadNames = squads.ToDictionary(x => x.Id, x => x.Name);
        var chapterNames = containerRoles.Any(x => x.StructureType.Equals("Chapter", StringComparison.OrdinalIgnoreCase))
            ? await _db.AgileChapters.IgnoreQueryFilters().AsNoTracking()
                .Where(x => !x.IsDeleted).ToDictionaryAsync(x => x.Id, x => x.Name, cancellationToken)
            : new Dictionary<long, string>();
        var guildNames = containerRoles.Any(x => x.StructureType.Equals("Guild", StringComparison.OrdinalIgnoreCase))
            ? await _db.AgileGuilds.IgnoreQueryFilters().AsNoTracking()
                .Where(x => !x.IsDeleted).ToDictionaryAsync(x => x.Id, x => x.Name, cancellationToken)
            : new Dictionary<long, string>();
        foreach (var row in containerRoles.Where(x => IsActiveModelStatus(x.Status)))
        {
            var roleName = roleNames.GetValueOrDefault(row.AgileRoleId);
            var structureName = row.StructureType.ToUpperInvariant() switch
            {
                "TRIBE" => tribeNames.GetValueOrDefault(row.StructureId),
                "SQUAD" => squadNames.GetValueOrDefault(row.StructureId),
                "CHAPTER" => chapterNames.GetValueOrDefault(row.StructureId),
                "GUILD" => guildNames.GetValueOrDefault(row.StructureId),
                _ => null
            };
            var sourceName = string.IsNullOrWhiteSpace(roleName) || string.IsNullOrWhiteSpace(structureName)
                ? null : $"{roleName} en {row.StructureType} {structureName}";
            AddValidityCandidates(activations, expirations, "AgileStructureRoleConfiguration", row.Id,
                sourceName ?? "Configuración de Rol Agile sin nombre disponible", row.ValidFrom, row.ValidTo, row.CreatedAt);
        }

        foreach (var row in assignments.Where(x => IsActiveAssignmentStatus(x.Status)))
        {
            AddValidityCandidates(activations, expirations, "PersonAgileRoleAssignment", row.Id,
                row.PersonDisplayName ?? "Asignación de Rol Agile", row.StartDate, row.EndDate, row.CreatedAt);
        }

        await KeepEffectiveAccountPreparationBoundariesAsync(activations, cancellationToken);
        return new ValidityCandidates(activations, expirations);
    }

    private async Task KeepEffectiveAccountPreparationBoundariesAsync(List<ActivationCandidate> activations, CancellationToken ct)
    {
        var pendingStarts = await ExecutionQueueDependencyQuery.ReadCommitted(_db).AsNoTracking()
            .Where(item => !item.IsDeleted && item.RequestSource == "SATAxis.AgileValidity" && item.EntityId.HasValue
                && item.EntityType.StartsWith("AgileActivation:PersonAgileRoleAssignment:")
                && item.Status != ExecutionQueueStatuses.Cancelled && item.Status != ExecutionQueueStatuses.Rejected)
            .Select(item => new { SourceId = item.EntityId!.Value, item.PayloadJson }).ToArrayAsync(ct);
        foreach (var pending in pendingStarts)
        {
            var payload = ParseObject(pending.PayloadJson);
            if (ReadAccountActivationApprovalId(payload) is not long approvalId
                || payload.GetValueOrDefault("activationAt") is not JsonElement { ValueKind: JsonValueKind.String } activation
                || !activation.TryGetDateTimeOffset(out var boundary)
                || await ReadAccountPreparationStartAsync(pending.SourceId, approvalId, ct) != boundary)
                continue;
            var index = activations.FindIndex(item => item.SourceType == nameof(PersonAgileRoleAssignment) && item.SourceId == pending.SourceId);
            if (index >= 0) activations[index] = activations[index] with { ActivationAt = boundary };
        }
    }

    private static void AddValidityCandidates(
        ICollection<ActivationCandidate> activations,
        ICollection<ExpirationCandidate> expirations,
        string type,
        long id,
        string name,
        DateTimeOffset? validFrom,
        DateTimeOffset? validTo,
        DateTimeOffset createdAt
    )
    {
        if (validFrom.HasValue)
        {
            activations.Add(new ActivationCandidate(
                type,
                id,
                name,
                validFrom.Value.ToUniversalTime(), createdAt));
        }
        if (validTo.HasValue)
        {
            expirations.Add(new ExpirationCandidate(
                type,
                id,
                name,
                validTo.Value.ToUniversalTime(),
                []));
        }
    }

    private async Task<Dictionary<string, StoredPolicy>> LoadPoliciesAsync(
        CancellationToken cancellationToken
    )
    {
        var rows = await _db.SystemParameters.IgnoreQueryFilters().AsNoTracking()
            .Where(x => !x.IsDeleted && x.Key.StartsWith(ParameterPrefix))
            .ToListAsync(cancellationToken);
        return rows.ToDictionary(x => x.Key, x => ParsePolicy(x.Value), StringComparer.OrdinalIgnoreCase);
    }

    private static StoredPolicy ResolvePolicy(
        IReadOnlyDictionary<string, StoredPolicy> policies,
        string sourceType,
        long sourceId
    )
    {
        return policies.TryGetValue(PolicyKey(sourceType, sourceId), out var value)
            ? value
            : policies.TryGetValue(PolicyKey(sourceType, null), out value) ? value : DefaultPolicy();
    }


    private async Task<string?> ResolveSourceNameAsync(
        string sourceType,
        long sourceId,
        CancellationToken cancellationToken
    )
    {
        switch (NormalizeSourceType(sourceType))
        {
            case "AgileTribe":
                return await _db.AgileTribes.IgnoreQueryFilters().AsNoTracking()
                    .Where(x => x.Id == sourceId && !x.IsDeleted)
                    .Select(x => x.Name)
                    .FirstOrDefaultAsync(cancellationToken);
            case "AgileSquad":
                return await _db.AgileSquads.IgnoreQueryFilters().AsNoTracking()
                    .Where(x => x.Id == sourceId && !x.IsDeleted)
                    .Select(x => x.Name)
                    .FirstOrDefaultAsync(cancellationToken);
            case "AgileRole":
                return await _db.AgileRoles.IgnoreQueryFilters().AsNoTracking()
                    .Where(x => x.Id == sourceId && !x.IsDeleted)
                    .Select(x => x.Name)
                    .FirstOrDefaultAsync(cancellationToken);
            case "AgileStructureRoleConfiguration":
            {
                var relation = await _db.AgileStructureRoleConfigurations.IgnoreQueryFilters().AsNoTracking()
                    .Where(x => x.Id == sourceId && !x.IsDeleted)
                    .Select(x => new { x.StructureType, x.StructureId, x.AgileRoleId })
                    .FirstOrDefaultAsync(cancellationToken);
                if (relation is null)
                {
                    return null;
                }
                var roleName = await _db.AgileRoles.IgnoreQueryFilters().AsNoTracking()
                    .Where(x => x.Id == relation.AgileRoleId && !x.IsDeleted)
                    .Select(x => x.Name)
                    .FirstOrDefaultAsync(cancellationToken);
                var structureName = relation.StructureType.ToUpperInvariant() switch
                {
                    "TRIBE" => await _db.AgileTribes.IgnoreQueryFilters().AsNoTracking().Where(x => x.Id == relation.StructureId && !x.IsDeleted).Select(x => x.Name).FirstOrDefaultAsync(cancellationToken),
                    "SQUAD" => await _db.AgileSquads.IgnoreQueryFilters().AsNoTracking().Where(x => x.Id == relation.StructureId && !x.IsDeleted).Select(x => x.Name).FirstOrDefaultAsync(cancellationToken),
                    "CHAPTER" => await _db.AgileChapters.IgnoreQueryFilters().AsNoTracking().Where(x => x.Id == relation.StructureId && !x.IsDeleted).Select(x => x.Name).FirstOrDefaultAsync(cancellationToken),
                    "GUILD" => await _db.AgileGuilds.IgnoreQueryFilters().AsNoTracking().Where(x => x.Id == relation.StructureId && !x.IsDeleted).Select(x => x.Name).FirstOrDefaultAsync(cancellationToken),
                    _ => null
                };
                if (string.IsNullOrWhiteSpace(roleName) || string.IsNullOrWhiteSpace(structureName))
                {
                    return null;
                }
                return $"{roleName} en {relation.StructureType} {structureName}";
            }
            case "PersonAgileRoleAssignment":
            {
                var assignment = await _db.PersonAgileRoleAssignments.IgnoreQueryFilters().AsNoTracking()
                    .Where(x => x.Id == sourceId && !x.IsDeleted)
                    .Select(x => new
                    {
                        x.PersonDisplayName,
                        x.EmployeeNumber,
                        x.AgileRoleName,
                        StructureName = x.SquadName ?? x.TribeName ?? x.ChapterName ?? x.GuildName
                    })
                    .FirstOrDefaultAsync(cancellationToken);
                if (assignment is null)
                {
                    return null;
                }
                var employee = string.IsNullOrWhiteSpace(assignment.EmployeeNumber) ? string.Empty : $" ({assignment.EmployeeNumber})";
                var role = string.IsNullOrWhiteSpace(assignment.AgileRoleName) ? string.Empty : $" · {assignment.AgileRoleName}";
                var structure = string.IsNullOrWhiteSpace(assignment.StructureName) ? string.Empty : $" en {assignment.StructureName}";
                return $"{assignment.PersonDisplayName ?? "Identidad"}{employee}{role}{structure}";
            }
            default:
                return null;
        }
    }

    private async Task<long?> ResolveSourceInternalIdAsync(
        string sourceType,
        Guid sourceId,
        bool includeDeleted,
        CancellationToken cancellationToken
    )
    {
        return NormalizeSourceType(sourceType) switch
        {
            "AgileTribe" => await _db.AgileTribes.IgnoreQueryFilters().AsNoTracking()
                .Where(x => x.PublicId == sourceId && (includeDeleted || !x.IsDeleted))
                .Select(x => (long?)x.Id)
                .FirstOrDefaultAsync(cancellationToken),
            "AgileSquad" => await _db.AgileSquads.IgnoreQueryFilters().AsNoTracking()
                .Where(x => x.PublicId == sourceId && (includeDeleted || !x.IsDeleted))
                .Select(x => (long?)x.Id)
                .FirstOrDefaultAsync(cancellationToken),
            "AgileRole" => await _db.AgileRoles.IgnoreQueryFilters().AsNoTracking()
                .Where(x => x.PublicId == sourceId && (includeDeleted || !x.IsDeleted))
                .Select(x => (long?)x.Id)
                .FirstOrDefaultAsync(cancellationToken),
            "AgileStructureRoleConfiguration" => await _db.AgileStructureRoleConfigurations.IgnoreQueryFilters().AsNoTracking()
                .Where(x => x.PublicId == sourceId && (includeDeleted || !x.IsDeleted))
                .Select(x => (long?)x.Id)
                .FirstOrDefaultAsync(cancellationToken),
            "PersonAgileRoleAssignment" => await _db.PersonAgileRoleAssignments.IgnoreQueryFilters().AsNoTracking()
                .Where(x => x.PublicId == sourceId && (includeDeleted || !x.IsDeleted))
                .Select(x => (long?)x.Id)
                .FirstOrDefaultAsync(cancellationToken),
            _ => null
        };
    }

    private async Task<Guid?> ResolveSourcePublicIdAsync(
        string sourceType,
        long sourceId,
        CancellationToken cancellationToken
    )
    {
        return NormalizeSourceType(sourceType) switch
        {
            "AgileTribe" => await _db.AgileTribes.IgnoreQueryFilters().AsNoTracking()
                .Where(x => x.Id == sourceId)
                .Select(x => (Guid?)x.PublicId)
                .FirstOrDefaultAsync(cancellationToken),
            "AgileSquad" => await _db.AgileSquads.IgnoreQueryFilters().AsNoTracking()
                .Where(x => x.Id == sourceId)
                .Select(x => (Guid?)x.PublicId)
                .FirstOrDefaultAsync(cancellationToken),
            "AgileRole" => await _db.AgileRoles.IgnoreQueryFilters().AsNoTracking()
                .Where(x => x.Id == sourceId)
                .Select(x => (Guid?)x.PublicId)
                .FirstOrDefaultAsync(cancellationToken),
            "AgileStructureRoleConfiguration" => await _db.AgileStructureRoleConfigurations.IgnoreQueryFilters().AsNoTracking()
                .Where(x => x.Id == sourceId)
                .Select(x => (Guid?)x.PublicId)
                .FirstOrDefaultAsync(cancellationToken),
            "PersonAgileRoleAssignment" => await _db.PersonAgileRoleAssignments.IgnoreQueryFilters().AsNoTracking()
                .Where(x => x.Id == sourceId)
                .Select(x => (Guid?)x.PublicId)
                .FirstOrDefaultAsync(cancellationToken),
            _ => null
        };
    }

    internal static bool IsActiveAssignmentStatus(
        string? status
    )
    {
        return string.IsNullOrWhiteSpace(status)
           || status.Equals("Active", StringComparison.OrdinalIgnoreCase)
           || status.Equals("Activo", StringComparison.OrdinalIgnoreCase)
           || status.Equals("Vigente", StringComparison.OrdinalIgnoreCase)
           || status.Equals("Temporal", StringComparison.OrdinalIgnoreCase)
           || status.Equals("Pendiente de baja", StringComparison.OrdinalIgnoreCase)
           || status.Equals("Baja fallida", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsActiveModelStatus(
        string? status
    )
    {
        return string.IsNullOrWhiteSpace(status)
           || status.Equals("Active", StringComparison.OrdinalIgnoreCase)
           || status.Equals("Activo", StringComparison.OrdinalIgnoreCase)
           || status.Equals("Pendiente de baja", StringComparison.OrdinalIgnoreCase)
           || status.Equals("Baja fallida", StringComparison.OrdinalIgnoreCase);
    }

    private static string PolicyKey(
        string sourceType,
        long? sourceId
    )
    {
        return sourceId.HasValue ? $"{ParameterPrefix}{sourceType}:{sourceId.Value}" : $"{ParameterPrefix}{sourceType}:Default";
    }

    private static string GetSourceTypeLabel(string sourceType) => sourceType switch
    {
        "AgileTribe" => "Tribe",
        "AgileSquad" => "Squad",
        "AgileRole" => "Rol Agile",
        "AgileStructureRoleConfiguration" => "configuración de Rol Agile",
        "PersonAgileRoleAssignment" => "asignación de Rol Agile",
        _ => "fuente Agile"
    };

    private static string? NormalizeSourceType(
        string? sourceType
    )
    {
        return SourceTypes.FirstOrDefault(x => x.Equals(sourceType?.Trim(), StringComparison.OrdinalIgnoreCase));
    }

    private static StoredPolicy DefaultPolicy()
    {
        return new(AgileExpirationPolicies.ReviewBeforeExpiration, 15, 3);
    }

    private static StoredPolicy ParsePolicy(
        string? value
    )
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return DefaultPolicy();
        }
        try
        {
            var parsed = JsonSerializer.Deserialize<StoredPolicy>(value, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
            if (parsed is null || !AgileExpirationPolicies.All.Contains(parsed.Policy, StringComparer.OrdinalIgnoreCase))
            {
                return DefaultPolicy();
            }
            return new StoredPolicy(parsed.Policy, Math.Clamp(parsed.NoticeDays, 0, 365), Math.Clamp(parsed.GraceDays, 0, 90));
        }
        catch (JsonException)
        {
            return DefaultPolicy();
        }
    }

    private static bool TryParseOverrideKey(
        string key,
        out string sourceType,
        out long sourceId
    )
    {
        sourceType = string.Empty;
        sourceId = 0;
        if (!key.StartsWith(ParameterPrefix, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }
        var parts = key[ParameterPrefix.Length..].Split(':', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length != 2 || !long.TryParse(parts[1], out sourceId))
        {
            return false;
        }
        sourceType = NormalizeSourceType(parts[0]) ?? string.Empty;
        return sourceType.Length > 0 && sourceId > 0;
    }

    private static Dictionary<string, object?> ParseObject(
        string? json
    )
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
        }
        try
        {
            return JsonSerializer.Deserialize<Dictionary<string, object?>>(json)
                   ?? new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
        }
        catch (JsonException)
        {
            return new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
        }
    }

    private static string ReadString(
        IReadOnlyDictionary<string, object?> values,
        string key
    )
    {
        var pair = values.FirstOrDefault(x => x.Key.Equals(key, StringComparison.OrdinalIgnoreCase));
        return pair.Value is JsonElement element && element.ValueKind == JsonValueKind.String
            ? element.GetString() ?? string.Empty
            : pair.Value?.ToString() ?? string.Empty;
    }

    private static bool ReadBoolean(
        IReadOnlyDictionary<string, object?> values,
        string key
    )
    {
        var pair = values.FirstOrDefault(x => x.Key.Equals(key, StringComparison.OrdinalIgnoreCase));
        if (pair.Value is JsonElement element)
        {
            return element.ValueKind == JsonValueKind.True || element.ValueKind == JsonValueKind.String && bool.TryParse(element.GetString(), out var parsed) && parsed;
        }
        return pair.Value is bool value && value;
    }

    private static bool TryReadInteger(
        IReadOnlyDictionary<string, object?> values,
        string key,
        out int value)
    {
        var pair = values.FirstOrDefault(x => x.Key.Equals(key, StringComparison.OrdinalIgnoreCase));
        if (pair.Value is JsonElement element)
        {
            if (element.ValueKind == JsonValueKind.Number && element.TryGetInt32(out value))
            {
                return true;
            }
            if (element.ValueKind == JsonValueKind.String && int.TryParse(element.GetString(), out value))
            {
                return true;
            }
        }
        if (pair.Value is int integer)
        {
            value = integer;
            return true;
        }
        if (int.TryParse(pair.Value?.ToString(), out value))
        {
            return true;
        }
        value = 0;
        return false;
    }

    private sealed record StoredPolicy(
        string Policy,
        int NoticeDays,
        int GraceDays
    );
    private sealed record ExpirationCandidate(
        string SourceType,
        long SourceId,
        string SourceName,
        DateTimeOffset ExpirationAt,
        IReadOnlyList<long> PersonIds
    );
    private sealed record ActivationCandidate(
        string SourceType,
        long SourceId,
        string SourceName,
        DateTimeOffset ActivationAt,
        DateTimeOffset SourceCreatedAt
    );
    private sealed record ValidityCandidates(
        IReadOnlyList<ActivationCandidate> Activations,
        IReadOnlyList<ExpirationCandidate> Expirations
    );
}
