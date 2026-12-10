using System.Text.Json.Serialization;
using SATAxis.Application.Common;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Operations;

// Contrato interno de la propuesta; nunca se aplica por reflexión sobre la entidad.
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record PersonUpdateSnapshot
{
    public const string ContractName = "person-update-v1";
    public string Contract { get; init; } = ContractName;
    public required byte[] RowVersion { get; init; }
    public UpdateIntent? UpdateIntent { get; init; }
    public required string EmployeeNumber { get; init; }
    public required string FirstName { get; init; }
    public required string LastName { get; init; }
    public required string Email { get; init; }
    public required string? DocumentNumber { get; init; }
    public required string EmploymentType { get; init; }
    public required string EmploymentStatus { get; init; }
    public required DateTimeOffset? HireDate { get; init; }
    public required DateTimeOffset? TerminationDate { get; init; }
    public required long? CompanyId { get; init; }
    public required long? CostCenterId { get; init; }
    public required string? Notes { get; init; }

    internal static bool ChangesUserProfile(UpdateIntent? intent) => intent is null
        || intent.ChangedProperties.Any(x => x is "firstName" or "lastName" or "email");

    public static PersonUpdateSnapshot Capture(Person person) => new()
    {
        RowVersion = person.RowVersion.ToArray(),
        EmployeeNumber = person.EmployeeNumber,
        FirstName = person.FirstName,
        LastName = person.LastName,
        Email = person.Email,
        DocumentNumber = person.DocumentNumber,
        EmploymentType = person.EmploymentType,
        EmploymentStatus = person.EmploymentStatus,
        HireDate = person.HireDate,
        TerminationDate = person.TerminationDate,
        CompanyId = person.CompanyId,
        CostCenterId = person.CostCenterId,
        Notes = person.Notes ?? string.Empty
    };

    public void ApplyTo(Person person)
    {
        person.EmployeeNumber = EmployeeNumber;
        person.FirstName = FirstName;
        person.LastName = LastName;
        person.Email = Email;
        person.DocumentNumber = DocumentNumber;
        person.EmploymentType = EmploymentType;
        person.EmploymentStatus = EmploymentStatus;
        person.HireDate = HireDate;
        person.TerminationDate = TerminationDate;
        person.CompanyId = CompanyId;
        person.CostCenterId = CostCenterId;
        person.Notes = Notes ?? string.Empty;
    }
}
