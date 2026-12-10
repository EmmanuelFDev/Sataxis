using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using System.Text.Json;
using SATAxis.Application.Agile;
using SATAxis.Application.Operations;
using SATAxis.Domain.Common;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Infrastructure.Persistence;

internal static class ApprovalContinuityPersistence
{
    internal sealed record AffectedApproval(Guid RequestId, string Title, string Source);

    internal static async Task<IReadOnlyList<AffectedApproval>> ReadUnavailableImpactAsync(SataxisDbContext db, long userId, CancellationToken ct)
    {
        var flows = await db.ApprovalWorkflows.AsNoTracking().Where(x => x.IsCurrent && x.Status == "Pending").ToListAsync(ct);
        var affected = new List<AffectedApproval>();
        foreach (var flow in flows)
        {
            var votes = await db.ApprovalWorkflowDecisions.AsNoTracking().Where(x => x.ApprovalWorkflowId == flow.Id && x.Decision == "Approved")
                .ToListAsync(ct);
            bool before;
            bool after;
            if (flow.Resolution is { } resolution)
            {
                var approved = votes.Select(x => x.ObligationId).OfType<Guid>().ToHashSet();
                var pending = resolution.Remaining(approved).ToArray();
                foreach (var vote in votes)
                    vote.ResolutionIsFixed = resolution.Obligations.FirstOrDefault(x => x.Id == vote.ObligationId)?.Responsibilities.Count is null or 0;
                before = await ContextualApproverResolver.CanCompleteAsync(db, flow.SourceType, pending, flow.RequesterSysUserId,
                    flow.AllowRequesterSelfApproval, resolution.AllowMultipleFunctions, votes, ct, resolution.AnyLevels);
                if (!before) continue;
                votes.Add(new ApprovalWorkflowDecision { SysUserId = userId, ResolutionIsFixed = true });
                after = await ContextualApproverResolver.CanCompleteAsync(db, flow.SourceType, pending, flow.RequesterSysUserId,
                    flow.AllowRequesterSelfApproval, resolution.AllowMultipleFunctions, votes, ct, resolution.AnyLevels);
            }
            else
            {
                var remaining = flow.Levels.Skip(flow.CurrentLevel - 1).ToArray();
                var used = votes.Select(x => x.SysUserId).ToHashSet();
                var candidates = await ApprovalWorkflowCapacity.ReadEligibleAsync(db, flow.SourceType, remaining, flow.RequesterSysUserId,
                    flow.AllowRequesterSelfApproval, used, ct);
                before = ApprovalWorkflowCapacity.CanAssignDistinct(candidates);
                after = ApprovalWorkflowCapacity.CanAssignDistinct(candidates.Select(group => group.Where(x => x != userId).ToArray()).ToArray());
            }
            if (before && !after) affected.Add(new(flow.SourceId, flow.Title, flow.SourceType));
        }
        return affected.DistinctBy(x => x.RequestId).ToArray();
    }
    internal static bool HasRelevantChanges(SataxisDbContext db) => db.ChangeTracker.Entries().Any(entry =>
        (entry.State is EntityState.Added or EntityState.Modified or EntityState.Deleted) && (entry.Entity switch
        {
            Person => entry.State != EntityState.Modified || Changed(entry, "EmploymentStatus", "IsDeleted", "CreationPending"),
            SysUser => entry.State != EntityState.Modified || Changed(entry, "IsActive", "IsDeleted", "PersonId"),
            SystemParameter parameter => parameter.Key.Equals(PersonFunctionPolicyParameters.AllowMultiple, StringComparison.OrdinalIgnoreCase),
            SysUserGroup or SysUserRole or SysGroupRole or SysGroup or SysRole or ActionGovernancePolicy or AccessGovernancePolicy => true,
            OrganizationUnit or Position or BusinessApplication or TechnicalPlatform or Connector or AgileTribe or AgileSquad or AgileChapter or AgileGuild =>
                entry.State != EntityState.Modified || entry.Properties.Any(p => p.IsModified
                    && (p.Metadata.Name.EndsWith("PersonId", StringComparison.Ordinal) || p.Metadata.Name is "IsDeleted"
                        or "Status" or "ParentOrganizationUnitId" or "TribeId" or "TechnicalPlatformId")),
            BusinessApplicationConnector or TechnicalConnection or PersonOrganizationalAssignment or OrganizationUnitPosition
                or OrganizationUnitPositionLaborRole or PersonAdditionalLaborRoleAssignment or TechnicalRole or TechnicalPermission
                or Account or AccessDeviation or CertificationCampaign or CertificationItem or SecurityMatrix or MatrixTemplate => true,
            _ => false
        }));

