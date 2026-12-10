using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using SATAxis.Domain.Entities;
using SATAxis.Application.Operations;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Infrastructure.Persistence;

internal static class ApprovalWorkflowPersistence
{
    internal static async Task PrepareAsync(SataxisDbContext db, CancellationToken ct)
    {
        foreach (var entry in db.ChangeTracker.Entries<ActionGovernancePolicy>().Where(Changed).ToArray())
        {
            var policy = entry.Entity;
            await ApprovalPolicyFlowValidation.NormalizeAsync(db, policy.Flows, policy.ReadOperationTypes(), policy.EntityType, policy.RequiredApprovalCount, ct,
                entry.State == EntityState.Added ? null : entry.Property(x => x.Flows).OriginalValue);
            if (entry.State != EntityState.Added)
                await ApprovalContinuityPersistence.ValidateModelPolicyEditAsync(db, entry, ct);
            policy.RequiredApprovalCount = policy.Flows.Select(flow => flow.Levels.Count).DefaultIfEmpty().Max();
            if (policy.ExecutionMode == "Immediate" && policy.RequiredApprovalCount > 0)
                throw new InvalidOperationException("Una política inmediata no puede requerir aprobación.");
        }
        foreach (var entry in db.ChangeTracker.Entries<AccessGovernancePolicy>().Where(Changed).ToArray())
        {
            var policy = entry.Entity;
            await ApprovalPolicyFlowValidation.NormalizeAsync(db, policy.Flows, ApprovalPolicyFlows.AccessOperations(policy.AppliesToGrant, policy.AppliesToRevoke), null, policy.RequiredApprovalCount, ct,
                entry.State == EntityState.Added ? null : entry.Property(x => x.Flows).OriginalValue);
            if (entry.State != EntityState.Added)
                await ApprovalContinuityPersistence.ValidateAccessPolicyEditAsync(db, entry, ct);
            policy.RequiredApprovalCount = policy.Flows.Select(flow => flow.Levels.Count).DefaultIfEmpty().Max();
        }

        foreach (var entry in db.ChangeTracker.Entries<ModelChangeRequest>().Where(Changed).ToArray())
        {
            var request = entry.Entity;
            if (request.IsDeleted || request.Status is ModelChangeRequestStatuses.Withdrawn or ModelChangeRequestStatuses.Rejected)
                await ClosePendingAsync(db, ModelChangeApprovalGate.RequestSource, request.PublicId, "Cancelled", ct);
            else if (request.Status == ModelChangeRequestStatuses.PendingApproval)
                await AddRequestWorkflowsAsync(db, request, ct);
        }

        foreach (var entry in db.ChangeTracker.Entries<ExecutionQueueItem>().Where(Changed).ToArray())
        {
            var item = entry.Entity;
            if (item.IsDeleted || item.Status is ExecutionQueueStatuses.Cancelled or ExecutionQueueStatuses.Rejected)
            {
                await ClosePendingAsync(db, "Model", item.PublicId, "Cancelled", ct);
                continue;
            }
            if (item.IsDeleted || item.Status != ExecutionQueueStatuses.Paused) continue;
            using var payload = JsonDocument.Parse(item.PayloadJson);
            var required = ReadInt(payload.RootElement, "requiredApprovalCount");
            if (required <= 0) continue;
            var requirements = ModelChangeApprovalRequirements.Read(payload.RootElement);
            if (requirements.Count > 0)
            {
                foreach (var requirement in requirements.Where(x => x.RequiredApprovalCount > 0))
                    await AddModelWorkflowAsync(db, item, requirement.FlowKey, requirement.ApprovalLevels.ToList(),
                        requirement.RequiredApprovalCount, requirement.AllowRequesterSelfApproval, ct, requirement);
            }
            else
            {
                var policy = await db.ActionGovernancePolicyOperations.AsNoTracking().IgnoreAutoIncludes()
                    .Where(x => x.ActiveEntityType == item.EntityType && x.OperationType == item.OperationType
                        && x.Policy.Status == GovernancePolicyStatuses.Active)
                    .Select(x => x.Policy).SingleOrDefaultAsync(ct);
                var levels = payload.RootElement.TryGetProperty("approvalLevels", out var frozenLevels)
                    ? JsonSerializer.Deserialize<List<ApprovalLevelDefinition>>(frozenLevels.GetRawText(), new JsonSerializerOptions(JsonSerializerDefaults.Web)) ?? []
                    : policy is null ? [] : ApprovalPolicyFlows.ForOperation(policy.Flows, item.OperationType).ToList();
                await AddModelWorkflowAsync(db, item, string.Empty, levels, required,
                    ReadBool(payload.RootElement, "allowRequesterSelfApproval"), ct);
            }
        }

        foreach (var entry in db.ChangeTracker.Entries<AccessRemediationTask>().Where(Changed).ToArray())
        {
            var task = entry.Entity;
            if (task.IsDeleted || task.Status == "Cancelled")
            {
                await ClosePendingAsync(db, "Access", task.PublicId, "Cancelled", ct);
                continue;
            }
            if (task.IsDeleted || task.RequiredApprovalCount <= 0 || task.Status is not ("Created" or "PendingApproval")) continue;
            var workflow = await CurrentAsync(db, "Access", task.PublicId, ct);
            if (workflow is not null && entry.State == EntityState.Modified
                && (entry.Property(x => x.ApprovalCount).OriginalValue > 0 && task.ApprovalCount == 0
                    || entry.Property(x => x.Status).OriginalValue == "Rejected"))
            {
                workflow.IsCurrent = false;
                workflow.Status = "Superseded";
                workflow.ResolvedAt = DateTimeOffset.UtcNow;
                workflow = null;
            }
            if (workflow is not null)
            {
                if (task.RequiredApprovalCount > 0 && string.IsNullOrWhiteSpace(task.Justification))
                    throw new InvalidOperationException("La aprobación no puede continuar sin el Motivo de la operación.");
                continue;
            }
            var policyIds = task.GovernancePolicyIds.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(value => Guid.TryParse(value, out var id) ? id : Guid.Empty).Where(value => value != Guid.Empty).ToArray();
            if (policyIds.Length != 1) throw new InvalidOperationException("La solicitud debe conservar una única política efectiva de aprobación.");
            var reasonContext = OperationReasonContextStorage.Read(task.OperationReasonContextJson);
            var levels = task.ApprovalLevelsForNewWorkflow?.ToList() ?? reasonContext?.DeferredApprovalLevels?.ToList();
            if (levels is null)
            {
                var access = await db.AccessGovernancePolicies.AsNoTracking().Where(x => policyIds.Contains(x.PublicId)).ToListAsync(ct);
                var model = access.Count == 0 ? await db.ActionGovernancePolicies.AsNoTracking().Where(x => policyIds.Contains(x.PublicId)).ToListAsync(ct) : [];
                if (access.Count + model.Count != 1) throw new InvalidOperationException("La solicitud no conserva una definición válida de sus aprobadores.");
                levels = access.Count == 1
                    ? ApprovalPolicyFlows.ForOperation(access[0].Flows, AccessApprovalPolicyState.From(task).Operation).ToList()
                    : model[0].ApprovalLevels.ToList();
            }
            await RequireCompleteDefinitionAsync(db, levels, levels.Count, ct);
            var requester = await AccessRemediationRequesterResolver.ForTaskAsync(db, task, ct);
            var resolution = reasonContext?.DeferredApprovalResolution;
            if (resolution is null && ContextualApproverResolver.RequiresResolution(levels))
                resolution = await new ContextualApproverResolver(db).ResolveAccessAsync(task, levels, requester, ct);
            if (resolution is null)
                await ApprovalWorkflowCapacity.RequireCompletableAsync(db, "Access", levels,
                    requester, task.AllowRequesterSelfApproval, new HashSet<long>(), ct);
            else
                task.RequiredApprovalCount = resolution.RequiredDecisions ?? levels.Count;
            task.RequiresJustification = true;
            if (reasonContext is null && task.ApprovalOriginExecutionQueueItemId is long originId)
            {
                reasonContext = await OperationReasonContextStorage.FromOriginAsync(db, originId, task.Justification, true, ct);
                if (reasonContext is not null) task.OperationReasonContextJson = OperationReasonContextStorage.Write(reasonContext);
            }
            else if (reasonContext is { Required: false })
            {
                reasonContext = reasonContext with { Required = true };
                task.OperationReasonContextJson = OperationReasonContextStorage.Write(reasonContext);
            }
            if (string.IsNullOrWhiteSpace(task.Justification))
            {
                var initiator = requester is long requesterId
                    ? await db.SysUsers.AsNoTracking().IgnoreQueryFilters().Where(user => user.Id == requesterId)
                        .Select(user => (Guid?)user.PublicId).SingleOrDefaultAsync(ct)
                    : null;
                task.OperationReasonContextJson = OperationReasonContextStorage.Write(
                    OperationReasonContextStorage.Waiting(levels, reasonContext, reasonContext?.OriginTaskId, initiator)
                    with { DeferredApprovalResolution = resolution });
                task.Status = AccessRemediationStatuses.Created;
                task.ApprovalLevelsForNewWorkflow = null;
                task.ApprovalOriginExecutionQueueItemId = null;
                continue;
            }
            var resourceType = task.TechnicalRoleId.HasValue ? nameof(TechnicalRole) : task.TechnicalPermissionId.HasValue ? nameof(TechnicalPermission) : nameof(AccessRemediationTask);
            var resourceInternalId = task.TechnicalRoleId ?? task.TechnicalPermissionId ?? (task.Id > 0 ? task.Id : (long?)null);
            var resource = await NotificationResourceState.FindAsync(db, resourceType, resourceInternalId, ct);
            var newWorkflow = new ApprovalWorkflow
            {
                SourceType = "Access", SourceId = task.PublicId,
                ResourceType = resourceType, ResourceInternalId = resourceInternalId, ResourceId = resource?.PublicId,
                Title = string.IsNullOrWhiteSpace(task.TaskNumber) ? "Solicitud de cambio de acceso" : $"Solicitud {task.TaskNumber}",
                RequesterSysUserId = requester, Levels = levels, Resolution = resolution,
                AllowRequesterSelfApproval = task.AllowRequesterSelfApproval
            };
            if (resolution?.BlockReason is not null)
            {
                task.Status = AccessRemediationStatuses.Created;
                task.ErrorMessage = resolution.BlockReason;
            }
            newWorkflow.ReportSnapshotJson = await ApprovalReportSnapshotFactory.ForAccessAsync(db, newWorkflow, task, policyIds[0], resource, ct);
            db.ApprovalWorkflows.Add(newWorkflow);
            task.ApprovalLevelsForNewWorkflow = null;
            task.ApprovalOriginExecutionQueueItemId = null;
        }

        foreach (var snapshot in db.ChangeTracker.Entries<AccessChangeEntitySnapshot>()
            .Where(x => x.State == EntityState.Added).Select(x => x.Entity).ToArray())
        {
            var item = db.ExecutionQueueItems.Local.FirstOrDefault(x => x.Id == snapshot.ExecutionQueueItemId)
                ?? await ExecutionQueueDependencyQuery.ReadCommitted(db).IgnoreQueryFilters().AsNoTracking()
                    .SingleOrDefaultAsync(x => x.Id == snapshot.ExecutionQueueItemId, ct);
            if (item is not null) await ApprovalReportSnapshotFactory.CompleteModelContextAsync(db, item, ct);
        }
    }

