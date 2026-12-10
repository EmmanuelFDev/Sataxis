using System.Text.Json.Serialization;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Operations.ModelDefinitions;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record ActionGovernancePolicyDefinition(
    [property: JsonRequired] string Code, [property: JsonRequired] string Name,
    [property: JsonRequired] string EntityType, [property: JsonRequired] List<string> OperationTypes,
    [property: JsonRequired] string ExecutionMode, [property: JsonRequired] string OperationReasonMode,
    [property: JsonRequired] int RequiredApprovalCount, [property: JsonRequired] List<ApprovalLevelDefinition> ApprovalLevels,
    [property: JsonRequired] string Status, [property: JsonRequired] bool IsDeleted = false)
{
    public List<ApprovalPolicyFlowDefinition>? Flows { get; init; }

    internal static ActionGovernancePolicyDefinition From(PutActionGovernancePolicyRequest value) => new(value.Code, value.Name,
        value.EntityType, value.OperationTypes!, value.ExecutionMode, value.OperationReasonMode,
        value.RequiredApprovalCount, value.ApprovalLevels.ToList(), value.Status) { Flows = value.Flows };

    internal PutActionGovernancePolicyRequest ToRequest(byte[] version) => new()
    {
        RowVersion = version, Code = Code, Name = Name, EntityType = EntityType, OperationTypes = OperationTypes.ToList(),
        ExecutionMode = ExecutionMode, OperationReasonMode = OperationReasonMode,
        RequiredApprovalCount = RequiredApprovalCount, ApprovalLevels = ApprovalLevels.ToList(), Flows = Flows?.ToList() ?? [], Status = Status
    };
}
