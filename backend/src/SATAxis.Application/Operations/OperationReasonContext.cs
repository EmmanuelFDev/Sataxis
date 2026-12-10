using SATAxis.Domain.Entities;

namespace SATAxis.Application.Operations;

/// <summary>Procedencia y requisito del Motivo, separados de la definición técnica del acceso.</summary>
public sealed record OperationReasonContext(
    string Origin,
    string InitiatorKind,
    Guid? InitiatorUserId,
    string AuthorKind,
    Guid? AuthorUserId,
    Guid? OriginTaskId,
    bool Required,
    IReadOnlyList<ApprovalLevelDefinition>? DeferredApprovalLevels = null,
    ApprovalResolution? DeferredApprovalResolution = null,
    IReadOnlyDictionary<Guid, string>? ApprovalReevaluations = null
);
