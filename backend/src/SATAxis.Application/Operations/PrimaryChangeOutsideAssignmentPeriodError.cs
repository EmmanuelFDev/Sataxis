namespace SATAxis.Application.Operations;

public sealed record PrimaryChangeOutsideAssignmentPeriodError(
    string Code,
    string Field,
    string Message,
    DateTimeOffset EffectiveAt,
    DateTimeOffset ValidFrom,
    DateTimeOffset? ValidTo,
    string Bounds
);
