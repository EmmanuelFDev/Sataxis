using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Operations;

public sealed partial class ApplicationConnectorAccountRecipientAccessService
{
    private Task AuditTechnicalPlanRefreshAsync(AccessRemediationTask task, string previousHash, CancellationToken ct)
        => _audit.WriteAsync("RemediationTechnicalConfigurationRefreshed", nameof(AccessRemediationTask), task.PublicId,
            oldValues: new { EffectiveOperationHash = previousHash },
            newValues: new { task.EffectiveOperationHash, AuthorizationPreserved = true, task.ApprovalCount },
            cancellationToken: ct,
            message: "Se actualizó el plan técnico durante la reconciliación; se conservaron las aprobaciones de la misma intención de acceso.");
}