    private static bool Changed(EntityEntry entry, params string[] fields) =>
        entry.Properties.Any(property => property.IsModified && fields.Contains(property.Metadata.Name));

    internal sealed record PolicyStructureLock(string Operation, Guid RequestId, string Title);

    internal static async Task<IReadOnlyList<PolicyStructureLock>> ReadStructureLocksAsync(SataxisDbContext db, Guid policyId, bool access, CancellationToken ct)
    {
        var key = policyId.ToString();
        if (access)
        {
            var tasks = await db.AccessRemediationTasks.AsNoTracking().Where(task => task.RequiredApprovalCount > 0 && task.GovernancePolicyIds.Contains(key)
                && (task.Status == AccessRemediationStatuses.Created || task.Status == AccessRemediationStatuses.PendingApproval)).ToListAsync(ct);
            return tasks.Where(task => task.GovernancePolicyIds.Split(',').Contains(key, StringComparer.OrdinalIgnoreCase))
                .Select(task => new PolicyStructureLock(AccessApprovalPolicyState.From(task).Operation, task.PublicId, task.TaskNumber)).ToArray();
        }
        var pending = await (from flow in db.ApprovalWorkflows.AsNoTracking()
                             join task in db.ExecutionQueueItems.AsNoTracking() on flow.SourceId equals task.PublicId
                             where flow.SourceType == "Model" && flow.IsCurrent && flow.Status == "Pending"
                                   && task.Status == ExecutionQueueStatuses.Paused && task.PayloadJson.Contains(key)
                             select new { flow.OperationType, BusinessOperation = task.OperationType, task.PayloadJson, task.PublicId, flow.Title }).ToListAsync(ct);
        pending.AddRange(await (from flow in db.ApprovalWorkflows.AsNoTracking()
                             join task in db.ModelChangeRequests.AsNoTracking() on flow.SourceId equals task.PublicId
                             where flow.SourceType == ModelChangeApprovalGate.RequestSource && flow.IsCurrent && flow.Status == "Pending"
                                   && task.Status == ModelChangeRequestStatuses.PendingApproval && task.PayloadJson.Contains(key)
                             select new { flow.OperationType, BusinessOperation = task.OperationType, task.PayloadJson, task.PublicId, flow.Title }).ToListAsync(ct));
        var result = new List<PolicyStructureLock>();
        foreach (var item in pending)
        {
            var requirement = ModelChangeApprovalRequirements.Read(item.PayloadJson)
                .FirstOrDefault(value => value.FlowKey == item.OperationType && value.PolicyId == policyId);
            if (requirement is not null || item.OperationType == string.Empty && LegacyModelPolicy(item.PayloadJson) == policyId)
                result.Add(new(requirement?.OperationType ?? item.BusinessOperation, item.PublicId, item.Title));
        }
        return result;
    }

    internal static async Task RequirePolicyStructureAsync(SataxisDbContext db, Guid policyId, bool access, bool active,
        IReadOnlyList<ApprovalPolicyFlowDefinition> previous, IReadOnlyList<ApprovalPolicyFlowDefinition> proposed, CancellationToken ct)
    {
        foreach (var pending in await ReadStructureLocksAsync(db, policyId, access, ct))
            if (!active || !SameStructure(ApprovalPolicyFlows.ForOperation(previous, pending.Operation),
                    ApprovalPolicyFlows.ForOperation(proposed, pending.Operation))) throw StructureBlocked(pending.RequestId);
    }

