using System.ComponentModel.DataAnnotations;

namespace SATAxis.Application.Certification;

public sealed record CertificationRunControlRequest(
    [Required(ErrorMessage = "Falta la versión de la campaña.")] string RowVersion,
    [Required(ErrorMessage = "Ingresá un motivo."), MaxLength(4000, ErrorMessage = "El motivo admite hasta 4000 caracteres.")] string Reason);
