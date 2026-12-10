using SATAxis.Application.Operations;

namespace SATAxis.Infrastructure.Operations;

internal static class AdministrativeClosureReservationPolicy
{
    internal const string BlockReason = "Hay reservas de trabajos fallidos sin resolver. El cierre administrativo no las libera.";

    // Cerrar el seguimiento nunca retira esta reserva ni autoriza otra escritura.
    // Sólo se admite conservarla si la evidencia física confirma ausencia de efectos.
    internal static bool CanRetain(string jobType, string resultJson, string resourceKey, bool? confirmedPreDispatch = null) =>
        (resourceKey.StartsWith("accounttechnicalconnection:", StringComparison.Ordinal)
            || resourceKey.StartsWith("account:", StringComparison.Ordinal))
        && ExecutionQueueOperationLabels.UsesAccessTask(jobType)
        && (confirmedPreDispatch ?? AccessRemediationExecutionPolicy.HasConfirmedNoExternalEffects(resultJson));
}
