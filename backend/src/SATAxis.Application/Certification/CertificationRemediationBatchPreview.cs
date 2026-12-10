using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace SATAxis.Application.Certification;

public sealed record CertificationRemediationBatchPreview(
    int TaskCount, int PendingReasonCount, string Mode, bool RequiredByApproval, string Version);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record CertificationRemediationBatchRequest(
    [MaxLength(4000, ErrorMessage = "El motivo no puede superar los 4000 caracteres.")] string? OperationReason,
    [MaxLength(64, ErrorMessage = "La versión del lote no es válida.")] string? Version = null);
