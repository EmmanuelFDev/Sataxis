using System.Text.Json.Serialization;

namespace SATAxis.Domain.Entities;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ApprovalPolicyFlowDefinition(Guid Id, string Name, List<string> Operations, List<ApprovalLevelDefinition> Levels);

public static class ApprovalPolicyFlows
{
    public static List<ApprovalPolicyFlowDefinition> FromSharedLevels(List<ApprovalLevelDefinition> levels) => levels.Count == 0
        ? [] : [new(Guid.Empty, "Flujo principal", [], levels)];

    public static IReadOnlyList<ApprovalLevelDefinition> ForOperation(
        IReadOnlyList<ApprovalPolicyFlowDefinition> flows, string operation)
        => flows.SingleOrDefault(flow => flow.Operations.Count == 0 || flow.Operations.Contains(operation))?.Levels ?? [];

    public static List<string> AccessOperations(bool grant, bool revoke)
    {
        var operations = new List<string>(2);
        if (grant) operations.Add("Grant");
        if (revoke) operations.Add("Revoke");
        return operations;
    }
}
