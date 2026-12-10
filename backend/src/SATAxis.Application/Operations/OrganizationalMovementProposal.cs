namespace SATAxis.Application.Operations;

/// <summary>DefiniciÃ³n interna congelada junto con la solicitud gobernada.</summary>
public sealed record OrganizationalMovementProposal(
    long TargetOrganizationUnitPositionId,
    DateTimeOffset EffectiveAt,
    DateTimeOffset? ReturnAt,
    string Reason,
    IReadOnlyList<AcceptedLogicalAccountDecision>? LogicalAccountDecisions = null,
    bool UseCurrentTime = false,
    AccessExclusionSelection? Exclusions = null
);
