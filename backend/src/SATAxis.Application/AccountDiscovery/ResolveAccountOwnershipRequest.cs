using System.ComponentModel.DataAnnotations;

namespace SATAxis.Application.AccountDiscovery;

public sealed record ResolveAccountOwnershipRequest(Guid PersonId, [Required, MaxLength(4000)] string Reason,
    [Required] byte[] RowVersion, Guid? PreviousResolutionId);
