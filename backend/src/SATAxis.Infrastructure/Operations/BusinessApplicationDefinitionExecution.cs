using SATAxis.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;

namespace SATAxis.Infrastructure.Operations;

// Autoridad interna, limitada a este DbContext y a la transacción del comando completo.
// Nunca se obtiene desde JSON, una ruta pública o una opción del cliente.
internal sealed class BusinessApplicationDefinitionExecution : IDisposable
{
    private readonly SataxisDbContext _db;
    private readonly BusinessApplicationDefinitionExecution? _previous;
    public Guid ApplicationId { get; }
    public bool Applying { get; }
    public bool Creating { get; }
    public bool LocalTechnicalProfiles { get; }
    public long? TaskId { get; }
    public IReadOnlyList<string>? RequestedProperties { get; }
    public OperationReasonContinuation? OperationReason { get; }
    public string? CapturedReason { get; }
    public bool CapturedReasonRequired { get; }
    public BusinessApplicationDefinitionExecution(SataxisDbContext db, Guid applicationId, bool applying, long? taskId = null, IReadOnlyList<string>? requestedProperties = null, bool creating = false, OperationReasonContinuation? operationReason = null, string? capturedReason = null, bool capturedReasonRequired = false, bool localTechnicalProfiles = false)
    {
        if (db.Database.CurrentTransaction is null && db.Database.IsRelational())
            throw new InvalidOperationException("La definición de Aplicación requiere una transacción de negocio.");
        _db = db; ApplicationId = applicationId; Applying = applying; TaskId = taskId; RequestedProperties = requestedProperties; Creating = creating; OperationReason = operationReason; CapturedReason = capturedReason; CapturedReasonRequired = capturedReasonRequired; LocalTechnicalProfiles = localTechnicalProfiles;
        _previous = db.ApplicationDefinitionExecution; db.ApplicationDefinitionExecution = this;
    }
    public void Dispose() => _db.ApplicationDefinitionExecution = _previous;
}
