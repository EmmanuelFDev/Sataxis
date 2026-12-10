namespace SATAxis.Application.Operations;

/// <summary>Retorno exacto que se cancela al finalizar el destino de un movimiento.</summary>
public sealed record OrganizationalClosureMovementPlan(
    long MovementId, string MovementRowVersion, long ReturnAssignmentId, string ReturnAssignmentRowVersion);
