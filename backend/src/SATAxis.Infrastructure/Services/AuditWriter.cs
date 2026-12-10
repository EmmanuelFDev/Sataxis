using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Auditing;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Services;

public sealed class AuditWriter : IAuditWriter
{
    private readonly SataxisDbContext _db;
    private readonly ICurrentSysUserService _currentSysUser;
    private readonly ILogger<AuditWriter> _logger;

    public AuditWriter(
        SataxisDbContext db,
        ICurrentSysUserService currentSysUser,
        ILogger<AuditWriter> logger
    )
    {
        _db = db;
        _currentSysUser = currentSysUser;
        _logger = logger;
    }

    public Task WriteAsync(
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
    )
        => WriteCoreAsync(action, targetEntityType, targetEntityPublicId, oldValues, newValues, result, justification,
            cancellationToken, module, category, severity, eventType, message, errorCode, source, sysUserPublicIdOverride, usernameOverride, null);

    public Task WriteOperationReasonAsync(string action, string targetEntityType, Guid? targetEntityPublicId,
        object? oldValues, object? newValues, string justification, OperationReasonContext context,
        CancellationToken cancellationToken = default, string? module = null, string? category = null,
        string? severity = null, string? eventType = null, string? message = null,
        string result = "Success", string? source = null)
        => WriteCoreAsync(action, targetEntityType, targetEntityPublicId, oldValues, newValues, result, justification,
            cancellationToken, module, category, severity, eventType, message, null, source, null, null, context);

    public Task WriteCapturedOperationReasonAsync(string action, string targetEntityType, Guid? targetEntityPublicId,
        object? oldValues = null, object? newValues = null, string justification = "", bool required = false,
        CancellationToken cancellationToken = default, string? module = null, string? category = null,
        string? severity = null, string? eventType = null, string? message = null)
    {
        var user = _currentSysUser.SysUserPublicId;
        var hasReason = !string.IsNullOrWhiteSpace(justification);
        var context = new OperationReasonContext(hasReason ? user.HasValue ? "HumanCaptured" : "Unknown" : "Absent",
            user.HasValue ? "Human" : "Unknown", user,
            hasReason ? user.HasValue ? "Human" : "Unknown" : "None", hasReason ? user : null, null, required);
        return WriteCoreAsync(action, targetEntityType, targetEntityPublicId, oldValues, newValues, "Success", justification,
            cancellationToken, module, category, severity, eventType, message, null, null, null, null, context);
    }

    private async Task WriteCoreAsync(string action, string targetEntityType, Guid? targetEntityPublicId,
        object? oldValues, object? newValues, string result, string justification, CancellationToken cancellationToken,
        string? module, string? category, string? severity, string? eventType, string? message, string? errorCode,
        string? source, Guid? sysUserPublicIdOverride, string? usernameOverride, OperationReasonContext? reasonContext)
    {
        var resolvedModule = AuditEventClassifier.ResolveModule(module, action, targetEntityType, _currentSysUser.RequestPath);
        var resolvedCategory = AuditEventClassifier.ResolveCategory(category, action, targetEntityType, _currentSysUser.RequestPath);
        var resolvedSeverity = AuditEventClassifier.ResolveSeverity(severity, result, action);
        var resolvedEventType = string.IsNullOrWhiteSpace(eventType) ? AuditEventClassifier.ResolveEventType(action) : eventType.Trim();
        var resolvedCode = AuditEventClassifier.BuildCode(resolvedModule, action, resolvedSeverity);

        var log = new AuditLog
        {
            Timestamp = DateTimeOffset.UtcNow,
            SysUserPublicId = sysUserPublicIdOverride ?? _currentSysUser.SysUserPublicId,
            Username = !string.IsNullOrWhiteSpace(usernameOverride) ? usernameOverride.Trim() : (string.IsNullOrWhiteSpace(_currentSysUser.Username) ? "anonymous" : _currentSysUser.Username),
            RoleSnapshot = string.Join(',', _currentSysUser.Roles),
            IpAddress = _currentSysUser.IpAddress,
            UserAgent = _currentSysUser.UserAgent,
            CorrelationId = _currentSysUser.CorrelationId,
            Action = action,
            TargetEntityType = targetEntityType,
            TargetEntityPublicId = targetEntityPublicId,
            OldValuesJson = SafeSerialize(oldValues),
            NewValuesJson = SafeSerialize(newValues),
            Result = result,
            Justification = justification,
            OperationReasonContextJson = reasonContext is null ? "{}" : SATAxis.Infrastructure.Operations.OperationReasonContextStorage.Write(reasonContext),
            EventCode = resolvedCode,
            Module = resolvedModule,
            Category = resolvedCategory,
            Severity = resolvedSeverity,
            EventType = resolvedEventType,
            Message = string.IsNullOrWhiteSpace(message) ? AuditEventClassifier.BuildMessage(action, targetEntityType, result) : message.Trim(),
            Source = string.IsNullOrWhiteSpace(source) ? "SATAxis.Api" : source.Trim(),
            RequestPath = _currentSysUser.RequestPath,
            HttpMethod = _currentSysUser.HttpMethod,
            ErrorCode = errorCode ?? string.Empty
        };

        _db.AuditLogs.Add(log);
        try
        {
            await _db.SaveChangesAsync(cancellationToken);
        }
        catch (Exception ex)
        {
            try { _db.Entry(log).State = EntityState.Detached; } catch { }

            if (ex is DbUpdateConcurrencyException concurrency)
            {
                try { await DbUpdateConcurrencyDiagnosticCapture.CaptureAndAttachAsync(concurrency, CancellationToken.None); }
                catch (Exception diagnosticError)
                {
                    _logger.LogWarning(diagnosticError, "No se pudo ampliar el diagnóstico del conflicto de auditoría. Correlation={CorrelationId}", log.CorrelationId);
                }
                _logger.LogError(ex, "La auditoría detectó un conflicto de persistencia de negocio. Action={Action} Entity={TargetEntityType} Correlation={CorrelationId}", action, targetEntityType, log.CorrelationId);
                throw;
            }

            // Cuando la operación de negocio está dentro de una transacción,
            // la auditoría forma parte del mismo contrato de consistencia. En ese caso
            // no se permite confirmar el cambio sin su evidencia: se propaga el error
            // para que SataxisEfTransaction ejecute rollback. Fuera de una transacción
            // conservamos tolerancia para no bloquear el login ante un esquema de
            // auditoría temporalmente incompleto durante una actualización.
            if (_db.Database.CurrentTransaction is not null)
            {
                _logger.LogError(ex, "Falló la auditoría transaccional SATAxis. Action={Action} Entity={TargetEntityType} Correlation={CorrelationId}", action, targetEntityType, log.CorrelationId);
                throw;
            }

            _logger.LogWarning(ex, "No se pudo registrar auditoría SATAxis. Action={Action} Entity={TargetEntityType} Correlation={CorrelationId}", action, targetEntityType, log.CorrelationId);
        }
    }

    private static string SafeSerialize(
        object? value
    )
    {
        return AuditValueSanitizer.Serialize(value);
    }
}
