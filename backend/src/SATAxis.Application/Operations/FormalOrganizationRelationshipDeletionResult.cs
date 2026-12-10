using SATAxis.Application.Common;

namespace SATAxis.Application.Operations;

public sealed record FormalOrganizationRelationshipDeletionResult(
    UseCaseResponse Response,
    IReadOnlyList<long> ReconciliationPersonIds
);