    internal static async Task ValidateModelPolicyEditAsync(SataxisDbContext db, EntityEntry<ActionGovernancePolicy> entry, CancellationToken ct)
    {
        var policy = entry.Entity;
        if (ApprovalPolicyFlowValidation.SameDefinition(entry.OriginalValues.GetValue<List<ApprovalPolicyFlowDefinition>>(nameof(policy.Flows)), policy.Flows)
            && !Changed(entry, nameof(policy.Status), nameof(policy.IsDeleted), nameof(policy.ExecutionMode))) return;
        var pending = await (from flow in db.ApprovalWorkflows.AsNoTracking()
                             join task in db.ExecutionQueueItems.AsNoTracking() on flow.SourceId equals task.PublicId
                             where flow.SourceType == "Model" && flow.IsCurrent && flow.Status == "Pending"
                                   && task.Status == ExecutionQueueStatuses.Paused && task.PayloadJson.Contains(policy.PublicId.ToString())
                             select new { flow.OperationType, BusinessOperation = task.OperationType, flow.Levels, task.PayloadJson, task.PublicId }).ToListAsync(ct);
        pending.AddRange(await (from flow in db.ApprovalWorkflows.AsNoTracking()
                             join task in db.ModelChangeRequests.AsNoTracking() on flow.SourceId equals task.PublicId
                             where flow.SourceType == ModelChangeApprovalGate.RequestSource && flow.IsCurrent && flow.Status == "Pending"
                                   && task.Status == ModelChangeRequestStatuses.PendingApproval && task.PayloadJson.Contains(policy.PublicId.ToString())
                             select new { flow.OperationType, BusinessOperation = task.OperationType, flow.Levels, task.PayloadJson, task.PublicId }).ToListAsync(ct));
        foreach (var item in pending)
        {
            var requirement = ModelChangeApprovalRequirements.Read(item.PayloadJson)
                .FirstOrDefault(value => value.FlowKey == item.OperationType && value.PolicyId == policy.PublicId);
            if (requirement is null && (item.OperationType != string.Empty || LegacyModelPolicy(item.PayloadJson) != policy.PublicId)) continue;
            var proposed = policy.IsDeleted || policy.Status != GovernancePolicyStatuses.Active
                ? [] : ApprovalPolicyFlows.ForOperation(policy.Flows, requirement?.OperationType ?? item.BusinessOperation);
            if (!SameStructure(item.Levels, proposed)) throw StructureBlocked(item.PublicId);
        }
    }

    internal static async Task ValidateAccessPolicyEditAsync(SataxisDbContext db, EntityEntry<AccessGovernancePolicy> entry, CancellationToken ct)
    {
        var policy = entry.Entity;
        if (ApprovalPolicyFlowValidation.SameDefinition(entry.OriginalValues.GetValue<List<ApprovalPolicyFlowDefinition>>(nameof(policy.Flows)), policy.Flows)
            && !Changed(entry, nameof(policy.Status), nameof(policy.IsDeleted), nameof(policy.AppliesToGrant), nameof(policy.AppliesToRevoke))) return;
        var policyId = policy.PublicId.ToString();
        var pending = await db.AccessRemediationTasks.AsNoTracking().Where(x => x.RequiredApprovalCount > 0 && x.GovernancePolicyIds.Contains(policyId)
            && (x.Status == AccessRemediationStatuses.Created || x.Status == AccessRemediationStatuses.PendingApproval)).ToListAsync(ct);
        foreach (var task in pending.Where(task => task.GovernancePolicyIds.Split(',').Contains(policyId, StringComparer.OrdinalIgnoreCase)))
        {
            var workflow = await db.ApprovalWorkflows.AsNoTracking().SingleOrDefaultAsync(x => x.SourceType == "Access"
                && x.SourceId == task.PublicId && x.IsCurrent, ct);
            if (workflow?.Status == "Approved") continue;
            var operation = AccessApprovalPolicyState.From(task).Operation;
            var before = workflow?.Levels ?? OperationReasonContextStorage.Read(task.OperationReasonContextJson)?.DeferredApprovalLevels?.ToList()
                ?? ApprovalPolicyFlows.ForOperation(entry.OriginalValues.GetValue<List<ApprovalPolicyFlowDefinition>>(nameof(policy.Flows)), operation).ToList();
            var proposed = policy.IsDeleted || policy.Status is not ("Active" or "Activo")
                || !ApprovalPolicyFlows.AccessOperations(policy.AppliesToGrant, policy.AppliesToRevoke).Contains(operation)
                ? [] : ApprovalPolicyFlows.ForOperation(policy.Flows, operation);
            if (!SameStructure(before, proposed)) throw StructureBlocked(task.PublicId);
        }
    }

