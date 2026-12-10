using System.ComponentModel.DataAnnotations;
using SATAxis.Domain.Entities;
using System.Text.Json.Serialization;

namespace SATAxis.Application.Operations;

public sealed record SavePersonRequest(
    string EmployeeNumber,
    [MaxLength(256, ErrorMessage = "El campo admite hasta 256 caracteres.")] string FirstName,
    [MaxLength(256, ErrorMessage = "El campo admite hasta 256 caracteres.")] string LastName,
    [MaxLength(320, ErrorMessage = "El campo admite hasta 320 caracteres.")] string Email,
    string? DocumentNumber,
    [MaxLength(64, ErrorMessage = "El campo admite hasta 64 caracteres.")] string EmploymentType,
    [MaxLength(64, ErrorMessage = "El estado laboral admite hasta 64 caracteres.")] string EmploymentStatus,
    DateTimeOffset? HireDate,
    DateTimeOffset? TerminationDate,
    Guid? CompanyId,
    Guid? CostCenterId,
    string? Notes = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? OperationReason = null
);
