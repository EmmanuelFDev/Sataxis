namespace SATAxis.Domain.Common;

public sealed record ConfiguredEffectiveState(
    string ConfiguredStatus,
    string EffectiveStatus,
    IReadOnlyList<EffectivenessBlockingReason> BlockingReasons
);
