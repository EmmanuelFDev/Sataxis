using SATAxis.Application.Auth;
using SATAxis.Infrastructure.Operations.ModelDefinitions;
using System.ComponentModel.DataAnnotations;
using System.Data;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Common;
using SATAxis.Application.Matrices;
using SATAxis.Application.Operations;
using SATAxis.Application.TechnicalAccess;
using SATAxis.Domain.Common;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Infrastructure.Operations;

public sealed partial class AccessChangeTaskApplicationService : IAccessChangeTaskApplicationService
{
    private readonly SataxisDbContext _db;
    private readonly ICurrentSysUserService _currentSysUser;
    private readonly IAccessGovernancePolicyService? _governancePolicies;
    private readonly IExecutionQueueService? _executionQueue;
    private readonly IWorkerDispatchModeResolver _workerDispatchModes;
    private readonly IAuditWriter? _audit;
    private readonly FluentValidation.IValidator<Company>? _companyValidator;
    private readonly IResourcePermissionEvaluator? _permissions;

    public AccessChangeTaskApplicationService(
        SataxisDbContext db,
        ICurrentSysUserService currentSysUser,
        IAccessGovernancePolicyService? governancePolicies = null,
        IExecutionQueueService? executionQueue = null,
        IWorkerDispatchModeResolver? workerDispatchModes = null,
        IAuditWriter? audit = null,
        FluentValidation.IValidator<Company>? companyValidator = null,
        IResourcePermissionEvaluator? permissions = null
    )
    {
        _db = db;
        _currentSysUser = currentSysUser;
        _governancePolicies = governancePolicies;
        _executionQueue = executionQueue;
        _workerDispatchModes = workerDispatchModes ?? new WorkerDispatchModeResolver(db);
        _audit = audit;
        _companyValidator = companyValidator;
        _permissions = permissions;
    }

    public Task<AccessChangeOperationalPage> ListAsync(
        int page,
        int pageSize,
        string? search,
        string? status,
        CancellationToken cancellationToken = default,
        string? sortBy = null,
        string? sortDir = null
    ) => ListAsync(page, pageSize, search, status, entityType: null, cancellationToken, sortBy, sortDir);

    public async Task<AccessChangeOperationalPage> ListAsync(
        int page,
        int pageSize,
        string? search,
        string? status,
        string? entityType,
        CancellationToken cancellationToken = default,
        string? sortBy = null,
        string? sortDir = null,
        long[]? reportEntityIds = null
    )
    {
        if (_db.Database.IsSqlServer() && _db.Database.CurrentTransaction is null)
            return await SataxisEfTransaction.ExecuteReadOnlyAsync(_db,
                ct => ListAsync(page, pageSize, search, status, entityType, ct, sortBy, sortDir, reportEntityIds), cancellationToken);
        page = page <= 0 ? 1 : page;
        pageSize = pageSize is <= 0 or > 300 ? 100 : pageSize;
        var jobTypes = GovernedExecutionQueueJobTypes.All.ToArray();
        var query = All<ExecutionQueueItem>().AsNoTracking().Where(x => !x.IsDeleted && jobTypes.Contains(x.JobType)
            && !UnavailableModelResources.EntityTypes.Contains(x.EntityType));
        if (reportEntityIds is not null)
        {
            if (reportEntityIds.Length > 100) throw new ArgumentException("La ventana de tareas del reporte admite hasta cien registros.");
            query = query.Where(item => reportEntityIds.Contains(item.Id));
        }
        var statuses = Array.Empty<string>();
        if (!string.IsNullOrWhiteSpace(status))
        {
            statuses = status.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (statuses.Length > 0)
            {
                var includePendingApproval = statuses.Contains(
                    AccessChangeSnapshotStatuses.PendingApproval,
                    StringComparer.OrdinalIgnoreCase);
                var includePendingExecution = statuses.Contains(
                    AccessChangeSnapshotStatuses.PendingExecution,
                    StringComparer.OrdinalIgnoreCase);
                var queueStatuses = statuses
                    .Where(x => !x.Equals(AccessChangeSnapshotStatuses.PendingApproval, StringComparison.OrdinalIgnoreCase)
                        && !x.Equals(AccessChangeSnapshotStatuses.PendingExecution, StringComparison.OrdinalIgnoreCase))
                    .ToArray();

                query = query.Where(x =>
                    queueStatuses.Contains(x.Status)
                    || (includePendingApproval
                        && x.Status == ExecutionQueueStatuses.Paused
                        && (_db.AccessChangeEntitySnapshots.Any(snapshot =>
                                !snapshot.IsDeleted
                                && snapshot.ExecutionQueueItemId == x.Id
                                && snapshot.Status == AccessChangeSnapshotStatuses.PendingApproval)
                            || (!_db.AccessChangeEntitySnapshots.Any(snapshot =>
                                    !snapshot.IsDeleted
                                    && snapshot.ExecutionQueueItemId == x.Id)
                                && !x.ResultJson.Contains("\"approved\":true")
                                && !x.ResultJson.Contains("\"Approved\":true"))))
                    || (includePendingExecution
                        && x.Status == ExecutionQueueStatuses.Paused
                        && (_db.AccessChangeEntitySnapshots.Any(snapshot =>
                                !snapshot.IsDeleted
                                && snapshot.ExecutionQueueItemId == x.Id
                                && snapshot.Status == AccessChangeSnapshotStatuses.PendingExecution)
                            || (!_db.AccessChangeEntitySnapshots.Any(snapshot =>
                                    !snapshot.IsDeleted
                                    && snapshot.ExecutionQueueItemId == x.Id)
                                && (x.ResultJson.Contains("\"approved\":true")
                                    || x.ResultJson.Contains("\"Approved\":true"))))));
            }
        }
        if (!string.IsNullOrWhiteSpace(entityType))
        {
            var trimmedEntity = entityType.Trim();
            if (trimmedEntity.Equals("AgileRole", StringComparison.OrdinalIgnoreCase) ||
                trimmedEntity.Equals("PersonAgileRoleAssignment", StringComparison.OrdinalIgnoreCase))
            {
                query = query.Where(x => x.EntityType == trimmedEntity || x.EntityType.StartsWith("AgileExpiration:"));
            }
            else
            {
                query = query.Where(x => x.EntityType == trimmedEntity);
            }
        }
        if (!string.IsNullOrWhiteSpace(search))
        {
            var value = search.Trim();
            if (Guid.TryParse(value, out var publicId))
            {
                query = query.Where(x => x.PublicId == publicId);
            }
            else
            {
                query = SqlServerTextSearch.WhereContains(query, value, _db.Database.IsSqlServer(),
                    x => x.ProgressMessage, x => x.PayloadJson, x => x.JobType, x => x.CorrelationId);
            }
        }
        query = ModelChangeHistory.StandaloneJobs(_db, query);
        var requests = FilteredRequests(statuses, entityType, search, reportEntityIds is not null);
        var history = ModelChangeHistory.Query(_db, query, requests);
        var localCounts = await requests.GroupBy(r => r.Status).Select(g => new { Status = g.Key, Count = g.Count() })
            .ToDictionaryAsync(g => g.Status, g => g.Count, cancellationToken);
        var total = await query.CountAsync(cancellationToken) + localCounts.Values.Sum();
        page = Math.Clamp(page, 1, Math.Max(1, (int)Math.Ceiling((double)total / pageSize)));
        var totals = await ReadTaskTotalsAsync(query, total, cancellationToken);
        // Las solicitudes locales por definición no calculan accesos ni personas afectadas.
        totals = totals with
        {
            PendingApproval = totals.PendingApproval + localCounts.GetValueOrDefault(ModelChangeRequestStatuses.PendingApproval),
            ApprovedReady = totals.ApprovedReady + localCounts.GetValueOrDefault(ModelChangeRequestStatuses.Accepted)
                + localCounts.GetValueOrDefault(ModelChangeRequestStatuses.Scheduled),
            RunningOrFailed = totals.RunningOrFailed + localCounts.GetValueOrDefault(ModelChangeRequestStatuses.Failed)
        };
        using var pageReadBudget = ReportReadBudget.Begin();

        var historyOrder = statuses.Length == 0 || statuses.All(x =>
            x == ExecutionQueueStatuses.Completed
            || x == ExecutionQueueStatuses.Cancelled
            || x == "Rejected");
        var orderedQuery = historyOrder
            ? history.OrderByDescending(x => x.CreatedAt).ThenByDescending(x => x.RequestId ?? x.JobId).ThenBy(x => x.PublicId)
            : history.OrderBy(x => x.Status == ExecutionQueueStatuses.Paused || x.Status == ModelChangeRequestStatuses.PendingApproval || x.Status == ModelChangeRequestStatuses.Accepted ? 0 : x.Status == ExecutionQueueStatuses.Scheduled ? 1 : 2)
                .ThenBy(x => x.AvailableAt).ThenBy(x => x.CreatedAt).ThenBy(x => x.RequestId ?? x.JobId).ThenBy(x => x.PublicId);
        var descending = string.Equals(sortDir, "desc", StringComparison.OrdinalIgnoreCase);
        orderedQuery = sortBy?.ToLowerInvariant() switch
        {
            "createdat" => descending
                ? history.OrderByDescending(x => x.CreatedAt).ThenBy(x => x.RequestId ?? x.JobId).ThenBy(x => x.PublicId)
                : history.OrderBy(x => x.CreatedAt).ThenBy(x => x.RequestId ?? x.JobId).ThenBy(x => x.PublicId),
            "startedat" => descending
                ? history.OrderBy(x => x.StartedAt == null).ThenByDescending(x => x.StartedAt).ThenBy(x => x.RequestId ?? x.JobId).ThenBy(x => x.PublicId)
                : history.OrderBy(x => x.StartedAt == null).ThenBy(x => x.StartedAt).ThenBy(x => x.RequestId ?? x.JobId).ThenBy(x => x.PublicId),
            "finishedat" => descending
                ? history.OrderBy(x => x.FinishedAt == null).ThenByDescending(x => x.FinishedAt).ThenBy(x => x.RequestId ?? x.JobId).ThenBy(x => x.PublicId)
                : history.OrderBy(x => x.FinishedAt == null).ThenBy(x => x.FinishedAt).ThenBy(x => x.RequestId ?? x.JobId).ThenBy(x => x.PublicId),
            _ => orderedQuery
        };
        List<Guid> selected;
        if (string.Equals(sortBy, "identity", StringComparison.OrdinalIgnoreCase)
            || string.Equals(sortBy, "status", StringComparison.OrdinalIgnoreCase))
        {
            if (_db.Database.IsSqlServer())
            {
                selected = await ReadTaskLabelPageAsync(query, requests, sortBy!, descending, page, pageSize, cancellationToken);
            }
            else
            {
                var candidates = await query.ToListAsync(cancellationToken);
                var candidateIds = candidates.Select(x => x.Id).ToArray();
                var candidateSnapshots = await _db.AccessChangeEntitySnapshots.AsNoTracking()
                    .Where(x => candidateIds.Contains(x.ExecutionQueueItemId) && !x.IsDeleted)
                    .ToDictionaryAsync(x => x.ExecutionQueueItemId, cancellationToken);
                var candidateReferences = await ExecutionQueueWaitingResourceReferenceResolver.ResolveAsync(_db, candidates, cancellationToken);
                var candidateDtos = candidates.Select(x => ToDto(
                    x,
                    candidateSnapshots.GetValueOrDefault(x.Id),
                    waitingResourceReference: candidateReferences.GetValueOrDefault(x.Id)));
                var local = await ReadLocalPageAsync(requests, cancellationToken);
                selected = AccessChangeTaskDisplayOrdering.Order(candidateDtos.Concat(local), sortBy!, descending)
                    .Skip((page - 1) * pageSize).Take(pageSize).Select(x => x.Id).ToList();
            }
        }
        else
        {
            selected = await orderedQuery.Skip((page - 1) * pageSize).Take(pageSize)
                .Select(x => x.PublicId).ToListAsync(cancellationToken);
        }
        var rows = await query.Where(x => selected.Contains(x.PublicId)).ToListAsync(cancellationToken);
        var localPage = localCounts.Count == 0 ? [] :
            await ReadLocalPageAsync(requests.Where(x => selected.Contains(x.PublicId)), cancellationToken, actions: true);
        IReadOnlyList<AccessChangeTaskDto> InPageOrder(IEnumerable<AccessChangeTaskDto> jobs)
        {
            var byId = jobs.Concat(localPage).ToDictionary(x => x.Id);
            return selected.Select(id => byId[id]).ToList();
        }
        var rowIds = rows.Select(x => x.Id).ToArray();
        var snapshots = await _db.AccessChangeEntitySnapshots.AsNoTracking()
            .Where(x => rowIds.Contains(x.ExecutionQueueItemId) && !x.IsDeleted)
            .ToDictionaryAsync(x => x.ExecutionQueueItemId, cancellationToken);
        var queuePublicIds = await LoadQueuePublicIdsAsync(rows, snapshots.Values, cancellationToken);
        var waitingResourceReferences = await ExecutionQueueWaitingResourceReferenceResolver.ResolveAsync(
            _db,
            rows,
            cancellationToken);
        if (reportEntityIds is not null)
        {
            // Esta ventana sólo presenta la tarea en un reporte. Sus etiquetas
            // no necesitan decisiones del actor, acciones ni árboles de hijos.
            return new AccessChangeOperationalPage(InPageOrder(rows.Select(item => ToDto(item,
                snapshots.GetValueOrDefault(item.Id), queuePublicIds,
                waitingResourceReference: waitingResourceReferences.GetValueOrDefault(item.Id)))),
                total, page, pageSize, totals);
        }
        var currentApprover = await ResolveCurrentApproverAsync(cancellationToken);
        var allowRequesterSelfApproval = false;
        if (rows.Any(x => x.Status == ExecutionQueueStatuses.Paused))
        {
            allowRequesterSelfApproval = await GetBoolParameterAsync(
                GovernanceParameterKeys.AllowRequesterSelfApproval,
                false,
                cancellationToken);
        }
        var actionCapabilities = new Dictionary<long, AccessChangeTaskDecisionCapabilityDto>();
        var expirationBlocks = await new AgileExpirationService(_db).ExtensionBlockReasonsAsync(rows, cancellationToken);
        var approvalRequirements = new Dictionary<long, IReadOnlyList<ModelChangeApprovalRequirementDto>>();
        foreach (var row in rows)
        {
            approvalRequirements[row.Id] = await ApprovalRequirementsDtoAsync(row, currentApprover?.SysUserId ?? 0, cancellationToken);
            actionCapabilities[row.Id] = await ResolveActionCapabilityAsync(
                row,
                currentApprover,
                allowRequesterSelfApproval,
                cancellationToken,
                snapshots.GetValueOrDefault(row.Id)?.AppliedAt is not null,
                expirationBlocks[row.Id]);
        }
        var descendantsByRoot = await ExecutionQueueDescendantQuery.LoadAsync(
            _db,
            rows.Select(x => x.Id),
            cancellationToken);
        var childSummaries = await ExecutionQueueDescendantQuery.SummariesAsync(_db, descendantsByRoot, cancellationToken);

        var pendingOperations = await TaskPendingOperationSummaryQuery.ModelAsync(
            _db, rows.Select(row => row.Id).ToArray(), cancellationToken, childSummaries);
        return new AccessChangeOperationalPage(
            InPageOrder(rows.Select(x => ToDto(
                x,
                snapshots.GetValueOrDefault(x.Id),
                queuePublicIds,
                actionCapabilities[x.Id],
                waitingResourceReferences.GetValueOrDefault(x.Id)) with
                {
                    ApprovalRequirements = approvalRequirements[x.Id],
                    ChildSummary = childSummaries.GetValueOrDefault(x.Id),
                    PendingOperations = pendingOperations.GetValueOrDefault(x.Id) ?? []
                })),
            total,
            page,
            pageSize,
            totals);
    }

    public async Task<AccessChangeTaskDto?> GetByIdAsync(
        Guid id,
        CancellationToken cancellationToken = default
    )
    {
        var request = await _db.ModelChangeRequests.AsNoTracking().Include(x => x.Snapshot)
            .SingleOrDefaultAsync(x => x.PublicId == id && !UnavailableModelResources.EntityTypes.Contains(x.EntityType), cancellationToken);
        if (request is not null) return await LocalDetailAsync(request, cancellationToken);
        var item = await ModelTasks().FirstOrDefaultAsync(x => x.PublicId == id
            && !UnavailableModelResources.EntityTypes.Contains(x.EntityType), cancellationToken);
        if (item is null) return null;
        var owner = await _db.ModelChangeRequests.AsNoTracking().Include(x => x.Snapshot)
            .SingleOrDefaultAsync(x => x.ExecutionQueueItemId == item.Id, cancellationToken);
        if (owner is not null) return await LocalDetailAsync(owner, cancellationToken);

        var snapshot = await _db.AccessChangeEntitySnapshots
            .FirstOrDefaultAsync(x => x.ExecutionQueueItemId == item.Id && !x.IsDeleted, cancellationToken);
        var queuePublicIds = await LoadQueuePublicIdsAsync([item], snapshot is null ? [] : [snapshot], cancellationToken);
        var waitingResourceReferences = await ExecutionQueueWaitingResourceReferenceResolver.ResolveAsync(
            _db,
            [item],
            cancellationToken);
        var currentApprover = await ResolveCurrentApproverAsync(cancellationToken);
        var allowRequesterSelfApproval = false;
        if (item.Status == ExecutionQueueStatuses.Paused)
        {
            allowRequesterSelfApproval = await GetBoolParameterAsync(
                GovernanceParameterKeys.AllowRequesterSelfApproval,
                false,
                cancellationToken);
        }
        var decisionCapability = await ResolveActionCapabilityAsync(
            item,
            currentApprover,
            allowRequesterSelfApproval,
            cancellationToken,
            snapshot?.AppliedAt is not null);

        var descendantsByRoot = await ExecutionQueueDescendantQuery.LoadAsync(
            _db,
            new[] { item.Id },
            cancellationToken);
        var childSummaries = await ExecutionQueueDescendantQuery.SummariesAsync(_db, descendantsByRoot, cancellationToken);

        var resourceRoles = await new NotificationAccessPolicy(_db, _currentSysUser)
            .RolesAsync(currentApprover?.SysUserId ?? 0, cancellationToken);
        var changeContext = await NotificationContextQuery.ForExecutionAsync(_db, item, "", cancellationToken, includeTaskActors: true);
        changeContext = await new NotificationEventSummaryQuery(_db, resourceRoles)
            .EnrichTaskResourceAsync(changeContext, item, cancellationToken, snapshot);

        var pendingOperations = await TaskPendingOperationSummaryQuery.ModelAsync(_db, [item.Id], cancellationToken, childSummaries);
        ExecutionQueueTaskReferenceDto? blockingTask = null;
        if (queuePublicIds.TryGetValue(item.WaitingForExecutionQueueItemId ?? 0, out var blockerId)
            && NotificationAccessPolicy.CanView(resourceRoles, SysMenuPermissionsDocument.ChangeTasks))
        {
            var references = await ExecutionQueueTaskReferenceQuery.ReadAsync(_db, [blockerId], cancellationToken);
            // El origen histórico de un auxiliar no sustituye la tarea que debe resolverse.
            if (references.GetValueOrDefault(blockerId) is { IsOrigin: false } reference) blockingTask = reference;
        }
        return ToDto(
            item,
            snapshot,
            queuePublicIds,
            decisionCapability,
            waitingResourceReferences.GetValueOrDefault(item.Id)) with
            {
                ApprovalRequirements = await ApprovalRequirementsDtoAsync(item, currentApprover?.SysUserId ?? 0, cancellationToken),
                PreviousApprovalCycles = await ApprovalFlowQuery.ReadPreviousCyclesAsync(_db, "Model", item.PublicId, cancellationToken, item),
                ChangeContext = changeContext,
                BlockingOperationalTask = blockingTask,
                Resources = await new NotificationResourceLinkQuery(_db, resourceRoles,
                    currentApprover?.SysUserId ?? 0).ReadModelAsync(item, cancellationToken),
                ChildSummary = childSummaries.GetValueOrDefault(item.Id),
                PendingOperations = pendingOperations.GetValueOrDefault(item.Id) ?? []
            };
    }

    private static int ParseAffectedPersons(string? payloadJson)
    {
        if (string.IsNullOrWhiteSpace(payloadJson)) return 0;
        try
        {
            using var doc = JsonDocument.Parse(payloadJson);
            if (doc.RootElement.TryGetProperty("affectedPersons", out var prop) && prop.TryGetInt32(out var val))
                return val;
            if (doc.RootElement.TryGetProperty("AffectedPersons", out var prop2) && prop2.TryGetInt32(out var val2))
                return val2;
        }
        catch { }
        return 0;
    }

    public Task<OperationReasonMode> GetGeneralOperationReasonModeAsync(CancellationToken cancellationToken = default)
        => OperationReasonPolicyResolver.ResolveGeneralAsync(_db, cancellationToken);

    public Task<ActionGovernanceSettingsDto> GetActionGovernanceSettingsAsync(
        CancellationToken cancellationToken = default
    )
    {
        return BuildActionGovernanceSettingsDtoAsync(cancellationToken);
    }


    public async Task<ActionGovernancePolicyDto> CreateActionGovernancePolicyAsync(
        SaveActionGovernancePolicyRequest request,
        CancellationToken cancellationToken = default
    )
    {
        ValidatePolicyRequest(request);
        return await SataxisEfTransaction.ExecuteAsync(_db, async ct =>
        {
            var policy = new ActionGovernancePolicy();
            var reasonMode = await OperationReasonPolicyResolver.ResolveGeneralAsync(_db, ct);
            var reason = OperationReasonRules.NormalizeAndValidate(request.OperationReason, reasonMode);
            ApplyPolicyRequest(policy, request, isNew: true);
            await ValidatePolicyPersistenceAsync(policy, ct);
            _db.ActionGovernancePolicies.Add(policy);
            await _db.SaveChangesAsync(ct);
            await PolicyAdministrationAudit().WriteCapturedOperationReasonAsync("Create", nameof(ActionGovernancePolicy), policy.PublicId,
                newValues: ToDto(policy), justification: reason ?? string.Empty, required: reasonMode == OperationReasonMode.Required,
                cancellationToken: ct, module: "Gobierno de cambios", category: "Configuración",
                message: "Se creó la política de gobierno de cambios.");
            await CatalogModelNotice.PublishAppliedAsync(_db, policy, [ExecutionOperationTypes.Create], ct);
            return ToDto(policy);
        }, cancellationToken, IsolationLevel.Serializable);
    }


    public Task<ActionGovernancePolicyDto> ActivateActionGovernancePolicyAsync(
        Guid policyId,
        CancellationToken cancellationToken = default
    )
    {
        return ChangeActionGovernancePolicyStatusAsync(policyId, GovernancePolicyStatuses.Active, cancellationToken);
    }

    public Task<ActionGovernancePolicyDto> DeactivateActionGovernancePolicyAsync(
        Guid policyId,
        CancellationToken cancellationToken = default
    )
    {
        return ChangeActionGovernancePolicyStatusAsync(policyId, GovernancePolicyStatuses.Inactive, cancellationToken);
    }

    public async Task DeleteActionGovernancePolicyAsync(
        Guid policyId,
        CancellationToken cancellationToken = default,
        string? operationReason = null
    )
    {
        await SataxisEfTransaction.ExecuteAsync(_db, async ct =>
        {
            var policy = await Current<ActionGovernancePolicy>()
                .FirstOrDefaultAsync(x => x.PublicId == policyId, ct)
                ?? throw new KeyNotFoundException("No se encontró la política de gobierno de la acción.");
            var reasonMode = await OperationReasonPolicyResolver.ResolveGeneralAsync(_db, ct);
            var reason = OperationReasonRules.NormalizeAndValidate(operationReason, reasonMode);
            var before = ToDto(policy);
            _db.ActionGovernancePolicies.Remove(policy);
            await _db.SaveChangesAsync(ct);
            await PolicyAdministrationAudit().WriteCapturedOperationReasonAsync("Delete", nameof(ActionGovernancePolicy), policy.PublicId,
                oldValues: before,
                justification: reason ?? string.Empty, required: reasonMode == OperationReasonMode.Required,
                cancellationToken: ct, module: "Gobierno de cambios", category: "Configuración",
                message: "Se eliminó la política de gobierno de cambios.");
            await CatalogModelNotice.PublishAppliedAsync(_db, policy, [ExecutionOperationTypes.Delete], ct);
            return true;
        }, cancellationToken, IsolationLevel.Serializable);
    }

    public async Task<string> ResolveActionExecutionModeAsync(
        string entityType,
        string operationType,
        CancellationToken cancellationToken = default
    )
    {
        return (await ActionGovernancePolicyResolver.ResolveAsync(
            _db,
            entityType,
            operationType,
            cancellationToken)).ExecutionMode;
    }

    public async Task<UseCaseResponse> ApproveAsync(Guid taskId, AccessChangeApprovalDecisionRequest? request = null,
        CancellationToken cancellationToken = default)
    {
        if (await _db.ModelChangeRequests.AnyAsync(x => x.PublicId == taskId, cancellationToken))
            return await DecideAndApplyLocalAsync(taskId, request ?? new(), true, cancellationToken);
        return await SataxisEfTransaction.ExecuteAsync(_db, ct => ApproveCoreAsync(taskId, request, ct), cancellationToken, IsolationLevel.Serializable);
    }