    private static GovernancePolicyChangeBlockedException StructureBlocked(Guid request) => new(
        $"No se puede cambiar la estructura ni la modalidad del flujo mientras la solicitud {request:D} tenga aprobaciones pendientes.");

    internal static async Task RefreshAsync(SataxisDbContext db, CancellationToken ct)
    {
        var workflows = await db.ApprovalWorkflows.Where(flow => flow.IsCurrent && flow.Status == "Pending").ToListAsync(ct);
        var resolver = new ContextualApproverResolver(db);
        foreach (var source in workflows.GroupBy(flow => (flow.SourceType, flow.SourceId)))
        {
            if (source.Key.SourceType is "Model" or ModelChangeApprovalGate.RequestSource)
            {
                var item = source.Key.SourceType == "Model"
                    ? await db.ExecutionQueueItems.AsNoTracking().FirstOrDefaultAsync(x => x.PublicId == source.Key.SourceId
                        && x.Status == ExecutionQueueStatuses.Paused, ct) : null;
                var request = source.Key.SourceType == ModelChangeApprovalGate.RequestSource
                    ? await db.ModelChangeRequests.AsNoTracking().FirstOrDefaultAsync(x => x.PublicId == source.Key.SourceId
                        && x.Status == ModelChangeRequestStatuses.PendingApproval, ct) : null;
                if (item is null && request is null) continue;
                var payload = request?.PayloadJson ?? item!.PayloadJson;
                var operation = request?.OperationType ?? item!.OperationType;
                var requirements = ModelChangeApprovalRequirements.Read(payload);
                foreach (var workflow in source)
                {
                    var requirement = requirements.FirstOrDefault(x => x.FlowKey == workflow.OperationType);
                    var levels = workflow.Levels;
                    if ((requirement?.PolicyId ?? (workflow.OperationType == string.Empty ? LegacyModelPolicy(payload) : null)) is Guid policyId)
                    {
                        var policy = await db.ActionGovernancePolicies.AsNoTracking()
                            .FirstOrDefaultAsync(x => x.PublicId == policyId && x.Status == GovernancePolicyStatuses.Active, ct);
                        if (policy is not null)
                            levels = ApprovalPolicyFlows.ForOperation(policy.Flows, requirement?.OperationType ?? operation).ToList();
                    }
                    var resolved = requirement is not null
                        ? request is not null
                            ? await resolver.ResolveRequestAsync(request, requirement with { ApprovalLevels = levels }, ct)
                            : await resolver.ResolveModelAsync(item!, requirement with { ApprovalLevels = levels }, ct)
                        : ContextualApproverResolver.HasContextualLevels(levels) && workflow.Resolution is { } stored ? stored
                        : await resolver.ResolveFixedModelAsync(levels, workflow.RequesterSysUserId, workflow.AllowRequesterSelfApproval, ct);
                    await RefreshWorkflowAsync(db, workflow, levels, resolved, ct);
                }
            }
            if (source.Key.SourceType == "Access")
            {
                var task = await db.AccessRemediationTasks.FirstOrDefaultAsync(x => x.PublicId == source.Key.SourceId, ct);
                if (task is null || task.Status is not (AccessRemediationStatuses.Created or AccessRemediationStatuses.PendingApproval)) continue;
                var workflow = source.Single();
                var levels = await ReadAccessLevelsAsync(db, task, ct) ?? workflow.Levels;
                var resolved = await resolver.ResolveAccessAsync(task, levels, workflow.RequesterSysUserId, ct);
                await RefreshWorkflowAsync(db, workflow, levels, resolved, ct);
                if (workflow.Resolution?.RequiredDecisions is int required && task.RequiredApprovalCount != required)
                    task.RequiredApprovalCount = required;
            }
        }

        var deferred = await AccessRemediationDependencyQuery.ReadCommitted(db)
            .Where(AccessRemediationReasonPending.Candidates).ToListAsync(ct);
        foreach (var task in deferred)
        {
            var context = OperationReasonContextStorage.Read(task.OperationReasonContextJson);
            if (context?.DeferredApprovalLevels is not { Count: > 0 } previous
                || context.DeferredApprovalResolution?.Diagnostic?.Code == "OperationChanged") continue;
            var levels = await ReadAccessLevelsAsync(db, task, ct) ?? previous.ToList();
            if (!SameStructure(previous, levels)) continue;
            var requester = await AccessRemediationRequesterResolver.ForTaskAsync(db, task, ct);
            var resolved = await resolver.ResolveAccessAsync(task, levels, requester, ct);
            resolved = PreserveIds(context.DeferredApprovalResolution, resolved, previous, levels, []);
            var updated = OperationReasonContextStorage.Write(context with { DeferredApprovalLevels = levels, DeferredApprovalResolution = resolved });
            if (updated != task.OperationReasonContextJson) task.OperationReasonContextJson = updated;
        }
    }

