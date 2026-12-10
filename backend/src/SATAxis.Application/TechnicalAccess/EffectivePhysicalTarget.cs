namespace SATAxis.Application.TechnicalAccess;

public sealed record EffectivePhysicalTarget(
    string AccessType,
    Guid Id,
    string Code,
    string Name
);
