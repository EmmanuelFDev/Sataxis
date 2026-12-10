using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Notifications;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Infrastructure.Operations;

internal static class ApprovalStepsQuery
{
    internal static async Task<IReadOnlyList<ApprovalStepDto>> ReadAsync(
        SataxisDbContext db, ApprovalWorkflow workflow, CancellationToken ct)
    {
        var decisions = await db.ApprovalWorkflowDecisions.AsNoTracking()
            .Where(x => x.ApprovalWorkflowId == workflow.Id).ToListAsync(ct);
        if (workflow.Resolution is { } resolution)
        {
            var approved = decisions.Where(x => x.Decision == "Approved").Select(x => x.ObligationId).OfType<Guid>().ToHashSet();
            var pending = resolution.Remaining(approved).Select(x => x.Id).ToHashSet();
            var historical = ReadFrozenAssignees(workflow).ToDictionary(x => x.Id);
            var assignedIds = resolution.Obligations.Select(x => x.UserId).OfType<Guid>().Where(id => !historical.ContainsKey(id));
            var assigned = (await ReportUserPresentation.ReadAsync(db, [], assignedIds, ct: ct)).ToDictionary(x => x.Id);
            return resolution.Obligations.Select(obligation =>
            {
                var decision = decisions.SingleOrDefault(x => x.ObligationId == obligation.Id);
                var actor = obligation.UserId is Guid id ? assigned.GetValueOrDefault(id) : null;
                var frozenActor = obligation.UserId is Guid frozenId ? historical.GetValueOrDefault(frozenId) : null;
                return new ApprovalStepDto(obligation.Level, obligation.Label, obligation.Responsibilities.Count > 0 ? "Responsible"
                    : obligation.GroupId.HasValue ? "Group" : "User", decision?.Decision ?? (!pending.Contains(obligation.Id) ? "NotRequired"
                    : !workflow.IsCurrent ? "Superseded"
                    : workflow.Status is "Cancelled" or "Rejected" ? "Cancelled" : obligation.Level == workflow.CurrentLevel ? "Pending" : "Waiting"),
                    decision?.Username, decision?.Comment, decision?.DecidedAt)
                {
                    ObligationId = obligation.Id, CycleId = workflow.ReportCycleId, RowVersion = Convert.ToBase64String(workflow.RowVersion),
                    ApproverUsername = frozenActor?.Username ?? actor?.Username, ApproverPersonName = frozenActor?.Name ?? actor?.PersonName, DecidedByPersonName = decision?.UserDisplayName
                };
            }).ToArray();
        }
        var frozenAssignees = ReadFrozenAssignees(workflow).ToDictionary(x => x.Id);
        var missingIds = workflow.Levels.Select(level => level.UserId).OfType<Guid>()
            .Where(id => !frozenAssignees.TryGetValue(id, out var frozen)
                || string.IsNullOrWhiteSpace(frozen.Name) || string.IsNullOrWhiteSpace(frozen.Username));
        var decisionsNeedingAccount = decisions.Where(x => string.IsNullOrWhiteSpace(x.UserDisplayName)
                || string.IsNullOrWhiteSpace(x.Username) || UsernameIsReference(x))
            .Select(x => (long?)x.SysUserId);
        var accounts = await ReportUserPresentation.ReadAsync(db, decisionsNeedingAccount, missingIds, ct: ct);
        var accountsByPublicId = accounts.ToDictionary(x => x.Id);
        var accountsByInternalId = accounts.ToDictionary(x => x.InternalId);

        return workflow.Levels.Select((level, index) =>
        {
            var decision = decisions.SingleOrDefault(x => x.Level == index + 1);
            var frozen = level.UserId is { } id ? frozenAssignees.GetValueOrDefault(id) : null;
            var assignedAccount = level.UserId is { } assignedId ? accountsByPublicId.GetValueOrDefault(assignedId) : null;
            var decidingAccount = decision is null ? null : accountsByInternalId.GetValueOrDefault(decision.SysUserId);
            var decidingUsername = decision is null ? null
                : string.IsNullOrWhiteSpace(decision.Username) || UsernameIsReference(decision)
                    ? decidingAccount?.Username ?? "Cuenta no disponible"
                    : decision.Username;
            return new ApprovalStepDto(index + 1, level.Label,
                level.UserId.HasValue ? "User" : level.GroupId.HasValue ? "Group" : "Unknown",
                decision?.Decision ?? (!workflow.IsCurrent ? "Superseded"
                    : workflow.Status is "Cancelled" or "Rejected" ? "Cancelled"
                    : workflow.Status == "Pending" && workflow.CurrentLevel == index + 1 ? "Pending" : "Waiting"),
                decidingUsername, decision?.Comment, decision?.DecidedAt)
            {
                ApproverUsername = string.IsNullOrWhiteSpace(frozen?.Username) ? assignedAccount?.Username : frozen.Username,
                ApproverPersonName = frozen?.Name ?? assignedAccount?.PersonName,
                ApproverAccountDisplayName = assignedAccount?.AccountDisplayName,
                DecidedByPersonName = decision is { UserPublicId: null } && string.IsNullOrWhiteSpace(decision.UserDisplayName)
                    ? decidingAccount?.PersonName : decision?.UserDisplayName,
                DecidedByAccountDisplayName = decidingAccount?.AccountDisplayName,
            };
        }).ToArray();
    }

    private static bool UsernameIsReference(ApprovalWorkflowDecision decision)
    {
        var value = decision.Username.Trim();
        return value == decision.SysUserId.ToString(CultureInfo.InvariantCulture)
            || Guid.TryParse(value, out var id) && decision.UserPublicId == id;
    }

    private static IReadOnlyList<ApprovalReportActor> ReadFrozenAssignees(ApprovalWorkflow workflow)
    {
        try
        {
            return ApprovalReportSnapshotFactory.Read(workflow) is { Version: 1 } snapshot ? snapshot.Assignees ?? [] : [];
        }
        catch (JsonException)
        {
            return [];
        }
    }
}
