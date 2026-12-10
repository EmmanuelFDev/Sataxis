using SATAxis.Domain.Common;

namespace SATAxis.Domain.Entities;

/// <summary>Decisión humana histórica para un objeto ambiguo; su vigencia siempre se vuelve a comprobar.</summary>
public sealed class AccountOwnershipResolution : PublicEntity
{
    public AccountDiscoveryObservation? AccountDiscoveryObservation { get; set; }
    public Person? Person { get; set; }
    public SysUser? DecidedBySysUser { get; set; }
    public long AccountDiscoveryObservationId { get; set; }
    public long PersonId { get; set; }
    public long DecidedBySysUserId { get; set; }
    public string Reason { get; set; } = "";
    public string DependencyRevision { get; set; } = "";
    public DateTimeOffset DecidedAt { get; set; } = DateTimeOffset.UtcNow;
}
