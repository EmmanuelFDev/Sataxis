using System.ComponentModel.DataAnnotations;

namespace SATAxis.Application.Operations;

public sealed record SapRoleRecoveryRequest(
    Guid AttemptId,
    bool RemoteExecutionFinished,
    [Required(ErrorMessage = "Debe indicar el motivo de la recuperación."),
     MaxLength(4000, ErrorMessage = "El motivo admite hasta 4000 caracteres.")] string Comment,
    [Required(ErrorMessage = "Debe indicar la referencia de evidencia."),
     MaxLength(1000, ErrorMessage = "La referencia de evidencia admite hasta 1000 caracteres.")] string EvidenceReference);