    private async Task<UseCaseResponse> ApproveCoreAsync(
        Guid taskId,
        AccessChangeApprovalDecisionRequest? request = null,
        CancellationToken cancellationToken = default
    )
    {
        await AcquireModelRegistrationLockAsync(cancellationToken);
        var item = await ModelTasks().FirstOrDefaultAsync(x => x.PublicId == taskId, cancellationToken);
        if (item is null)
        {
            return Error(UseCaseHttpStatus.NotFound, "No se encontró la tarea pendiente.");
        }
        await _db.Entry(item).ReloadAsync(cancellationToken);
        if (item.Status != ExecutionQueueStatuses.Paused || item.CancelRequested)
        {
            return Error(UseCaseHttpStatus.BadRequest, "Sólo puede aprobarse una tarea pendiente de aprobación.");
        }
        var current = await ResolveCurrentApproverAsync(cancellationToken);
        var requiredApprovalCount = await ResolveRequiredApprovalCountAsync(
            item.EntityType, item.EntityId, item.OperationType, item.PayloadJson, minimumApprovalCount: 0, cancellationToken);
        if (requiredApprovalCount <= 0)
        {
            return Error(UseCaseHttpStatus.BadRequest, "La tarea no requiere aprobaciones.");
        }
        if (!current.CanApprove)
        {
            return UseCaseResponse.Forbidden("No tiene permiso para decidir aprobaciones.");
        }
        if (!await CanCurrentUserDecideTaskAsync(item, current, cancellationToken))
        {
            return UseCaseResponse.Forbidden("La persona solicitante no puede aprobar su propia solicitud.");
        }
        var result = ParseResultJson(item.ResultJson);
        var payloadHash = ComputeApprovalHash(item);
        var workflow = await new ApprovalWorkflowService(_db, _currentSysUser).DecideAsync("Model", item.PublicId, _currentSysUser, true, request?.Comment, cancellationToken, request?.WorkflowId, request?.ExpectedLevel, request?.ObligationId, request?.CycleId, request?.RowVersion);
        // La comprobación de aplicación lee votos persistidos. Ambos guardados permanecen
        // dentro de la misma transacción: decisión, resultado y despacho se confirman juntos.
        await _db.SaveChangesAsync(cancellationToken);
        var approvals = ReadValidApprovals(result, payloadHash);
        var approverKey = current.PublicId?.ToString("D") ?? current.Username.Trim().ToUpperInvariant();
        if (request?.ObligationId is not null || !approvals.Any(approval => string.Equals(ReadApprovalValue(approval, "approverKey"), approverKey, StringComparison.OrdinalIgnoreCase)
            && ReadApprovalValue(approval, "workflowId") == workflow.PublicId.ToString("D")))
        {
            approvals.Add(new Dictionary<string, object?>
            {
                ["approverKey"] = approverKey,
                ["workflowId"] = workflow.PublicId.ToString("D"),
                ["obligationId"] = request?.ObligationId,
                ["operationType"] = workflow.OperationType,
                ["approvalPayloadHash"] = payloadHash,
                ["approvedAt"] = DateTimeOffset.UtcNow,
                ["username"] = current.Username,
                ["displayName"] = current.DisplayName,
                ["email"] = current.Email,
                ["sysUserId"] = current.SysUserId,
                ["id"] = current.PublicId?.ToString("D") ?? string.Empty,
                ["roles"] = current.Roles,
                ["groupIds"] = current.GroupIds,
                ["groupNames"] = current.GroupNames,
                ["ipAddress"] = _currentSysUser.IpAddress,
                ["userAgent"] = _currentSysUser.UserAgent,
                ["requestPath"] = _currentSysUser.RequestPath,
                ["correlationId"] = _currentSysUser.CorrelationId,
                ["comment"] = request?.Comment?.Trim() ?? string.Empty
            });
        }
        var approvalCount = approvals.Count;
        var approved = approvalCount >= requiredApprovalCount
            && await ModelChangeApprovalGate.IsSatisfiedAsync(_db, item, cancellationToken);
        if (approved)
            await ResourcePermissionApprovalGuard.RequireRequesterAsync(_db, item.PayloadJson, item.RequestedBySysUserId, cancellationToken);
        result["approved"] = approved;
        result["approvedAt"] = approved ? DateTimeOffset.UtcNow : null;
        result["approvalPayloadHash"] = approved ? payloadHash : string.Empty;
        result["requiredApprovalCount"] = requiredApprovalCount;
        result["approvalCount"] = approvalCount;
        result["approvals"] = approvals;
        result["approvalResetAt"] = null;
        result["approvalResetReason"] = string.Empty;
        result["approvedByUsername"] = current.Username;
        result["approvedByDisplayName"] = current.DisplayName;
        result["approvedByEmail"] = current.Email;
        result["approvedBySysUserId"] = current.SysUserId;
        result["approvedByPublicId"] = current.PublicId?.ToString() ?? string.Empty;
        result["approvedByRoles"] = current.Roles;
        result["approvedByGroupIds"] = current.GroupIds;
        result["approvedByGroupNames"] = current.GroupNames;
        result["approvedFromIp"] = _currentSysUser.IpAddress;
        result["approvedFromUserAgent"] = _currentSysUser.UserAgent;
        result["approvedRequestPath"] = _currentSysUser.RequestPath;
        result["approvedCorrelationId"] = _currentSysUser.CorrelationId;
        var workerDispatch = approved
            ? await ApplyModelDispatchDecisionAsync(item, result, approvalCount, requiredApprovalCount, cancellationToken)
            : null;
        item.ResultJson = JsonSerializer.Serialize(result);
        if (!approved)
        {
            item.ProgressMessage = $"Aprobación registrada por {current.DisplayNameOrUsername}: {approvalCount} de {requiredApprovalCount}.";
        }
        else if (workerDispatch is null)
        {
            item.ProgressMessage = $"Aprobado por {current.DisplayNameOrUsername}. Pendiente de programar o aplicar en plataforma.";
        }
        item.UpdatedAt = DateTimeOffset.UtcNow;
        await UpdateSnapshotStatusAsync(
            item.Id,
            approved ? AccessChangeSnapshotStatuses.PendingExecution : AccessChangeSnapshotStatuses.PendingApproval,
            cancellationToken);
        await ProjectSecurityMatrixPublicationStateAsync(
            item,
            approved ? SecurityMatrixStatuses.Approved : SecurityMatrixStatuses.PendingApproval,
            approved ? current.SysUserId : null,
            cancellationToken);
        await ProjectAccessPolicyExceptionChangeStateAsync(
            item,
            approved ? "PendingApplication" : "PendingApproval",
            cancellationToken);
        await _db.SaveChangesAsync(cancellationToken);
        if (workerDispatch is not null)
        {
            await AuditWorkerDispatchDecisionAsync(item, workerDispatch, "AccessChangeTaskApproval", cancellationToken);
        }
        return UseCaseResponse.Ok(await ToDtoAsync(item, cancellationToken: cancellationToken));
    }

    public async Task<UseCaseResponse> RejectAsync(Guid taskId, AccessChangeApprovalDecisionRequest request,
        CancellationToken cancellationToken = default)
    {
        if (await _db.ModelChangeRequests.AnyAsync(x => x.PublicId == taskId, cancellationToken))
            return await DecideAndApplyLocalAsync(taskId, request, false, cancellationToken);
        return await SataxisEfTransaction.ExecuteAsync(_db, ct => RejectCoreAsync(taskId, request, ct), cancellationToken, IsolationLevel.Serializable);
    }

    private async Task<UseCaseResponse> RejectCoreAsync(
        Guid taskId,
        AccessChangeApprovalDecisionRequest request,
        CancellationToken cancellationToken = default
    )
    {
        if (string.IsNullOrWhiteSpace(request.Comment))
        {
            return Error(UseCaseHttpStatus.BadRequest, "El comentario es obligatorio para rechazar la tarea.");
        }
        await AcquireModelRegistrationLockAsync(cancellationToken);
        var item = await ModelTasks().FirstOrDefaultAsync(x => x.PublicId == taskId, cancellationToken);
        if (item is null)
        {
            return Error(UseCaseHttpStatus.NotFound, "No se encontró la tarea pendiente.");
        }
        await _db.Entry(item).ReloadAsync(cancellationToken);
        if (item.Status != ExecutionQueueStatuses.Paused)
        {
            return Error(UseCaseHttpStatus.BadRequest, "Sólo puede rechazarse una tarea pendiente de aprobación.");
        }
        var current = await ResolveCurrentApproverAsync(cancellationToken);
        if (!current.CanApprove)
        {
            return UseCaseResponse.Forbidden("No tiene permiso para decidir aprobaciones.");
        }
        if (!await CanCurrentUserDecideTaskAsync(item, current, cancellationToken))
        {
            return UseCaseResponse.Forbidden("La persona solicitante no puede rechazar su propia solicitud.");
        }
        return await SataxisEfTransaction.ExecuteAsync(_db, async ct =>
        {
            await new ApprovalWorkflowService(_db, _currentSysUser).DecideAsync("Model", item.PublicId, _currentSysUser, false, request.Comment, ct, request.WorkflowId, request.ExpectedLevel, request.ObligationId, request.CycleId, request.RowVersion);
            if (IsDiscardableModelProposal(item) || AgileAssignmentRemovalReservation.IsRemoval(item))
                await RevertEntitySnapshotAsync(item, ct);

            var result = ParseResultJson(item.ResultJson);
            result["approved"] = false;
            result["rejected"] = true;
            result["rejectedAt"] = DateTimeOffset.UtcNow;
            result["rejectedByUsername"] = current.Username;
            result["rejectedByDisplayName"] = current.DisplayName;
            result["rejectedByPublicId"] = current.PublicId?.ToString("D") ?? string.Empty;
            result["rejectionComment"] = request.Comment.Trim();
            item.ResultJson = JsonSerializer.Serialize(result);
            item.Status = ExecutionQueueStatuses.Rejected;
            item.FinishedAt = DateTimeOffset.UtcNow;
            item.PausedAt = null;
            item.PauseReason = string.Empty;
            item.ProgressMessage = $"Rechazado por {current.DisplayNameOrUsername}. La propuesta no alteró el modelo efectivo.";
            item.UpdatedAt = DateTimeOffset.UtcNow;
            await UpdateSnapshotStatusAsync(item.Id, AccessChangeSnapshotStatuses.Rejected, ct);
            await ProjectSecurityMatrixPublicationStateAsync(item, SecurityMatrixStatuses.Rejected, null, ct);
            await ProjectAccessPolicyExceptionChangeStateAsync(item, "Rejected", ct);
            await _db.SaveChangesAsync(ct);
            return UseCaseResponse.Ok(await ToDtoAsync(item, cancellationToken: ct));
        }, cancellationToken, IsolationLevel.Serializable);
    }

    public async Task<UseCaseResponse> PrepareEntityAsync(
        PrepareEntityAccessChangeTaskRequest request,
        CancellationToken cancellationToken = default
    )
    {
        if (request.EntityId <= 0 || string.IsNullOrWhiteSpace(request.EntityType))
        {
            return Error(UseCaseHttpStatus.BadRequest, "La entidad del cambio es obligatoria.");
        }
        if (!GovernedExecutionQueueJobTypes.Contains(request.JobType))
        {
            return Error(UseCaseHttpStatus.BadRequest, "El tipo de trabajo no pertenece a «Cambios y operaciones generales».");
        }
        if (!ExecutionOperationTypes.All.Contains(request.OperationType, StringComparer.OrdinalIgnoreCase))
        {
            return Error(UseCaseHttpStatus.BadRequest, "Debe indicar un tipo de operación válido para el cambio gobernado.");
        }
        request = await WithFormalResourcePermissionsAsync(request, cancellationToken);
        var unitModel = request.EntityType == nameof(OrganizationUnit) && request.OperationVariant == "OrganizationUnitModel";
        var applicationModel = request.EntityType == nameof(BusinessApplication) && request.OperationVariant == BusinessApplicationManagementService.ModelVariant;
        var positionModel = request.EntityType == nameof(Position) && request.JobType == ExecutionQueueTypes.PositionModelApplication
            && request.OperationVariant == FormalOrganizationModelProposalVariants.Position;
        var contextualModel = request.EntityType == nameof(OrganizationUnitPosition) && request.JobType == ExecutionQueueTypes.AccessModelReconciliation
            && request.OperationType == ExecutionOperationTypes.UpdateAttributes
            && request.OperationVariant is null;
        var personModel = request.EntityType == nameof(Person)
            && PersonDefinitionModelCommand.IsPersonScope(request.OperationVariant, request.GovernanceEntityType ?? request.EntityType, request.OperationType);
        var linkedUser = request.EntityType == nameof(Person) && request.LinkedUserCommandJson is not null
            ? JsonSerializer.Deserialize<PersonLinkedUserLifecycle>(request.LinkedUserCommandJson) : null;
        if (request.PolicyScopes is not null && ((!unitModel && !applicationModel && !personModel && !positionModel && !contextualModel && linkedUser is null) || request.PolicyScopes.Count == 0
            || request.PolicyScopes[0].EntityType != (request.GovernanceEntityType ?? request.EntityType)
            || request.PolicyScopes[0].OperationType != request.OperationType
            || request.PolicyScopes.Any(x => personModel
                ? !PersonDefinitionModelCommand.IsPersonScope(request.OperationVariant, x.EntityType, x.OperationType)
                    && !(linkedUser is not null && x.EntityType == nameof(SysUser) && x.OperationType == linkedUser.Operation)
                : linkedUser is not null ? x.EntityType != nameof(Person) && (x.EntityType != nameof(SysUser) || x.OperationType != linkedUser.Operation)
                : unitModel ? x.EntityType is not (nameof(OrganizationUnit) or nameof(OrganizationUnitPosition) or nameof(OrganizationUnitPositionLaborRole))
                : positionModel ? x.EntityType != nameof(Position) && (x.EntityType != nameof(PositionLaborRole) || x.OperationType is not (ExecutionOperationTypes.Create or ExecutionOperationTypes.Delete))
                : contextualModel ? x.EntityType != nameof(OrganizationUnitPosition) && (x.EntityType != nameof(OrganizationUnitPositionLaborRole) || x.OperationType is not (ExecutionOperationTypes.Create or ExecutionOperationTypes.Delete))
                : x.EntityType is not (nameof(BusinessApplication) or nameof(BusinessApplicationConnector) or nameof(TechnicalRole) or nameof(TechnicalPermission)))))
            return UseCaseResponse.BadRequest("Los ámbitos de aprobación no corresponden al comando de cambio de modelo.");
        if (request.GovernanceEntityType is not null
            && !(request.EntityType == nameof(Person) && request.GovernanceEntityType == nameof(Account)
                && (request.OperationType is ExecutionOperationTypes.Create or ExecutionOperationTypes.UpdateConnectors) && request.OperationVariant == "AccountCreationPlan")
                && !(unitModel && request.GovernanceEntityType == nameof(OrganizationUnitPosition) && request.PolicyScopes is not null)
                && !(applicationModel && request.PolicyScopes is not null)
                && !(personModel && request.PolicyScopes is not null)
                && !(request.OperationVariant == ManualBusinessActionService.Variant && request.EntityType == nameof(CertificationItem)
                    && request.GovernanceEntityType == nameof(AccessDeviation) && request.OperationType is ExecutionOperationTypes.Grant or ExecutionOperationTypes.Revoke))
            return UseCaseResponse.BadRequest("El alcance de la política no corresponde a esta propuesta de modelo.");
        if (ModelActionExecutionPolicies.Find(request.GovernanceEntityType ?? request.EntityType, request.OperationType) is null)
        {
            return Error(
                UseCaseHttpStatus.BadRequest,
                $"La acción {request.EntityType}/{request.OperationType} no pertenece al catálogo configurable.");
        }
        if ((request.Resources ?? Array.Empty<AccessChangeExecutionResource>()).Any(x =>
                string.IsNullOrWhiteSpace(x.ResourceKey) || string.IsNullOrWhiteSpace(x.SafeDescription)))
        {
            return Error(UseCaseHttpStatus.BadRequest, "Cada recurso adicional debe indicar una clave y una descripción segura.");
        }
        var snapshotValidationError = ValidateSnapshotContract(
            request.BeforeJson,
            request.AfterJson,
            request.OperationType,
            request.EntityType,
            request.OperationVariant);
        if (snapshotValidationError is not null)
        {
            return Error(UseCaseHttpStatus.BadRequest, snapshotValidationError);
        }

        var people = (request.PersonIds ?? Array.Empty<long>()).Where(x => x > 0).Distinct().OrderBy(x => x).ToArray();
        var requiresCapturedReason = request.OperationVariant is "CatalogDefinition" or "SecurityDefinition"
            || request.EntityType is nameof(Company) or nameof(CostCenter) or nameof(Person) or nameof(PersonOrganizationalAssignment)
            or nameof(PersonAdditionalLaborRoleAssignment)
            or nameof(TechnicalPlatform) or nameof(Connector) or nameof(TechnicalConnection)
            or nameof(OrganizationUnit) or nameof(OrganizationUnitType) or nameof(Position)
            or nameof(OrganizationUnitPosition) or nameof(OrganizationUnitPositionLaborRole) or nameof(PositionLaborRole)
            or nameof(LaborRole) or nameof(TechnicalRole) or nameof(TechnicalPermission)
            or nameof(BusinessProcess) or nameof(BusinessApplication) or nameof(BusinessApplicationConnector)
            or nameof(SysUser) or nameof(SysGroup) or nameof(SysRole) or nameof(SoDRule)
            or nameof(AccessDeviation) or nameof(CertificationItem) or nameof(ScheduledJob) or nameof(AccessPolicyException)
            or nameof(CertificationCampaign) or nameof(MatrixGroup) or nameof(MatrixTemplate) or nameof(SecurityMatrix)
            or nameof(ReportDefinition) or nameof(Account)
            or nameof(AgileTribe) or nameof(AgileSquad) or nameof(AgileChapter) or nameof(AgileGuild)
            or nameof(AgileRole) or nameof(AgileStructureRoleConfiguration) or nameof(PersonAgileRoleAssignment);
        ModelChangeAdmissionEvidence? modelAdmission = null;
        string BuildPayload(string? reason, OperationReasonRequirements? reasonRequirements) => JsonSerializer.Serialize(new
        {
            action = request.Summary,
            operationType = request.OperationType,
            operationTypes = request.OperationTypes ?? [request.OperationType],
            operationVariant = string.IsNullOrWhiteSpace(request.OperationVariant)
                ? null
                : request.OperationVariant.Trim(),
            entityType = request.EntityType,
            governanceEntityType = request.GovernanceEntityType,
            policyScopes = request.PolicyScopes,
            requiredResourcePermissionKeys = request.RequiredResourcePermissionKeys,
            approvalTargetScopes = request.ApprovalTargetScopes,
            entityId = request.EntityId,
            personIds = people,
            resourceKeys = (request.Resources ?? Array.Empty<AccessChangeExecutionResource>())
                .Select(x => x.ResourceKey.Trim().ToLowerInvariant())
                .Distinct(StringComparer.Ordinal)
                .OrderBy(x => x, StringComparer.Ordinal)
                .ToArray(),
            affectedPersons = people.Length,
            modelDefinitionJson = request.ModelDefinitionJson,
            modelAdmission,
            linkedUserCommandJson = request.LinkedUserCommandJson,
            modelDependencyTaskIds = request.ModelDependencyTaskIds,
            updateIntent = request.UpdateIntent,
            baseRowVersion = request.BaseRowVersion,
            execute = request.Execute,
            dryRun = request.DryRun,
            addedRoles = request.AddedRoles ?? Array.Empty<AccessChangeItem>(),
            removedRoles = request.RemovedRoles ?? Array.Empty<AccessChangeItem>(),
            addedPermissions = request.AddedPermissions ?? Array.Empty<AccessChangeItem>(),
            removedPermissions = request.RemovedPermissions ?? Array.Empty<AccessChangeItem>(),
            reason,
            reasonRequirements,
            beforeJson = string.IsNullOrWhiteSpace(request.BeforeJson) ? "{}" : request.BeforeJson,
            afterJson = string.IsNullOrWhiteSpace(request.AfterJson) ? "{}" : request.AfterJson
        });
        return await SataxisEfTransaction.ExecuteAsync(_db, async ct =>
        {
            await AcquireModelRegistrationLockAsync(ct);
            OperationReasonRequirements? reasonRequirements = null;
            string? reason;
            if (requiresCapturedReason)
            {
                IReadOnlyList<ModelChangePolicyScope> scopes = request.PolicyScopes ?? (request.OperationTypes ?? [request.OperationType])
                    .Select(operation => new ModelChangePolicyScope(request.GovernanceEntityType ?? request.EntityType, operation))
                    .ToArray();
                if (contextualModel || request.EntityType == nameof(PersonAgileRoleAssignment)
                    || request.EntityType == nameof(PositionLaborRole) && request.OperationType == ExecutionOperationTypes.UpdateAttributes
                    || request.EntityType == nameof(PersonOrganizationalAssignment) && request.OperationType == ExecutionOperationTypes.UpdateAttributes)
                {
                    using var scopePayload = JsonDocument.Parse(JsonSerializer.Serialize(new
                    {
                        beforeJson = request.BeforeJson, afterJson = request.AfterJson, operationVariant = request.OperationVariant
                    }));
                    scopes = ModelBusinessActionScopes.Resolve(scopes, scopePayload.RootElement);
                }
                reasonRequirements = await OperationReasonPolicyResolver.ResolveAsync(_db, scopes,
                    request.EntityType == nameof(AccessPolicyException) && request.OperationType == ExecutionOperationTypes.Grant, ct);
                try { reason = OperationReasonRules.NormalizeAndValidate(request.Reason, reasonRequirements.EffectiveMode); }
                catch (ValidationException error) { return UseCaseResponse.BadRequest(error.Message); }
            }
            else
            {
                reason = string.IsNullOrWhiteSpace(request.Reason) ? request.Summary : request.Reason.Trim();
            }
            modelAdmission = await ModelChangeAdmissionGuard.RequireProposalAsync(_db, request, ct);
            var payload = BuildPayload(reason, reasonRequirements);
            if (request.InternalOperationReasonContext is { } inheritedReasonContext)
            {
                var payloadNode = JsonNode.Parse(payload)!.AsObject();
                payloadNode["reasonContext"] = JsonSerializer.SerializeToNode(inheritedReasonContext,
                    new JsonSerializerOptions(JsonSerializerDefaults.Web));
                payload = payloadNode.ToJsonString();
            }
            var continuityValidationError = await ValidateSnapshotContinuityAsync(
                request.EntityType.Trim(),
                request.EntityId,
                request.JobType,
                request.BeforeJson,
                ct,
                request.OperationVariant);
            if (continuityValidationError is not null)
            {
                return Error(UseCaseHttpStatus.BadRequest, continuityValidationError);
            }
            var task = await CreatePausedTaskAsync(
                request.JobType,
                request.EntityType.Trim(),
                request.EntityId,
                request.OperationType,
                payload,
                $"{request.Summary} · Alcance inicial: {people.Length} Identidades",
                ct,
                personIds: people,
                declaredResources: request.Resources,
                baseSnapshotJson: request.BeforeJson,
                governanceEntityType: request.GovernanceEntityType,
                requestedAvailableAt: request.AvailableAt,
                organizationalNoticeRequest: request);
            await UpsertEntitySnapshotAsync(task.Id, request, ct);
            await new FormalAssignmentReconciliationCheckpointService(_db).CaptureAsync(task, request, people, ct);
            return UseCaseResponse.Created(await ToDtoAsync(task, cancellationToken: ct));
        }, cancellationToken, IsolationLevel.Serializable);
    }

