namespace SATAxis.Application.Operations;

/// <summary>Regla común de un guardado y detalle de cada intención alcanzada.</summary>
public sealed record OperationReasonRequirements(
    OperationReasonMode EffectiveMode,
    IReadOnlyList<OperationReasonIntentionSnapshot> Intentions);
