using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using SATAxis.Application.Operations;

namespace SATAxis.Application.Operations;

public sealed record CreateAccessRemediationRequest(
    Guid? AccessDeviationId,
    Guid? CertificationCampaignId,
    Guid? CertificationItemId,
    string RemediationType,
    string RecommendedAction,
    Guid? ResponsibleSysUserPublicId = null,
    DateTimeOffset? DueDate = null,
    bool IsAutomatic = false,
    [param: MaxLength(OperationReasonRules.MaximumLength, ErrorMessage = "El motivo no puede superar los 4000 caracteres.")] string Justification = ""
)
{
    [JsonIgnore] public long? InternalOriginExecutionQueueItemId { get; init; }
}
