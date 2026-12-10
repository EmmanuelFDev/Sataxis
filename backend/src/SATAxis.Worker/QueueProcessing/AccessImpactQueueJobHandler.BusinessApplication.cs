using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;

namespace SATAxis.Worker.QueueProcessing;

public sealed partial class AccessImpactQueueJobHandler
{
    private async Task<object> ApplyBusinessApplicationDefinitionAsync(ExecutionQueueJobContext context, CancellationToken ct)
    {
        if (!context.Payload.GetBool("execute", true) || context.Payload.GetBool("dryRun", false))
            return new { success = true, planningOnly = true };
        var applications = _businessApplications ?? throw new InvalidOperationException("No está disponible el aplicador de definiciones de Aplicación.");
        await context.EnsureCanContinueAsync(ct);
        await applications.PrepareModelPopulationAsync(context.Item.Id, ct);
        var result = await ExecuteActivationGuardedAsync(context, token => applications.ApplyDefinitionModelAsync(context.Item.Id, token), ct);
        await applications.ValidateModelResultAsync(context.Item.Id, result, ct);
        await context.UpdateProgressAsync(20, 0, result.PersonIds.Count, "Definición aprobada aplicada; reconciliando sus destinos afectados", ct);
        var (applied, failed, queued, samples, conflicts) = await ApplyToPersonsAsync(result.PersonIds,
            personId => new AccessModelPersonReconciliationRequest(personId, AccessModelPersonReconciliationOperations.ReconcileAccess, null,
                true, false, context.Payload.GetString("reason", "Cambio de definición de Aplicación"), $"{context.Item.PublicId:N}:{personId}",
                ReconciliationScope: result.ReconciliationScope), context, "Reconciliación de la Aplicación", ct,
            resumeFrom: ResolveResumeIndex(context, result.PersonIds));
        if (failed > 0) throw new SataxisExecutionException("APPLICATION_MODEL_RECONCILIATION_FAILED",
            $"La reconciliación de la Aplicación falló para {failed} Identidades.", retryable: true,
            userAction: "Revise los destinos y resultados técnicos antes de reintentar.");
        return new { success = true, modelApplied = true, applied, queued, failed, samples, concurrencyConflicts = conflicts };
    }
}
