namespace SATAxis.Application.Operations;

/// <summary>Elección validada para un destino de la propuesta organizativa.</summary>
public sealed record AcceptedLogicalAccountDecision(
    Guid ApplicationId, Guid ConnectorId, bool IsReturn, LogicalAccountDecisionMode Mode,
    Guid? AssignedUserId, string? ProposedName, string? NamePolicyRevision, Guid? ReusableAccountId = null,
    ManualLogicalAccountDraft? ManualAccount = null, OperationReasonContext? ManualReasonContext = null,
    Guid? ReusableIdentityRevision = null);
