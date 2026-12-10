namespace SATAxis.Application.Operations;

/// <summary>Regla de motivo resuelta para una intención de operación.</summary>
public sealed record OperationReasonResolution(
    OperationReasonMode BaseMode,
    OperationReasonMode EffectiveMode,
    bool RequiredByApproval,
    bool RequiredByOperation);
