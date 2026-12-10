using SATAxis.Domain.Common;

namespace SATAxis.Domain.Entities;

/// <summary>Sólo objetos que coinciden con alguna Persona del alcance; no constituye un inventario global.</summary>
public sealed class AccountDiscoveryObservation : PublicEntity
{
    public AccountDiscoveryExecution? AccountDiscoveryExecution { get; set; }
    public Person? Person { get; set; }
    public Account? Account { get; set; }
    public AccountOwnershipResolution? AccountOwnershipResolution { get; set; }
    public long AccountDiscoveryExecutionId { get; set; }
    public string ExternalAccountId { get; set; } = "";
    public string AccountName { get; set; } = "";
    public string CandidatePersonIdsJson { get; set; } = "[]";
    public string DependencyRevision { get; set; } = "";
    public string Status { get; set; } = "";
    public string Message { get; set; } = "";
    public long? PersonId { get; set; }
    public long? AccountId { get; set; }
    public Guid? AccountIdentityRevision { get; set; }
    public long? AccountOwnershipResolutionId { get; set; }
}
