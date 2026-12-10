namespace SATAxis.Application.Operations;

public sealed record AccountViewApplication(
    Guid Id,
    string ApplicationName,
    IReadOnlyList<string> AccessNames
)
{
    public bool IsCandidate { get; init; }
}
