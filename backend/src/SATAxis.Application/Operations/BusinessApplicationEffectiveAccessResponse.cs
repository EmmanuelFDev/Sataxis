using SATAxis.Domain.Entities;

namespace SATAxis.Application.Operations;

public sealed record BusinessApplicationEffectiveAccessResponse(
    Guid BusinessApplicationId,
    IReadOnlyList<BusinessApplicationAccountResponse> Accounts,
    IReadOnlyList<BusinessApplicationAccountTechnicalRoleResponse> AccountTechnicalRoleAssignments,
    IReadOnlyList<BusinessApplicationAccountTechnicalPermissionResponse> AccountTechnicalPermissionAssignments,
    IReadOnlyList<PersonSummaryResponse> Persons
);
