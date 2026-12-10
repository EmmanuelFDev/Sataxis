namespace SATAxis.Application.Operations;

public sealed record ExecutionQueueTraceSummary(
    bool HasRecordedAssociations,
    int Persons,
    int TaskCount,
    int JobCount,
    int OriginCount,
    IReadOnlyDictionary<string, int> AccessTaskStatuses,
    IReadOnlyDictionary<string, int> IdentityTaskStatuses,
    IReadOnlyDictionary<string, int> OtherTaskStatuses,
    IReadOnlyDictionary<string, int> JobStatuses
);
