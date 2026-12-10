using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Infrastructure.Operations;

// Autoridad interna del guardado completo. No se obtiene del cliente ni del payload.
internal sealed class PersonDefinitionExecution : IDisposable
{
    private readonly SataxisDbContext _db;
    private readonly PersonDefinitionExecution? _previous;
    internal long PersonId { get; }
    internal bool Applying { get; }
    internal long? TaskId { get; }
    internal DateTimeOffset? EffectiveAt { get; }
    internal PolicyAccessReconciliationScope? AccessScope { get; }
    internal IReadOnlyDictionary<Guid, Guid>? ContinuationIds { get; }
    internal IReadOnlyList<AcceptedLogicalAccountDecision>? IntegralAccountDecisions { get; }
    internal Guid? IntegralAccountGroupId { get; }
    internal List<long> ContinuationTaskIds { get; } = [];

    internal PersonDefinitionExecution(SataxisDbContext db, long personId, bool applying, long? taskId = null,
        DateTimeOffset? effectiveAt = null, PolicyAccessReconciliationScope? accessScope = null,
        IReadOnlyDictionary<Guid, Guid>? continuationIds = null,
        IReadOnlyList<AcceptedLogicalAccountDecision>? integralAccountDecisions = null)
    {
        if (db.Database.IsRelational() && db.Database.CurrentTransaction is null)
            throw new InvalidOperationException("La definición de Identidad requiere una transacción de negocio.");
        if (personId <= 0) throw new InvalidOperationException("La definición no identifica a su Persona.");
        _db = db; PersonId = personId; Applying = applying; TaskId = taskId; EffectiveAt = effectiveAt; AccessScope = accessScope;
        ContinuationIds = continuationIds;
        IntegralAccountDecisions = integralAccountDecisions;
        IntegralAccountGroupId = integralAccountDecisions is { Count: > 0 } ? Guid.NewGuid() : null;
        _previous = db.PersonDefinitionExecution; db.PersonDefinitionExecution = this;
    }

    public void Dispose() => _db.PersonDefinitionExecution = _previous;
}
