namespace SATAxis.Application.Operations;

/// <summary>Regla de motivo congelada para una intención canónica.</summary>
public sealed record OperationReasonIntentionSnapshot(
    ModelChangePolicyScope Scope,
    Guid? ActionPolicyId,
    string? ActionPolicyRowVersion,
    ActionOperationReasonMode ConfiguredMode,
    OperationReasonMode GeneralMode,
    string? GeneralParameterRowVersion,
    OperationReasonResolution Resolution);