    private static async Task AddRequestWorkflowsAsync(SataxisDbContext db, ModelChangeRequest request, CancellationToken ct)
    {
        const string source = ModelChangeApprovalGate.RequestSource;
        var requirements = ModelChangeApprovalRequirements.Read(request.PayloadJson);
        using var payload = JsonDocument.Parse(request.PayloadJson);
        var required = payload.RootElement.GetProperty("requiredApprovalCount").GetInt32();
        if (required <= 0 || required != requirements.Sum(x => x.RequiredApprovalCount)
            || request.ApprovalStatus != ModelChangeApprovalStatuses.Pending)
            throw new InvalidOperationException("La solicitud no conserva todos sus requisitos de aprobación.");
        var hash = AccessChangeTaskApprovalState.ComputePayloadHash(request.PayloadJson);
        var resource = await NotificationResourceState.FindAsync(db, request.EntityType, request.EntityId, ct);
        var cycle = Guid.NewGuid();
        foreach (var requirement in requirements.Where(x => x.RequiredApprovalCount > 0))
        {
            var previous = await CurrentAsync(db, source, request.PublicId, ct, requirement.FlowKey);
            if (previous is not null)
            {
                if (previous.ProposalHash != hash)
                    throw new InvalidOperationException("La propuesta cambió durante el circuito de aprobación.");
                continue;
            }
            var levels = requirement.ApprovalLevels.ToList();
            await RequireCompleteDefinitionAsync(db, levels, requirement.RequiredApprovalCount, ct);
            var resolution = ContextualApproverResolver.RequiresResolution(levels)
                ? await new ContextualApproverResolver(db).ResolveRequestAsync(request, requirement with { ApprovalLevels = levels }, ct)
                : null;
            if (resolution is null)
                await ApprovalWorkflowCapacity.RequireCompletableAsync(db, source, levels,
                    request.RequestedBySysUserId, requirement.AllowRequesterSelfApproval, new HashSet<long>(), ct);
            var label = ModelBusinessActionCatalog.Find(requirement.EntityType ?? request.EntityType, requirement.OperationType)
                ?? throw new InvalidOperationException("La política de la solicitud no corresponde al catálogo vigente.");
            var title = $"{label.OperationLabel} · {payload.RootElement.GetProperty("action").GetString()}";
            var workflow = new ApprovalWorkflow
            {
                SourceType = source, SourceId = request.PublicId, OperationType = requirement.FlowKey,
                ProposalHash = hash, ReportCycleId = cycle, Title = title[..Math.Min(title.Length, 512)],
                ResourceType = request.EntityType, ResourceInternalId = request.EntityId, ResourceId = resource?.PublicId,
                RequesterSysUserId = request.RequestedBySysUserId, Levels = levels, Resolution = resolution,
                AllowRequesterSelfApproval = requirement.AllowRequesterSelfApproval
            };
            workflow.ReportSnapshotJson = await ApprovalReportSnapshotFactory.ForRequestAsync(db, workflow, request, requirement, resource, ct);
            db.ApprovalWorkflows.Add(workflow);
        }
    }

