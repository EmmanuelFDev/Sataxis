namespace SATAxis.Application.Operations;

public sealed record ModelChangePolicyScope(string EntityType, string OperationType)
{
    [System.Text.Json.Serialization.JsonIgnore]
    public string Key => $"{EntityType}/{OperationType}";
}
