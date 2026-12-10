namespace SATAxis.Domain.Entities;

public sealed class ActionGovernancePolicyOperation
{
    public long PolicyId { get; private set; }
    public ActionGovernancePolicy Policy { get; private set; } = null!;
    public string OperationType { get; init; } = string.Empty;
    public string? ActiveEntityType { get; set; }
}