    public async Task<UseCaseResponse> UpdatePersonByInternalIdAsync(
        long internalPersonId,
        Person input,
        CancellationToken cancellationToken = default,
        IReadOnlyList<string>? requestedProperties = null,
        string? operationReason = null,
        string? linkedUserAction = null,
        bool canManageLinkedUser = false
    )
    {
        var personId = internalPersonId;
        var submissionKey = _db.Database.CurrentTransaction is null && _audit is not null ? ModelSubmissionKey : null;
        var result = await SataxisEfTransaction.ExecuteAsync(_db, async ct =>
        {
        await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(_db, ct);
        _db.ChangeTracker.Clear();
        var person = await All<Person>().FirstOrDefaultAsync(x => x.Id == personId && !x.IsDeleted && !x.CreationPending, ct);
        if (person is null)
        {
            return Error(UseCaseHttpStatus.NotFound, "No se encontró la Identidad.");
        }
        if (!person.RowVersion.AsSpan().SequenceEqual(input.RowVersion))
            return UseCaseResponse.Conflict("La Identidad cambió desde su lectura. Recargue los datos antes de guardar.");
        var before = PersonUpdateSnapshot.Capture(person);
        var proposed = PersonUpdateSnapshot.Capture(input) with { RowVersion = before.RowVersion };
        var intent = GovernedProfileUpdateIntent.Describe(before, proposed, requestedProperties);
        var changePending = await ExecutionQueueDependencyQuery.ReadCommitted(_db).BlockingModelOperations().AsNoTracking().Where(x =>
            !x.IsDeleted
            && x.EntityType == ModelActionExecutionPolicies.PersonEntityType
            && x.EntityId == person.Id
            && (x.OperationType == ExecutionOperationTypes.Delete || x.OperationType == ExecutionOperationTypes.UpdateAttributes
                || x.OperationType == ExecutionOperationTypes.Activate || x.OperationType == ExecutionOperationTypes.Deactivate
                || x.OperationType == ExecutionOperationTypes.Create || x.OperationType == ExecutionOperationTypes.AssignRelation)
            && (x.Status == ExecutionQueueStatuses.Paused
                || x.Status == ExecutionQueueStatuses.Scheduled
                || x.Status == ExecutionQueueStatuses.Queued
                || x.Status == ExecutionQueueStatuses.Retry
                || x.Status == ExecutionQueueStatuses.Running || x.Status == ExecutionQueueStatuses.Failed)).Select(x => x.PayloadJson).ToArrayAsync(ct);
        if (changePending.Any(payload => !ApplicationConnectorAccountRecipientAccessService.AllowsIndependentNotes(payload, intent)))
        {
            return Error(UseCaseHttpStatus.Conflict, "La Identidad tiene otro cambio pendiente y no puede modificarse.");
        }

        var costCenterValidation = await FormalOrganizationValidation.ValidatePersonCostCenterAsync(
            _db,
            input.CompanyId,
            input.CostCenterId,
            ct,
            !IsActivePersonStatus(input.EmploymentStatus) ? person.CostCenterId : null);
        if (costCenterValidation is not null)
        {
            return costCenterValidation;
        }

        var previousEmploymentStatus = person.EmploymentStatus;
        var requestedEmploymentStatus = input.EmploymentStatus;
        var wasActive = IsActivePersonStatus(previousEmploymentStatus);
        var willBeActive = IsActivePersonStatus(requestedEmploymentStatus);
        if (intent.ChangedProperties.Count == 0)
            return UseCaseResponse.Ok(person);
        if (!PersonEmploymentTermination.IsRequested(before, proposed))
            await ModelChangeAdmissionGuard.RequireWriteAsync(_db, nameof(Person), person.Id, ct, intent);
        if (PersonEmploymentStatuses.IsTerminated(proposed.EmploymentStatus)
            && (!PersonEmploymentStatuses.IsTerminated(before.EmploymentStatus)
                || before.TerminationDate != proposed.TerminationDate))
        {
            if (!proposed.TerminationDate.HasValue)
                return UseCaseResponse.BadRequest("Indique la fecha de baja de la Identidad.");
            if (proposed.TerminationDate.Value > DateTimeOffset.UtcNow)
                return UseCaseResponse.BadRequest("La fecha de baja debe ser hoy o una fecha anterior.");
        }
        proposed = proposed with { UpdateIntent = intent };
        var employmentChanged = PersonProfileModelCommand.StateChanged(before, proposed);
        PersonLinkedUserLifecycle? linkedUser;
        try
        {
            linkedUser = employmentChanged ? await PersonLinkedUserLifecycle.PrepareAsync(_db, person, proposed.EmploymentStatus,
                false, linkedUserAction, canManageLinkedUser, _currentSysUser.SysUserPublicId, ct, _permissions) : null;
        }
        catch (ValidationException error) { return UseCaseResponse.Conflict(error.Message); }
        var personOperations = PersonProfileModelCommand.Operations(before, proposed);
        var requiredPermissions = await CatalogResourcePermissions.RequireAsync(_permissions, nameof(Person), personOperations, ct);
        if (_permissions is not null && before.CostCenterId != proposed.CostCenterId)
        {
            await _permissions.RequireAsync([CostCenterPermissions.UpdateMembership], ct);
            requiredPermissions = [.. requiredPermissions ?? [], CostCenterPermissions.UpdateMembership];
        }
        var scopes = PersonProfileModelCommand.Scopes(personOperations, linkedUser);
        var operations = scopes.Select(x => x.OperationType).Distinct().ToArray();
        var reasonRequirements = await OperationReasonPolicyResolver.ResolveAsync(_db, scopes, false, ct);
        string? reason;
        try { reason = OperationReasonRules.NormalizeAndValidate(operationReason, reasonRequirements.EffectiveMode); }
        catch (ValidationException error) { return UseCaseResponse.BadRequest(error.Message); }
        var syncProfile = PersonUpdateSnapshot.ChangesUserProfile(intent);
        var linkedUserError = syncProfile ? await SysUserIdentityProfileSynchronization.ValidateAsync(
            _db, person.Id, proposed.Email, string.Join(' ', new[] { proposed.FirstName, proposed.LastName }.Where(x => !string.IsNullOrWhiteSpace(x))), ct) : null;
        if (linkedUserError is not null) return UseCaseResponse.BadRequest(linkedUserError);
        if (submissionKey is Guid key && operations.SequenceEqual([ExecutionOperationTypes.UpdateAttributes])
            && IsLocalPersonProfile(intent))
        {
            var local = await RegisterLocalAsync(person, new(nameof(Person), person.Id, ExecutionQueueTypes.FormalOrganizationLifecycle,
                ExecutionOperationTypes.UpdateAttributes, $"Actualizar ficha de la Identidad · {person.FullName}", reason,
                JsonSerializer.Serialize(before), JsonSerializer.Serialize(proposed), [],
                OperationVariant: LocalPersonProfileVariant, UpdateIntent: intent,
                BaseRowVersion: Convert.ToBase64String(before.RowVersion), RequiredResourcePermissionKeys: requiredPermissions), key, ct);
            await _audit!.WriteCapturedChangeAsync("RequestPersonChange", nameof(Person), person.PublicId, before, proposed,
                context: new { TaskId = local.PublicId, Operations = operations }, reason ?? "",
                reasonRequirements.EffectiveMode == OperationReasonMode.Required, cancellationToken: ct,
                module: "IAM", category: "Identidades", message: "Se registró la propuesta completa de la Identidad.");
            return UseCaseResponse.Accepted(await LocalDetailAsync(local, ct));
        }
        if (employmentChanged || await GovernedCatalogCommand.NeedsGovernanceAsync(_db, nameof(Person), personOperations, ct))
        {
            var stateChanged = wasActive != willBeActive || PersonEmploymentTermination.IsRequested(before, proposed);
            var registration = await PrepareEntityAsync(
                new PrepareEntityAccessChangeTaskRequest(
                    nameof(Person),
                    person.Id,
                    stateChanged ? willBeActive ? ExecutionQueueTypes.AccessModelReconciliation : ExecutionQueueTypes.AgilePersonLifecycle
                        : ExecutionQueueTypes.FormalOrganizationLifecycle,
                    operations[0],
                    $"Actualizar ficha de la Identidad · {person.FullName}",
                    reason,
                    JsonSerializer.Serialize(before),
                    JsonSerializer.Serialize(proposed),
                    stateChanged ? new[] { person.Id } : Array.Empty<long>(),
                    Execute: true,
                    OperationVariant: stateChanged ? willBeActive ? null : "PersonAgileLifecycle" : PersonProfileModelCommand.Variant,
                    UpdateIntent: intent, BaseRowVersion: Convert.ToBase64String(before.RowVersion), OperationTypes: operations,
                    PolicyScopes: linkedUser is null ? null : scopes,
                    ModelDefinitionJson: PersonEmploymentTermination.IsRequested(before, proposed)
                        ? await PersonEmploymentTermination.CaptureAsync(_db, person.Id, ct) : null,
                    LinkedUserCommandJson: linkedUser is null ? null : JsonSerializer.Serialize(linkedUser),
                    RequiredResourcePermissionKeys: _permissions is not null && linkedUser is not null
                        ? [.. requiredPermissions ?? [], .. linkedUser.RequiredPermissions()] : requiredPermissions),
                ct);
            if ((int)registration.Status >= 400 || registration.Value is not AccessChangeTaskDto task)
            {
                throw new InvalidOperationException("No se pudo registrar la actualización gobernada de la Identidad; no se guardó ningún campo.");
            }
            if (!stateChanged)
            {
                var queued = _db.ExecutionQueueItems.Local.Single(x => x.PublicId == task.Id);
                await GovernedCommandApplicationCheckpoint.CaptureAsync<Person>(_db, queued.Id, person.Id, ct);
            }
            if (_audit is not null)
                await _audit.WriteCapturedChangeAsync("RequestPersonChange", nameof(Person), person.PublicId, before,
                    proposed, context: new { TaskId = task.Id, Operations = operations }, reason ?? string.Empty,
                    reasonRequirements.EffectiveMode == OperationReasonMode.Required, cancellationToken: ct,
                    module: "IAM", category: "Identidades", message: "Se registró la propuesta completa de la Identidad.");
            return UseCaseResponse.Accepted(new GovernedUpdateReceipt(false, "person", person.PublicId, task.Id));
        }

        await ModelChangeAdmissionGuard.RequireDefinitionAsync(_db, nameof(Person), person.Id, before, proposed, ct, intent);
        linkedUserError = syncProfile ? await SysUserIdentityProfileSynchronization.ApplyAsync(
            _db, person.Id, proposed.Email, string.Join(' ', new[] { proposed.FirstName, proposed.LastName }.Where(x => !string.IsNullOrWhiteSpace(x))), ct) : null;
        if (linkedUserError is not null) return UseCaseResponse.BadRequest(linkedUserError);
        proposed.ApplyTo(person);
        person.UpdatedAt = DateTimeOffset.UtcNow;
        await _db.SaveChangesAsync(ct);
        if (_audit is not null)
            await _audit.WriteCapturedOperationReasonAsync("Update", nameof(Person), person.PublicId, before, proposed,
                reason ?? string.Empty, reasonRequirements.EffectiveMode == OperationReasonMode.Required,
                cancellationToken: ct, module: "IAM", category: "Identidades", message: "Se actualizó la ficha de la Identidad.");
        await FormalCatalogNotice.CaptureAsync(_db, person, personOperations, [], ct, beforeValues: before, afterValues: proposed);
        return UseCaseResponse.Ok(person);
        }, cancellationToken, IsolationLevel.Serializable);
        if (result.Value is not AccessChangeTaskDto localTask) return result;
        if (localTask.ApplicationStatus == ModelChangeRequestStatuses.Accepted)
            localTask = await GovernedCatalogCommand.ApplyAcceptedAsync(_db, this, localTask, ApplyLocalPersonProfileAsync, cancellationToken);
        var effective = await All<Person>().SingleAsync(x => x.Id == personId && !x.IsDeleted, cancellationToken);
        if (localTask.ApplicationStatus == ModelChangeRequestStatuses.Applied)
            return UseCaseResponse.Ok(effective);
        return UseCaseResponse.Accepted(new GovernedUpdateReceipt(false, "person", effective.PublicId, localTask.Id, localTask));
    }

    public async Task<UseCaseResponse> RevertAsync(
        Guid taskId,
        CancellationToken cancellationToken = default
    ) => await RevertAsync(taskId, null, cancellationToken);

    public async Task<UseCaseResponse> RevertAsync(Guid taskId, string? operationReason,
        CancellationToken cancellationToken = default)
    {
        OperationReasonMode reasonMode;
        string? reason;
        try
        {
            reasonMode = await OperationReasonPolicyResolver.ResolveGeneralAsync(_db, cancellationToken);
            reason = OperationReasonRules.NormalizeAndValidate(operationReason, reasonMode);
        }
        catch (ValidationException validationError) { return UseCaseResponse.BadRequest(validationError.Message); }
        if (await _db.ModelChangeRequests.AnyAsync(x => x.PublicId == taskId, cancellationToken))
            return await WithdrawLocalAsync(taskId, reason, reasonMode, cancellationToken);
        var item = await ModelTasks().FirstOrDefaultAsync(x => x.PublicId == taskId, cancellationToken);
        if (item is null)
        {
            return Error(UseCaseHttpStatus.NotFound, "No se encontró la tarea pendiente.");
        }
        var snapshotApplied = await _db.AccessChangeEntitySnapshots.AnyAsync(snapshot =>
            snapshot.ExecutionQueueItemId == item.Id && !snapshot.IsDeleted && (snapshot.AppliedAt.HasValue
                || snapshot.ApplicationCheckpointJson != null && snapshot.ApplicationCheckpointJson.Contains("\"personDeletionCleanupApplied\":true")), cancellationToken);
        var revertBlockReason = ResolveRevertBlockReason(item, snapshotApplied);
        if (!string.IsNullOrWhiteSpace(revertBlockReason))
        {
            return Error(UseCaseHttpStatus.BadRequest, revertBlockReason);
        }

        await SataxisEfTransaction.ExecuteAsync(_db, async ct =>
        {
            var reverted = await RevertEntitySnapshotAsync(item, ct);
            if (!reverted && item.JobType == ExecutionQueueTypes.PositionModelApplication && item.EntityId.HasValue)
            {
                await RevertPositionModelDiffAsync(item.EntityId.Value, item.PayloadJson, ct);
            }

            item.Status = ExecutionQueueStatuses.Cancelled;
            item.CancelRequested = true;
            item.CancelRequestedAt = DateTimeOffset.UtcNow;
            item.CancelReason = reason ?? string.Empty;
            item.ProgressMessage = reverted
                ? "Revertida: se recuperó el estado anterior de la propuesta y no se ejecutará en plataforma"
                : "Cancelada: la tarea no se ejecutará en plataforma";
            if (AgileAssignmentRemovalReservation.IsRemoval(item))
            {
                var result = ParseResultJson(item.ResultJson);
                result["reverted"] = reverted;
                result["cancelled"] = true;
                result["revertedAt"] = DateTimeOffset.UtcNow;
                item.ResultJson = JsonSerializer.Serialize(result);
            }
            else
                item.ResultJson = JsonSerializer.Serialize(new { reverted, cancelled = true, revertedAt = DateTimeOffset.UtcNow });
            item.FinishedAt = DateTimeOffset.UtcNow;
            item.UpdatedAt = DateTimeOffset.UtcNow;
            await MarkSnapshotRevertedAsync(item.Id, reverted, ct);
            await _db.SaveChangesAsync(ct);
            if (_audit is not null)
                await _audit.WriteCapturedOperationReasonAsync("Revert", nameof(ExecutionQueueItem), item.PublicId,
                    newValues: new { item.Status, item.CancelRequested, reverted }, justification: reason ?? string.Empty,
                    required: reasonMode == OperationReasonMode.Required, cancellationToken: ct,
                    module: "Gobierno de cambios", category: "Tareas pendientes",
                    message: "Se revirtió una propuesta pendiente de cambio del modelo.");
        }, cancellationToken);

        return UseCaseResponse.Ok(await ToDtoAsync(item, cancellationToken: cancellationToken));
    }

    public Task<UseCaseResponse> ApplyNowAsync(
        AccessChangeTaskSelectionRequest request,
        CancellationToken cancellationToken = default
    ) => RunDispatchTransactionAsync(ct => ApplyNowCoreAsync(request, ct), cancellationToken);

    private async Task<UseCaseResponse> ApplyNowCoreAsync(
        AccessChangeTaskSelectionRequest request,
        CancellationToken cancellationToken
    )
    {
        string? operationReason;
        try { operationReason = OperationReasonRules.NormalizeAndValidate(request.OperationReason, await OperationReasonPolicyResolver.ResolveGeneralAsync(_db, cancellationToken)); }
        catch (ValidationException validationError) { return UseCaseResponse.BadRequest(validationError.Message); }
        var ids = request.Ids?.ToArray() ?? Array.Empty<Guid>();
        if (ids.Length == 0)
        {
            return Error(UseCaseHttpStatus.BadRequest, "Debe seleccionar al menos una tarea de cambio del modelo.");
        }
        if (ids.Any(id => id == Guid.Empty))
        {
            return Error(UseCaseHttpStatus.BadRequest, "Todas las tareas seleccionadas deben tener un identificador público válido.");
        }
        if (ids.Distinct().Count() != ids.Length)
        {
            return Error(UseCaseHttpStatus.BadRequest, "La selección contiene tareas repetidas.");
        }
        if (ids.Length > 200)
        {
            return Error(UseCaseHttpStatus.BadRequest, "Sólo se pueden aplicar hasta 200 tareas por lote.");
        }

        var internalIds = await ResolveTaskInternalIdsAsync(ids, cancellationToken);
        if (internalIds.Count != ids.Length)
        {
            return Error(UseCaseHttpStatus.BadRequest, "Una o más tareas seleccionadas no existen o fueron eliminadas. No se aplicó ninguna tarea.");
        }

        var error = await ValidateApprovalBeforeExecutionAsync(internalIds, cancellationToken);
        if (!string.IsNullOrWhiteSpace(error))
        {
            return Error(UseCaseHttpStatus.BadRequest, error);
        }
        error = await ValidateExpirationExecutionTimeAsync(internalIds, DateTimeOffset.UtcNow, cancellationToken);
        if (!string.IsNullOrWhiteSpace(error))
        {
            return Error(UseCaseHttpStatus.BadRequest, error);
        }
        return await UpdateTasksAsync(internalIds, ExecutionQueueStatuses.Queued, DateTimeOffset.UtcNow, "Listo para ejecución inmediata", cancellationToken, operationReason);
    }

    public Task<UseCaseResponse> ScheduleAsync(
        ScheduleAccessChangeTaskRequest request,
        CancellationToken cancellationToken = default
    ) => RunDispatchTransactionAsync(ct => ScheduleCoreAsync(request, ct), cancellationToken);

    private async Task<UseCaseResponse> ScheduleCoreAsync(
        ScheduleAccessChangeTaskRequest request,
        CancellationToken cancellationToken
    )
    {
        string? operationReason;
        try { operationReason = OperationReasonRules.NormalizeAndValidate(request.OperationReason, await OperationReasonPolicyResolver.ResolveGeneralAsync(_db, cancellationToken)); }
        catch (ValidationException validationError) { return UseCaseResponse.BadRequest(validationError.Message); }
        var scheduledAt = request.ScheduledAt.ToUniversalTime();
        if (scheduledAt <= DateTimeOffset.UtcNow.AddSeconds(30))
        {
            return Error(UseCaseHttpStatus.BadRequest, "La fecha/hora de programación debe ser futura. No se encoló la tarea para ejecución inmediata.");
        }
        var ids = request.Ids?.ToArray() ?? Array.Empty<Guid>();
        if (ids.Length == 0)
        {
            return Error(UseCaseHttpStatus.BadRequest, "Debe seleccionar al menos una tarea de cambio del modelo.");
        }
        if (ids.Any(id => id == Guid.Empty))
        {
            return Error(UseCaseHttpStatus.BadRequest, "Todas las tareas seleccionadas deben tener un identificador público válido.");
        }
        if (ids.Distinct().Count() != ids.Length)
        {
            return Error(UseCaseHttpStatus.BadRequest, "La selección contiene tareas repetidas.");
        }
        if (ids.Length > 200)
        {
            return Error(UseCaseHttpStatus.BadRequest, "Sólo se pueden programar hasta 200 tareas por lote.");
        }

        var internalIds = await ResolveTaskInternalIdsAsync(ids, cancellationToken);
        if (internalIds.Count != ids.Length)
        {
            return Error(UseCaseHttpStatus.BadRequest, "Una o más tareas seleccionadas no existen o fueron eliminadas. No se programó ninguna tarea.");
        }

        var error = await ValidateApprovalBeforeExecutionAsync(internalIds, cancellationToken);
        if (!string.IsNullOrWhiteSpace(error))
        {
            return Error(UseCaseHttpStatus.BadRequest, error);
        }
        error = await ValidateExpirationExecutionTimeAsync(internalIds, scheduledAt, cancellationToken);
        if (!string.IsNullOrWhiteSpace(error))
        {
            return Error(UseCaseHttpStatus.BadRequest, error);
        }
        return await UpdateTasksAsync(internalIds, ExecutionQueueStatuses.Scheduled, scheduledAt, $"Programado para {scheduledAt.UtcDateTime:yyyy-MM-dd HH:mm:ss} UTC", cancellationToken, operationReason);
    }

    public Task<UseCaseResponse> RetryDispatchAsync(
        Guid taskId,
        CancellationToken cancellationToken = default, string? operationReason = null
    ) => RunDispatchTransactionAsync(ct => RetryDispatchCoreAsync(taskId, operationReason, ct), cancellationToken);

    private Task<UseCaseResponse> RunDispatchTransactionAsync(Func<CancellationToken, Task<UseCaseResponse>> operation, CancellationToken ct)
        // El despacho no aplica negocio. ReadCommitted libera las lecturas de la
        // cola; RowVersion protege las escrituras y evita pisar al Worker.
        => _db.Database.IsRelational() ? SataxisEfTransaction.ExecuteAsync(_db, operation, ct) : operation(ct);

    private async Task<UseCaseResponse> RetryDispatchCoreAsync(
        Guid taskId,
        string? operationReason,
        CancellationToken cancellationToken
    )
    {
        try { operationReason = OperationReasonRules.NormalizeAndValidate(operationReason, await OperationReasonPolicyResolver.ResolveGeneralAsync(_db, cancellationToken)); }
        catch (ValidationException error) { return UseCaseResponse.BadRequest(error.Message); }
        var item = await ModelTasks().FirstOrDefaultAsync(x => x.PublicId == taskId, cancellationToken);
        if (item is null)
        {
            return Error(UseCaseHttpStatus.NotFound, "No se encontró la tarea pendiente.");
        }
        await _db.Entry(item).ReloadAsync(cancellationToken);
        if (item.IsDeleted || _db.Entry(item).State == EntityState.Detached)
            return Error(UseCaseHttpStatus.NotFound, "No se encontró la tarea pendiente.");
        var requiredApprovalCount = await ResolveRequiredApprovalCountAsync(
            item.EntityType, item.EntityId, item.OperationType, item.PayloadJson, minimumApprovalCount: 0, cancellationToken);
        var retryBlockReason = ResolveRetryDispatchBlockReason(item, requiredApprovalCount);
        if (!string.IsNullOrWhiteSpace(retryBlockReason))
        {
            return Error(UseCaseHttpStatus.BadRequest, retryBlockReason);
        }
        if (item.CancelRequested || !await ModelChangeApprovalGate.IsSatisfiedAsync(_db, item, cancellationToken))
            return Error(UseCaseHttpStatus.BadRequest, "La tarea tiene una cancelaci\u00f3n solicitada o flujos de aprobaci\u00f3n pendientes.");
        var currentDecision = WorkerDispatchMetadata.ReadFromResult(item.ResultJson)!;
        var result = ParseResultJson(item.ResultJson);
        var approvalCount = ReadValidApprovals(result, ComputeApprovalHash(item)).Count;
        var decision = await ApplyModelDispatchDecisionAsync(
            item,
            result,
            approvalCount,
            requiredApprovalCount,
            cancellationToken,
            currentDecision.Mode);
        item.ResultJson = JsonSerializer.Serialize(result);
        item.UpdatedAt = DateTimeOffset.UtcNow;
        await UpdateSnapshotStatusAsync(item.Id, AccessChangeSnapshotStatuses.PendingExecution, cancellationToken);
        await _db.SaveChangesAsync(cancellationToken);
        if (decision is not null)
        {
            await AuditWorkerDispatchDecisionAsync(item, decision, "AccessChangeTaskRetryDispatch", cancellationToken, operationReason);
        }
        return UseCaseResponse.Ok(await ToDtoAsync(item, cancellationToken: cancellationToken));
    }

    private IQueryable<T> All<T>() where T : BaseEntity
    {
        return _db.Set<T>().IgnoreQueryFilters();
    }
    private IQueryable<T> Current<T>() where T : BaseEntity
    {
        return _db.Set<T>();
    }
    private static UseCaseResponse Error(
        UseCaseHttpStatus status,
        string message
    )
    {
        return new(status, new { error = message });
    }

    private async Task<IReadOnlyList<long>> ResolveTaskInternalIdsAsync(
        IReadOnlyList<Guid>? publicIds,
        CancellationToken cancellationToken
    )
    {
        var selected = (publicIds ?? Array.Empty<Guid>())
            .Where(x => x != Guid.Empty)
            .Distinct()
            .ToArray();
        if (selected.Length == 0)
        {
            return Array.Empty<long>();
        }
        return await ModelTasks().Where(x => selected.Contains(x.PublicId))
            .Select(x => x.Id)
            .ToArrayAsync(cancellationToken);
    }

    private IQueryable<ExecutionQueueItem> ModelTasks()
    {
        var jobTypes = GovernedExecutionQueueJobTypes.All.ToArray();
        return All<ExecutionQueueItem>().Where(x => !x.IsDeleted && jobTypes.Contains(x.JobType));
    }

    private async Task<IReadOnlyList<InternalAccessChangeItem>> ToInternalAccessChangeItemsAsync<TEntity>(
        IReadOnlyList<AccessChangeItem>? items,
        CancellationToken cancellationToken
    )
        where TEntity : PublicEntity
    {
        var requested = (items ?? Array.Empty<AccessChangeItem>())
            .Where(x => x.Id != Guid.Empty)
            .GroupBy(x => x.Id)
            .Select(x => x.First())
            .ToArray();
        if (requested.Length == 0)
        {
            return Array.Empty<InternalAccessChangeItem>();
        }
        var publicIds = requested.Select(x => x.Id).ToArray();
        var internalIds = await All<TEntity>()
            .Where(x => !x.IsDeleted && publicIds.Contains(x.PublicId))
            .Select(x => new { x.PublicId, x.Id })
            .ToDictionaryAsync(x => x.PublicId, x => x.Id, cancellationToken);
        return requested
            .Where(x => internalIds.ContainsKey(x.Id))
            .Select(x => new InternalAccessChangeItem(internalIds[x.Id], x.Code, x.Name, x.Platform))
            .ToArray();
    }

    private async Task<string> ValidateApprovalBeforeExecutionAsync(
        IReadOnlyList<long>? ids,
        CancellationToken cancellationToken
    )
    {
        var selected = (ids ?? Array.Empty<long>()).Where(x => x > 0).Distinct().ToArray();
        if (selected.Length == 0)
        {
            return string.Empty;
        }
        var rows = await All<ExecutionQueueItem>()
            .Where(x => selected.Contains(x.Id) && !x.IsDeleted)
            .ToListAsync(cancellationToken);
        // Una consulta con tracking puede devolver una ficha cargada antes de
        // esta solicitud. Fijar aquí la versión que se validará y se escribirá.
        foreach (var row in rows) await _db.Entry(row).ReloadAsync(cancellationToken);
        if (rows.Count != selected.Length || rows.Any(x => x.IsDeleted || _db.Entry(x).State == EntityState.Detached
                || !GovernedExecutionQueueJobTypes.Contains(x.JobType)))
            return "Una o más tareas seleccionadas ya no están disponibles. No se despachó ninguna tarea.";
        var completedTasks = rows.Where(x => x.Status == ExecutionQueueStatuses.Completed).Select(x => x.PublicId).ToArray();
        var runningTasks = rows.Where(x => x.Status == ExecutionQueueStatuses.Running).Select(x => x.PublicId).ToArray();
        var cancelledTasks = rows.Where(x => x.Status == ExecutionQueueStatuses.Cancelled).Select(x => x.PublicId).ToArray();
        var rejectedTasks = rows.Where(x => x.Status == ExecutionQueueStatuses.Rejected).Select(x => x.PublicId).ToArray();
        var missingApprovals = new List<Guid>();
        var missingJustifications = new List<Guid>();
        var automaticDispatch = new List<Guid>();
        var invalidManualExecution = new List<Guid>();
        foreach (var row in rows)
        {
            var validation = await ResolveManualExecutionValidationAsync(row, cancellationToken);
            if (validation.MissingApprovals)
            {
                missingApprovals.Add(row.PublicId);
            }
            if (validation.MissingJustification)
            {
                missingJustifications.Add(row.PublicId);
            }
            if (validation.AutomaticDispatch)
            {
                automaticDispatch.Add(row.PublicId);
            }
            if (validation.InvalidState
                && row.Status is not ExecutionQueueStatuses.Completed
                and not ExecutionQueueStatuses.Running
                and not ExecutionQueueStatuses.Cancelled
                and not ExecutionQueueStatuses.Rejected)
            {
                invalidManualExecution.Add(row.PublicId);
            }
        }

        var messages = new List<string>();
        if (completedTasks.Length > 0)
        {
            messages.Add($"Hay {completedTasks.Length} tarea(s) que ya fueron completadas: {string.Join(", ", completedTasks.Select(x => $"ID público {x:D}"))}.");
        }
        if (runningTasks.Length > 0)
        {
            messages.Add($"Hay {runningTasks.Length} tarea(s) que ya están en ejecución: {string.Join(", ", runningTasks.Select(x => $"ID público {x:D}"))}.");
        }
        if (cancelledTasks.Length > 0)
        {
            messages.Add($"Hay {cancelledTasks.Length} tarea(s) canceladas: {string.Join(", ", cancelledTasks.Select(x => $"ID público {x:D}"))}.");
        }
        if (rejectedTasks.Length > 0)
        {
            messages.Add($"Hay {rejectedTasks.Length} tarea(s) rechazadas: {string.Join(", ", rejectedTasks.Select(x => $"ID público {x:D}"))}.");
        }
        if (missingApprovals.Count > 0)
        {
            messages.Add($"Hay {missingApprovals.Count} tarea(s) sin la cantidad de aprobaciones requerida: {string.Join(", ", missingApprovals.Select(x => $"ID público {x:D}"))}. Deben completar sus aprobaciones antes de programar o aplicar ahora.");
        }
        if (missingJustifications.Count > 0)
        {
            messages.Add($"Hay {missingJustifications.Count} tarea(s) sin la justificación requerida por la política efectiva: {string.Join(", ", missingJustifications.Select(x => $"ID público {x:D}"))}. Deben registrar la justificación antes de programar o aplicar ahora.");
        }
        if (automaticDispatch.Count > 0)
        {
            messages.Add($"Hay {automaticDispatch.Count} tarea(s) cuyo modo es despacho automático después de la aprobación: {string.Join(", ", automaticDispatch.Select(x => $"ID público {x:D}"))}. No pueden programarse ni aplicarse manualmente.");
        }
        if (invalidManualExecution.Count > 0)
        {
            messages.Add($"Hay {invalidManualExecution.Count} tarea(s) que no admiten programación ni aplicación manual en su estado actual: {string.Join(", ", invalidManualExecution.Select(x => $"ID público {x:D}"))}.");
        }
        return string.Join(" ", messages);
    }

    private static bool IsTaskApproved(
        ExecutionQueueItem task,
        int requiredApprovalCount
    )
    {
        if (requiredApprovalCount <= 0)
        {
            return true;
        }
        var result = ParseResultJson(task.ResultJson);
        var payloadHash = ComputeApprovalHash(task);
        var approvals = ReadValidApprovals(result, payloadHash);
        var requirements = ModelChangeApprovalRequirements.Read(task.PayloadJson);
        return approvals.Count >= requiredApprovalCount && requirements.All(requirement =>
            approvals.Count(x => ReadApprovalValue(x, "operationType") == requirement.FlowKey
                && !string.IsNullOrEmpty(ReadApprovalValue(x, "workflowId"))) >= requirement.RequiredApprovalCount);
    }

