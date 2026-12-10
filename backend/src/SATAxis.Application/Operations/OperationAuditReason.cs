namespace SATAxis.Application.Operations;

/// <summary>Motivo resuelto para los eventos de una misma operación.</summary>
public sealed record OperationAuditReason(string Reason, OperationReasonContext? Context, bool Required)
{
    public static OperationAuditReason Captured(string? reason, bool required)
        => new(reason ?? string.Empty, null, required);

    public static OperationAuditReason Reused(OperationReasonContinuation continuation)
        => new(continuation.Reason, continuation.Context, continuation.Context.Required);
}
