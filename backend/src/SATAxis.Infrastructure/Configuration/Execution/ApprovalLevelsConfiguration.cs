using System.Text.Json;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Configuration.Execution;

internal static class ApprovalLevelsConfiguration
{
    internal static void ConfigureFlows(PropertyBuilder<List<ApprovalPolicyFlowDefinition>> property)
    {
        property.HasConversion(
            value => WriteFlows(value),
            value => ReadFlows(value));
        property.Metadata.SetValueComparer(new ValueComparer<List<ApprovalPolicyFlowDefinition>>(
            (left, right) => left != null && right != null && WriteFlows(left) == WriteFlows(right),
            value => WriteFlows(value).GetHashCode(),
            value => ReadFlows(WriteFlows(value))));
    }

    private static string WriteFlows(List<ApprovalPolicyFlowDefinition> value) => JsonSerializer.Serialize(value);

    private static List<ApprovalPolicyFlowDefinition> ReadFlows(string value) =>
        JsonSerializer.Deserialize<List<ApprovalPolicyFlowDefinition>>(value) ?? [];

    internal static void Configure(PropertyBuilder<List<ApprovalLevelDefinition>> property)
    {
        property.HasConversion(
            value => WriteLevels(value),
            value => ReadLevels(value));
        property.Metadata.SetValueComparer(new ValueComparer<List<ApprovalLevelDefinition>>(
            (left, right) => left != null && right != null && WriteLevels(left) == WriteLevels(right),
            value => WriteLevels(value).GetHashCode(),
            value => ReadLevels(WriteLevels(value))));
    }

    private static string WriteLevels(List<ApprovalLevelDefinition> value) => JsonSerializer.Serialize(value);

    private static List<ApprovalLevelDefinition> ReadLevels(string value) =>
        JsonSerializer.Deserialize<List<ApprovalLevelDefinition>>(value) ?? [];
}
