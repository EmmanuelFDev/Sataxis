namespace SATAxis.Application.Operations;

public sealed record ExecutionQueueActionCapabilitiesDto(
    OperationActionCapabilityDto CanPause,
    OperationActionCapabilityDto CanResume,
    OperationActionCapabilityDto CanRetry,
    OperationActionCapabilityDto CanCancel,
    OperationActionCapabilityDto CanObserve)
{
    public OperationActionCapabilityDto CanCloseAdministrative { get; init; } = new(false, "El trabajo no admite cierre administrativo.");
    public OperationActionCapabilityDto CanRecoverOperability { get; init; } = new(false, "El trabajo no admite recuperar la operabilidad.");
    public OperationActionCapabilityDto CanResolveExternalOutcome { get; init; } = new(false, "El trabajo no admite resolver una reserva externa.");
}
