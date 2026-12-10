using System.Text.Json.Serialization;

namespace SATAxis.Domain.Entities;

public sealed record ApprovalObligation(Guid Id, int Level, Guid? UserId, Guid? GroupId,
    Guid? PersonId, string Label, IReadOnlyList<string> Responsibilities)
{
    public int? Designation { get; init; }
    public string? UnavailableReason { get; init; }
    public ApprovalResolutionDiagnostic? Diagnostic { get; init; }
}

public sealed record ApprovalResolutionDiagnostic(string Code, int? Level = null, string? SourceId = null,
    IReadOnlyList<string>? Resources = null);

public sealed record ApprovalResolution(bool AllowMultipleFunctions, IReadOnlyList<ApprovalObligation> Obligations,
    string? BlockReason = null)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int[]? AnyLevels { get; init; }

    public int? RequiredDecisions => BlockReason is null ? DecisionCount : null;

    private int DecisionCount => Obligations.GroupBy(obligation => obligation.Level)
        .Sum(level => RequiresAny(level.Key) ? 1 : level.Count());

    public bool RequiresAny(int level) => AnyLevels?.Contains(level) == true;

    public IEnumerable<ApprovalObligation> Remaining(IReadOnlySet<Guid> approved)
    {
        var completedLevels = Obligations.Where(x => RequiresAny(x.Level) && approved.Contains(x.Id))
            .Select(x => x.Level).ToHashSet();
        return Obligations.Where(x => !completedLevels.Contains(x.Level) && !approved.Contains(x.Id));
    }

    public bool HasAllRequiredVotes(IEnumerable<(int Level, Guid Id)> votes)
    {
        var approved = votes.ToHashSet();
        return Obligations.Count > 0 && approved.Count == DecisionCount
            && approved.IsSubsetOf(Obligations.Select(x => (x.Level, x.Id)))
            && !Remaining(approved.Select(x => x.Id).ToHashSet()).Any();
    }
    public ApprovalResolutionDiagnostic? Diagnostic { get; init; }
}
