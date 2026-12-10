using System.ComponentModel.DataAnnotations;

namespace SATAxis.Application.Operations;

public sealed record OrganizationalAssignmentReasonRequest(
    [StringLength(4000, ErrorMessage = "El motivo no puede superar 4000 caracteres.")]
    string? Reason
);
