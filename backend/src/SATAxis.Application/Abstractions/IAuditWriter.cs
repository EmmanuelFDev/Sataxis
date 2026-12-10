using SATAxis.Application.Auth;
using SATAxis.Application.Auditing;
using SATAxis.Application.Common;
using SATAxis.Application.Matrices;
using SATAxis.Application.Operations;
using SATAxis.Application.DynamicQueries;
using SATAxis.Domain.Common;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Abstractions;

public interface IAuditWriter
{
    Task WriteChangeAsync<TSnapshot, TContext>(string action, string targetEntityType,
        Guid? targetEntityPublicId, TSnapshot? before, TSnapshot? after, TContext context,
        string result = "Success", string justification = "", CancellationToken cancellationToken = default,
        string? module = null, string? category = null, string? severity = null,
        string? eventType = null, string? message = null, string? errorCode = null,
        string? source = null, Guid? sysUserPublicIdOverride = null, string? usernameOverride = null)
        where TSnapshot : class
        where TContext : notnull
        => WriteAsync(action, targetEntityType, targetEntityPublicId,
            before is null ? null : AuditEvidence.Capture(before),
            after is null ? null : AuditEvidence.Capture(after, context),
            result, justification, cancellationToken, module, category, severity, eventType,
            message, errorCode, source, sysUserPublicIdOverride, usernameOverride);

    /// <summary>
    /// Registra un cambio de estado con un contrato canónico. El tipo genérico
    /// obliga a que Antes y Después representen el mismo modelo de negocio.
    /// </summary>
    Task WriteCapturedChangeAsync<TSnapshot, TContext>(string action, string targetEntityType,
        Guid? targetEntityPublicId, TSnapshot? before, TSnapshot? after, TContext context,
        string justification = "", bool required = false, CancellationToken cancellationToken = default,
        string? module = null, string? category = null, string? severity = null,
        string? eventType = null, string? message = null)
        where TSnapshot : class
        where TContext : notnull
        => WriteCapturedOperationReasonAsync(action, targetEntityType, targetEntityPublicId,
            before is null ? null : AuditEvidence.Capture(before),
            after is null ? null : AuditEvidence.Capture(after, context),
            justification, required, cancellationToken, module, category, severity, eventType, message);

    /// <summary>
    /// Variante para la aplicación de una operación cuyo Motivo ya fue capturado.
    /// Conserva el mismo contrato de snapshot que la solicitud original.
    /// </summary>
    Task WriteOperationChangeAsync<TSnapshot, TContext>(string action, string targetEntityType,
        Guid? targetEntityPublicId, TSnapshot? before, TSnapshot? after, TContext auditContext,
        string justification, OperationReasonContext reasonContext,
        CancellationToken cancellationToken = default, string? module = null, string? category = null,
        string? severity = null, string? eventType = null, string? message = null,
        string result = "Success", string? source = null)
        where TSnapshot : class
        where TContext : notnull
        => WriteOperationReasonAsync(action, targetEntityType, targetEntityPublicId,
            before is null ? null : AuditEvidence.Capture(before),
            after is null ? null : AuditEvidence.Capture(after, auditContext),
            justification, reasonContext, cancellationToken, module, category, severity, eventType,
            message, result, source);

    Task WriteCapturedOperationReasonAsync(string action, string targetEntityType, Guid? targetEntityPublicId,
        object? oldValues = null, object? newValues = null, string justification = "", bool required = false,
        CancellationToken cancellationToken = default, string? module = null, string? category = null,
        string? severity = null, string? eventType = null, string? message = null)
        => WriteAsync(action, targetEntityType, targetEntityPublicId, oldValues, newValues, justification: justification,
            cancellationToken: cancellationToken, module: module, category: category, severity: severity, eventType: eventType, message: message);

    Task WriteOperationReasonAsync(string action, string targetEntityType, Guid? targetEntityPublicId,
        object? oldValues, object? newValues, string justification, OperationReasonContext context,
        CancellationToken cancellationToken = default, string? module = null, string? category = null,
        string? severity = null, string? eventType = null, string? message = null,
        string result = "Success", string? source = null)
        => WriteAsync(action, targetEntityType, targetEntityPublicId, oldValues, newValues, result: result, justification: justification,
            cancellationToken: cancellationToken, module: module, category: category, severity: severity,
            eventType: eventType, message: message, source: source);

    Task WriteAsync(
        string action,
        string targetEntityType,
        Guid? targetEntityPublicId,
        object? oldValues = null,
        object? newValues = null,
        string result = "Success",
        string justification = "",
        CancellationToken cancellationToken = default,
        string? module = null,
        string? category = null,
        string? severity = null,
        string? eventType = null,
        string? message = null,
        string? errorCode = null,
        string? source = null,
        Guid? sysUserPublicIdOverride = null,
        string? usernameOverride = null
    );
}
