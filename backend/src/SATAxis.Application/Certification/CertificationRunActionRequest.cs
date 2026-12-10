using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace SATAxis.Application.Certification;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record CertificationRunActionRequest(
    [MaxLength(4000, ErrorMessage = "El motivo no puede superar los 4000 caracteres.")]
    string? OperationReason);
