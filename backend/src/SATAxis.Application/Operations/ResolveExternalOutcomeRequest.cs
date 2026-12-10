using System.ComponentModel.DataAnnotations;

namespace SATAxis.Application.Operations;

public sealed record ResolveExternalOutcomeRequest(
    [Required] string RowVersion,
    [Required, StringLength(4000)] string Reason,
    [Required, StringLength(1000)] string EvidenceReference,
    bool RemoteExecutionFinished);