    private static string ComputeApprovalHash(
        ExecutionQueueItem task
    )
    {
        if (!task.EntitySequence.HasValue || string.IsNullOrWhiteSpace(task.OperationType))
        {
            return AccessChangeTaskApprovalState.ComputePayloadHash(task.PayloadJson);
        }

        var contract = JsonSerializer.Serialize(new
        {
            task.EntityType,
            task.EntityId,
            task.EntitySequence,
            task.OperationType,
            task.OperationVersion,
            task.BaseSnapshotHash,
            PayloadHash = ExecutionQueueModelRegistration.ComputeCanonicalJsonHash(task.PayloadJson),
            ResourceHash = ExecutionQueueModelRegistration.ComputeCanonicalJsonHash(task.ResourceKeysJson)
        });
        return AccessChangeTaskApprovalState.ComputePayloadHash(contract);
    }

    private async Task<int> ResolveRequiredApprovalCountAsync(
        string entityType,
        long? entityId,
        string operationType,
        string payloadJson,
        int minimumApprovalCount,
        CancellationToken cancellationToken
    )
    {
        using var payload = ParsePayloadSafe(payloadJson);
        if (TryGetProperty(payload.RootElement, "requiredApprovalCount", out var frozenCount)
            && frozenCount.ValueKind == JsonValueKind.Number
            && frozenCount.TryGetInt32(out var parsedFrozenCount))
        {
            return Math.Max(minimumApprovalCount, Math.Max(0, parsedFrozenCount));
        }

        var requiredApprovalCount = Math.Max(0, minimumApprovalCount);
        var effectivePolicy = await ResolveGovernancePolicyAsync(
            entityType,
            entityId,
            operationType,
            cancellationToken);
        if (effectivePolicy is null)
        {
            return requiredApprovalCount;
        }
        return Math.Max(requiredApprovalCount, effectivePolicy.RequiredApprovalCount);
    }

    private async Task<bool> TaskRequiresJustificationAsync(
        string entityType,
        long? entityId,
        string operationType,
        string payloadJson,
        CancellationToken cancellationToken
    )
    {
        using var payload = ParsePayloadSafe(payloadJson);
        if (TryGetProperty(payload.RootElement, "requiresJustification", out var frozen)
            && frozen.ValueKind is JsonValueKind.True or JsonValueKind.False)
        {
            return frozen.GetBoolean();
        }
        return (await ResolveGovernancePolicyAsync(
            entityType,
            entityId,
            operationType,
            cancellationToken))?.RequiresJustification == true;
    }

    private async Task<EffectiveAccessGovernancePolicyDto?> ResolveGovernancePolicyAsync(
        string entityType,
        long? entityId,
        string operationType,
        CancellationToken cancellationToken
    )
    {
        if (_governancePolicies is null || !entityId.HasValue || entityId.Value <= 0)
        {
            return null;
        }

        if (entityType.Equals(nameof(TechnicalRole), StringComparison.OrdinalIgnoreCase))
        {
            return await _governancePolicies.ResolveForTechnicalRoleAsync(
                entityId.Value,
                operationType,
                cancellationToken);
        }
        if (entityType.Equals(nameof(TechnicalPermission), StringComparison.OrdinalIgnoreCase))
        {
            return await _governancePolicies.ResolveForTechnicalPermissionAsync(
                entityId.Value,
                operationType,
                cancellationToken);
        }
        return null;
    }

    private static bool TaskHasJustification(
        string payloadJson
    )
    {
        using var payload = ParsePayloadSafe(payloadJson);
        foreach (var propertyName in new[] { "justification", "reason" })
        {
            if (TryGetProperty(payload.RootElement, propertyName, out var value)
                && value.ValueKind == JsonValueKind.String
                && !string.IsNullOrWhiteSpace(value.GetString()))
            {
                return true;
            }
        }
        return false;
    }

    private static List<Dictionary<string, object?>> ReadValidApprovals(
        IReadOnlyDictionary<string, object?> result,
        string payloadHash
    )
    {
        var approvals = new List<Dictionary<string, object?>>();
        var approvalsRaw = result.FirstOrDefault(pair => pair.Key.Equals("approvals", StringComparison.OrdinalIgnoreCase)).Value;
        if (approvalsRaw is JsonElement { ValueKind: JsonValueKind.Array } approvalsElement)
        {
            foreach (var approvalElement in approvalsElement.EnumerateArray())
            {
                var approval = JsonSerializer.Deserialize<Dictionary<string, object?>>(approvalElement.GetRawText());
                if (approval is not null)
                {
                    approvals.Add(approval);
                }
            }
        }
        else if (approvalsRaw is IEnumerable<Dictionary<string, object?>> materialized)
        {
            approvals.AddRange(materialized);
        }

        approvals = approvals
            .Where(approval => string.Equals(
                ReadApprovalValue(approval, "approvalPayloadHash"), payloadHash, StringComparison.OrdinalIgnoreCase))
            .GroupBy(approval => $"{ReadApprovalValue(approval, "workflowId")}:{ReadApprovalValue(approval, "approverKey")}", StringComparer.OrdinalIgnoreCase)
            .Select(group => group.First())
            .ToList();
        if (approvals.Count > 0)
        {
            return approvals;
        }

        var approvedRaw = result.FirstOrDefault(pair => pair.Key.Equals("approved", StringComparison.OrdinalIgnoreCase)).Value;
        var legacyApproved = approvedRaw is bool approvedValue
            ? approvedValue
            : approvedRaw is JsonElement approvedElement && approvedElement.ValueKind == JsonValueKind.True;
        if (!legacyApproved)
        {
            return approvals;
        }

        var legacyHash = ReadApprovalValue(result, "approvalPayloadHash");
        if (!string.IsNullOrWhiteSpace(legacyHash)
            && !string.Equals(legacyHash, payloadHash, StringComparison.OrdinalIgnoreCase))
        {
            return approvals;
        }

        var legacyApproverKey = ReadApprovalValue(result, "approvedByPublicId");
        if (string.IsNullOrWhiteSpace(legacyApproverKey))
        {
            legacyApproverKey = ReadApprovalValue(result, "approvedBySysUserId");
        }
        if (string.IsNullOrWhiteSpace(legacyApproverKey))
        {
            legacyApproverKey = ReadApprovalValue(result, "approvedByUsername");
        }
        if (string.IsNullOrWhiteSpace(legacyApproverKey))
        {
            legacyApproverKey = "legacy";
        }
        approvals.Add(new Dictionary<string, object?>
        {
            ["approverKey"] = legacyApproverKey,
            ["approvalPayloadHash"] = payloadHash,
            ["approvedAt"] = ReadApprovalValue(result, "approvedAt"),
            ["username"] = ReadApprovalValue(result, "approvedByUsername")
        });
        return approvals;
    }

    private static string ReadApprovalValue(
        IReadOnlyDictionary<string, object?> values,
        string propertyName
    )
    {
        var raw = values.FirstOrDefault(pair => pair.Key.Equals(propertyName, StringComparison.OrdinalIgnoreCase)).Value;
        return raw switch
        {
            null => string.Empty,
            JsonElement { ValueKind: JsonValueKind.String } element => element.GetString()?.Trim() ?? string.Empty,
            JsonElement element => element.GetRawText().Trim('"'),
            _ => raw.ToString()?.Trim() ?? string.Empty
        };
    }

    private async Task<UseCaseResponse> UpdateTasksAsync(
        IReadOnlyList<long>? ids,
        string status,
        DateTimeOffset availableAt,
        string reason,
        CancellationToken cancellationToken, string? operationReason = null
    )
    {
        var selected = (ids ?? Array.Empty<long>()).Where(x => x > 0).Distinct().ToList();
        if (selected.Count == 0)
        {
            return Error(UseCaseHttpStatus.BadRequest, "Debe seleccionar al menos una tarea de cambio de modelo.");
        }
        var jobTypes = GovernedExecutionQueueJobTypes.All.ToArray();
        var rows = await All<ExecutionQueueItem>()
            .Where(x => selected.Contains(x.Id) && !x.IsDeleted && jobTypes.Contains(x.JobType))
            .ToListAsync(cancellationToken);
        if (rows.Count != selected.Count)
            return Error(UseCaseHttpStatus.BadRequest, "Una o más tareas seleccionadas ya no están disponibles. No se despachó ninguna tarea.");
        var predecessorIds = rows
            .Where(x => x.PredecessorExecutionQueueItemId.HasValue)
            .Select(x => x.PredecessorExecutionQueueItemId!.Value)
            .Distinct()
            .ToArray();
        var predecessors = await All<ExecutionQueueItem>()
            .Where(x => predecessorIds.Contains(x.Id))
            .ToDictionaryAsync(x => x.Id, cancellationToken);
        var dispatchDecisions = new List<(ExecutionQueueItem Item, WorkerDispatchDecisionDto Decision)>();

        foreach (var row in rows)
        {
            row.Status = status;
            row.AvailableAt = availableAt;
            row.PauseRequested = false;
            row.PausedAt = null;
            row.PauseReason = string.Empty;
            row.ErrorMessage = string.Empty;
            if (row.PredecessorExecutionQueueItemId.HasValue
                && predecessors.TryGetValue(row.PredecessorExecutionQueueItemId.Value, out var predecessor)
                && !(IndependentResponsibilityChange.IsWaitingBeforeExecution(predecessor)
                    && IndependentResponsibilityChange.IsIndependentReplacement(row, predecessor))
                && predecessor.Status is not ExecutionQueueStatuses.Completed
                    and not ExecutionQueueStatuses.Cancelled)
            {
                row.WaitingForExecutionQueueItemId = predecessor.Id;
                row.WaitingForResource = $"la secuencia de {row.EntityType}";
                row.WaitingReasonCode = ExecutionQueueWaitingReasonCodes.PredecessorPending;
                row.ProgressMessage = $"Solicitud aceptada. En espera del cambio anterior {predecessor.PublicId:D}; se ejecutará respetando el orden de registro.";
            }
            else
            {
                row.WaitingForExecutionQueueItemId = null;
                row.WaitingForResource = string.Empty;
                row.WaitingReasonCode = string.Empty;
                row.ProgressMessage = reason;
            }
            if (GovernedExecutionQueueJobTypes.Contains(row.JobType))
            {
                var result = ParseResultJson(row.ResultJson);
                var requiredApprovalCount = await ResolveRequiredApprovalCountAsync(
                    row.EntityType, row.EntityId, row.OperationType, row.PayloadJson, minimumApprovalCount: 0, cancellationToken);
                var approvalCount = ReadValidApprovals(result, ComputeApprovalHash(row)).Count;
                var decision = WorkerDispatchMetadata.Create(
                    WorkerDispatchGroups.AccessModelChange,
                    WorkerDispatchModes.Manual,
                    WorkerDispatchStatuses.Queued,
                    string.Empty,
                    ResolveDispatchPolicy(row.PayloadJson),
                    approvalCount,
                    requiredApprovalCount);
                WorkerDispatchMetadata.WriteToResult(result, decision);
                row.ResultJson = JsonSerializer.Serialize(result);
                dispatchDecisions.Add((row, decision));
            }
            row.UpdatedAt = DateTimeOffset.UtcNow;
            await UpdateSnapshotStatusAsync(
                row.Id,
                status == ExecutionQueueStatuses.Scheduled
                    ? AccessChangeSnapshotStatuses.Scheduled
                    : AccessChangeSnapshotStatuses.PendingExecution,
                cancellationToken);
        }
        await _db.SaveChangesAsync(cancellationToken);
        foreach (var dispatchDecision in dispatchDecisions)
        {
            await AuditWorkerDispatchDecisionAsync(dispatchDecision.Item, dispatchDecision.Decision, "AccessChangeTaskManualDispatch", cancellationToken, operationReason);
        }
        var queuePublicIds = await LoadQueuePublicIdsAsync(rows, Array.Empty<AccessChangeEntitySnapshot>(), cancellationToken);
        return UseCaseResponse.Ok(rows.Select(x => ToDto(x, queuePublicIds: queuePublicIds)).ToList());
    }

