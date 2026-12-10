using SATAxis.Domain.Common;
using System.Text.Json.Serialization;

namespace SATAxis.Domain.Entities;

/// <summary>Recorrido conservado de una solicitud. Los miembros de sus grupos se consultan al decidir.</summary>
public sealed class ApprovalWorkflow : PublicEntity
{
    public string SourceType { get; set; } = string.Empty;
    public Guid SourceId { get; set; }
    public string OperationType { get; set; } = string.Empty;
    public string ProposalHash { get; set; } = string.Empty;
    /// <summary>Ciclo histórico compartido por las políticas de una misma propuesta.</summary>
    public Guid ReportCycleId { get; set; } = Guid.NewGuid();
    /// <summary>Contexto funcional seguro conservado al solicitar, independiente de los nombres actuales.</summary>
    [JsonIgnore]
    public string ReportSnapshotJson { get; set; } = "{}";
    public bool IsCurrent { get; set; } = true;
    public string Title { get; set; } = string.Empty;
    public string ResourceType { get; set; } = string.Empty;
    public long? ResourceInternalId { get; set; }
    public Guid? ResourceId { get; set; }
    public long? RequesterSysUserId { get; set; }
    public List<ApprovalLevelDefinition> Levels { get; set; } = [];
    [JsonIgnore]
    [System.ComponentModel.DataAnnotations.Schema.NotMapped]
    public ApprovalResolution? Resolution
    {
        get => ResolutionJson is null ? null : System.Text.Json.JsonSerializer.Deserialize<ApprovalResolution>(ResolutionJson);
        set => ResolutionJson = value is null ? null : System.Text.Json.JsonSerializer.Serialize(value);
    }

    [JsonIgnore]
    public string? ResolutionJson { get; set; }
    public int CurrentLevel { get; set; } = 1;
    public string Status { get; set; } = "Pending";
    public bool AllowRequesterSelfApproval { get; set; }
    public DateTimeOffset? ResolvedAt { get; set; }
}
