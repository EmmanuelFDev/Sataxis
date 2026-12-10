namespace SATAxis.Application.Operations;

public sealed record PersonSummaryResponse(
    Guid Id,
    string EmployeeNumber,
    string FirstName,
    string LastName,
    string FullName,
    string Email,
    string EmploymentStatus
);
