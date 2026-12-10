using System.ComponentModel.DataAnnotations;

namespace SATAxis.Application.Operations;

public sealed record RecoverOperabilityRequest(
    [Required] string RowVersion,
    [Required, StringLength(4000)] string Reason,
    bool AcknowledgeOpenIncidents)
{
    public bool CloseFollowUp { get; init; }
    public string ScopeVersion { get; init; } = "";
}
