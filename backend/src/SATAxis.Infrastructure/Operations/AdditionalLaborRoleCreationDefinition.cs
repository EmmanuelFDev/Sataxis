using SATAxis.Application.Operations;

namespace SATAxis.Infrastructure.Operations;

internal sealed record AdditionalLaborRoleCreationDefinition(Guid PersonId, Guid LaborRoleId,
    DateTimeOffset ValidFrom, string Reason, IReadOnlyList<AcceptedLogicalAccountDecision>? LogicalAccountDecisions = null);
