using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Infrastructure.Operations;

internal sealed record AccessApprovalPolicyState(string Status, string GovernancePolicyIds,
    int RequiredApprovalCount, bool RequiresJustification, bool RequiresEvidence, string Operation = "Grant",
    long? TechnicalRoleId = null, long? TechnicalPermissionId = null)
{
    internal static AccessApprovalPolicyState From(AccessRemediationTask task)
        => new(task.Status, task.GovernancePolicyIds, task.RequiredApprovalCount,
            task.RequiresJustification, task.RequiresEvidence, AccessRemediationTaskOperation(task), task.TechnicalRoleId, task.TechnicalPermissionId);

    private static string AccessRemediationTaskOperation(AccessRemediationTask task) =>
        SATAxis.Infrastructure.Services.AccessRemediationTaskService.NormalizeRemediationOperation(task.RemediationType, task.RecommendedAction);
}

internal static class AccessApprovalPolicyValidity
{
    internal const string ChangedMessage =
        "La política de acceso cambió. Las aprobaciones anteriores ya no corresponden; actualice la tarea.";

    internal static bool HasCompletedAuthorization(AccessApprovalPolicyState task, ApprovalWorkflow? workflow)
        => workflow?.Status == "Approved"
            && task.Status is AccessRemediationStatuses.Approved or AccessRemediationStatuses.PendingExecution
                or AccessRemediationStatuses.Executed or AccessRemediationStatuses.VerificationPending
                or AccessRemediationStatuses.Verified or AccessRemediationStatuses.Closed;

    internal static async Task<bool> HasContextualAuthorizationAsync(SataxisDbContext db, AccessRemediationTask task,
        ApprovalWorkflow? workflow, CancellationToken ct)
    {
        if (workflow?.Resolution is not { } resolution) return true;
        if (workflow.Status != "Approved" || resolution.BlockReason is not null || resolution.Obligations.Count == 0
            || resolution.RequiredDecisions != task.RequiredApprovalCount) return false;
        var votes = await db.ApprovalWorkflowDecisions.AsNoTracking()
            .Where(vote => vote.ApprovalWorkflowId == workflow.Id && vote.ObligationId != null && vote.Decision == "Approved")
            .Select(vote => new { vote.Level, vote.ObligationId }).ToArrayAsync(ct);
        return resolution.HasAllRequiredVotes(votes.Select(vote => (vote.Level, vote.ObligationId!.Value)));
    }

    internal static async Task<string?> CheckAsync(SataxisDbContext db, AccessApprovalPolicyState task,
        ApprovalWorkflow? workflow, CancellationToken ct)
    {
        if (HasCompletedAuthorization(task, workflow))
            return null;
        if (workflow?.Resolution?.BlockReason is { } issue) return issue;
        var ids = task.GovernancePolicyIds.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(value => Guid.TryParse(value, out var id) ? id : Guid.Empty)
            .Where(id => id != Guid.Empty).ToArray();
        if (ids.Length == 0) return null;
        var policies = await db.AccessGovernancePolicies.IgnoreQueryFilters().AsNoTracking()
            .Where(policy => ids.Contains(policy.PublicId)).ToArrayAsync(ct);
        // Otras tareas guardan el ID de una política de cambio de modelo.
        if (policies.Length == 0) return null;
        if (policies.Length != ids.Length || policies.Any(policy => policy.IsDeleted
                || policy.Status is not ("Active" or "Activo"))) return ChangedMessage;
        if (policies.Length != 1) return ChangedMessage;
        var current = policies[0];
        if (workflow?.Resolution is not null)
        {
            var governance = new AccessGovernancePolicyService(db);
            var effective = task.TechnicalRoleId is long roleId
                ? await governance.ResolveForTechnicalRoleAsync(roleId, task.Operation, ct)
                : task.TechnicalPermissionId is long permissionId
                    ? await governance.ResolveForTechnicalPermissionAsync(permissionId, task.Operation, ct) : null;
            if (effective is not null && !ids.ToHashSet().SetEquals(effective.PolicyIds))
                return ChangedMessage;
        }
        if (!ApprovalPolicyFlows.AccessOperations(current.AppliesToGrant, current.AppliesToRevoke).Contains(task.Operation))
            return ChangedMessage;
        var levels = ApprovalPolicyFlows.ForOperation(current.Flows, task.Operation);
        if (task.RequiredApprovalCount != (workflow?.Resolution?.RequiredDecisions ?? levels.Count)
            || task.RequiresJustification != (levels.Count > 0)
            || task.RequiresEvidence != current.RequiresEvidence) return ChangedMessage;
        if (levels.Count == 0) return null;
        if (workflow is null) return task.Status is AccessRemediationStatuses.Approved
            or AccessRemediationStatuses.PendingExecution ? ChangedMessage : null;
        return ApprovalPolicyFlowValidation.SameLevels(workflow.Levels.Skip(workflow.CurrentLevel - 1), levels.Skip(workflow.CurrentLevel - 1))
            ? null : ChangedMessage;
    }
}
