using System.Text.Json.Serialization;

namespace SATAxis.Application.Operations;

// La consulta por envío devuelve sólo el resultado propio, sin conceder lectura de la ficha.
public sealed record ModelSubmissionReceipt(Guid Id, string ApplicationStatus, string ApprovalStatus)
{
    [JsonIgnore]
    public string? Proof { get; init; }
}
