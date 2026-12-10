using Microsoft.EntityFrameworkCore;
using System.Text.Json;
using System.Runtime.CompilerServices;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Application.Operations;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Infrastructure.Persistence;

/// <summary>
/// Lee las propuestas confirmadas sin retener bloqueos de la cola hasta el cierre
/// de una transacción de negocio. La reserva y el progreso usan otra conexión.
/// </summary>
internal static class ExecutionQueueDependencyQuery
{
    /// <summary>Excluye propuestas retiradas y evaluaciones directas bloqueadas sin tareas derivadas.
    /// Las consultas de historial y las reservas físicas conservan todas sus filas.</summary>
    public static IQueryable<ExecutionQueueItem> BlockingModelOperations(this IQueryable<ExecutionQueueItem> query)
        => query.Where(x => !(x.Status == ExecutionQueueStatuses.Failed
                && x.JobType == ExecutionQueueTypes.AccessModelReconciliation
                && x.RequestSource == ApplicationConnectorAccountRecipientAccessService.DirectScopedReconciliationSource))
            .Where(x => x.WaitingReasonCode != OperationalRecoveryMetadata.WaitingReasonCode
            || (!x.EntitySequence.HasValue && x.JobType != ExecutionQueueTypes.AccessModelPersonReconciliation)
            || (x.Status != ExecutionQueueStatuses.Failed && x.Status != ExecutionQueueStatuses.Completed));

    // Bajo una transacción ajena puede haber filas sin confirmar. Un filtro LINQ no garantiza
    // un seek: estos índices evitan barrer esas filas para comprobar otra entidad o recurso.
    public static IQueryable<ExecutionQueueItem> ReadCommittedForEntity(SataxisDbContext db, string entityType, long entityId)
        => db.Database.IsSqlServer() && !ReportReadScope.IsActive
            ? db.ExecutionQueueItems.FromSqlInterpolated($"SELECT * FROM [sataxis].[ExecutionQueueItem] WITH (READCOMMITTED, FORCESEEK, INDEX(IX_ExecutionQueueItem_EntityIdentity)) WHERE EntityType={entityType} AND EntityId={entityId}")
            : db.ExecutionQueueItems.Where(x => x.EntityType == entityType && x.EntityId == entityId);

    public static IQueryable<ExecutionQueueItem> ReadCommittedForEntities(SataxisDbContext db, string entityType, IReadOnlyCollection<long> ids)
        => db.Database.IsSqlServer() && !ReportReadScope.IsActive
            ? db.ExecutionQueueItems.FromSqlInterpolated($"SELECT * FROM [sataxis].[ExecutionQueueItem] WITH (READCOMMITTED, FORCESEEK, INDEX(IX_ExecutionQueueItem_EntityIdentity)) WHERE EntityType={entityType} AND EntityId IN (SELECT value FROM OPENJSON({JsonSerializer.Serialize(ids)}) WITH (value bigint '$'))")
            // Recorrer las claves de la ventana y buscar cada entidad por índice
            // evita reinterpretar su JSON por cada raíz. Mantener los valores
            // parametrizados también evita una compilación EF8 por conjunto de IDs.
            : db.Database.IsSqlServer() && ReportReadScope.IsActive
                ? db.ExecutionQueueItems.FromSqlInterpolated($"""
                    SELECT q.*
                    FROM (SELECT DISTINCT value FROM OPENJSON({JsonSerializer.Serialize(ids)}) WITH(value bigint '$')) requested
                    INNER LOOP JOIN sataxis.ExecutionQueueItem q WITH(FORCESEEK,INDEX(IX_ExecutionQueueItem_EntityIdentity))
                        ON q.EntityType={entityType} AND q.EntityId=requested.value
                    """)
            : db.ExecutionQueueItems.Where(x => x.EntityType == entityType && x.EntityId.HasValue && ids.Contains(x.EntityId.Value));

    public static IQueryable<ExecutionQueueItem> ReadCommittedForIds(SataxisDbContext db, IReadOnlyCollection<long> ids)
        => db.Database.IsSqlServer() && !ReportReadScope.IsActive
            ? db.ExecutionQueueItems.FromSqlInterpolated($"SELECT * FROM [sataxis].[ExecutionQueueItem] WITH (READCOMMITTED, FORCESEEK, INDEX(PK_ExecutionQueueItem)) WHERE Id IN (SELECT value FROM OPENJSON({JsonSerializer.Serialize(ids)}) WITH (value bigint '$'))")
            : db.ExecutionQueueItems.Where(x => ids.Contains(x.Id));

