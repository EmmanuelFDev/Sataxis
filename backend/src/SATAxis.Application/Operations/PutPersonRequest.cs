using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using SATAxis.Application.Common;

namespace SATAxis.Application.Operations;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class PutPersonRequest : PutRequest
{
    [JsonRequired, Required(ErrorMessage = "El número de empleado es obligatorio.")]
    public string EmployeeNumber { get; init; } = string.Empty;
    [MaxLength(256, ErrorMessage = "El campo admite hasta 256 caracteres.")] [JsonRequired, Required(ErrorMessage = "El nombre es obligatorio.")]
    public string FirstName { get; init; } = string.Empty;
    [MaxLength(256, ErrorMessage = "El campo admite hasta 256 caracteres.")] [JsonRequired, Required(ErrorMessage = "El apellido es obligatorio.")]
    public string LastName { get; init; } = string.Empty;
    [MaxLength(320, ErrorMessage = "El campo admite hasta 320 caracteres.")] [JsonRequired, Required(AllowEmptyStrings = true, ErrorMessage = "El correo no puede ser nulo.")]
    public string Email { get; init; } = string.Empty;
    [JsonRequired] public string? DocumentNumber { get; init; }
    [MaxLength(64, ErrorMessage = "El campo admite hasta 64 caracteres.")] [JsonRequired, Required(ErrorMessage = "El tipo de relación laboral es obligatorio.")]
    public string EmploymentType { get; init; } = string.Empty;
    [JsonRequired, Required(ErrorMessage = "El estado laboral es obligatorio.")]
    public string EmploymentStatus { get; init; } = string.Empty;
    [JsonRequired] public DateTimeOffset? HireDate { get; init; }
    [JsonRequired] public DateTimeOffset? TerminationDate { get; init; }
    [JsonRequired] public Guid? CompanyId { get; init; }
    [JsonRequired] public Guid? CostCenterId { get; init; }
    [JsonRequired] public string? Notes { get; init; }
    public string? LinkedUserAction { get; init; }

    public SavePersonRequest ToSaveRequest() => new(EmployeeNumber, FirstName, LastName, Email,
        DocumentNumber, EmploymentType, EmploymentStatus, HireDate, TerminationDate,
        CompanyId, CostCenterId, Notes, OperationReason);

    public static PutPersonRequest From(PersonResponse person) => new()
    {
        RowVersion = person.RowVersion.ToArray(), EmployeeNumber = person.EmployeeNumber,
        FirstName = person.FirstName, LastName = person.LastName, Email = person.Email,
        DocumentNumber = person.DocumentNumber, EmploymentType = person.EmploymentType,
        EmploymentStatus = person.EmploymentStatus, HireDate = person.HireDate, TerminationDate = person.TerminationDate,
        CompanyId = person.CompanyId, CostCenterId = person.CostCenterId, Notes = person.Notes
    };
}
