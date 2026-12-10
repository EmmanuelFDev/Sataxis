namespace SATAxis.Application.Operations;

public sealed record ModelBusinessActionDefinition(
    string EntityType,
    string OperationType,
    string EntityLabel,
    string OperationLabel,
    string PolicyEntityType,
    string PolicyOperationType)
{
    public string PolicyKey => new ModelChangePolicyScope(PolicyEntityType, PolicyOperationType).Key;
    public bool IsShared => ModelBusinessActionCatalog.All.Count(x => x.PolicyKey == PolicyKey) > 1;
}
