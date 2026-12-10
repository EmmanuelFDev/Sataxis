namespace SATAxis.Application.Operations;

public sealed record AccessExclusionTarget(string Kind, Guid Id);
public sealed record AccessExclusionSelection(IReadOnlyList<AccessExclusionTarget> Targets, string Reason, string? Version = null);
public sealed record PersonAccessExclusionRequest(Guid? PersonId, string Origin, Guid? AssignmentId = null,
    Guid? OrganizationUnitPositionId = null, Guid? StructureId = null, Guid? AgileRoleId = null,
    DateTimeOffset? ValidFrom = null, DateTimeOffset? ValidTo = null, Guid? RuleId = null,
    AccessExclusionSelection? Selection = null);
public sealed record AccessExclusionOption(string Kind, Guid Id, string Name, string Code, string? Application,
    string[] Sources, bool Selected, bool Available, string[] OtherSources, string? BlockedBy = null);
public sealed record AccessExclusionPreview(string Version, IReadOnlyList<AccessExclusionOption> Options,
    int Grants, int Revokes, int Retained, DateTimeOffset EffectiveAt, bool Scheduled, string? Warning,
    IReadOnlyList<AccessExclusionChange> Changes, bool WithoutTechnicalAccess = false, bool Inactive = false);
public sealed record AccessExclusionChange(string Action, string Name, string Code, string? Application,
    string? Connector, string[] Accounts, string[] OtherSources);
public sealed record AccessExclusionRow(Guid Id, string Origin, Guid? AssignmentId, string Context, string Kind,
    Guid TargetId, string Name, string Code, string State, string Reason, string Author, DateTimeOffset CreatedAt,
    DateTimeOffset? StartsAt, bool Withdraws, string? Incident, string[] OtherSources);

public sealed record AccessExclusionEvent(DateTimeOffset At, string Author, string Reason, bool Scheduled,
    string[] Added, string[] Removed, int Revokes, int Grants, int Retained, Guid? TaskId, bool Cancelled);

public sealed record AccessExclusionFilter(string? Search = null, string? Origin = null, string? Kind = null,
    string? Context = null, string? State = null, int Page = 1, int PageSize = 8, bool Descending = false, bool IncludeOperations = false);
public sealed record AccessExclusionPage(IReadOnlyList<AccessExclusionRow> Items, int Page, int Total, int Count,
    int Incidents, string[] Origins, string[] Kinds, string[] Contexts, string[] States,
    IReadOnlyList<AccessExclusionSummary> Assignments)
{
    public IReadOnlyList<AccessExclusionOperation> ActiveOperations { get; init; } = [];
}
public sealed record AccessExclusionOperation(Guid AssignmentId, GovernedOperationSummaryDto Operation);
public sealed record AccessExclusionSummary(Guid AssignmentId, int Count, int Dormant, int Additions, int Withdrawals);
