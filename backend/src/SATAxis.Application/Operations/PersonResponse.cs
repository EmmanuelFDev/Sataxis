using SATAxis.Domain.Entities;

namespace SATAxis.Application.Operations;

public sealed record PersonResponse(
    Guid Id,
    string EmployeeNumber,
    string FirstName,
    string LastName,
    string FullName,
    string Email,
    string? DocumentNumber,
    string EmploymentType,
    string EmploymentStatus,
    DateTimeOffset? HireDate,
    DateTimeOffset? TerminationDate,
    Guid? CompanyId,
    Guid? CostCenterId,
    string Notes,
    PersonPrimaryPositionResponse? PrimaryPosition,
    DateTimeOffset CreatedAt,
    Guid? CreatedBy,
    DateTimeOffset? UpdatedAt,
    Guid? UpdatedBy,
    DateTimeOffset? DeletedAt,
    Guid? DeletedBy,
    bool IsDeleted,
    bool DeletionPending,
    Guid? DeletionTaskId,
    IReadOnlyList<GovernedOperationSummaryDto> GovernedOperations,
    byte[] RowVersion
)
{
    // Lectura visible completa; GovernedOperations conserva el alcance de bloqueo propio.
    public IReadOnlyList<GovernedOperationSummaryDto> PendingOperations { get; init; } = [];
}