    public static IQueryable<ExecutionQueueItem> ReadCommittedProposalReferences(SataxisDbContext db, FormattableString query)
    {
        if (ReportReadScope.IsActive)
        {
            // La lectura operativa libera sus bloqueos. El reporte conserva el
            // aislamiento de su transacción; sólo se retira READCOMMITTED.
            // Los valores interpolados siguen siendo parámetros independientes.
            var format = query.Format.Replace(
                "WITH (READCOMMITTED, FORCESEEK, INDEX(IX_ExecutionQueueItem_EntityIdentity))",
                "WITH (FORCESEEK, INDEX(IX_ExecutionQueueItem_EntityIdentity))", StringComparison.Ordinal);
            query = FormattableStringFactory.Create(format, query.GetArguments());
        }
        return db.ExecutionQueueItems.FromSqlInterpolated(query);
    }

    public static IQueryable<ExecutionQueueItem> ReadCommittedForParents(SataxisDbContext db, IReadOnlyCollection<long> ids)
        => db.Database.IsSqlServer() && !ReportReadScope.IsActive
            ? db.ExecutionQueueItems.FromSqlInterpolated($"SELECT * FROM [sataxis].[ExecutionQueueItem] WITH (READCOMMITTED, FORCESEEK, INDEX(IX_ExecutionQueueItem_ParentExecutionQueueItemId)) WHERE ParentExecutionQueueItemId IN (SELECT value FROM OPENJSON({JsonSerializer.Serialize(ids)}) WITH (value bigint '$'))")
            : db.ExecutionQueueItems.Where(x => x.ParentExecutionQueueItemId.HasValue && ids.Contains(x.ParentExecutionQueueItemId.Value));

    public static IQueryable<ExecutionQueueItemResource> ResourcesReadCommittedForTasks(SataxisDbContext db, IReadOnlyCollection<long> ids)
        => db.Database.IsSqlServer() && !ReportReadScope.IsActive
            ? db.ExecutionQueueItemResources.FromSqlInterpolated($"SELECT * FROM [sataxis].[ExecutionQueueItemResource] WITH (READCOMMITTED, FORCESEEK, INDEX(IX_ExecutionQueueItemResource_ExecutionQueueItemId)) WHERE ExecutionQueueItemId IN (SELECT value FROM OPENJSON({JsonSerializer.Serialize(ids)}) WITH (value bigint '$'))")
            : db.ExecutionQueueItemResources.Where(x => ids.Contains(x.ExecutionQueueItemId));

    public static IQueryable<ExecutionQueueItemResource> ResourcesReadCommittedForKey(SataxisDbContext db, string resourceKey)
        => db.Database.IsSqlServer() && !ReportReadScope.IsActive
            ? db.ExecutionQueueItemResources.FromSqlInterpolated($"SELECT * FROM [sataxis].[ExecutionQueueItemResource] WITH (READCOMMITTED, FORCESEEK, INDEX(IX_ExecutionQueueItemResource_ResourceKey_ResourceSequence)) WHERE ResourceKey={resourceKey} AND IsDeleted=0")
            : db.ExecutionQueueItemResources.Where(x => x.ResourceKey == resourceKey && !x.IsDeleted);

    public static IQueryable<ExecutionQueueItemResource> ResourcesReadCommitted(SataxisDbContext db)
        => db.Database.IsSqlServer() && !ReportReadScope.IsActive
            ? db.ExecutionQueueItemResources.FromSqlRaw(
                "SELECT * FROM [sataxis].[ExecutionQueueItemResource] WITH (READCOMMITTED)")
            : db.ExecutionQueueItemResources;

    public static IQueryable<ExecutionQueueItem> ReadCommitted(SataxisDbContext db)
    {
        // El bloqueo de registro del modelo y las filas de negocio protegen los
        // cambios de identidad. La cola no debe bloquear su propio heartbeat.
        // READCOMMITTED conserva todas las propuestas y no permite lecturas sucias;
        // usa versiones si RCSI está habilitado o libera los bloqueos de lectura
        // al terminar la consulta si RCSI está deshabilitado.
        // El seguimiento operativo usa READCOMMITTED; un reporte conserva su corte.
        return db.Database.IsSqlServer() && !ReportReadScope.IsActive
            ? db.ExecutionQueueItems.FromSqlRaw(
                "SELECT * FROM [sataxis].[ExecutionQueueItem] WITH (READCOMMITTED)")
            : db.ExecutionQueueItems;
    }
}