    private static Guid? LegacyModelPolicy(string payload)
    {
        using var json = JsonDocument.Parse(payload);
        return json.RootElement.TryGetProperty("actionGovernancePolicyId", out var id) && id.ValueKind == JsonValueKind.String
            && id.TryGetGuid(out var policy) ? policy : null;
    }

    private static async Task<List<ApprovalLevelDefinition>?> ReadAccessLevelsAsync(SataxisDbContext db, AccessRemediationTask task, CancellationToken ct)
    {
        if (!Guid.TryParse(task.GovernancePolicyIds, out var policyId)) return null;
        var policy = await db.AccessGovernancePolicies.AsNoTracking().FirstOrDefaultAsync(
            x => x.PublicId == policyId && (x.Status == "Active" || x.Status == "Activo"), ct);
        return policy is null ? null : ApprovalPolicyFlows.ForOperation(policy.Flows, AccessApprovalPolicyState.From(task).Operation).ToList();
    }

    private static async Task RefreshWorkflowAsync(SataxisDbContext db, ApprovalWorkflow workflow,
        List<ApprovalLevelDefinition> levels, ApprovalResolution resolved, CancellationToken ct)
    {
        if (!SameStructure(workflow.Levels, levels) || workflow.Resolution?.Diagnostic?.Code == "OperationChanged") return;
        var votes = await db.ApprovalWorkflowDecisions.Where(x => x.ApprovalWorkflowId == workflow.Id)
            .ToArrayAsync(ct);
        // Los flujos anteriores con votos por nivel conservan su representación y su evidencia.
        if (workflow.Resolution is null && !ContextualApproverResolver.RequiresResolution(levels))
        {
            if (!ApprovalPolicyFlowValidation.SameLevels(workflow.Levels, levels))
            {
                var effective = workflow.Levels.Take(workflow.CurrentLevel - 1).Concat(levels.Skip(workflow.CurrentLevel - 1)).ToList();
                if (ApprovalPolicyFlowValidation.SameLevels(workflow.Levels, effective)) return;
                WriteAssignmentAudit(db, workflow, workflow.Levels, effective);
                workflow.Levels = effective;
                workflow.UpdatedAt = DateTimeOffset.UtcNow;
            }
            return;
        }
        var previous = workflow.Resolution;
        if (previous is null && votes.Length > 0)
        {
            var earlier = new List<ApprovalObligation>();
            foreach (var vote in votes.Where(x => x.Decision == "Approved" && x.ObligationId == null))
            {
                var level = workflow.Levels[vote.Level - 1];
                var obligation = new ApprovalObligation(Guid.NewGuid(), vote.Level, level.UserId, level.GroupId, null, level.Label, []) { Designation = 0 };
                vote.ObligationId = obligation.Id;
                earlier.Add(obligation);
            }
            previous = new(false, earlier);
        }
        resolved = PreserveIds(previous, resolved, workflow.Levels, levels, votes);
        resolved = await ContextualApproverResolver.WithCurrentLevelDiagnosticAsync(db, workflow.SourceType, resolved,
            workflow.CurrentLevel, workflow.RequesterSysUserId, workflow.AllowRequesterSelfApproval, votes, ct);
        var json = System.Text.Json.JsonSerializer.Serialize(resolved);
        if (workflow.ResolutionJson == json && ApprovalPolicyFlowValidation.SameLevels(workflow.Levels, levels)) return;
        if (!ApprovalPolicyFlowValidation.SameLevels(workflow.Levels, levels)
            || previous is not null && !previous.Obligations.Select(AssignedActor).ToHashSet().SetEquals(resolved.Obligations.Select(AssignedActor)))
            WriteAssignmentAudit(db, workflow, new { workflow.Levels, Obligations = previous?.Obligations }, new { Levels = levels, resolved.Obligations });
        workflow.Levels = levels;
        workflow.ResolutionJson = json;
        workflow.UpdatedAt = DateTimeOffset.UtcNow;
    }

