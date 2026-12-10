namespace SATAxis.Application.Operations;

/// <summary>Estado de aprobación de una operación de la propuesta; no representa una ejecución separada.</summary>
public sealed record GovernedOperationApprovalSummaryDto(
    string EntityType, string OperationType, string OperationLabel, string Status,
    int RequiredApprovalCount, int ApprovalCount);