    private async Task<ExecutionQueueItem> CreatePausedTaskAsync(
        string jobType,
        string entityType,
        long entityId,
        string operationType,
        string payloadJson,
        string message,
        CancellationToken cancellationToken,
        string priority = "Normal",
        int priorityWeight = 50,
        bool shouldReuseActive = true,
        IReadOnlyList<long>? personIds = null,
        IReadOnlyList<AccessChangeExecutionResource>? declaredResources = null,
        string? baseSnapshotJson = null,
        string? governanceEntityType = null,
        DateTimeOffset? requestedAvailableAt = null,
        PrepareEntityAccessChangeTaskRequest? organizationalNoticeRequest = null
    )
    {
        var queueBlockReason = await ResolveGovernedQueueBlockReasonAsync(cancellationToken);
        return await SataxisEfTransaction.ExecuteAsync(_db, async ct =>
        {
            if (!ExecutionOperationTypes.All.Contains(operationType, StringComparer.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException("La tarea gobernada no declaró un tipo de operación válido.");
            }

            await AcquireModelRegistrationLockAsync(ct);
            // La causa no sustituye al predecesor ni a los recursos que ordenan la ejecución.
            var parentId = organizationalNoticeRequest?.InternalParentExecutionQueueItemId;
            var parent = parentId.HasValue
                ? await ExecutionQueueDependencyQuery.ReadCommittedForIds(_db, [parentId.Value])
                    .AsNoTracking().SingleOrDefaultAsync(x => !x.IsDeleted, ct)
                : null;
            if (parentId.HasValue && parent is null)
                throw new InvalidOperationException("La operación de origen del trabajo derivado ya no está disponible.");
            var frozenPolicyPayload = JsonNode.Parse(payloadJson) as JsonObject
                ?? throw new InvalidOperationException("La solicitud debe declarar un objeto de datos válido.");
            var requirements = await FreezeApprovalRequirementsAsync(governanceEntityType ?? entityType, operationType, frozenPolicyPayload, ct);
            var firstRequirement = requirements[0];
            var actionGovernance = new ResolvedActionGovernancePolicy(firstRequirement.PolicyId, firstRequirement.ExecutionMode,
                firstRequirement.RequiredApprovalCount, firstRequirement.AllowRequesterSelfApproval, firstRequirement.PolicyName,
                firstRequirement.ApprovalLevels, firstRequirement.PolicyRowVersion);
            if (requirements.Any(x => x.PolicyId is null && x.RequiredApprovalCount > 0))
                throw new InvalidOperationException("La operación requiere una política activa con niveles de aprobación definidos. Configure sus aprobadores antes de solicitar el cambio.");
            var requiredApprovalCount = requirements.Count == 0 ? actionGovernance.RequiredApprovalCount : requirements.Sum(x => x.RequiredApprovalCount);
            var requiresApproval = requiredApprovalCount > 0;
            frozenPolicyPayload["actionGovernancePolicyId"] = actionGovernance.PolicyId;
            frozenPolicyPayload["actionGovernancePolicyName"] = actionGovernance.PolicyId.HasValue
                ? actionGovernance.PolicyName
                : null;
            frozenPolicyPayload["actionExecutionMode"] = requirements.Count == 0 ? actionGovernance.ExecutionMode
                : requirements.Any(x => x.ExecutionMode == ActionExecutionModes.Governed) ? ActionExecutionModes.Governed : ActionExecutionModes.Immediate;
            frozenPolicyPayload["requiredApprovalCount"] = requiredApprovalCount;
            frozenPolicyPayload["approvalLevels"] = JsonSerializer.SerializeToNode(actionGovernance.ApprovalLevels ?? []);
            frozenPolicyPayload["allowRequesterSelfApproval"] = actionGovernance.AllowRequesterSelfApproval;
            frozenPolicyPayload["requiresJustification"] = false;
            var requester = await ResolveCurrentApproverAsync(ct);
            var originalRequesterId = requester.SysUserId ?? (parentId.HasValue
                ? await AccessRemediationRequesterResolver.ForOriginAsync(_db, parentId.Value, ct)
                : null);
            if (frozenPolicyPayload["reasonRequirements"] is JsonNode reasonRequirementsNode)
            {
                var requirementsForReason = reasonRequirementsNode.Deserialize<OperationReasonRequirements>()
                    ?? throw new InvalidOperationException("La solicitud no conserva la regla de Motivo.");
                var text = frozenPolicyPayload["reason"]?.GetValue<string>();
                var human = requester.SysUserId.HasValue ? requester.PublicId : null;
                var context = frozenPolicyPayload["reasonContext"] is JsonNode supplied
                    ? supplied.Deserialize<OperationReasonContext>(new JsonSerializerOptions(JsonSerializerDefaults.Web))
                        ?? throw new InvalidOperationException("La solicitud no conserva una procedencia de Motivo válida.")
                    : new OperationReasonContext(string.IsNullOrWhiteSpace(text) ? "Absent" : human.HasValue ? "HumanCaptured" : "Unknown",
                        human.HasValue ? "Human" : "Unknown", human, string.IsNullOrWhiteSpace(text) ? "None" : human.HasValue ? "Human" : "Unknown",
                        string.IsNullOrWhiteSpace(text) ? null : human, null, false);
                if (context.AuthorKind == "Human" && (!context.AuthorUserId.HasValue || string.IsNullOrWhiteSpace(text)))
                    throw new InvalidOperationException("El Motivo humano no conserva texto y autor válidos.");
                context = context with { Required = requirementsForReason.EffectiveMode == OperationReasonMode.Required };
                frozenPolicyPayload["reasonContext"] = JsonSerializer.SerializeToNode(context, new JsonSerializerOptions(JsonSerializerDefaults.Web));
            }
            payloadJson = frozenPolicyPayload.ToJsonString();
            var existing = shouldReuseActive
                ? await ExecutionQueueDependencyQuery.ReadCommittedForEntity(_db, entityType, entityId).IgnoreQueryFilters()
                    .Where(x => !x.IsDeleted && x.JobType == jobType && x.EntityType == entityType && x.EntityId == entityId
                        && x.ParentExecutionQueueItemId == parentId
                        && x.OperationType == operationType
                        && (x.Status == ExecutionQueueStatuses.Paused || x.Status == ExecutionQueueStatuses.Scheduled
                            || x.Status == ExecutionQueueStatuses.Queued || x.Status == ExecutionQueueStatuses.Retry
                            || x.Status == ExecutionQueueStatuses.Running))
                    .OrderByDescending(x => x.EntitySequence)
                    .ThenByDescending(x => x.Id)
                    .FirstOrDefaultAsync(ct)
                : null;
            if (existing is not null && AccessChangeTaskApprovalState.PayloadsEquivalent(existing.PayloadJson, payloadJson))
            {
                var existingResult = ParseResultJson(existing.ResultJson);
                existingResult["requiredApprovalCount"] = requiredApprovalCount;
                existingResult["approvalCount"] = ReadValidApprovals(
                    existingResult,
                    ComputeApprovalHash(existing)).Count;
                existingResult["approved"] = IsTaskApproved(existing, requiredApprovalCount);
                existing.ResultJson = JsonSerializer.Serialize(existingResult);
                if (!string.IsNullOrWhiteSpace(queueBlockReason)
                    && !existing.ProgressMessage.Contains(queueBlockReason, StringComparison.Ordinal))
                {
                    existing.ProgressMessage = $"{existing.ProgressMessage} · {queueBlockReason}";
                }
                await _db.SaveChangesAsync(ct);
                return existing;
            }

            var status = ExecutionQueueStatuses.Paused;
            var approved = !requiresApproval;
            var now = DateTimeOffset.UtcNow;
            var availableAt = requestedAvailableAt ?? now;
            var progressMessage = requiresApproval
                ? $"Pendiente de aprobación · {message}"
                : $"Aprobada · pendiente de aplicar o programar · {message}";
            if (!string.IsNullOrWhiteSpace(queueBlockReason))
            {
                progressMessage = $"{progressMessage} · {queueBlockReason}";
            }
            var pauseReason = requiresApproval
                ? "Pendiente de aprobación/aplicación desde SATAxis"
                : "Pendiente de aplicación manual desde SATAxis";
            var item = new ExecutionQueueItem
            {
                QueueName = "iam-access",
                JobType = jobType,
                OperationType = operationType,
                OperationVersion = 1,
                Status = status,
                Priority = priority,
                PriorityWeight = priorityWeight,
                PayloadJson = payloadJson,
                RequestSource = "SATAxis.AccessChange",
                RequestedBySysUserId = originalRequesterId,
                CreatedBySysUserId = requester.SysUserId,
                EntityType = entityType,
                EntityId = entityId,
                ParentExecutionQueueItemId = parentId,
                CorrelationId = parent?.CorrelationId ?? Guid.NewGuid().ToString("N"),
                AvailableAt = availableAt,
                MaxAttempts = 3,
                ProgressPercent = 0,
                ProgressCurrent = 0,
                ProgressTotal = 0,
                ProgressMessage = progressMessage,
                PausedAt = now,
                PauseReason = pauseReason,
                ResultJson = "{}"
            };
            // El contexto informativo debe existir antes de congelar la aprobación.
            // Agregarlo después cambia la propuesta y deja inválida su resolución.
            if (organizationalNoticeRequest is not null)
                await OrganizationalNoticeService.CaptureProposalAsync(_db, item, organizationalNoticeRequest, ct);
            var registeredItem = await ExecutionQueueModelRegistration.RegisterNewAsync(
                _db,
                item,
                personIds,
                (declaredResources ?? Array.Empty<AccessChangeExecutionResource>())
                    .Select(x => new ExecutionQueueResourceDescriptor(x.ResourceKey, x.SafeDescription))
                    .ToArray(),
                baseSnapshotJson ?? ReadPayloadJson(payloadJson, "beforeJson"),
                ct);
            if (!ReferenceEquals(item, registeredItem))
            {
                return registeredItem;
            }
            item = registeredItem;
            item.ResultJson = BuildApprovalResultJson(
                approved,
                ComputeApprovalHash(item),
                approvalWasReset: false,
                requiredApprovalCount);
            WorkerDispatchDecisionDto? dispatchDecision = null;
            if (!requiresApproval)
            {
                var result = ParseResultJson(item.ResultJson);
                dispatchDecision = await ApplyModelDispatchDecisionAsync(
                    item,
                    result,
                    approvalCount: 0,
                    requiredApprovalCount,
                    ct);
                item.ResultJson = JsonSerializer.Serialize(result);
            }
            await _db.SaveChangesAsync(ct);
            if (dispatchDecision is not null)
            {
                await AuditWorkerDispatchDecisionAsync(item, dispatchDecision, "AccessChangeTaskCreated", ct);
            }
            return item;
        }, cancellationToken, IsolationLevel.Serializable);
    }

    private async Task<WorkerDispatchDecisionDto?> ApplyModelDispatchDecisionAsync(
        ExecutionQueueItem item,
        IDictionary<string, object?> result,
        int approvalCount,
        int requiredApprovalCount,
        CancellationToken cancellationToken,
        string? fixedMode = null
    )
    {
        if (OperationalRecoveryMetadata.IsRecovered(item.ResultJson, item.PublicId))
            throw new InvalidOperationException("La propuesta fue retirada al recuperar la operabilidad. Realice un cambio nuevo sobre el modelo vigente.");
        if (!await ModelChangeApprovalGate.IsSatisfiedAsync(_db, item, cancellationToken))
            throw new InvalidOperationException("La solicitud completa todavía tiene flujos de aprobación pendientes.");
        // El despacho de un trabajo real depende de la configuración general.

        if (!GovernedExecutionQueueJobTypes.Contains(item.JobType))
        {
            return null;
        }

        var mode = string.IsNullOrWhiteSpace(fixedMode)
            ? await _workerDispatchModes.ResolveModeAsync(WorkerDispatchGroups.AccessModelChange, cancellationToken)
            : fixedMode;
        if (mode.Equals(WorkerDispatchModes.Manual, StringComparison.OrdinalIgnoreCase))
        {
            var manual = WorkerDispatchMetadata.Create(
                WorkerDispatchGroups.AccessModelChange,
                WorkerDispatchModes.Manual,
                WorkerDispatchStatuses.WaitingManual,
                "La tarea aprobada espera que una persona seleccione Aplicar ahora o Programar.",
                ResolveDispatchPolicy(item.PayloadJson),
                approvalCount,
                requiredApprovalCount);
            ApplyPausedDispatch(item, "Aprobada. Pendiente de Aplicar ahora o Programar.");
            WorkerDispatchMetadata.WriteToResult(result, manual);
            return manual;
        }

        var blockReason = await ResolveModelDispatchBlockReasonAsync(item, cancellationToken);
        if (!string.IsNullOrWhiteSpace(blockReason))
        {
            var blocked = WorkerDispatchMetadata.Create(
                WorkerDispatchGroups.AccessModelChange,
                WorkerDispatchModes.AutomaticAfterApproval,
                WorkerDispatchStatuses.Blocked,
                blockReason,
                ResolveDispatchPolicy(item.PayloadJson),
                approvalCount,
                requiredApprovalCount);
            ApplyPausedDispatch(item, $"Aprobada, pero no se encoló automáticamente: {blockReason}");
            WorkerDispatchMetadata.WriteToResult(result, blocked);
            return blocked;
        }

        var automatic = WorkerDispatchMetadata.Create(
            WorkerDispatchGroups.AccessModelChange,
            WorkerDispatchModes.AutomaticAfterApproval,
            WorkerDispatchStatuses.Queued,
            string.Empty,
            ResolveDispatchPolicy(item.PayloadJson),
            approvalCount,
            requiredApprovalCount);
        ApplyQueuedDispatch(item, "Aprobada y enviada automáticamente al Worker.");
        WorkerDispatchMetadata.WriteToResult(result, automatic);
        return automatic;
    }

    private async Task<string> ResolveModelDispatchBlockReasonAsync(
        ExecutionQueueItem item,
        CancellationToken cancellationToken
    )
    {
        using var payload = ParsePayloadSafe(item.PayloadJson);
        if (TryGetProperty(payload.RootElement, "execute", out var execute)
            && execute.ValueKind is JsonValueKind.False)
        {
            return "La tarea fue creada sin autorización para ejecutar el cambio.";
        }
        if (TryGetProperty(payload.RootElement, "dryRun", out var dryRun)
            && dryRun.ValueKind is JsonValueKind.True)
        {
            return "La tarea es una simulación y no puede despacharse automáticamente.";
        }
        if (await TaskRequiresJustificationAsync(
                item.EntityType,
                item.EntityId,
                item.OperationType,
                item.PayloadJson,
                cancellationToken)
            && !TaskHasJustification(item.PayloadJson))
        {
            return "La política efectiva requiere una justificación antes del despacho.";
        }
        return string.Empty;
    }

    private static void ApplyQueuedDispatch(
        ExecutionQueueItem item,
        string progressMessage
    )
    {
        var now = DateTimeOffset.UtcNow;
        item.AvailableAt = item.AvailableAt > now ? item.AvailableAt : now;
        item.Status = item.AvailableAt > now ? ExecutionQueueStatuses.Scheduled : ExecutionQueueStatuses.Queued;
        item.PauseRequested = false;
        item.PausedAt = null;
        item.PauseReason = string.Empty;
        item.ErrorMessage = string.Empty;
        item.ProgressMessage = progressMessage;
    }

    private static void ApplyPausedDispatch(
        ExecutionQueueItem item,
        string progressMessage
    )
    {
        var now = DateTimeOffset.UtcNow;
        item.Status = ExecutionQueueStatuses.Paused;
        item.AvailableAt = item.AvailableAt > now ? item.AvailableAt : now;
        item.PausedAt ??= now;
        item.PauseReason = "Pendiente de despacho desde SATAxis";
        item.ProgressMessage = progressMessage;
    }

    private static string ResolveDispatchPolicy(
        string payloadJson
    )
    {
        var policyId = ReadPayloadJson(payloadJson, "actionGovernancePolicyId");
        if (!string.IsNullOrWhiteSpace(policyId))
        {
            return policyId;
        }
        var actionMode = ReadPayloadJson(payloadJson, "actionExecutionMode");
        return string.IsNullOrWhiteSpace(actionMode) ? "Gobierno efectivo congelado en la tarea" : actionMode;
    }

    private async Task AuditWorkerDispatchDecisionAsync(
        ExecutionQueueItem item,
        WorkerDispatchDecisionDto decision,
        string requestSource,
        CancellationToken cancellationToken, string? operationReason = null
    )
    {
        if (_audit is null)
        {
            return;
        }
        await _audit.WriteAsync(
            "WorkerDispatchDecisionRecorded",
            nameof(ExecutionQueueItem),
            item.PublicId,
            newValues: new
            {
                decision.Group,
                decision.Mode,
                decision.Status,
                decision.BlockReason,
                decision.Policy,
                decision.ApprovalCount,
                decision.RequiredApprovalCount,
                decision.DecidedAt,
                RequestSource = requestSource
            },
            justification: operationReason ?? string.Empty,
            cancellationToken: cancellationToken,
            module: "IAM",
            category: "Despacho Worker",
            severity: decision.Status is WorkerDispatchStatuses.Blocked or WorkerDispatchStatuses.DispatchFailed
                ? "Warning"
                : "Information",
            message: string.IsNullOrWhiteSpace(decision.BlockReason)
                ? "Se registró la decisión de despacho de la tarea gobernada del modelo."
                : decision.BlockReason);
    }

    private async Task AcquireModelRegistrationLockAsync(
        CancellationToken cancellationToken
    )
    {
        if (!_db.Database.IsSqlServer())
        {
            return;
        }

        var result = new SqlParameter("@result", System.Data.SqlDbType.Int)
        {
            Direction = System.Data.ParameterDirection.Output
        };
        await _db.Database.ExecuteSqlInterpolatedAsync(
            $"EXEC {result} = sys.sp_getapplock @Resource = N'SATAxis.ExecutionQueue.ModelRegistration', @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = 15000;",
            cancellationToken);
        if (result.Value is not int code || code < 0)
        {
            throw new InvalidOperationException("No se pudo reservar el orden de cambios de modelo. La operación puede reintentarse.");
        }
    }

    private static string ReadPayloadJson(
        string payloadJson,
        string propertyName
    )
    {
        using var payload = ParsePayloadSafe(payloadJson);
        if (!TryGetProperty(payload.RootElement, propertyName, out var value))
        {
            return "{}";
        }
        if (value.ValueKind == JsonValueKind.String)
        {
            return value.GetString() ?? "{}";
        }
        return value.GetRawText();
    }

    private static string BuildApprovalResultJson(
        bool approved,
        string approvalHash,
        bool approvalWasReset,
        int requiredApprovalCount
    )
    {
        return JsonSerializer.Serialize(new
        {
            approved,
            approvedAt = approved ? DateTimeOffset.UtcNow : (DateTimeOffset?)null,
            requiredApprovalCount,
            approvalCount = 0,
            approvals = Array.Empty<object>(),
            approvalPayloadHash = approved
                ? approvalHash
                : string.Empty,
            approvalResetAt = approvalWasReset ? DateTimeOffset.UtcNow : (DateTimeOffset?)null,
            approvalResetReason = approvalWasReset
                ? "La tarea cambió después de su aprobación y debe aprobarse nuevamente."
                : string.Empty
        });
    }

    private async Task RevertPositionModelDiffAsync(
        long positionId,
        string payloadJson,
        CancellationToken cancellationToken
    )
    {
        using var doc = ParsePayloadSafe(payloadJson);
        var root = doc.RootElement;

        foreach (var laborRoleId in ReadChangeIds(root, "addedLaborRoles", "AddedLaborRoles"))
        {
            var rows = await All<PositionLaborRole>()
                .Where(x => !x.IsDeleted && x.PositionId == positionId && x.LaborRoleId == laborRoleId)
                .ToListAsync(cancellationToken);
            foreach (var row in rows)
            {
                row.IsDeleted = true;
                row.DeletedAt = DateTimeOffset.UtcNow;
                row.UpdatedAt = DateTimeOffset.UtcNow;
            }
        }

        foreach (var laborRoleId in ReadChangeIds(root, "removedLaborRoles", "RemovedLaborRoles"))
        {
            var exists = await All<PositionLaborRole>()
                .AnyAsync(x => !x.IsDeleted && x.PositionId == positionId && x.LaborRoleId == laborRoleId, cancellationToken);
            if (exists)
            {
                continue;
            }
            _db.Add(new PositionLaborRole
            {
                PositionId = positionId,
                LaborRoleId = laborRoleId,
                Status = "Active"
            });
        }
    }

    private async Task<bool> RevertEntitySnapshotAsync(
        ExecutionQueueItem item,
        CancellationToken cancellationToken
    )
    {
        if (AgileAssignmentRemovalReservation.IsRemoval(item))
            return await AgileAssignmentRemovalReservation.ReleaseAsync(_db, item, cancellationToken);

        if (!item.EntityId.HasValue)
        {
            return false;
        }
        var snapshot = await ReadEntitySnapshotAsync(item.Id, cancellationToken);
        if (snapshot is null)
        {
            return false;
        }

        if (ReadPayloadJson(item.PayloadJson, "operationVariant") == ManualBusinessActionService.Variant)
            return !snapshot.AppliedAt.HasValue; // Una intención aplicada no se revierte restaurando atributos de su recurso.
        using var document = ParsePayloadSafe(snapshot.BeforeJson);
        var before = document.RootElement;
        var entityId = item.EntityId.Value;
        if (!snapshot.AppliedAt.HasValue
            && ReadPayloadJson(item.PayloadJson, "operationVariant") == SATAxis.Infrastructure.Services.TechnicalAccessModelService.ModelProposalVariant
            && (item.EntityType == nameof(TechnicalRole) && item.JobType == ExecutionQueueTypes.RoleModelApplication
                || item.EntityType == nameof(TechnicalPermission) && item.JobType == ExecutionQueueTypes.PermissionModelApplication))
            return true; // La propuesta diferida no escribió el modelo. Conservar también la reserva Pending del alta.
        if (!snapshot.AppliedAt.HasValue && !IsEmptyObject(before)
            && (ReadPayloadJson(item.PayloadJson, "operationVariant") == FormalOrganizationModelProposalVariants.Position
                || item.EntityType == nameof(PositionLaborRole) && item.JobType == ExecutionQueueTypes.AccessModelReconciliation
                    && ReadPayloadJson(item.PayloadJson, "operationVariant") == FormalOrganizationModelProposalVariants.PositionLaborRole
                || item.JobType == ExecutionQueueTypes.LaborRoleModelApplication))
            return true; // La propuesta diferida nunca escribió estos atributos ni sus relaciones.
        if (string.Equals(snapshot.EntityType, "PersonAgileRoleAssignment", StringComparison.OrdinalIgnoreCase))
        {
            // Estas propuestas no modifican el modelo antes de aplicarse; descartarlas no restaura campos.
            if (item.JobType == ExecutionQueueTypes.FormalOrganizationLifecycle)
                return true;
            await RevertPersonAgileRoleAssignmentProposalAsync(entityId, before, cancellationToken);
            return true;
        }
        if (string.Equals(snapshot.EntityType, ModelActionExecutionPolicies.AccessPolicyExceptionEntityType, StringComparison.OrdinalIgnoreCase))
        {
            var exception = await All<AccessPolicyException>()
                .FirstOrDefaultAsync(x => x.Id == entityId && !x.IsDeleted, cancellationToken);
            if (exception is null)
            {
                return false;
            }
            if (string.Equals(item.OperationType, ExecutionOperationTypes.Grant, StringComparison.OrdinalIgnoreCase)
                && IsEmptyObject(before))
            {
                exception.Status = "Cancelled";
                exception.ApprovedBySysUserId = null;
                exception.UpdatedAt = DateTimeOffset.UtcNow;
            }
            return true;
        }
        if (string.Equals(snapshot.EntityType, "AgileStructureRoleConfiguration", StringComparison.OrdinalIgnoreCase))
        {
            await RevertAgileStructureRoleConfigurationProposalAsync(entityId, before, cancellationToken);
            return true;
        }
        if (string.Equals(snapshot.EntityType, "AgileRole", StringComparison.OrdinalIgnoreCase))
        {
            await RevertPendingAgileRoleAsync(entityId, before, cancellationToken);
            return true;
        }
        if (string.Equals(snapshot.EntityType, ModelActionExecutionPolicies.PositionLaborRoleEntityType, StringComparison.OrdinalIgnoreCase)
            && ReadPayloadJson(item.PayloadJson, "operationVariant") == FormalOrganizationModelProposalVariants.PositionLaborRole)
        {
            await RestorePositionLaborRoleProposalAsync(entityId, before, cancellationToken);
            return true;
        }
        var agileStructureType = snapshot.EntityType.ToUpperInvariant() switch
        {
            "AGILETRIBE" => "Tribe",
            "AGILESQUAD" => "Squad",
            "AGILECHAPTER" => "Chapter",
            "AGILEGUILD" => "Guild",
            _ => null
        };
        if (agileStructureType is not null)
        {
            await RevertPendingAgileStructureAsync(agileStructureType, entityId, before, cancellationToken);
            return true;
        }
        if (string.Equals(item.JobType, ExecutionQueueTypes.PositionModelApplication, StringComparison.OrdinalIgnoreCase))
        {
            await RestorePositionAsync(entityId, before, cancellationToken);
            return true;
        }
        if (string.Equals(item.JobType, ExecutionQueueTypes.LaborRoleModelApplication, StringComparison.OrdinalIgnoreCase))
        {
            await RestoreLaborRoleAsync(entityId, before, cancellationToken);
            return true;
        }
        if (string.Equals(item.JobType, ExecutionQueueTypes.RoleModelApplication, StringComparison.OrdinalIgnoreCase))
        {
            await RevertPendingTechnicalRoleAsync(entityId, before, cancellationToken);
            return true;
        }
        if (string.Equals(item.JobType, ExecutionQueueTypes.PermissionModelApplication, StringComparison.OrdinalIgnoreCase))
        {
            await RevertPendingTechnicalPermissionAsync(entityId, before, cancellationToken);
            return true;
        }
        return false;
    }

    private static bool IsDiscardableModelProposal(ExecutionQueueItem item)
    {
        var variant = ReadPayloadJson(item.PayloadJson, "operationVariant");
        return variant == "AccountCreationPlan"
               || variant == "TechnicalModelProposal"
               || variant == FormalOrganizationModelProposalVariants.Position
               || variant == FormalOrganizationModelProposalVariants.PositionLaborRole;
    }

    private async Task RestorePositionLaborRoleProposalAsync(
        long entityId,
        JsonElement before,
        CancellationToken cancellationToken
    )
    {
        var entity = await All<PositionLaborRole>()
            .FirstOrDefaultAsync(x => x.Id == entityId, cancellationToken);
        if (entity is null)
            return;
        if (IsEmptyObject(before))
        {
            await _db.HardDeleteAsync<PositionLaborRole>([entityId], cancellationToken);
            return;
        }

        entity.PositionId = ReadLong(before, "PositionId", entity.PositionId);
        entity.LaborRoleId = ReadLong(before, "LaborRoleId", entity.LaborRoleId);
        entity.Status = ReadString(before, "Status", entity.Status);
        entity.UpdatedAt = DateTimeOffset.UtcNow;
    }

    private async Task<string> ValidateExpirationExecutionTimeAsync(
        IReadOnlyList<long>? ids,
        DateTimeOffset executionAt,
        CancellationToken cancellationToken
    )
    {
        var selected = (ids ?? Array.Empty<long>()).Where(x => x > 0).Distinct().ToList();
        if (selected.Count == 0)
        {
            return string.Empty;
        }
        var rows = await All<ExecutionQueueItem>()
            .Where(x => selected.Contains(x.Id) && !x.IsDeleted
                && (x.EntityType.StartsWith("AgileExpiration:") || x.EntityType.StartsWith("AccessPolicyExceptionExpiration:")))
            .ToListAsync(cancellationToken);
        foreach (var row in rows)
        {
            var blockReason = ResolveExpirationExecutionTimeBlockReason(row, executionAt);
            if (!string.IsNullOrWhiteSpace(blockReason))
            {
                return blockReason;
            }
        }
        return string.Empty;
    }

    internal static string ResolveExpirationExecutionTimeBlockReason(
        ExecutionQueueItem item,
        DateTimeOffset executionAt,
        bool allowFutureScheduling = false
    )
    {
        var isException = item.EntityType.StartsWith("AccessPolicyExceptionExpiration:", StringComparison.Ordinal);
        if (!isException && !item.EntityType.StartsWith("AgileExpiration:", StringComparison.Ordinal))
        {
            return string.Empty;
        }
        using var document = JsonDocument.Parse(string.IsNullOrWhiteSpace(item.PayloadJson) ? "{}" : item.PayloadJson);
        var root = document.RootElement;
        if (!root.TryGetProperty("expirationAt", out var expirationElement)
            || !expirationElement.TryGetDateTimeOffset(out var expirationAt))
        {
            return isException ? "La tarea de vencimiento de excepción no conserva una fecha de ejecución válida." : string.Empty;
        }
        if (executionAt < expirationAt)
        {
            if (allowFutureScheduling) return string.Empty;
            return $"La tarea de vencimiento con ID público {item.PublicId:D} no puede ejecutarse antes de {expirationAt.UtcDateTime:yyyy-MM-dd HH:mm:ss} UTC.";
        }
        var requiredApprovalCount = TryGetProperty(root, "requiredApprovalCount", out var requiredElement)
            && requiredElement.ValueKind == JsonValueKind.Number
            && requiredElement.TryGetInt32(out var parsedRequired)
                ? Math.Max(0, parsedRequired)
                : 0;
        if (requiredApprovalCount == 0)
        {
            return string.Empty;
        }
        var graceUntil = root.TryGetProperty("graceUntil", out var graceElement) && graceElement.TryGetDateTimeOffset(out var parsedGrace)
            ? parsedGrace
            : expirationAt;
        return executionAt < graceUntil && !IsTaskApproved(item, requiredApprovalCount)
            ? $"La tarea de vencimiento con ID público {item.PublicId:D} requiere aprobación hasta finalizar el período de gracia."
            : string.Empty;
    }

    private async Task RevertPersonAgileRoleAssignmentProposalAsync(
        long entityId,
        JsonElement before,
        CancellationToken cancellationToken
    )
    {
        var assignment = await All<PersonAgileRoleAssignment>()
            .FirstOrDefaultAsync(x => x.Id == entityId, cancellationToken);
        if (assignment is null)
        {
            return;
        }

        if (IsEmptyObject(before))
        {
            assignment.Status = "Cancelado";
            assignment.ExecutionQueueItemId = null;
            SoftDelete(assignment);
            return;
        }

        assignment.StartDate = ReadNullableDateTimeOffset(before, "StartDate") ?? ReadNullableDateTimeOffset(before, "ValidFrom");
        assignment.EndDate = ReadNullableDateTimeOffset(before, "EndDate") ?? ReadNullableDateTimeOffset(before, "ValidTo");
        assignment.Status = ReadString(before, "Status", "Activo");
        assignment.RemovalRequestedAt = ReadNullableDateTimeOffset(before, "RemovalRequestedAt");
        assignment.RemovalCompletedAt = ReadNullableDateTimeOffset(before, "RemovalCompletedAt");
        assignment.RemovalFailedAt = ReadNullableDateTimeOffset(before, "RemovalFailedAt");
        assignment.RemovalReason = ReadString(before, "RemovalReason", string.Empty);
        assignment.RemovalFailure = ReadString(before, "RemovalFailure", string.Empty);
        assignment.ExecutionQueueItemId = null;
        assignment.IsDeleted = false;
        assignment.DeletedAt = null;
        assignment.UpdatedAt = DateTimeOffset.UtcNow;
    }

    private async Task RevertPendingAgileStructureAsync(
        string structureType,
        long entityId,
        JsonElement before,
        CancellationToken cancellationToken
    )
    {
        if (!IsEmptyObject(before))
        {
            return;
        }

        BaseEntity entity = structureType switch
        {
            "Tribe" => (BaseEntity?)await All<AgileTribe>().FirstOrDefaultAsync(x => x.Id == entityId, cancellationToken),
            "Squad" => await All<AgileSquad>().FirstOrDefaultAsync(x => x.Id == entityId, cancellationToken),
            "Chapter" => await All<AgileChapter>().FirstOrDefaultAsync(x => x.Id == entityId, cancellationToken),
            _ => await All<AgileGuild>().FirstOrDefaultAsync(x => x.Id == entityId, cancellationToken)
        } ?? throw new InvalidOperationException("No se encontró la estructura Agile pendiente que debe revertirse.");
        SoftDelete(entity);
        foreach (var containerRole in await All<AgileStructureRoleConfiguration>()
                     .Where(x => x.StructureType == structureType && x.StructureId == entityId && !x.IsDeleted)
                     .ToListAsync(cancellationToken))
        {
            SoftDelete(containerRole);
        }
    }

    private async Task RevertPendingAgileRoleAsync(
        long entityId,
        JsonElement before,
        CancellationToken cancellationToken
    )
    {
        if (!IsEmptyObject(before))
        {
            return;
        }
        var entity = await All<AgileRole>().FirstOrDefaultAsync(x => x.Id == entityId, cancellationToken)
            ?? throw new InvalidOperationException("No se encontró el Rol Agile pendiente que debe revertirse.");
        SoftDelete(entity);
    }

    private async Task RevertAgileStructureRoleConfigurationProposalAsync(
        long entityId,
        JsonElement before,
        CancellationToken cancellationToken
    )
    {
        var container = await All<AgileStructureRoleConfiguration>()
            .FirstOrDefaultAsync(x => x.Id == entityId, cancellationToken);
        if (container is null)
        {
            return;
        }

        var currentRoles = await _db.AgileStructureRoleTechnicalRoles
            .Where(x => x.AgileStructureRoleConfigurationId == entityId)
            .ToListAsync(cancellationToken);
        var currentPermissions = await _db.AgileStructureRoleTechnicalPermissions
            .Where(x => x.AgileStructureRoleConfigurationId == entityId)
            .ToListAsync(cancellationToken);
        _db.AgileStructureRoleTechnicalRoles.RemoveRange(currentRoles);
        _db.AgileStructureRoleTechnicalPermissions.RemoveRange(currentPermissions);

        if (IsEmptyObject(before))
        {
            container.Status = "Retirado";
            container.IsDeleted = true;
            container.DeletedAt = DateTimeOffset.UtcNow;
            container.ExecutionQueueItemId = null;
            container.UpdatedAt = DateTimeOffset.UtcNow;
            await _db.SaveChangesAsync(cancellationToken);
            return;
        }

        container.StructureType = ReadString(before, "StructureType", container.StructureType);
        container.TribeId = ReadNullableLong(before, "TribeId", null);
        container.SquadId = ReadNullableLong(before, "SquadId", null);
        container.ChapterId = ReadNullableLong(before, "ChapterId", null);
        container.GuildId = ReadNullableLong(before, "GuildId", null);
        container.AgileRoleId = ReadLong(before, "AgileRoleId", container.AgileRoleId);
        container.ValidFrom = ReadNullableDateTimeOffset(before, "ValidFrom");
        container.ValidTo = ReadNullableDateTimeOffset(before, "ValidTo");
        container.Status = ReadString(before, "Status", "Activo");
        container.IsDeleted = ReadBoolean(before, "IsDeleted", false);
        container.DeletedAt = container.IsDeleted ? ReadNullableDateTimeOffset(before, "DeletedAt") ?? DateTimeOffset.UtcNow : null;
        container.ExecutionQueueItemId = ReadNullableLong(before, "ExecutionQueueItemId", null);
        container.UpdatedAt = DateTimeOffset.UtcNow;
        foreach (var technicalRoleId in ReadIds(before, "TechnicalRoleIds"))
        {
            _db.AgileStructureRoleTechnicalRoles.Add(new AgileStructureRoleTechnicalRole { AgileStructureRoleConfigurationId = entityId, TechnicalRoleId = technicalRoleId });
        }
        foreach (var technicalPermissionId in ReadIds(before, "TechnicalPermissionIds"))
        {
            _db.AgileStructureRoleTechnicalPermissions.Add(new AgileStructureRoleTechnicalPermission { AgileStructureRoleConfigurationId = entityId, TechnicalPermissionId = technicalPermissionId });
        }
        await _db.SaveChangesAsync(cancellationToken);
    }

    private async Task RestorePositionAsync(
        long entityId,
        JsonElement before,
        CancellationToken cancellationToken
    )
    {
        var entity = await All<Position>().FirstOrDefaultAsync(x => x.Id == entityId, cancellationToken)
                     ?? throw new InvalidOperationException("No se encontró la Posición Laboral que debe revertirse.");
        if (IsEmptyObject(before))
        {
            var linkIds = await All<PositionLaborRole>()
                .Where(x => x.PositionId == entityId)
                .Select(x => x.Id)
                .ToArrayAsync(cancellationToken);
            await _db.HardDeleteAsync<PositionLaborRole>(linkIds, cancellationToken);
            if (_db.Entry(entity).State == EntityState.Detached)
            {
                _db.Attach(entity);
            }
            SoftDelete(entity);
            return;
        }

        Restore(entity);
        entity.Code = ReadString(before, "Code", entity.Code);
        entity.Name = ReadString(before, "Name", entity.Name);
        entity.Description = ReadString(before, "Description", entity.Description);
        entity.Criticality = ReadString(before, "Criticality", entity.Criticality);
        entity.Status = ReadString(before, "Status", entity.Status);
        await _db.SaveChangesAsync(cancellationToken);
        await SyncPositionLaborRolesAsync(
            entityId,
            await ResolveSnapshotEntityIdsAsync<LaborRole>(before, cancellationToken, "LaborRoles", "LaborRoleIds"),
            cancellationToken);
    }

    private async Task RestoreLaborRoleAsync(
        long entityId,
        JsonElement before,
        CancellationToken cancellationToken
    )
    {
        var entity = await All<LaborRole>().FirstOrDefaultAsync(x => x.Id == entityId, cancellationToken)
                     ?? throw new InvalidOperationException("No se encontró el Rol Laboral que debe revertirse.");
        if (IsEmptyObject(before))
        {
            var roleLinkIds = await All<LaborRoleTechnicalRoleRequirement>()
                .Where(x => x.LaborRoleId == entityId)
                .Select(x => x.Id)
                .ToArrayAsync(cancellationToken);
            var permissionLinkIds = await All<LaborRoleTechnicalPermissionRequirement>()
                .Where(x => x.LaborRoleId == entityId)
                .Select(x => x.Id)
                .ToArrayAsync(cancellationToken);
            await _db.HardDeleteAsync<LaborRoleTechnicalRoleRequirement>(roleLinkIds, cancellationToken);
            await _db.HardDeleteAsync<LaborRoleTechnicalPermissionRequirement>(permissionLinkIds, cancellationToken);
            if (_db.Entry(entity).State == EntityState.Detached)
            {
                _db.Attach(entity);
            }
            SoftDelete(entity);
            return;
        }

        Restore(entity);
        entity.Code = ReadString(before, "Code", entity.Code);
        entity.Name = ReadString(before, "Name", entity.Name);
        entity.Description = ReadString(before, "Description", entity.Description);
        entity.Criticality = ReadString(before, "Criticality", entity.Criticality);
        entity.Status = ReadString(before, "Status", entity.Status);
        await _db.SaveChangesAsync(cancellationToken);
        await SyncLaborRoleRolesAsync(
            entityId,
            await ResolveSnapshotEntityIdsAsync<TechnicalRole>(before, cancellationToken, "TechnicalRoles", "TechnicalRoleIds"),
            cancellationToken);
        await SyncLaborRolePermissionsAsync(
            entityId,
            await ResolveSnapshotEntityIdsAsync<TechnicalPermission>(before, cancellationToken, "TechnicalPermissions", "TechnicalPermissionIds"),
            cancellationToken);
    }

    private async Task RevertPendingTechnicalRoleAsync(
        long entityId,
        JsonElement before,
        CancellationToken cancellationToken
    )
    {
        var entity = await All<TechnicalRole>().FirstOrDefaultAsync(x => x.Id == entityId, cancellationToken)
                     ?? throw new InvalidOperationException("No se encontró el Rol Técnico que debe revertirse.");
        if (IsEmptyObject(before))
        {
            SoftDelete(entity);
            var permissionLinkIds = await _db.TechnicalRolePermissions
                .IgnoreQueryFilters()
                .Where(x => x.TechnicalRoleId == entityId)
                .Select(x => x.Id)
                .ToArrayAsync(cancellationToken);
            await _db.HardDeleteAsync<TechnicalRolePermission>(permissionLinkIds, cancellationToken);
            var compositionIds = await _db.TechnicalRoleCompositions
                .IgnoreQueryFilters()
                .Where(x => x.ReceivingTechnicalRoleId == entityId)
                .Select(x => x.Id)
                .ToArrayAsync(cancellationToken);
            await _db.HardDeleteAsync<TechnicalRoleComposition>(compositionIds, cancellationToken);
            foreach (var operation in await All<TechnicalRoleOperation>().Where(x => x.TechnicalRoleId == entityId && !x.IsDeleted).ToListAsync(cancellationToken))
            {
                SoftDelete(operation);
            }
            return;
        }

        Restore(entity);
        entity.Code = ReadString(before, "Code", entity.Code);
        entity.Name = ReadString(before, "Name", entity.Name);
        entity.MaterializationMode = ReadString(before, "MaterializationMode", entity.MaterializationMode);
        entity.Action = ReadString(before, "Action", entity.Action);
        entity.AccessRight = ReadString(before, "AccessRight", entity.AccessRight);
        entity.AccessMechanismId = Guid.TryParse(ReadString(before, "AccessMechanismId", ""), out var mechanismId) ? mechanismId : null;
        entity.DefaultTargetScope = ReadString(before, "DefaultTargetScope", entity.DefaultTargetScope);
        entity.BusinessApplicationId = ReadNullableLong(before, "BusinessApplicationId", entity.BusinessApplicationId);
        entity.ConnectorId = ReadNullableLong(before, "ConnectorId", entity.ConnectorId);
        entity.TechnicalAccessResourceId = ReadNullableLong(before, "TechnicalAccessResourceId", entity.TechnicalAccessResourceId);
        entity.Description = ReadString(before, "Description", entity.Description);
        entity.Criticality = ReadString(before, "Criticality", entity.Criticality);
        entity.Status = ReadString(before, "Status", entity.Status);
        await SyncRolePermissionsAsync(
            entityId,
            await ResolveSnapshotEntityIdsAsync<TechnicalPermission>(before, cancellationToken, "TechnicalPermissions", "TechnicalPermissionIds"),
            cancellationToken);
        await SyncTechnicalRoleRelationsAsync(entityId, before, cancellationToken);
        await RestoreRoleOperationsAsync(entity, before, cancellationToken);
        await ReapplyTechnicalAccessResourceSnapshotAsync(before, cancellationToken);
    }

    private async Task RevertPendingTechnicalPermissionAsync(
        long entityId,
        JsonElement before,
        CancellationToken cancellationToken
    )
    {
        var entity = await All<TechnicalPermission>().FirstOrDefaultAsync(x => x.Id == entityId, cancellationToken)
                     ?? throw new InvalidOperationException("No se encontró el Permiso Técnico que debe revertirse.");
        if (IsEmptyObject(before))
        {
            SoftDelete(entity);
            foreach (var operation in await All<TechnicalPermissionOperation>().Where(x => x.TechnicalPermissionId == entityId && !x.IsDeleted).ToListAsync(cancellationToken))
            {
                SoftDelete(operation);
            }
            return;
        }

        Restore(entity);
        entity.Code = ReadString(before, "Code", entity.Code);
        entity.Name = ReadString(before, "Name", entity.Name);
        entity.BusinessApplicationId = ReadLong(before, "BusinessApplicationId", entity.BusinessApplicationId);
        entity.ConnectorId = ReadLong(before, "ConnectorId", entity.ConnectorId);
        entity.TechnicalAccessResourceId = ReadLong(before, "TechnicalAccessResourceId", entity.TechnicalAccessResourceId);
        entity.Action = ReadString(before, "Action", entity.Action);
        entity.AccessRight = ReadString(before, "AccessRight", entity.AccessRight);
        entity.AccessMechanismId = Guid.TryParse(ReadString(before, "AccessMechanismId", ""), out var mechanismId) ? mechanismId : null;
        entity.Description = ReadString(before, "Description", entity.Description);
        entity.Criticality = ReadString(before, "Criticality", entity.Criticality);
        entity.Status = ReadString(before, "Status", entity.Status);
        await RestorePermissionOperationsAsync(entity, before, cancellationToken);
        await ReapplyTechnicalAccessResourceSnapshotAsync(before, cancellationToken);
    }

    private async Task RestorePermissionOperationsAsync(
        TechnicalPermission permission,
        JsonElement before,
        CancellationToken cancellationToken
    )
    {
        var existing = await All<TechnicalPermissionOperation>()
            .Where(x => x.TechnicalPermissionId == permission.Id)
            .ToListAsync(cancellationToken);
        if (!TryGetProperty(before, "Operations", out var operationsJson) || operationsJson.ValueKind != JsonValueKind.Array)
        {
            foreach (var operation in existing.Where(x => !x.IsDeleted))
            {
                SoftDelete(operation);
            }
            return;
        }

        var restoredIds = new HashSet<long>();
        foreach (var operationJson in operationsJson.EnumerateArray())
        {
            if (operationJson.ValueKind != JsonValueKind.Object)
            {
                continue;
            }
            var operationType = ReadString(operationJson, "OperationType", string.Empty);
            if (string.IsNullOrWhiteSpace(operationType))
            {
                continue;
            }
            var operationId = ReadNullableLong(operationJson, "InternalId", null);
            var operation = existing.FirstOrDefault(x => operationId.HasValue && x.Id == operationId.Value)
                            ?? existing.FirstOrDefault(x => x.OperationType.Equals(operationType, StringComparison.OrdinalIgnoreCase))
                            ?? new TechnicalPermissionOperation();
            if (operation.Id == 0)
            {
                _db.TechnicalPermissionOperations.Add(operation);
            }
            Restore(operation);
            operation.TechnicalPermissionId = permission.Id;
            operation.OperationType = operationType;
            operation.ExecutionMode = ReadString(operationJson, "ExecutionMode", TechnicalPermissionExecutionModes.InheritConnector);
            var commandTemplate = ReadString(operationJson, "CommandTemplate", string.Empty);
            operation.CommandTemplate = string.IsNullOrWhiteSpace(commandTemplate) ? null : commandTemplate;
            operation.TimeoutSeconds = (int?)ReadNullableLong(operationJson, "TimeoutSeconds", null);
            operation.MaxRetries = (int?)ReadNullableLong(operationJson, "MaxRetries", null);
            var idempotencyMode = ReadString(operationJson, "IdempotencyMode", string.Empty);
            operation.IdempotencyMode = string.IsNullOrWhiteSpace(idempotencyMode) ? null : idempotencyMode;
            operation.Status = ReadString(operationJson, "Status", "Active");
            if (operation.Id > 0)
            {
                restoredIds.Add(operation.Id);
            }
        }
        foreach (var operation in existing.Where(x => !x.IsDeleted && !restoredIds.Contains(x.Id)))
        {
            SoftDelete(operation);
        }
    }

    private async Task SyncTechnicalRoleRelationsAsync(
        long technicalRoleId,
        JsonElement before,
        CancellationToken cancellationToken
    )
    {
        var desired = new HashSet<long>();
        if (TryGetProperty(before, "RoleRelations", out var relationsJson)
            && relationsJson.ValueKind == JsonValueKind.Array)
        {
            foreach (var relationJson in relationsJson.EnumerateArray())
            {
                if (relationJson.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }
                var contributingRoleId = ReadLong(relationJson, "ContributingTechnicalRoleId", 0);
                if (contributingRoleId <= 0 || contributingRoleId == technicalRoleId)
                {
                    continue;
                }
                desired.Add(contributingRoleId);
            }
        }
        else
        {
            foreach (var contributingRoleId in ReadIds(before, "IncludedRoles", "IncludedRoleIds"))
            {
                if (contributingRoleId > 0 && contributingRoleId != technicalRoleId)
                {
                    desired.Add(contributingRoleId);
                }
            }
        }

        var existing = await _db.TechnicalRoleCompositions.AsNoTracking().IgnoreQueryFilters()
            .Where(x => x.ReceivingTechnicalRoleId == technicalRoleId)
            .ToListAsync(cancellationToken);
        var retainedByChild = new Dictionary<long, long>();
        var deleteIds = new List<long>();
        foreach (var group in existing.GroupBy(x => x.ContributingTechnicalRoleId))
        {
            var keep = group.OrderBy(x => x.Id).FirstOrDefault();
            if (!desired.Contains(group.Key) || keep is null)
            {
                deleteIds.AddRange(group.Select(x => x.Id));
                continue;
            }

            retainedByChild[group.Key] = keep.Id;
            deleteIds.AddRange(group.Where(x => x.Id != keep.Id).Select(x => x.Id));
        }
        await _db.HardDeleteAsync<TechnicalRoleComposition>(deleteIds, cancellationToken);

        foreach (var contributingRoleId in desired.Where(id => !retainedByChild.ContainsKey(id)))
        {
            _db.TechnicalRoleCompositions.Add(new TechnicalRoleComposition
            {
                ReceivingTechnicalRoleId = technicalRoleId,
                ContributingTechnicalRoleId = contributingRoleId
            });
        }
    }

    private async Task RestoreRoleOperationsAsync(
        TechnicalRole role,
        JsonElement before,
        CancellationToken cancellationToken
    )
    {
        var existing = await _db.TechnicalRoleOperations.IgnoreQueryFilters()
            .Where(x => x.TechnicalRoleId == role.Id)
            .ToListAsync(cancellationToken);
        if (TechnicalRoleMaterializationModes.Normalize(role.MaterializationMode)
            == TechnicalRoleMaterializationModes.LogicalContainer)
        {
            foreach (var operation in existing.Where(x => !x.IsDeleted))
            {
                SoftDelete(operation);
            }
            return;
        }

        if (!TryGetProperty(before, "Operations", out var operationsJson)
            || operationsJson.ValueKind != JsonValueKind.Array)
        {
            foreach (var operation in existing.Where(x => !x.IsDeleted))
            {
                SoftDelete(operation);
            }
            return;
        }

        var restoredIds = new HashSet<long>();
        foreach (var operationJson in operationsJson.EnumerateArray())
        {
            if (operationJson.ValueKind != JsonValueKind.Object)
            {
                continue;
            }
            var operationId = ReadNullableLong(operationJson, "InternalId", null);
            if (!operationId.HasValue)
            {
                continue;
            }
            var operationType = ReadString(operationJson, "OperationType", string.Empty);
            if (string.IsNullOrWhiteSpace(operationType))
            {
                continue;
            }
            var operation = existing.FirstOrDefault(x => x.Id == operationId.Value)
                            ?? existing.FirstOrDefault(x => x.OperationType.Equals(operationType, StringComparison.OrdinalIgnoreCase))
                            ?? new TechnicalRoleOperation();
            if (operation.Id == 0)
            {
                _db.TechnicalRoleOperations.Add(operation);
            }
            Restore(operation);
            operation.TechnicalRoleId = role.Id;
            operation.OperationType = operationType;
            operation.ConfigurationSource = ReadString(
                operationJson,
                "ConfigurationSource",
                TechnicalRoleOperationConfigurationSources.Inherited);
            operation.ExecutionMode = EmptyToNull(ReadString(operationJson, "ExecutionMode", string.Empty));
            operation.TargetScope = EmptyToNull(ReadString(operationJson, "TargetScope", string.Empty));
            operation.CommandTemplate = EmptyToNull(ReadString(operationJson, "CommandTemplate", string.Empty));
            operation.TimeoutSeconds = (int?)ReadNullableLong(operationJson, "TimeoutSeconds", null);
            operation.MaxRetries = (int?)ReadNullableLong(operationJson, "MaxRetries", null);
            operation.IdempotencyMode = EmptyToNull(ReadString(operationJson, "IdempotencyMode", string.Empty));
            operation.Status = ReadString(operationJson, "Status", "Active");
            if (operation.Id > 0)
            {
                restoredIds.Add(operation.Id);
            }
        }
        foreach (var operation in existing.Where(x => !x.IsDeleted && !restoredIds.Contains(x.Id)))
        {
            SoftDelete(operation);
        }
    }

    private async Task ReapplyTechnicalAccessResourceSnapshotAsync(
        JsonElement before,
        CancellationToken cancellationToken
    )
    {
        if (!TryGetProperty(before, "Resource", out var resourceJson)
            || resourceJson.ValueKind != JsonValueKind.Object)
        {
            return;
        }
        var resourceId = ReadNullableLong(resourceJson, "InternalId", null);
        if (!resourceId.HasValue)
        {
            return;
        }
        var resource = await _db.TechnicalAccessResources.IgnoreQueryFilters()
            .FirstOrDefaultAsync(x => x.Id == resourceId.Value, cancellationToken);
        if (resource is null)
        {
            return;
        }
        if (resource.IsDeleted)
        {
            throw new InvalidOperationException("No se puede reaplicar la fotografía porque el Recurso Técnico fue eliminado.");
        }
        resource.Code = ReadString(resourceJson, "Code", resource.Code);
        resource.ResourceType = TechnicalAccessResourceTypes.Normalize(
            ReadString(resourceJson, "ResourceType", resource.ResourceType));
        resource.ExternalReference = ReadString(resourceJson, "ExternalReference", resource.ExternalReference);
        resource.ExternalReferenceType = ReadString(resourceJson, "ExternalReferenceType", resource.ExternalReferenceType);
        resource.ExternalScope = EmptyToNull(ReadString(resourceJson, "ExternalScope", string.Empty));
        resource.ResourcePath = EmptyToNull(ReadString(resourceJson, "ResourcePath", string.Empty));
    }

    private static string? EmptyToNull(
        string value
    )
    {
        return string.IsNullOrWhiteSpace(value) ? null : value;
    }

    private async Task SyncPositionLaborRolesAsync(
        long positionId,
        IReadOnlyCollection<long> desiredIds,
        CancellationToken cancellationToken
    )
    {
        var desired = desiredIds.Where(x => x > 0).Distinct().ToHashSet();
        var existing = await _db.PositionLaborRoles.AsNoTracking().IgnoreQueryFilters()
            .Where(x => x.PositionId == positionId)
            .ToListAsync(cancellationToken);
        var activeByTarget = existing.Where(x => !x.IsDeleted)
            .GroupBy(x => x.LaborRoleId)
            .ToDictionary(group => group.Key, group => group.OrderByDescending(x => x.Id).First());
        var idsToDelete = existing
            .Where(x => x.IsDeleted
                        || !desired.Contains(x.LaborRoleId)
                        || (activeByTarget.TryGetValue(x.LaborRoleId, out var active) && active.Id != x.Id))
            .Select(x => x.Id)
            .ToArray();
        await _db.HardDeleteAsync<PositionLaborRole>(idsToDelete, cancellationToken);
        var keptIds = activeByTarget.Where(pair => desired.Contains(pair.Key)).Select(pair => pair.Value.Id).ToArray();
        var kept = await _db.PositionLaborRoles.Where(x => keptIds.Contains(x.Id)).ToListAsync(cancellationToken);
        foreach (var link in kept) { link.Status = "Active"; }
        foreach (var id in desired.Where(id => !activeByTarget.ContainsKey(id)))
        {
            _db.PositionLaborRoles.Add(new PositionLaborRole { PositionId = positionId, LaborRoleId = id, Status = "Active" });
        }
    }

    private async Task SyncLaborRoleRolesAsync(
        long laborRoleId,
        IReadOnlyCollection<long> desiredIds,
        CancellationToken cancellationToken
    )
    {
        var desired = desiredIds.Where(x => x > 0).Distinct().ToHashSet();
        var existing = await _db.LaborRoleTechnicalRoleRequirements.AsNoTracking().IgnoreQueryFilters()
            .Where(x => x.LaborRoleId == laborRoleId)
            .ToListAsync(cancellationToken);
        var activeByTarget = existing.Where(x => !x.IsDeleted)
            .GroupBy(x => x.TechnicalRoleId)
            .ToDictionary(group => group.Key, group => group.OrderByDescending(x => x.Id).First());
        var idsToDelete = existing
            .Where(x => x.IsDeleted
                        || !desired.Contains(x.TechnicalRoleId)
                        || (activeByTarget.TryGetValue(x.TechnicalRoleId, out var active) && active.Id != x.Id))
            .Select(x => x.Id)
            .ToArray();
        await _db.HardDeleteAsync<LaborRoleTechnicalRoleRequirement>(idsToDelete, cancellationToken);
        foreach (var id in desired.Where(id => !activeByTarget.ContainsKey(id)))
        {
            _db.LaborRoleTechnicalRoleRequirements.Add(new LaborRoleTechnicalRoleRequirement { LaborRoleId = laborRoleId, TechnicalRoleId = id });
        }
    }

    private async Task SyncLaborRolePermissionsAsync(
        long laborRoleId,
        IReadOnlyCollection<long> desiredIds,
        CancellationToken cancellationToken
    )
    {
        var desired = desiredIds.Where(x => x > 0).Distinct().ToHashSet();
        var existing = await _db.LaborRoleTechnicalPermissionRequirements.AsNoTracking().IgnoreQueryFilters()
            .Where(x => x.LaborRoleId == laborRoleId)
            .ToListAsync(cancellationToken);
        var activeByTarget = existing.Where(x => !x.IsDeleted)
            .GroupBy(x => x.TechnicalPermissionId)
            .ToDictionary(group => group.Key, group => group.OrderByDescending(x => x.Id).First());
        var idsToDelete = existing
            .Where(x => x.IsDeleted
                        || !desired.Contains(x.TechnicalPermissionId)
                        || (activeByTarget.TryGetValue(x.TechnicalPermissionId, out var active) && active.Id != x.Id))
            .Select(x => x.Id)
            .ToArray();
        await _db.HardDeleteAsync<LaborRoleTechnicalPermissionRequirement>(idsToDelete, cancellationToken);
        foreach (var id in desired.Where(id => !activeByTarget.ContainsKey(id)))
        {
            _db.LaborRoleTechnicalPermissionRequirements.Add(new LaborRoleTechnicalPermissionRequirement { LaborRoleId = laborRoleId, TechnicalPermissionId = id });
        }
    }

    private async Task SyncRolePermissionsAsync(
        long technicalRoleId,
        IReadOnlyCollection<long> desiredIds,
        CancellationToken cancellationToken
    )
    {
        var desired = desiredIds.Where(x => x > 0).Distinct().ToHashSet();
        var existing = await _db.TechnicalRolePermissions.AsNoTracking()
            .Where(x => x.TechnicalRoleId == technicalRoleId)
            .ToListAsync(cancellationToken);
        var retainedPermissions = new HashSet<long>();
        var deleteIds = new List<long>();
        foreach (var group in existing.GroupBy(x => x.TechnicalPermissionId))
        {
            var keep = group.OrderBy(x => x.Id).FirstOrDefault();
            if (!desired.Contains(group.Key) || keep is null)
            {
                deleteIds.AddRange(group.Select(x => x.Id));
                continue;
            }

            retainedPermissions.Add(group.Key);
            deleteIds.AddRange(group.Where(x => x.Id != keep.Id).Select(x => x.Id));
        }
        await _db.HardDeleteAsync<TechnicalRolePermission>(deleteIds, cancellationToken);
        foreach (var id in desired.Except(retainedPermissions))
        {
            _db.TechnicalRolePermissions.Add(new TechnicalRolePermission { TechnicalRoleId = technicalRoleId, TechnicalPermissionId = id });
        }
    }

    private async Task<EntitySnapshot?> ReadEntitySnapshotAsync(
        long taskId,
        CancellationToken cancellationToken
    )
    {
        var snapshot = await _db.AccessChangeEntitySnapshots
            .AsNoTracking()
            .Where(x => x.ExecutionQueueItemId == taskId && !x.IsDeleted)
            .OrderByDescending(x => x.Id)
            .Select(x => new { x.BeforeJson, x.EntityType, x.EntityId, x.AppliedAt })
            .FirstOrDefaultAsync(cancellationToken);
        return snapshot is null
            ? null
            : new EntitySnapshot(snapshot.BeforeJson, snapshot.EntityType, snapshot.EntityId, snapshot.AppliedAt);
    }

    private async Task MarkSnapshotRevertedAsync(
        long taskId,
        bool wasRestored,
        CancellationToken cancellationToken
    )
    {
        var snapshots = await _db.AccessChangeEntitySnapshots
            .Where(x => x.ExecutionQueueItemId == taskId && !x.IsDeleted)
            .ToListAsync(cancellationToken);
        foreach (var snapshot in snapshots)
        {
            snapshot.Status = wasRestored
                ? AccessChangeSnapshotStatuses.Reverted
                : AccessChangeSnapshotStatuses.Cancelled;
            snapshot.RevertedAt = wasRestored ? DateTimeOffset.UtcNow : null;
              TechnicalConfigurationModelCommand.DiscardProtectedCredentials(snapshot);
        }
    }

    private async Task UpdateSnapshotStatusAsync(
        long taskId,
        string status,
        CancellationToken cancellationToken
    )
    {
        var snapshot = await _db.AccessChangeEntitySnapshots
            .FirstOrDefaultAsync(x => x.ExecutionQueueItemId == taskId && !x.IsDeleted, cancellationToken);
        if (snapshot is null)
        {
            return;
        }
        snapshot.Status = status;
        if (status is AccessChangeSnapshotStatuses.Rejected or AccessChangeSnapshotStatuses.Cancelled)
            TechnicalConfigurationModelCommand.DiscardProtectedCredentials(snapshot);
    }

    private static bool IsEmptyObject(
        JsonElement element
    )
    {
        return element.ValueKind != JsonValueKind.Object || !element.EnumerateObject().Any();
    }

    private static string? ValidateSnapshotContract(
        string? beforeJson,
        string? afterJson,
        string operationType,
        string entityType,
        string? operationVariant
    )
    {
        try
        {
            using var before = JsonDocument.Parse(string.IsNullOrWhiteSpace(beforeJson) ? "{}" : beforeJson);
            using var after = JsonDocument.Parse(string.IsNullOrWhiteSpace(afterJson) ? "{}" : afterJson);
            if (before.RootElement.ValueKind != JsonValueKind.Object
                || after.RootElement.ValueKind != JsonValueKind.Object)
            {
                return "Las fotografías anterior y posterior del cambio deben ser objetos JSON.";
            }

            var beforeIsEmpty = IsEmptyObject(before.RootElement);
            var afterIsEmpty = IsEmptyObject(after.RootElement);
            if (afterIsEmpty)
            {
                return "La fotografía posterior debe conservar el contrato completo de la entidad, incluso para una baja.";
            }
            if (beforeIsEmpty
                && !operationType.Equals(ExecutionOperationTypes.Create, StringComparison.OrdinalIgnoreCase)
                && !operationType.Equals(ExecutionOperationTypes.AssignRelation, StringComparison.OrdinalIgnoreCase)
                && !operationType.Equals(ExecutionOperationTypes.Grant, StringComparison.OrdinalIgnoreCase))
            {
                return "La fotografía anterior sólo puede estar vacía al crear una entidad o asignar una relación nueva.";
            }
            if (!beforeIsEmpty && !HaveCompatibleSnapshotContracts(before.RootElement, after.RootElement, entityType, operationVariant))
            {
                return "Las fotografías anterior y posterior no usan el mismo contrato de estado de la entidad.";
            }
            return null;
        }
        catch (JsonException)
        {
            return "Las fotografías anterior y posterior deben contener JSON válido.";
        }
    }

    private static bool HaveCompatibleSnapshotContracts(JsonElement left, JsonElement right, string entityType, string? operationVariant)
    {
        try
        {
            // Los DTO completos definen el contrato de estos editores. Las claves de
            // configuración y los miembros opcionales son datos que pueden cambiar;
            // la aplicación sigue exigiendo versión, propuesta exacta y aprobaciones.
            if (entityType == nameof(Connector) && operationVariant == ConnectorConsoleApplicationService.ModelOperationVariant)
                return left.Deserialize<ConnectorDefinition>(ConsoleUpdateExecution.Json) is not null
                    && right.Deserialize<ConnectorDefinition>(ConsoleUpdateExecution.Json) is not null;
            if (entityType == nameof(TechnicalConnection) && operationVariant == TechnicalConnectionConsoleApplicationService.ModelOperationVariant)
                return left.Deserialize<TechnicalConnectionDefinition>(ConsoleUpdateExecution.Json) is { Configuration.ValueKind: JsonValueKind.Object }
                    && right.Deserialize<TechnicalConnectionDefinition>(ConsoleUpdateExecution.Json) is { Configuration.ValueKind: JsonValueKind.Object };
            if (entityType == nameof(CertificationCampaign) && operationVariant == "CampaignDraft")
            {
                // Las selecciones de alcance son variables. La cubierta del borrador debe mantenerse completa.
                static bool IsDraft(JsonElement value) =>
                    value.TryGetProperty("Scope", out var scope) && scope.ValueKind == JsonValueKind.Object
                    && value.TryGetProperty("Status", out var status) && status.ValueKind == JsonValueKind.String
                    && status.GetString() == CertificationCampaignStatuses.Draft
                    && value.TryGetProperty("PublicId", out var id) && id.ValueKind == JsonValueKind.String && id.TryGetGuid(out _)
                    && value.TryGetProperty("Name", out var name) && name.ValueKind == JsonValueKind.String;
                static JsonElement Header(JsonElement value) => JsonSerializer.SerializeToElement(value.EnumerateObject()
                    .Where(x => x.Name != "Scope").ToDictionary(x => x.Name, x => x.Value));
                return IsDraft(left) && IsDraft(right) && HaveCompatibleJsonShapes(Header(left), Header(right));
            }
            if (entityType == nameof(CertificationCampaign) && operationVariant == "CatalogDefinition")
            {
                // La solicitud adicional es una intención del comando, no un atributo
                // persistido de la agenda. No cambia el contrato entre comandos sucesivos.
                const string requestMarker = "manualExecutionRequested";
                if (left.ValueKind != JsonValueKind.Object || right.ValueKind != JsonValueKind.Object
                    || left.TryGetProperty(requestMarker, out var leftMarker) && leftMarker.ValueKind is not (JsonValueKind.True or JsonValueKind.False)
                    || right.TryGetProperty(requestMarker, out var rightMarker) && rightMarker.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
                    return false;
                var leftState = JsonSerializer.SerializeToElement(left.EnumerateObject()
                    .Where(x => x.Name != requestMarker).ToDictionary(x => x.Name, x => x.Value));
                var rightState = JsonSerializer.SerializeToElement(right.EnumerateObject()
                    .Where(x => x.Name != requestMarker).ToDictionary(x => x.Name, x => x.Value));
                return HaveCompatibleJsonShapes(leftState, rightState);
            }
            return HaveCompatibleJsonShapes(left, right);
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static bool HaveCompatibleJsonShapes(
        JsonElement left,
        JsonElement right
    )
    {
        if (left.ValueKind == JsonValueKind.Null || right.ValueKind == JsonValueKind.Null)
        {
            return true;
        }
        if (left.ValueKind == JsonValueKind.Object || right.ValueKind == JsonValueKind.Object)
        {
            if (left.ValueKind != JsonValueKind.Object || right.ValueKind != JsonValueKind.Object)
            {
                return false;
            }
            var leftProperties = left.EnumerateObject()
                .ToDictionary(x => x.Name, x => x.Value, StringComparer.Ordinal);
            var rightProperties = right.EnumerateObject()
                .ToDictionary(x => x.Name, x => x.Value, StringComparer.Ordinal);
            return leftProperties.Count == rightProperties.Count
                && leftProperties.All(x => rightProperties.TryGetValue(x.Key, out var value)
                    && HaveCompatibleJsonShapes(x.Value, value));
        }
        if (left.ValueKind == JsonValueKind.Array || right.ValueKind == JsonValueKind.Array)
        {
            if (left.ValueKind != JsonValueKind.Array || right.ValueKind != JsonValueKind.Array)
            {
                return false;
            }
            var leftSample = left.EnumerateArray().FirstOrDefault(x => x.ValueKind != JsonValueKind.Null);
            var rightSample = right.EnumerateArray().FirstOrDefault(x => x.ValueKind != JsonValueKind.Null);
            return leftSample.ValueKind == JsonValueKind.Undefined
                || rightSample.ValueKind == JsonValueKind.Undefined
                || HaveCompatibleJsonShapes(leftSample, rightSample);
        }
        var leftKind = left.ValueKind is JsonValueKind.True or JsonValueKind.False
            ? JsonValueKind.True
            : left.ValueKind;
        var rightKind = right.ValueKind is JsonValueKind.True or JsonValueKind.False
            ? JsonValueKind.True
            : right.ValueKind;
        return leftKind == rightKind;
    }

    private async Task<string?> ValidateSnapshotContinuityAsync(
        string entityType,
        long entityId,
        string currentJobType,
        string? beforeJson,
        CancellationToken cancellationToken,
        string? operationVariant = null
    )
    {
        if (operationVariant == ManualBusinessActionService.Variant) return null; // Cada aplicador compara su intención congelada y su autoridad.
        if (entityType == nameof(BusinessApplication) && operationVariant == BusinessApplicationManagementService.ModelVariant)
            return null; // El comando compara su agregado completo y su versión capturada; su envelope conserva además la definición solicitada.

        using var current = JsonDocument.Parse(string.IsNullOrWhiteSpace(beforeJson) ? "{}" : beforeJson);
        if (IsEmptyObject(current.RootElement))
        {
            return null;
        }

        var previous = await (
            from item in ExecutionQueueDependencyQuery.ReadCommitted(_db).IgnoreQueryFilters().AsNoTracking()
            join snapshot in _db.AccessChangeEntitySnapshots.IgnoreQueryFilters().AsNoTracking()
                on item.Id equals snapshot.ExecutionQueueItemId
            where !item.IsDeleted
                  && !snapshot.IsDeleted
                  && item.EntityType == entityType
                  && item.EntityId == entityId
                  && item.EntitySequence.HasValue
            orderby item.EntitySequence descending, item.Id descending
            select new
            {
                item.Id,
                item.PublicId,
                item.JobType,
                item.Status,
                item.PayloadJson,
                snapshot.BeforeJson,
                snapshot.AfterJson
            }).FirstOrDefaultAsync(cancellationToken);
        if (previous is null)
        {
            return null;
        }
        if (!string.Equals(previous.JobType, currentJobType, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        // El guardado y la baja de estos catálogos tienen fotografías propias.
        // La continuidad compara el mismo comando; cada aplicador conserva
        // sus controles de versión, aprobación, definición y dependencias.
        if (entityType is nameof(Person) or nameof(Connector) or nameof(TechnicalConnection)
            or nameof(BusinessApplication) or nameof(TechnicalPlatform) or nameof(OrganizationUnit) or nameof(OrganizationUnitType)
            or nameof(BusinessProcess) or nameof(CostCenter) or nameof(SysUser) or nameof(SysGroup) or nameof(SysRole)
            or nameof(MatrixGroup) or nameof(MatrixTemplate) or nameof(SecurityMatrix) or nameof(SoDRule) or nameof(ScheduledJob) or nameof(ReportDefinition) or nameof(CertificationCampaign))
        {
            using var previousPayload = JsonDocument.Parse(previous.PayloadJson);
            var previousVariant = previousPayload.RootElement.TryGetProperty("operationVariant", out var unitVariant) ? unitVariant.GetString() : null;
            if (previousVariant != operationVariant) return null;
        }
        if (entityType == nameof(Account))
        {
            using var previousPayload = JsonDocument.Parse(previous.PayloadJson);
            var previousVariant = previousPayload.RootElement.TryGetProperty("operationVariant", out var variant)
                ? variant.GetString() : null;
            if (!string.Equals(previousVariant, operationVariant, StringComparison.Ordinal))
                return null;
        }

        var expectedJson = previous.Status == ExecutionQueueStatuses.Cancelled
            ? previous.BeforeJson
            : previous.AfterJson;
        try
        {
            using var expected = JsonDocument.Parse(string.IsNullOrWhiteSpace(expectedJson) ? "{}" : expectedJson);
            // Las tareas de Proceso registradas antes de separar Motivo del estado
            // conservan este metadato en la raíz. Sólo se excluye al comparar
            // contratos sucesivos; la fotografía histórica sigue intacta.
            var previousState = expected.RootElement;
            if (entityType == nameof(BusinessProcess) && operationVariant is null
                && TryGetProperty(previousState, "operationReason", out var legacyReason)
                && !TryGetProperty(current.RootElement, "operationReason", out _))
            {
                if (legacyReason.ValueKind is not (JsonValueKind.Null or JsonValueKind.String))
                    return $"El cambio gobernado previo {previous.PublicId} conserva una fotografía inválida y no permite registrar otra tarea para la misma entidad.";
                previousState = JsonSerializer.SerializeToElement(previousState.EnumerateObject()
                    .Where(property => !property.Name.Equals("operationReason", StringComparison.OrdinalIgnoreCase))
                    .ToDictionary(property => property.Name, property => property.Value));
            }
            return HaveCompatibleSnapshotContracts(current.RootElement, previousState, entityType, operationVariant)
                ? null
                : $"El contrato de la fotografía anterior no coincide con el cambio gobernado previo {previous.PublicId} para la misma entidad.";
        }
        catch (JsonException)
        {
            return $"El cambio gobernado previo {previous.PublicId} conserva una fotografía inválida y no permite registrar otra tarea para la misma entidad.";
        }
    }

    private static bool TryGetProperty(
        JsonElement element,
        string name,
        out JsonElement value
    )
    {
        value = default;
        if (element.ValueKind != JsonValueKind.Object)
        {
            return false;
        }
        foreach (var property in element.EnumerateObject())
        {
            if (!property.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }
            value = property.Value;
            return true;
        }
        return false;
    }

    private static string ReadString(
        JsonElement element,
        string name,
        string fallback
    )
    {
        if (!TryGetProperty(element, name, out var value) || value.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
        {
            return fallback;
        }
        return value.ValueKind == JsonValueKind.String ? value.GetString() ?? fallback : value.ToString();
    }

    private static long ReadLong(
        JsonElement element,
        string name,
        long fallback
    )
    {
        return ReadNullableLong(element, name, fallback) ?? fallback;
    }

    private static long? ReadNullableLong(
        JsonElement element,
        string name,
        long? fallback
    )
    {
        if (!TryGetProperty(element, name, out var value) || value.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
        {
            return fallback;
        }
        if (value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out var number))
        {
            return number;
        }
        return value.ValueKind == JsonValueKind.String && long.TryParse(value.GetString(), out number) ? number : fallback;
    }

    private static int ReadInt(
        JsonElement element,
        string name,
        int fallback
    )
    {
        if (!TryGetProperty(element, name, out var value))
        {
            return fallback;
        }
        if (value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number))
        {
            return number;
        }
        return value.ValueKind == JsonValueKind.String && int.TryParse(value.GetString(), out number) ? number : fallback;
    }

    private static bool ReadBoolean(
        JsonElement element,
        string name,
        bool fallback
    )
    {
        if (!TryGetProperty(element, name, out var value))
        {
            return fallback;
        }
        if (value.ValueKind == JsonValueKind.True)
        {
            return true;
        }
        if (value.ValueKind == JsonValueKind.False)
        {
            return false;
        }
        return value.ValueKind == JsonValueKind.String && bool.TryParse(value.GetString(), out var result) ? result : fallback;
    }

    private static bool IsActivePersonStatus(string? status) => PersonEmploymentStatuses.IsActive(status);

    private static DateTimeOffset? ReadNullableDateTimeOffset(
        JsonElement element,
        string name
    )
    {
        return TryGetProperty(element, name, out var value)
            && value.ValueKind == JsonValueKind.String
            && DateTimeOffset.TryParse(value.GetString(), out var parsed)
            ? parsed
            : null;
    }

    private async Task<IReadOnlyCollection<long>> ResolveSnapshotEntityIdsAsync<TEntity>(
        JsonElement element,
        CancellationToken cancellationToken,
        params string[] names
    )
        where TEntity : PublicEntity
    {
        var internalIds = ReadIds(element, names).ToHashSet();
        var publicIds = ReadPublicIds(element, names);
        if (publicIds.Count > 0)
        {
            var resolved = await All<TEntity>()
                .Where(x => publicIds.Contains(x.PublicId))
                .Select(x => x.Id)
                .ToArrayAsync(cancellationToken);
            internalIds.UnionWith(resolved);
        }
        return internalIds;
    }

    private static IReadOnlyCollection<Guid> ReadPublicIds(
        JsonElement element,
        params string[] names
    )
    {
        foreach (var name in names)
        {
            if (!TryGetProperty(element, name, out var values))
            {
                continue;
            }
            var result = new HashSet<Guid>();
            if (values.ValueKind == JsonValueKind.String)
            {
                foreach (var part in (values.GetString() ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                {
                    if (Guid.TryParse(part, out var id) && id != Guid.Empty)
                    {
                        result.Add(id);
                    }
                }
                return result;
            }
            if (values.ValueKind != JsonValueKind.Array)
            {
                continue;
            }
            foreach (var value in values.EnumerateArray())
            {
                if (value.ValueKind == JsonValueKind.String && Guid.TryParse(value.GetString(), out var direct) && direct != Guid.Empty)
                {
                    result.Add(direct);
                    continue;
                }
                if (value.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }
                if (TryGetProperty(value, "PublicId", out var publicId)
                    && publicId.ValueKind == JsonValueKind.String
                    && Guid.TryParse(publicId.GetString(), out var nestedPublicId)
                    && nestedPublicId != Guid.Empty)
                {
                    result.Add(nestedPublicId);
                    continue;
                }
                if (TryGetProperty(value, "Id", out var id)
                    && id.ValueKind == JsonValueKind.String
                    && Guid.TryParse(id.GetString(), out var nestedId)
                    && nestedId != Guid.Empty)
                {
                    result.Add(nestedId);
                }
            }
            return result;
        }
        return Array.Empty<Guid>();
    }

    private static IReadOnlyCollection<long> ReadIds(
        JsonElement element,
        params string[] names
    )
    {
        foreach (var name in names)
        {
            if (!TryGetProperty(element, name, out var values))
            {
                continue;
            }
            var result = new HashSet<long>();
            if (values.ValueKind == JsonValueKind.String)
            {
                foreach (var part in (values.GetString() ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                {
                    if (long.TryParse(part, out var id) && id > 0)
                    {
                        result.Add(id);
                    }
                }
                return result;
            }
            if (values.ValueKind != JsonValueKind.Array)
            {
                continue;
            }
            foreach (var value in values.EnumerateArray())
            {
                if (value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out var direct) && direct > 0) { result.Add(direct); continue; }
                if (value.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }
                var id = ReadNullableLong(value, "InternalId", null) ?? ReadNullableLong(value, "Id", null);
                if (id is > 0)
                {
                    result.Add(id.Value);
                }
            }
            return result;
        }
        return Array.Empty<long>();
    }

    private static void SoftDelete(
        BaseEntity entity
    )
    {
        entity.IsDeleted = true;
        entity.DeletedAt = DateTimeOffset.UtcNow;
        entity.UpdatedAt = DateTimeOffset.UtcNow;
    }

    private static void Restore(
        BaseEntity entity
    )
    {
        entity.IsDeleted = false;
        entity.DeletedAt = null;
        entity.DeletedBySysUserId = null;
        entity.UpdatedAt = DateTimeOffset.UtcNow;
    }

    private sealed record EntitySnapshot(
        string BeforeJson,
        string EntityType,
        long EntityId,
        DateTimeOffset? AppliedAt
    );

    private static JsonDocument ParsePayloadSafe(
        string payloadJson
    )
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(payloadJson))
            {
                return JsonDocument.Parse(payloadJson);
            }
        }
        catch { }
        return JsonDocument.Parse("{}");
    }

    private static IReadOnlyList<long> ReadChangeIds(
        JsonElement root,
        params string[] propertyNames
    )
    {
        if (root.ValueKind != JsonValueKind.Object)
        {
            return Array.Empty<long>();
        }
        foreach (var propertyName in propertyNames)
        {
            if (!root.TryGetProperty(propertyName, out var items) || items.ValueKind != JsonValueKind.Array)
            {
                continue;
            }
            var values = new List<long>();
            foreach (var item in items.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }
                if (TryGetLong(item, "id", out var id) || TryGetLong(item, "Id", out id))
                {
                    values.Add(id);
                }
            }
            return values.Where(x => x > 0).Distinct().ToArray();
        }
        return Array.Empty<long>();
    }

    private static bool TryGetLong(
        JsonElement item,
        string propertyName,
        out long value
    )
    {
        value = 0;
        if (!item.TryGetProperty(propertyName, out var raw))
        {
            return false;
        }
        if (raw.ValueKind == JsonValueKind.Number && raw.TryGetInt64(out value))
        {
            return true;
        }
        if (raw.ValueKind == JsonValueKind.String && long.TryParse(raw.GetString(), out value))
        {
            return true;
        }
        return false;
    }

    private async Task<ActionGovernanceSettingsDto> BuildActionGovernanceSettingsDtoAsync(
        CancellationToken cancellationToken
    )
    {
        var policies = await AvailableProductQueries.Policies(Current<ActionGovernancePolicy>())
            .OrderBy(x => x.EntityType)
            .ThenBy(x => x.OperationType)
            .ThenByDescending(x => x.Status == GovernancePolicyStatuses.Active)
            .ThenBy(x => x.Code)
            .ToListAsync(cancellationToken);
        var activePolicies = policies
            .Where(x => x.Status.Equals(GovernancePolicyStatuses.Active, StringComparison.OrdinalIgnoreCase))
            .SelectMany(policy => policy.Operations.Select(operation => (policy, operation.OperationType)))
            .ToDictionary(
                x => $"{x.policy.EntityType}|{x.OperationType}", x => x.policy,
                StringComparer.OrdinalIgnoreCase);
        var generalReasonMode = await OperationReasonPolicyResolver.ResolveGeneralAsync(_db, cancellationToken);
        var actionPolicies = ModelActionExecutionPolicies.Defaults
            .Where(definition => !UnavailableModelResources.Contains(definition.EntityType))
            .Select(definition =>
            {
                activePolicies.TryGetValue($"{definition.PolicyEntityType ?? definition.EntityType}|{definition.PolicyOperationType ?? definition.OperationType}", out var activePolicy);
                var configuredReasonMode = activePolicy?.OperationReasonMode ?? nameof(ActionOperationReasonMode.Inherit);
                if (!Enum.TryParse<ActionOperationReasonMode>(configuredReasonMode, out var reasonMode)
                    || !Enum.IsDefined(reasonMode) || reasonMode.ToString() != configuredReasonMode)
                    throw new InvalidOperationException("El modo de motivo de la política de cambio no es válido.");
                var requiredApprovalCount = activePolicy is null ? definition.RequiredApprovalCount
                    : ApprovalPolicyFlows.ForOperation(activePolicy.Flows, definition.PolicyOperationType ?? definition.OperationType).Count;
                var requiresApproval = requiredApprovalCount > 0;
                var reason = OperationReasonRules.Resolve(generalReasonMode, reasonMode, requiresApproval, false);
                return definition with
                {
                    Mode = requiresApproval ? ActionExecutionModes.Governed : definition.Mode,
                    RequiredApprovalCount = requiredApprovalCount,
                    Status = activePolicy?.Status ?? "Default",
                    PolicyId = activePolicy?.PublicId,
                    OperationReasonMode = reason.EffectiveMode.ToString(),
                    OperationReasonRequiredByApproval = reason.RequiredByApproval
                };
            })
            .ToArray();
        var current = await ResolveCurrentApproverAsync(cancellationToken);
        var settings = await ReadActionGovernanceSettingsAsync(cancellationToken);
        return new ActionGovernanceSettingsDto(
            settings.AllowRequesterSelfApproval,
            current.CanApprove,
            await CountEligibleApproversAsync(cancellationToken),
            actionPolicies,
            policies.Select(ToDto).ToArray(),
            new GovernanceCurrentSysUserDto(
                current.Username,
                current.DisplayName,
                current.Email,
                current.GroupNames,
                current.Roles)) { RowVersion = settings.RowVersion, GeneralOperationReasonMode = generalReasonMode.ToString() };
    }

    private async Task<ActionGovernancePolicyDto> ChangeActionGovernancePolicyStatusAsync(
        Guid policyId,
        string status,
        CancellationToken cancellationToken
    )
    {
        return await SataxisEfTransaction.ExecuteAsync(_db, async ct =>
        {
            var policy = await Current<ActionGovernancePolicy>()
                .FirstOrDefaultAsync(x => x.PublicId == policyId, ct)
                ?? throw new KeyNotFoundException("No se encontró la política de gobierno de la acción.");
            if (policy.Status.Equals(status, StringComparison.OrdinalIgnoreCase)) return ToDto(policy);
            var before = ToDto(policy);
            await ActionGovernancePolicyDefinitionRules.ValidatePersistenceAsync(_db, policy, ct, status);
            policy.Status = status;
            await _db.SaveChangesAsync(ct);
            var activate = status == GovernancePolicyStatuses.Active;
            var after = ToDto(policy);
            await PolicyAdministrationAudit().WriteAsync(activate ? "Activate" : "Deactivate", nameof(ActionGovernancePolicy), policy.PublicId,
                oldValues: before, newValues: after, cancellationToken: ct, module: "Gobierno de cambios", category: "Configuración",
                message: activate ? "Se activó la política de gobierno de cambios." : "Se desactivó la política de gobierno de cambios.");
            await CatalogModelNotice.PublishAppliedAsync(_db, policy,
                [activate ? ExecutionOperationTypes.Activate : ExecutionOperationTypes.Deactivate], ct, beforeValues: before, afterValues: after);
            return after;
        }, cancellationToken, IsolationLevel.Serializable);
    }

    private async Task<string> ResolveGovernedQueueBlockReasonAsync(
        CancellationToken cancellationToken
    )
    {
        if (_executionQueue is null)
        {
            return string.Empty;
        }
        var settings = await _executionQueue.GetSettingsAsync(cancellationToken);
        if (settings.Paused)
        {
            return "Procesamiento temporalmente bloqueado: las colas están pausadas.";
        }
        var queue = settings.Queues.FirstOrDefault(x =>
            x.QueueName.Equals(ExecutionQueueNames.IamAccess, StringComparison.OrdinalIgnoreCase));
        if (queue is null || !queue.Enabled)
        {
            return "Procesamiento temporalmente bloqueado: la cola de cambios está deshabilitada.";
        }

        var workerWindow = DateTimeOffset.UtcNow.AddSeconds(-Math.Max(60, settings.PollIntervalSeconds * 4));
        var workerOnline = await _db.WorkerNodes.AsNoTracking().IgnoreQueryFilters()
            .AnyAsync(x => !x.IsDeleted
                           && x.LastHeartbeatAt >= workerWindow
                           && x.Status != "Stopping"
                           && x.Status != "Stopped",
                cancellationToken);
        return workerOnline
            ? string.Empty
            : "Procesamiento temporalmente bloqueado: no hay un Worker activo.";
    }

    private static void ValidatePolicyRequest(SaveActionGovernancePolicyRequest request)
        => ActionGovernancePolicyDefinitionRules.Validate(request);

    private static void ApplyPolicyRequest(ActionGovernancePolicy policy, SaveActionGovernancePolicyRequest request, bool isNew)
        => ActionGovernancePolicyDefinitionRules.Apply(policy, request, isNew);

    private Task ValidatePolicyPersistenceAsync(ActionGovernancePolicy policy, CancellationToken ct)
        => ActionGovernancePolicyDefinitionRules.ValidatePersistenceAsync(_db, policy, ct);

    private async Task<int> CountEligibleApproversAsync(
        CancellationToken cancellationToken
    )
    {
        return (await LoadEligibleApproverUserIdsAsync(cancellationToken)).Count;
    }

    private async Task<HashSet<long>> LoadEligibleApproverUserIdsAsync(CancellationToken ct) =>
        (await Current<SysUser>().Where(user => user.IsActive).Select(user => user.Id).ToArrayAsync(ct)).ToHashSet();

    private async Task<bool> CanCurrentUserDecideTaskAsync(
        ExecutionQueueItem item,
        CurrentApprover current,
        CancellationToken cancellationToken
    )
    {
        if (!await new ApprovalWorkflowService(_db, _currentSysUser).CanDecideAsync("Model", item.PublicId, current.SysUserId ?? 0, cancellationToken)) return false;
        if (ModelChangeApprovalRequirements.Read(item.PayloadJson).Count > 0) return true;
        if (!current.SysUserId.HasValue || !item.CreatedBySysUserId.HasValue
            || current.SysUserId.Value != item.CreatedBySysUserId.Value)
        {
            return true;
        }
        return await ResolveRequesterSelfApprovalAsync(item.PayloadJson, cancellationToken);
    }

    private async Task<bool> ResolveRequesterSelfApprovalAsync(
        string payloadJson,
        CancellationToken cancellationToken
    )
    {
        using var payload = ParsePayloadSafe(payloadJson);
        if (TryGetProperty(payload.RootElement, "allowRequesterSelfApproval", out var frozen)
            && frozen.ValueKind is JsonValueKind.True or JsonValueKind.False)
        {
            return frozen.GetBoolean();
        }
        return await GetBoolParameterAsync(
            GovernanceParameterKeys.AllowRequesterSelfApproval,
            false,
            cancellationToken);
    }

    private static AccessChangeTaskDecisionCapabilityDto ResolveDecisionCapability(
        ExecutionQueueItem item,
        CurrentApprover? current,
        bool allowRequesterSelfApproval
    )
    {
        if (item.Status != ExecutionQueueStatuses.Paused || item.CancelRequested)
        {
            return new(false, false, "La tarea no está pendiente de aprobación.");
        }
        if (current is null || !current.CanApprove)
        {
            return new(false, false, "No tiene permiso para decidir aprobaciones.");
        }
        if (ModelChangeApprovalRequirements.Read(item.PayloadJson).Count == 0 && current.SysUserId.HasValue
            && item.CreatedBySysUserId.HasValue
            && current.SysUserId.Value == item.CreatedBySysUserId.Value)
        {
            using var payload = ParsePayloadSafe(item.PayloadJson);
            var requesterCanDecide = TryGetProperty(
                    payload.RootElement,
                    "allowRequesterSelfApproval",
                    out var frozen)
                && frozen.ValueKind is JsonValueKind.True or JsonValueKind.False
                    ? frozen.GetBoolean()
                    : allowRequesterSelfApproval;
            if (!requesterCanDecide)
            {
                return new(false, false, ApprovalWorkflowService.RequesterSelfApprovalBlockReason);
            }
        }
        return new(true, true, string.Empty);
    }

    private async Task<AccessChangeTaskDecisionCapabilityDto> ResolveActionCapabilityAsync(
        ExecutionQueueItem item,
        CurrentApprover? current,
        bool allowRequesterSelfApproval,
        CancellationToken cancellationToken,
        bool snapshotApplied,
        string? expirationExtensionBlock = null
    )
    {
        if (OperationalRecoveryMetadata.IsRecovered(item.ResultJson, item.PublicId))
        {
            const string retired = "La propuesta fue retirada para recuperar la operabilidad. Cree un cambio nuevo sobre el estado vigente.";
            return new(false, false, retired, false, retired, false, retired, false, retired, false, retired,
                false, retired, false, retired);
        }
        var executionValidation = await ResolveManualExecutionValidationAsync(item, cancellationToken);
        var decision = executionValidation.MissingApprovals
            ? ResolveDecisionCapability(item, current, allowRequesterSelfApproval)
            : new AccessChangeTaskDecisionCapabilityDto(
                false,
                false,
                "La tarea ya completó sus aprobaciones y está pendiente de ejecución.");
        var scheduleBlockReason = ResolveManualExecutionBlockReason(executionValidation);
        if (decision.CanApprove)
        {
            var approvalState = await new ApprovalWorkflowService(_db, _currentSysUser)
                .DecisionStateAsync("Model", item.PublicId, current?.SysUserId ?? 0, cancellationToken);
            if (!approvalState.CanDecide)
                decision = new(false, false, approvalState.BlockReason);
        }
        var applyBlockReason = scheduleBlockReason;
        if (string.IsNullOrWhiteSpace(applyBlockReason))
        {
            applyBlockReason = ResolveExpirationExecutionTimeBlockReason(item, DateTimeOffset.UtcNow);
        }
        var revertBlockReason = ResolveRevertBlockReason(item, snapshotApplied);
        var retryDispatchBlockReason = ResolveRetryDispatchBlockReason(
            item,
            executionValidation.RequiredApprovalCount);
        const string permissionBlock = "No tiene permiso para realizar esta acción sobre tareas de cambio.";
        var roles = current?.EffectiveRoles ?? [];
        if (!ChangeTaskAuthorization.CanOperate(roles, ChangeTaskAction.Dispatch))
            scheduleBlockReason = applyBlockReason = permissionBlock;
        if (!ChangeTaskAuthorization.CanOperate(roles, ChangeTaskAction.Withdraw))
            revertBlockReason = permissionBlock;
        if (!ChangeTaskAuthorization.CanOperate(roles, ChangeTaskAction.RetryDispatch))
            retryDispatchBlockReason = permissionBlock;
        else if (executionValidation.MissingApprovals && string.IsNullOrWhiteSpace(retryDispatchBlockReason))
            retryDispatchBlockReason = "La tarea todavía no completó todos sus flujos de aprobación.";
        if (item.CancelRequested)
            scheduleBlockReason = applyBlockReason = retryDispatchBlockReason = "La tarea tiene una cancelación solicitada.";
        var agileExpiration = new AgileExpirationService(_db);
        expirationExtensionBlock ??= (await agileExpiration
            .ExtensionBlockReasonsAsync([item], cancellationToken))[item.Id];
        if (_permissions is not null && string.IsNullOrWhiteSpace(expirationExtensionBlock))
        {
            var grants = await _permissions.ReadCurrentAsync(cancellationToken);
            var needed = await agileExpiration.ResolveExtensionPermissionsAsync(item, cancellationToken);
            if (!needed.All(grants.Contains)) expirationExtensionBlock = permissionBlock;
        }
        var extensionReasonMode = string.IsNullOrWhiteSpace(expirationExtensionBlock)
            ? await agileExpiration.ResolveExtensionReasonModeAsync(item, cancellationToken) : (OperationReasonMode?)null;
        var acknowledgeBlock = AgileExpirationService.AcknowledgementBlockReason(item);
        if (!NotificationAccessPolicy.HasTaskPermission(roles, ChangeTaskPermissions.AcknowledgeAgileExpiration))
            acknowledgeBlock = permissionBlock;
        return new(
            decision.CanApprove,
            decision.CanReject,
            decision.BlockReason,
            string.IsNullOrWhiteSpace(scheduleBlockReason),
            scheduleBlockReason,
            string.IsNullOrWhiteSpace(applyBlockReason),
            applyBlockReason,
            string.IsNullOrWhiteSpace(revertBlockReason),
            revertBlockReason,
            string.IsNullOrWhiteSpace(retryDispatchBlockReason),
            retryDispatchBlockReason,
            string.IsNullOrWhiteSpace(expirationExtensionBlock), expirationExtensionBlock,
            string.IsNullOrWhiteSpace(acknowledgeBlock), acknowledgeBlock, extensionReasonMode?.ToString());
    }

    private async Task<ManualExecutionValidation> ResolveManualExecutionValidationAsync(
        ExecutionQueueItem item,
        CancellationToken cancellationToken
    )
    {
        var requiredApprovalCount = await ResolveRequiredApprovalCountAsync(
            item.EntityType,
            item.EntityId,
            item.OperationType,
            item.PayloadJson,
            minimumApprovalCount: 0,
            cancellationToken);
        var requiresJustification = await TaskRequiresJustificationAsync(
            item.EntityType,
            item.EntityId,
            item.OperationType,
            item.PayloadJson,
            cancellationToken);
        var dispatch = WorkerDispatchMetadata.ReadFromResult(item.ResultJson);
        return new(
            item.Status,
            OperationalRecoveryMetadata.IsRecovered(item.ResultJson, item.PublicId)
                || item.CancelRequested || item.PauseRequested || item.LockedUntil.HasValue || !string.IsNullOrWhiteSpace(item.LockedByWorkerName)
                || item.Status is not ExecutionQueueStatuses.Paused
                and not ExecutionQueueStatuses.Scheduled,
            !IsTaskApproved(item, requiredApprovalCount) || !await ModelChangeApprovalGate.IsSatisfiedAsync(_db, item, cancellationToken),
            requiresJustification && !TaskHasJustification(item.PayloadJson),
            dispatch?.Mode.Equals(WorkerDispatchModes.AutomaticAfterApproval, StringComparison.OrdinalIgnoreCase) == true,
            requiredApprovalCount);
    }

    private static string ResolveManualExecutionBlockReason(
        ManualExecutionValidation validation
    )
    {
        if (validation.Status == ExecutionQueueStatuses.Completed)
        {
            return "La tarea ya fue completada.";
        }
        if (validation.Status == ExecutionQueueStatuses.Running)
        {
            return "La tarea ya está en ejecución.";
        }
        if (validation.Status == ExecutionQueueStatuses.Cancelled)
        {
            return "La tarea fue cancelada.";
        }
        if (validation.Status == ExecutionQueueStatuses.Rejected)
        {
            return "La tarea fue rechazada.";
        }
        if (validation.Status == ExecutionQueueStatuses.Queued)
        {
            return "La tarea ya se encuentra en cola.";
        }
        if (validation.Status == ExecutionQueueStatuses.Retry)
        {
            return "La tarea está en reintento y no admite ejecución manual.";
        }
        if (validation.Status == ExecutionQueueStatuses.Failed)
        {
            return "La tarea falló y no admite ejecución manual.";
        }
        if (validation.InvalidState)
        {
            return "La tarea no admite programación ni aplicación manual en su estado actual.";
        }
        if (validation.MissingApprovals)
        {
            return "La tarea todavía no completó todas sus aprobaciones.";
        }
        if (validation.MissingJustification)
        {
            return "La tarea no tiene la justificación requerida por la política efectiva.";
        }
        return validation.AutomaticDispatch
            ? "La tarea usa despacho automático después de la aprobación y no admite programación ni aplicación manual."
            : string.Empty;
    }

    private static string ResolveRevertBlockReason(
        ExecutionQueueItem item,
        bool snapshotApplied
    )
    {
        if (!GovernedExecutionQueueJobTypes.Contains(item.JobType))
            return "El trabajo no corresponde a una propuesta de cambio de modelo.";
        if (OperationalRecoveryMetadata.IsRecovered(item.ResultJson, item.PublicId))
            return "La propuesta ya fue retirada para recuperar la operabilidad.";
        if (AgileAssignmentRemovalReservation.IsRemoval(item) && AgileAssignmentRemovalReservation.HasStarted(item))
            return "El retiro Agile ya comenzó. Consulte el trabajo y sus resultados antes de continuar.";
        if (ReadPayloadJson(item.PayloadJson, "operationVariant") == ManualBusinessActionService.Variant && item.StartedAt.HasValue)
            return "La operación manual ya comenzó. Consulte o continúe sus trabajos; no puede revertirse restaurando atributos del recurso.";
        if (item.Status == ExecutionQueueStatuses.Running)
        {
            return "La tarea ya está en ejecución y no puede revertirse en este momento.";
        }
        if (item.Status == ExecutionQueueStatuses.Completed)
        {
            return "La tarea ya fue completada. Para revertir una ejecución completada debe generarse una tarea inversa con evidencia de plataforma.";
        }
        if (item.Status is ExecutionQueueStatuses.Cancelled or ExecutionQueueStatuses.Rejected)
        {
            return "La propuesta ya está cancelada o rechazada y no puede revertirse otra vez.";
        }
        if (snapshotApplied || item.StartedAt.HasValue || item.LockedUntil.HasValue || !string.IsNullOrWhiteSpace(item.LockedByWorkerName))
            return "La propuesta ya inició su aplicación y no puede retirarse como cambio pendiente.";
        return string.Empty;
    }

    private static string ResolveRetryDispatchBlockReason(
        ExecutionQueueItem item,
        int requiredApprovalCount
    )
    {
        if (!GovernedExecutionQueueJobTypes.Contains(item.JobType))
        {
            return "La tarea no pertenece a «Cambios y operaciones generales».";
        }
        if (item.Status != ExecutionQueueStatuses.Paused || item.CancelRequested || item.PauseRequested
            || item.Attempts > 0 || item.StartedAt.HasValue
            || item.LockedUntil.HasValue || !string.IsNullOrWhiteSpace(item.LockedByWorkerName))
            return "La tarea no está pendiente de despacho o tiene un control operativo o una reserva vigente. No puede reenviarse desde esta acción.";
        var currentDecision = WorkerDispatchMetadata.ReadFromResult(item.ResultJson);
        if (currentDecision?.Mode.Equals(WorkerDispatchModes.AutomaticAfterApproval, StringComparison.OrdinalIgnoreCase) != true
            || !currentDecision.Status.Equals(WorkerDispatchStatuses.DispatchFailed, StringComparison.OrdinalIgnoreCase))
        {
            return "La tarea no tiene un intento de despacho automático fallido que pueda reintentarse.";
        }
        return IsTaskApproved(item, requiredApprovalCount)
            ? string.Empty
            : "La tarea todavía no completó todas sus aprobaciones.";
    }

    private static ActionGovernancePolicyDto ToDto(
        ActionGovernancePolicy policy
    )
    {
        return new(
            policy.PublicId,
            policy.Code,
            policy.Name,
            policy.EntityType,
            policy.OperationType,
            policy.ExecutionMode,
            policy.RequiredApprovalCount,
            policy.Status,
            policy.CreatedAt,
            policy.UpdatedAt) { RowVersion = policy.RowVersion, ApprovalLevels = policy.ApprovalLevels.ToList(), Flows = policy.Flows.ToList(),
                OperationReasonMode = policy.OperationReasonMode, OperationTypes = policy.ReadOperationTypes() };
    }

    private async Task<CurrentApprover> ResolveCurrentApproverAsync(
        CancellationToken cancellationToken
    )
    {
        var username = _currentSysUser.Username;
        var publicId = _currentSysUser.SysUserPublicId;
        var user = await All<SysUser>()
            .Where(x => !x.IsDeleted && x.IsActive && (publicId.HasValue ? x.PublicId == publicId.Value : x.Username == username))
            .Select(x => new { x.Id, x.PublicId, x.Username, x.DisplayName, x.Email })
            .FirstOrDefaultAsync(cancellationToken);

        var groupRows = new List<GroupMembershipRow>();
        if (user is not null)
        {
            var rawGroups = await (from ug in All<SysUserGroup>()
                                   join g in All<SysGroup>() on ug.SysGroupId equals g.Id
                                   where !ug.IsDeleted && !g.IsDeleted && g.IsActive && ug.SysUserId == user.Id
                                   select new { g.Id, g.Name, g.Code })
                .ToListAsync(cancellationToken);
            groupRows = rawGroups.Select(x => new GroupMembershipRow(x.Id, x.Name, x.Code)).ToList();
        }

        var groupIds = groupRows.Select(x => x.Id).Distinct().ToArray();
        var effectiveRoles = user is null ? [] : await new NotificationAccessPolicy(_db, _currentSysUser).RolesAsync(user.Id, cancellationToken);
        var roles = effectiveRoles.Select(x => x.Code).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        return new CurrentApprover(
            user?.Id,
            user?.PublicId ?? publicId,
            user?.Username ?? username,
            string.IsNullOrWhiteSpace(user?.DisplayName) ? username : user!.DisplayName,
            user?.Email ?? string.Empty,
            roles,
            groupIds,
            groupRows.Select(x => string.IsNullOrWhiteSpace(x.Name) ? x.Code : x.Name).Where(x => !string.IsNullOrWhiteSpace(x)).Distinct().ToArray(),
            user is not null,
            effectiveRoles);
    }

    private async Task<string> GetStringParameterAsync(
        string key,
        string fallback,
        CancellationToken cancellationToken
    )
    {
        var value = await All<SystemParameter>()
            .Where(x => !x.IsDeleted && x.Key == key)
            .Select(x => x.Value)
            .FirstOrDefaultAsync(cancellationToken);
        return string.IsNullOrWhiteSpace(value) ? fallback : value.Trim();
    }

    private async Task<bool> GetBoolParameterAsync(
        string key,
        bool fallback,
        CancellationToken cancellationToken
    )
    {
        var raw = await GetStringParameterAsync(key, fallback ? "true" : "false", cancellationToken);
        if (string.IsNullOrWhiteSpace(raw))
        {
            return fallback;
        }
        return raw.Equals("true", StringComparison.OrdinalIgnoreCase) || raw == "1" || raw.Equals("si", StringComparison.OrdinalIgnoreCase) || raw.Equals("sí", StringComparison.OrdinalIgnoreCase);
    }

    private async Task UpsertSystemParameterAsync(
        string key,
        string value,
        string valueType,
        string group,
        string description,
        CancellationToken cancellationToken
    )
    {
        var row = await All<SystemParameter>()
            .FirstOrDefaultAsync(x => !x.IsDeleted && x.Key == key, cancellationToken);
        if (row is null)
        {
            _db.Add(new SystemParameter
            {
                Key = key,
                Value = value,
                ValueType = valueType,
                Group = group,
                Description = description,
                IsEditable = true,
                IsSensitive = false
            });
        }
        else
        {
            row.Value = value;
            row.ValueType = valueType;
            row.Group = group;
            row.Description = description;
            row.IsEditable = true;
            row.UpdatedAt = DateTimeOffset.UtcNow;
        }
        await _db.SaveChangesAsync(cancellationToken);
    }

    private static Dictionary<string, object?> ParseResultJson(
        string raw
    )
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(raw))
            {
                var values = JsonSerializer.Deserialize<Dictionary<string, object?>>(raw);
                if (values is not null)
                {
                    return values;
                }
            }
        }
        catch { }
        return new Dictionary<string, object?>();
    }

    private static IReadOnlyList<long> ParseLongList(
        string raw
    )
    {
        return string.IsNullOrWhiteSpace(raw)
            ? Array.Empty<long>()
            : raw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(x => long.TryParse(x, out var id) ? id : 0)
                .Where(x => x > 0)
                .Distinct()
                .ToArray();
    }

    private async Task UpsertEntitySnapshotAsync(
        long taskId,
        PrepareEntityAccessChangeTaskRequest request,
        CancellationToken cancellationToken
    )
    {
        var taskApproval = await All<ExecutionQueueItem>()
            .AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == taskId && !x.IsDeleted, cancellationToken);
        var requiredApprovalCount = taskApproval is null
            ? 0
            : await ResolveRequiredApprovalCountAsync(
                request.EntityType, request.EntityId, taskApproval.OperationType, taskApproval.PayloadJson, 0, cancellationToken);
        var approvalIsCurrent = taskApproval is not null
            && IsTaskApproved(taskApproval, requiredApprovalCount);
        var beforeJson = string.IsNullOrWhiteSpace(request.BeforeJson) ? "{}" : request.BeforeJson!;
        var afterJson = string.IsNullOrWhiteSpace(request.AfterJson) ? "{}" : request.AfterJson!;
        var baseHash = ExecutionQueueModelRegistration.ComputeCanonicalJsonHash(beforeJson);
        var effectiveHash = ExecutionQueueModelRegistration.ComputeCanonicalJsonHash(afterJson);
        var existing = await _db.AccessChangeEntitySnapshots
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(x => x.ExecutionQueueItemId == taskId, cancellationToken);
        if (existing is not null)
        {
            if (existing.IsDeleted)
            {
                throw new InvalidOperationException("La fotografía histórica eliminada no puede reutilizarse.");
            }
            if (!string.Equals(existing.BaseSnapshotHash, baseHash, StringComparison.Ordinal)
                || !string.Equals(existing.EffectiveSnapshotHash, effectiveHash, StringComparison.Ordinal))
            {
                throw new InvalidOperationException("La fotografía aprobable de una tarea existente no puede sobrescribirse.");
            }
            return;
        }

        _db.AccessChangeEntitySnapshots.Add(new AccessChangeEntitySnapshot
        {
            ExecutionQueueItemId = taskId,
            EntityType = request.EntityType,
            EntityId = request.EntityId,
            BeforeJson = beforeJson,
            AfterJson = afterJson,
            ReversalJson = beforeJson,
            BaseSnapshotHash = baseHash,
            EffectiveSnapshotHash = effectiveHash,
            Revision = 1,
            Status = requiredApprovalCount > 0 && !approvalIsCurrent
                ? AccessChangeSnapshotStatuses.PendingApproval
                : AccessChangeSnapshotStatuses.PendingExecution
        });
        await _db.SaveChangesAsync(cancellationToken);
    }

    private static void AddParameter(
        System.Data.Common.DbCommand command,
        string name,
        object value
    )
    {
        var parameter = command.CreateParameter();
        parameter.ParameterName = name;
        parameter.Value = value;
        command.Parameters.Add(parameter);
    }

    private async Task ProjectSecurityMatrixPublicationStateAsync(
        ExecutionQueueItem item,
        string status,
        long? approvedBySysUserId,
        CancellationToken cancellationToken
    )
    {
        if (!string.Equals(item.EntityType, ModelActionExecutionPolicies.SecurityMatrixEntityType, StringComparison.OrdinalIgnoreCase)
            || !string.Equals(item.OperationType, ExecutionOperationTypes.PublishVersion, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        var afterJson = ReadPayloadJson(item.PayloadJson, "afterJson");
        SecurityMatrixPublicationSnapshot? target;
        try
        {
            target = JsonSerializer.Deserialize<SecurityMatrixPublicationSnapshot>(
                afterJson,
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
        }
        catch (JsonException)
        {
            target = null;
        }
        if (target is null || item.EntityId is null)
        {
            throw new InvalidOperationException("La tarea de publicación no conserva la versión exacta aprobada.");
        }

        var matrix = await All<SecurityMatrix>()
            .FirstOrDefaultAsync(x => x.Id == item.EntityId.Value && !x.IsDeleted, cancellationToken);
        var version = await All<SecurityMatrixVersion>()
            .FirstOrDefaultAsync(x => x.PublicId == target.VersionId
                                      && x.SecurityMatrixId == item.EntityId.Value
                                      && !x.IsDeleted, cancellationToken);
        if (matrix is null || version is null || matrix.CurrentVersionId != version.Id)
        {
            throw new InvalidOperationException("La versión aprobada ya no coincide con la versión actual de la Matriz.");
        }

        version.Status = status;
        matrix.Status = status;
        if (string.Equals(status, SecurityMatrixVersionStatuses.Approved, StringComparison.OrdinalIgnoreCase))
        {
            version.ApprovedAt = DateTimeOffset.UtcNow;
            version.ApprovedBySysUserId = approvedBySysUserId;
        }
        else if (string.Equals(status, SecurityMatrixVersionStatuses.Rejected, StringComparison.OrdinalIgnoreCase))
        {
            version.ApprovedAt = null;
            version.ApprovedBySysUserId = null;
        }
    }

    private async Task ProjectAccessPolicyExceptionChangeStateAsync(
        ExecutionQueueItem item,
        string status,
        CancellationToken cancellationToken
    )
    {
        if (!string.Equals(item.EntityType, ModelActionExecutionPolicies.AccessPolicyExceptionEntityType, StringComparison.OrdinalIgnoreCase)
            || !string.Equals(item.OperationType, ExecutionOperationTypes.Grant, StringComparison.OrdinalIgnoreCase)
            || !item.EntityId.HasValue)
        {
            return;
        }

        var exception = await All<AccessPolicyException>()
            .FirstOrDefaultAsync(x => x.Id == item.EntityId.Value && !x.IsDeleted, cancellationToken);
        if (exception is null || exception.ApprovedBySysUserId.HasValue)
        {
            return;
        }
        exception.Status = status;
        exception.UpdatedAt = DateTimeOffset.UtcNow;
    }

    private async Task<AccessChangeTaskDto> ToDtoAsync(
        ExecutionQueueItem item,
        AccessChangeEntitySnapshot? snapshot = null,
        CancellationToken cancellationToken = default
    )
    {
        var queuePublicIds = await LoadQueuePublicIdsAsync(
            new[] { item },
            snapshot is null ? Array.Empty<AccessChangeEntitySnapshot>() : new[] { snapshot },
            cancellationToken);
        var waitingResourceReferences = await ExecutionQueueWaitingResourceReferenceResolver.ResolveAsync(
            _db,
            new[] { item },
            cancellationToken);
        CurrentApprover? currentApprover = null;
        var allowRequesterSelfApproval = false;
        if (item.Status == ExecutionQueueStatuses.Paused)
        {
            currentApprover = await ResolveCurrentApproverAsync(cancellationToken);
            allowRequesterSelfApproval = await GetBoolParameterAsync(
                GovernanceParameterKeys.AllowRequesterSelfApproval,
                false,
                cancellationToken);
        }
        var actionCapability = await ResolveActionCapabilityAsync(
            item,
            currentApprover,
            allowRequesterSelfApproval,
            cancellationToken,
            snapshot?.AppliedAt is not null);
        var dto = ToDto(
            item,
            snapshot,
            queuePublicIds,
            actionCapability,
            waitingResourceReferences.GetValueOrDefault(item.Id));
        var descendantsByRoot = await ExecutionQueueDescendantQuery.LoadAsync(
            _db,
            new[] { item.Id },
            cancellationToken);
        var childSummaries = await ExecutionQueueDescendantQuery.SummariesAsync(_db, descendantsByRoot, cancellationToken);
        return dto with
        {
            ApprovalRequirements = await ApprovalRequirementsDtoAsync(
                item,
                currentApprover?.SysUserId ?? 0,
                cancellationToken),
            ChildSummary = childSummaries.GetValueOrDefault(item.Id)
        };
    }

    private async Task<IReadOnlyDictionary<long, Guid>> LoadQueuePublicIdsAsync(
        IEnumerable<ExecutionQueueItem> items,
        IEnumerable<AccessChangeEntitySnapshot> snapshots,
        CancellationToken cancellationToken
    )
    {
        var ids = items
            .SelectMany(x => new[] { x.PredecessorExecutionQueueItemId, x.WaitingForExecutionQueueItemId })
            .Concat(snapshots.Select(x => x.RebasedFromExecutionQueueItemId))
            .Where(x => x.HasValue)
            .Select(x => x!.Value)
            .Distinct()
            .ToArray();
        if (ids.Length == 0)
        {
            return new Dictionary<long, Guid>();
        }
        return await All<ExecutionQueueItem>()
            .Where(x => ids.Contains(x.Id) && !x.IsDeleted)
            .ToDictionaryAsync(x => x.Id, x => x.PublicId, cancellationToken);
    }

    private static AccessChangeTaskDto ToDto(
        ExecutionQueueItem item,
        AccessChangeEntitySnapshot? snapshot = null,
        IReadOnlyDictionary<long, Guid>? queuePublicIds = null,
        AccessChangeTaskDecisionCapabilityDto? decisionCapability = null,
        ExecutionQueueResourceReferenceDto? waitingResourceReference = null
    )
    {
        var publicWaitingForResource = ExecutionQueueWaitingResourceReferenceResolver.PublicDescription(
            item.WaitingForResource,
            waitingResourceReference);
        var publicProgressMessage = ExecutionQueueWaitingResourceReferenceResolver.PublicProgressMessage(
            item.ProgressMessage,
            item.WaitingForResource,
            waitingResourceReference);
        return new(
            item.PublicId,
            item.JobType,
            item.OperationType,
            item.Status,
            item.EntityType,
            item.EntitySequence,
            PublicQueueId(item.PredecessorExecutionQueueItemId, queuePublicIds),
            PublicQueueId(item.WaitingForExecutionQueueItemId, queuePublicIds),
            publicWaitingForResource,
            item.WaitingReasonCode,
            publicProgressMessage,
            SanitizeJsonForPublicContract(item.PayloadJson),
            item.AvailableAt,
            item.CreatedAt,
            item.ProgressPercent,
            item.ProgressCurrent,
            item.ProgressTotal,
            item.ErrorMessage,
            item.CorrelationId,
            SanitizeJsonForPublicContract(item.ResultJson),
            snapshot is null
                ? null
                : new AccessChangeSnapshotDto(
                    snapshot.Status,
                    SanitizeJsonForPublicContract(snapshot.BeforeJson),
                    SanitizeJsonForPublicContract(snapshot.AfterJson),
                    SanitizeJsonForPublicContract(snapshot.ReversalJson),
                    snapshot.CreatedAt,
                    snapshot.AppliedAt,
                    snapshot.RevertedAt,
                    snapshot.BaseSnapshotHash,
                    snapshot.EffectiveSnapshotHash,
                    snapshot.Revision,
                    PublicQueueId(snapshot.RebasedFromExecutionQueueItemId, queuePublicIds)),
            ResolveModelWorkerDispatch(item),
            decisionCapability,
            waitingResourceReference)
        {
            InternalId = item.Id,
            GovernanceEntityType = string.IsNullOrWhiteSpace(ReadPayloadJson(item.PayloadJson, "governanceEntityType"))
                ? null : ReadPayloadJson(item.PayloadJson, "governanceEntityType"),
            BusinessOperationLabel = AccessTaskOperationLabels.ModelFromPayload(item.JobType, item.OperationType, item.EntityType, item.PayloadJson),
            StartedAt = item.StartedAt,
            FinishedAt = item.FinishedAt
        };
    }

    private static WorkerDispatchDecisionDto? ResolveModelWorkerDispatch(
        ExecutionQueueItem item
    )
    {
        var persisted = WorkerDispatchMetadata.ReadFromResult(item.ResultJson);
        if (persisted is not null)
        {
            return persisted;
        }

        var actionExecutionMode = ReadPayloadJson(item.PayloadJson, "actionExecutionMode");
        if (actionExecutionMode.Equals(ActionExecutionModes.Immediate, StringComparison.OrdinalIgnoreCase))
        {
            return new WorkerDispatchDecisionDto(
                WorkerDispatchGroups.AccessModelChange,
                WorkerDispatchModes.Immediate,
                WorkerDispatchStatuses.Queued,
                string.Empty,
                ResolveDispatchPolicy(item.PayloadJson),
                0,
                0,
                null,
                false);
        }
        if (!GovernedExecutionQueueJobTypes.Contains(item.JobType))
        {
            return null;
        }

        // Sin evidencia guardada no se adivina el modo de una tarea ya despachada o terminada.
        // El fallback conservador sólo corresponde a propuestas que siguen pausadas.
        if (item.Status != ExecutionQueueStatuses.Paused)
        {
            return null;
        }

        var result = ParseResultJson(item.ResultJson);
        var requiredApprovalCount = int.TryParse(ReadApprovalValue(result, "requiredApprovalCount"), out var required)
            ? Math.Max(0, required)
            : int.TryParse(ReadPayloadJson(item.PayloadJson, "requiredApprovalCount"), out var payloadRequired)
                ? Math.Max(0, payloadRequired)
                : 0;
        var approvalCount = int.TryParse(ReadApprovalValue(result, "approvalCount"), out var count)
            ? Math.Max(0, count)
            : 0;
        if (approvalCount < requiredApprovalCount)
        {
            return new WorkerDispatchDecisionDto(
                WorkerDispatchGroups.AccessModelChange,
                string.Empty,
                WorkerDispatchStatuses.PendingApproval,
                string.Empty,
                ResolveDispatchPolicy(item.PayloadJson),
                approvalCount,
                requiredApprovalCount,
                null,
                false);
        }
        return new WorkerDispatchDecisionDto(
            WorkerDispatchGroups.AccessModelChange,
            WorkerDispatchModes.Manual,
            WorkerDispatchStatuses.WaitingManual,
            "La tarea no tiene una decisión automática persistida y conserva el despacho manual.",
            ResolveDispatchPolicy(item.PayloadJson),
            approvalCount,
            requiredApprovalCount,
            null,
            false);
    }

    private static Guid? PublicQueueId(
        long? internalId,
        IReadOnlyDictionary<long, Guid>? publicIds
    )
    {
        return internalId.HasValue && publicIds is not null && publicIds.TryGetValue(internalId.Value, out var publicId)
            ? publicId
            : null;
    }

    private static string SanitizeJsonForPublicContract(
        string raw
    )
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return "{}";
        }
        try
        {
            var node = JsonNode.Parse(raw);
            SanitizeJsonNode(node);
            return node?.ToJsonString() ?? "{}";
        }
        catch (JsonException)
        {
            return "{}";
        }
    }

    private static void SanitizeJsonNode(
        JsonNode? node
    )
    {
        if (node is JsonObject jsonObject)
        {
            foreach (var propertyName in jsonObject.Select(x => x.Key).ToArray())
            {
                var value = jsonObject[propertyName];
                if (ExecutionQueuePublicSerialization.IsPrivateStateProperty(propertyName)
                    || propertyName.Equals("resourceKeys", StringComparison.OrdinalIgnoreCase)
                    || propertyName.Equals("reconciliationScopes", StringComparison.OrdinalIgnoreCase)
                    || (IsIdentifierProperty(propertyName) && !ContainsOnlyPublicIdentifiers(value)))
                {
                    jsonObject.Remove(propertyName);
                    continue;
                }
                if (value is JsonValue scalar && scalar.TryGetValue<string>(out var text)
                    && (text.TrimStart().StartsWith('{') || text.TrimStart().StartsWith('[')))
                {
                    jsonObject[propertyName] = SanitizeJsonForPublicContract(text);
                    continue;
                }
                SanitizeJsonNode(value);
            }
            return;
        }
        if (node is JsonArray jsonArray)
        {
            for (var index = 0; index < jsonArray.Count; index++)
            {
                var item = jsonArray[index];
                if (item is JsonValue scalar && scalar.TryGetValue<string>(out var text)
                    && (text.TrimStart().StartsWith('{') || text.TrimStart().StartsWith('[')))
                {
                    jsonArray[index] = SanitizeJsonForPublicContract(text);
                    continue;
                }
                SanitizeJsonNode(item);
            }
        }
    }

    private static bool IsIdentifierProperty(
        string propertyName
    )
    {
        if (propertyName.Equals("correlationId", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }
        if (propertyName.Contains("publicId", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }
        return propertyName.Equals("id", StringComparison.OrdinalIgnoreCase)
            || propertyName.Equals("numericId", StringComparison.OrdinalIgnoreCase)
            || propertyName.EndsWith("Id", StringComparison.OrdinalIgnoreCase)
            || propertyName.EndsWith("Ids", StringComparison.OrdinalIgnoreCase);
    }

    private static bool ContainsOnlyPublicIdentifiers(
        JsonNode? node
    )
    {
        if (node is null)
        {
            return true;
        }
        if (node is JsonValue value)
        {
            return value.TryGetValue<string>(out var raw)
                && (Guid.TryParse(raw, out _) || !long.TryParse(raw, out _));
        }
        if (node is JsonArray array)
        {
            return array.All(ContainsOnlyPublicIdentifiers);
        }
        return false;
    }

    private sealed record InternalAccessChangeItem(
        long Id,
        string Code,
        string Name,
        string Platform
    );
    private sealed record GroupMembershipRow(
        long Id,
        string Name,
        string Code
    );
    private sealed record ManualExecutionValidation(
        string Status,
        bool InvalidState,
        bool MissingApprovals,
        bool MissingJustification,
        bool AutomaticDispatch,
        int RequiredApprovalCount
    );
    private sealed record CurrentApprover(
        long? SysUserId,
        Guid? PublicId,
        string Username,
        string DisplayName,
        string Email,
        IReadOnlyList<string> Roles,
        IReadOnlyList<long> GroupIds,
        IReadOnlyList<string> GroupNames,
        bool CanApprove,
        IReadOnlyCollection<SysRole> EffectiveRoles
    )
    {
        public string DisplayNameOrUsername => string.IsNullOrWhiteSpace(DisplayName) ? Username : DisplayName;
    }
}
