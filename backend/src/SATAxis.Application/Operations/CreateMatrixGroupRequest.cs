using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace SATAxis.Application.Operations;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record CreateMatrixGroupRequest(
    [Required, MaxLength(240)] string Name,
    string Description,
    [MaxLength(4000, ErrorMessage = "El motivo no puede superar los 4000 caracteres.")] string? OperationReason = null);