    private static (Guid Id, Guid? User, Guid? Group, Guid? Person) AssignedActor(ApprovalObligation value) =>
        (value.Id, value.UserId, value.GroupId, value.PersonId);

    private static void WriteAssignmentAudit(SataxisDbContext db, ApprovalWorkflow workflow, object before, object after)
    {
        var actor = db.CurrentAuditActor;
        db.AuditLogs.Add(new AuditLog
        {
            Timestamp = DateTimeOffset.UtcNow,
            SysUserPublicId = actor?.SysUserPublicId,
            Username = actor?.Username ?? string.Empty,
            CorrelationId = actor?.CorrelationId ?? string.Empty,
            TargetEntityType = nameof(ApprovalWorkflow),
            TargetEntityPublicId = workflow.PublicId,
            Action = "UpdateApprovalAssignment",
            OldValuesJson = JsonSerializer.Serialize(before),
            NewValuesJson = JsonSerializer.Serialize(new { workflow.SourceId, workflow.SourceType, workflow.OperationType, Assignment = after })
        });
    }

    internal static ApprovalResolution PreserveIds(ApprovalResolution? previous, ApprovalResolution next,
        IReadOnlyList<ApprovalLevelDefinition> previousLevels, IReadOnlyList<ApprovalLevelDefinition> nextLevels,
        IReadOnlyCollection<ApprovalWorkflowDecision> votes)
    {
        if (previous is null) return next;
        var voted = votes.Where(x => x.Decision == "Approved").Select(x => x.ObligationId).OfType<Guid>().ToHashSet();
        var approved = previous.Obligations.Where(x => voted.Contains(x.Id)).ToArray();
        var designationMaps = previousLevels.Zip(nextLevels, CorrespondingDesignations).ToArray();
        var output = approved.Select(old => old with
        {
            Designation = old.Designation is int index ? Array.IndexOf(designationMaps[old.Level - 1], index) : null
        }).ToList();
        var used = voted.ToHashSet();
        foreach (var candidate in next.Obligations)
        {
            if (approved.Any(old => old.Level == candidate.Level &&
                (candidate.Responsibilities.Count > 0 && candidate.Responsibilities.All(old.Responsibilities.Contains)
                    || candidate.Responsibilities.Count == 0 && IsSameDesignation(old, candidate, previousLevels, designationMaps)
                    || old.Responsibilities.Count == 0 && IsSameDesignation(old, candidate, previousLevels, designationMaps)))) continue;
            var uncovered = candidate.Responsibilities.Where(key => !approved.Any(old => old.Level == candidate.Level
                && old.Responsibilities.Contains(key))).ToArray();
            var match = previous.Obligations.FirstOrDefault(old => !used.Contains(old.Id) && old.Level == candidate.Level
                && (candidate.Responsibilities.Count > 0 && old.Responsibilities.ToHashSet().SetEquals(uncovered)
                    || candidate.Responsibilities.Count == 0 && IsSameDesignation(old, candidate, previousLevels, designationMaps)));
            if (match is not null) used.Add(match.Id);
            output.Add(candidate with { Id = match?.Id ?? candidate.Id, Responsibilities = uncovered });
        }
        return next with { Obligations = output.OrderBy(x => x.Level).ThenBy(x => x.Designation).ToArray() };
    }

