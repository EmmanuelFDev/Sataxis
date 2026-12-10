using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Infrastructure.Operations;

internal static class SecurityOperationAudit
{
    public static async Task<OperationAuditReason> CaptureAsync(SataxisDbContext db, string entityType,
        IReadOnlyList<string> operations, string? requestedReason, CancellationToken ct)
    {
        var requirements = await OperationReasonPolicyResolver.ResolveAsync(db,
            operations.Select(operation => new ModelChangePolicyScope(entityType, operation)).ToArray(), false, ct);
        var reason = OperationReasonRules.NormalizeAndValidate(requestedReason, requirements.EffectiveMode);
        return OperationAuditReason.Captured(reason, requirements.EffectiveMode == OperationReasonMode.Required);
    }

    public static Task WriteAsync(IAuditWriter audit, string action, string entityType, Guid publicId,
        object? before, object? after, OperationAuditReason reason, CancellationToken ct, string? message = null)
        => reason.Context is { } context
            ? audit.WriteOperationReasonAsync(action, entityType, publicId, before, after,
                reason.Reason, context, ct, module: "Seguridad interna", category: "Autorización", message: message)
            : audit.WriteCapturedOperationReasonAsync(action, entityType, publicId, before, after,
                reason.Reason, reason.Required, ct, module: "Seguridad interna", category: "Autorización", message: message);

    public static Task WriteChangeAsync<TSnapshot, TContext>(IAuditWriter audit, string action,
        string entityType, Guid publicId, TSnapshot? before, TSnapshot? after, TContext auditContext,
        OperationAuditReason reason, CancellationToken ct, string? message = null)
        where TSnapshot : class
        where TContext : notnull
        => reason.Context is { } context
            ? audit.WriteOperationChangeAsync(action, entityType, publicId, before, after, auditContext,
                reason.Reason, context, ct, module: "Seguridad interna", category: "Autorización", message: message)
            : audit.WriteCapturedChangeAsync(action, entityType, publicId, before, after, auditContext,
                reason.Reason, reason.Required, ct, module: "Seguridad interna", category: "Autorización", message: message);
}
