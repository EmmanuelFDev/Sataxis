using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Operations;

/// <summary>La historia no bloquea mantenimiento; una ejecución activa conserva su configuración.</summary>
internal static class ConnectorConfigurationMaintenance
{
    internal const string RunningWorkMessage = "Hay una ejecución en curso que utiliza esta configuración. Espere a que finalice antes de guardar los parámetros o las credenciales.";

    // El editor llama dentro de su transacción serializable. Los estados terminales
    // y las tareas pendientes no impiden corregir una configuración inválida.
    internal static async Task<bool> HasRunningWorkAsync(SataxisDbContext db, long connectionId, long? connectorId, CancellationToken ct)
    {
        var connectors = db.Connectors.IgnoreQueryFilters()
            .Where(x => x.TechnicalConnectionId == connectionId && (!connectorId.HasValue || x.Id == connectorId.Value))
            .Select(x => x.Id);
        // La prueba LDAP puede esperar red. No retener bloqueos de progreso operativo
        // mientras la transacción de configuración conserva los bloqueos de negocio.
        var runs = db.Database.IsSqlServer()
            ? db.ConnectorRuns.FromSqlRaw("SELECT * FROM [sataxis].[ConnectorRun] WITH (READCOMMITTED)") : db.ConnectorRuns;
        var tasks = db.Database.IsSqlServer()
            ? db.AccessRemediationTasks.FromSqlRaw("SELECT * FROM [sataxis].[AccessRemediationTask] WITH (READCOMMITTED)") : db.AccessRemediationTasks;
        var discoveries = db.Database.IsSqlServer()
            ? db.AccountDiscoveryExecutions.FromSqlRaw("SELECT * FROM [sataxis].[AccountDiscoveryExecution] WITH (READCOMMITTED)") : db.AccountDiscoveryExecutions;
        var observationTasks = tasks.IgnoreQueryFilters()
            .Where(x => x.ConnectorId.HasValue && connectors.Contains(x.ConnectorId.Value)).Select(x => x.Id);
        return await runs.IgnoreQueryFilters().AnyAsync(x => connectors.Contains(x.ConnectorId)
                   && x.Status == ConnectorRunStatuses.Running, ct)
            || await tasks.IgnoreQueryFilters().AnyAsync(x => x.ConnectorId.HasValue
                   && connectors.Contains(x.ConnectorId.Value) && x.Status == AccessRemediationStatuses.Running, ct)
            || await discoveries.IgnoreQueryFilters().AnyAsync(x => connectors.Contains(x.ConnectorId)
                   && x.Status == "Reading", ct)
            || await ExecutionQueueDependencyQuery.ReadCommitted(db).IgnoreQueryFilters().AnyAsync(x => !x.IsDeleted
                   && x.JobType == ExecutionQueueTypes.AccessRemediationObservation && x.Status == ExecutionQueueStatuses.Running
                   && x.EntityType == nameof(AccessRemediationTask) && x.EntityId.HasValue
                   && observationTasks.Contains(x.EntityId.Value), ct);
    }
}