    private static async Task AddModelWorkflowAsync(SataxisDbContext db, ExecutionQueueItem item, string operationType,
        List<ApprovalLevelDefinition> levels, int required, bool allowSelfApproval, CancellationToken ct, ModelChangeApprovalRequirement? requirement = null)
    {
        if (await CurrentAsync(db, "Model", item.PublicId, ct, operationType) is not null) return;
        await RequireCompleteDefinitionAsync(db, levels, required, ct);
        ApprovalResolution? resolution = null;
        if (ContextualApproverResolver.RequiresResolution(levels))
        {
            var resolver = new ContextualApproverResolver(db);
            if (requirement is not null)
                resolution = await resolver.ResolveModelAsync(item, requirement with { ApprovalLevels = levels }, ct);
            else if (!ContextualApproverResolver.HasContextualLevels(levels))
                resolution = await resolver.ResolveFixedModelAsync(levels, item.RequestedBySysUserId ?? item.CreatedBySysUserId, allowSelfApproval, ct);
            else
                throw new InvalidOperationException("La propuesta no conserva la operación de la responsabilidad.");
        }
        if (resolution is null)
            await ApprovalWorkflowCapacity.RequireCompletableAsync(db, "Model", levels,
                item.RequestedBySysUserId ?? item.CreatedBySysUserId, allowSelfApproval, new HashSet<long>(), ct);
        var resourceType = item.EntityType.StartsWith("AgileExpiration:", StringComparison.Ordinal)
            ? item.EntityType.Split(':')[1] : item.EntityType;
        var resource = await NotificationResourceState.FindAsync(db, resourceType, item.EntityId, ct);
        using var payload = JsonDocument.Parse(item.PayloadJson);
        var policyEntityType = payload.RootElement.TryGetProperty("governanceEntityType", out var policyEntity)
            && policyEntity.ValueKind == JsonValueKind.String ? policyEntity.GetString() : null;
        var scoped = ModelChangeApprovalRequirements.Read(payload.RootElement).SingleOrDefault(x => x.FlowKey == operationType);
        var title = string.IsNullOrEmpty(operationType) ? item.ProgressMessage
            : $"{AccessTaskOperationLabels.Model(item.JobType, scoped?.OperationType ?? operationType, scoped?.EntityType ?? policyEntityType ?? item.EntityType, item.EntityType)} · {item.ProgressMessage}";
        var proposalHash = AccessChangeTaskApprovalState.ComputePayloadHash(item.PayloadJson);
        var cycle = db.ApprovalWorkflows.Local.FirstOrDefault(x => x.SourceType == "Model" && x.SourceId == item.PublicId
            && x.IsCurrent && !x.IsDeleted && x.ProposalHash == proposalHash)?.ReportCycleId
            // La sustitución puede estar pendiente de guardar. Una proyección
            // AsNoTracking volvería a leer IsCurrent=1 de la base y mezclar ciclos.
            ?? (await db.ApprovalWorkflows.Where(x => x.SourceType == "Model" && x.SourceId == item.PublicId
                && x.IsCurrent && x.ProposalHash == proposalHash).ToListAsync(ct))
                .FirstOrDefault(x => x.IsCurrent && !x.IsDeleted)?.ReportCycleId
            ?? Guid.NewGuid();
        var workflow = new ApprovalWorkflow
        {
            SourceType = "Model", SourceId = item.PublicId, OperationType = operationType,
            ProposalHash = proposalHash, ReportCycleId = cycle,
            Title = string.IsNullOrWhiteSpace(title) ? "Solicitud de cambio pendiente" : title[..Math.Min(title.Length, 512)],
            ResourceType = resourceType, ResourceInternalId = item.EntityId, ResourceId = resource?.PublicId,
            RequesterSysUserId = item.RequestedBySysUserId ?? item.CreatedBySysUserId,
            Levels = levels, Resolution = resolution, AllowRequesterSelfApproval = allowSelfApproval
        };
        var policyName = scoped?.PolicyName ?? (payload.RootElement.TryGetProperty("actionGovernancePolicyName", out var name)
            && name.ValueKind == JsonValueKind.String ? name.GetString() ?? string.Empty : string.Empty);
        workflow.ReportSnapshotJson = await ApprovalReportSnapshotFactory.ForModelAsync(db, workflow, item, policyName, resource, ct);
        db.ApprovalWorkflows.Add(workflow);
    }

