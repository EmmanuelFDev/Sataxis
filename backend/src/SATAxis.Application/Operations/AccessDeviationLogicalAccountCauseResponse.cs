namespace SATAxis.Application.Operations;

public sealed record AccessDeviationLogicalAccountCauseResponse(
    Guid Id, Guid OriginTaskId, DateTimeOffset EffectiveAt, int GrantTargetCount);
