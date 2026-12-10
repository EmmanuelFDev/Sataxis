using System.Text.Json.Serialization;

namespace SATAxis.Domain.Entities;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public record ApprovalAssigneeDefinition
{
    public Guid? UserId { get; init; }
    public Guid? GroupId { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? SourceId { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ApprovalSourcesByStructureType? SourcesByStructureType { get; init; }
    public string Label { get; init; } = string.Empty;
}

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ApprovalLevelDefinition : ApprovalAssigneeDefinition
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Guid? LevelId { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<ApprovalAssigneeDefinition>? Approvers { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? DecisionMode { get; init; }

    public IEnumerable<ApprovalAssigneeDefinition> ReadApprovers() =>
        Approvers is not null ? Approvers : [this];
}

public static class ApprovalDecisionModes
{
    public const string All = "All";
    public const string Any = "Any";
}

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ApprovalSourcesByStructureType(string Tribe, string Squad, string Chapter, string Guild);