    private static bool Changed<TEntity>(EntityEntry<TEntity> entry) where TEntity : class =>
        entry.State is EntityState.Added or EntityState.Modified;

    private static async Task<ApprovalWorkflow?> CurrentAsync(SataxisDbContext db, string type, Guid id, CancellationToken ct, string operationType = "")
    {
        var local = db.ApprovalWorkflows.Local.FirstOrDefault(x => x.SourceType == type && x.SourceId == id && x.IsCurrent && x.OperationType == operationType);
        if (local is not null) return local;
        var row = await db.ApprovalWorkflows.SingleOrDefaultAsync(x => x.SourceType == type && x.SourceId == id && x.IsCurrent && x.OperationType == operationType, ct);
        return row?.IsCurrent == true ? row : null;
    }

    internal static Task<ApprovalWorkflow?> ReadCurrentAccessAsync(SataxisDbContext db, AccessRemediationTask task, CancellationToken ct)
        => CurrentAsync(db, "Access", task.PublicId, ct);

    internal static async Task SupersedeAsync(SataxisDbContext db, string type, Guid id, CancellationToken ct)
    {
        foreach (var workflow in await db.ApprovalWorkflows.Where(x => x.SourceType == type && x.SourceId == id && x.IsCurrent).ToListAsync(ct))
        {
            workflow.IsCurrent = false;
            workflow.Status = "Superseded";
            workflow.ResolvedAt = DateTimeOffset.UtcNow;
        }
    }

    private static async Task ClosePendingAsync(SataxisDbContext db, string type, Guid id, string status, CancellationToken ct)
    {
        foreach (var workflow in await db.ApprovalWorkflows.Where(x => x.SourceType == type && x.SourceId == id && x.IsCurrent && x.Status == "Pending").ToListAsync(ct))
        {
            if (workflow.Status != "Pending") continue;
            workflow.Status = status;
            workflow.ResolvedAt = DateTimeOffset.UtcNow;
        }
    }

    private static async Task RequireCompleteDefinitionAsync(SataxisDbContext db, List<ApprovalLevelDefinition> levels, int required, CancellationToken ct)
    {
        await ApprovalWorkflowService.ValidateLevelsAsync(db, levels, required, ct);
        if (levels.Count != required)
            throw new InvalidOperationException("La política de aprobación cambió mientras se preparaba la solicitud. Vuelva a solicitar el cambio.");
    }

    private static int ReadInt(JsonElement payload, string name) =>
        payload.TryGetProperty(name, out var value) && value.TryGetInt32(out var number) ? number : 0;
    private static bool ReadBool(JsonElement payload, string name) =>
        payload.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.True;
}
