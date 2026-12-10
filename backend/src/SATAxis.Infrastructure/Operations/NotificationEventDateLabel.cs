using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Operations;

internal static class NotificationEventDateLabel
{
    internal static string For(NotificationOccurrence source)
    {
        if (RegisteredRunNotice.IsNotice(source))
        {
            if (source.EventKey.Contains(":annotation:", StringComparison.Ordinal)) return "Fecha de registro";
            if (source.EventKey.Contains(":verified:", StringComparison.Ordinal)) return "Fecha de verificación humana";
        }
        if (source.Kind == "ApprovalResolved") return "Fecha de decisión";
        if (source.Kind == "ApprovalPending") return "Fecha de solicitud";
        if (source.Kind == CatalogModelNotice.ControlKind) return "Fecha del control";
        if (source.SourceType == CatalogModelNotice.SourceType) return source.Kind == CatalogModelNotice.StartedKind
            || source.ExecutionId is null ? "Fecha del cambio" : "Finalización";
        if (source.Kind == "ProcessStarted") return "Inicio";
        if (source.Kind is "ProcessResult" or "ConnectorFailure" or "ConnectorRecovery") return "Finalización";
        if (source.Kind is "AccessExecutionResult" or "AccessVerificationResult") return "Fecha de registro";
        return "Fecha del evento";
    }
}
