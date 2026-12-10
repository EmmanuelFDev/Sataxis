using System.Text.Json.Serialization;

namespace SATAxis.Domain.Entities;

/// <summary>Una sola fotografía por propuesta, incluso cuando se programa.</summary>
public sealed class ModelChangeSnapshot
{
    public long ModelChangeRequestId { get; set; }
    public int Revision { get; set; } = 1;
    [JsonIgnore] public string BeforeJson { get; set; } = "{}";
    [JsonIgnore] public string AfterJson { get; set; } = "{}";
    [JsonIgnore] public string? EffectiveJson { get; set; }
    [JsonIgnore] public string ReversalJson { get; set; } = "{}";
    [JsonIgnore] public string ChangeReferenceNamesJson { get; set; } = "{}";
    [JsonIgnore] public string BaseSnapshotHash { get; set; } = string.Empty;
    [JsonIgnore] public string? EffectiveSnapshotHash { get; set; }
    [JsonIgnore] public string? ApplicationCheckpointJson { get; set; }
    public byte[] RowVersion { get; set; } = [];
}