    private static bool IsSameDesignation(ApprovalObligation old, ApprovalObligation next,
        IReadOnlyList<ApprovalLevelDefinition> previousLevels, int[][] designationMaps)
    {
        if (next.Designation is not int newIndex || newIndex >= designationMaps[old.Level - 1].Length) return false;
        var oldIndex = designationMaps[old.Level - 1][newIndex];
        // Una alternativa agregada no reemplaza ninguna designación anterior.
        // Tampoco puede heredar el voto o el ID de un requisito legado sin índice.
        if (oldIndex < 0) return false;
        if (old.Designation.HasValue) return old.Designation == oldIndex;
        var definitions = previousLevels[old.Level - 1].ReadApprovers().ToArray();
        if (definitions.Length == 1) return true;
        return oldIndex >= 0 && oldIndex < definitions.Length
            && (old.UserId.HasValue && definitions[oldIndex].UserId == old.UserId || old.GroupId.HasValue && definitions[oldIndex].GroupId == old.GroupId);
    }

    private static int[] CorrespondingDesignations(ApprovalLevelDefinition before, ApprovalLevelDefinition after)
    {
        var old = before.ReadApprovers().Select(ApprovalPolicyFlowValidation.AssigneeKey).ToList();
        var map = after.ReadApprovers().Select(value => old.IndexOf(ApprovalPolicyFlowValidation.AssigneeKey(value))).ToArray();
        var unassigned = new Queue<int>(Enumerable.Range(0, old.Count).Except(map));
        for (var index = 0; index < map.Length; index++)
            if (map[index] < 0 && unassigned.TryDequeue(out var replacement)) map[index] = replacement;
        return map;
    }

    internal static bool SameStructure(IReadOnlyList<ApprovalLevelDefinition> old, IReadOnlyList<ApprovalLevelDefinition> proposed) =>
        old.Count == proposed.Count && old.Zip(proposed).All(pair =>
            (!pair.First.LevelId.HasValue || !pair.Second.LevelId.HasValue || pair.First.LevelId == pair.Second.LevelId)
            &&
            (pair.First.DecisionMode ?? ApprovalDecisionModes.All) == (pair.Second.DecisionMode ?? ApprovalDecisionModes.All)
            && (pair.First.DecisionMode == ApprovalDecisionModes.Any
                ? pair.Second.ReadApprovers().Any()
                : pair.First.ReadApprovers().Count() == pair.Second.ReadApprovers().Count()))
        && !old.Select((level, index) => (level, index)).Any(pair =>
            !ApprovalPolicyFlowValidation.SameLevels([pair.level], [proposed[pair.index]])
            && proposed.Where((_, index) => index != pair.index).Any(other => ApprovalPolicyFlowValidation.SameLevels([pair.level], [other])));
}
