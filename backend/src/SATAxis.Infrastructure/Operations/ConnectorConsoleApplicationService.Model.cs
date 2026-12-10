using SATAxis.Infrastructure.Operations.ModelDefinitions;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Operations;

public sealed partial class ConnectorConsoleApplicationService
{
    internal const string ModelOperationVariant = "ConnectorModel";

    public async Task ApplyModelChangeByInternalTaskIdAsync(long taskId, CancellationToken ct = default)
    {
        var task = await ExecutionQueueDependencyQuery.ReadCommitted(_db).AsNoTracking().SingleAsync(x => x.Id == taskId && !x.IsDeleted, ct);
        var snapshot = await _db.AccessChangeEntitySnapshots.AsNoTracking().SingleAsync(x => x.ExecutionQueueItemId == taskId && !x.IsDeleted, ct);
        var id = await _db.Connectors.IgnoreQueryFilters().AsNoTracking().Where(x => x.Id == task.EntityId && !x.IsDeleted).Select(x => x.PublicId).SingleAsync(ct);
        var definition = GovernedModelDefinitionJson.Read<ConnectorDefinition>(snapshot.AfterJson, "Falta la definición aprobada del Conector.", ConsoleUpdateExecution.Json);
        var after = definition.ToRequest(GovernedModelUpdateIntent.ReadVersionForApplication(task, snapshot));
        var result = await UpdateCoreAsync(id, _ => after, ct, taskId);
        if ((int)result.Status >= 400) throw new InvalidOperationException("No se pudo aplicar el cambio aprobado del Conector. Revise su versión y dependencias.");
    }

    private async Task<string> ModelContextAsync(Connector entity, Guid? ownerId, long connectionId, CancellationToken ct)
    {
        var connection = await _db.TechnicalConnections.AsNoTracking().SingleAsync(x => x.Id == connectionId, ct);
        var owner = ownerId.HasValue ? await _db.Persons.AsNoTracking().SingleAsync(x => x.PublicId == ownerId, ct) : null;
        return JsonSerializer.Serialize(new { ConnectionId = connection.PublicId, ConnectionVersion = Convert.ToBase64String(connection.RowVersion),
            OwnerId = owner?.PublicId, OwnerVersion = owner is null ? null : Convert.ToBase64String(owner.RowVersion),
            AccountSourceRevision = entity.AccountSourceRevision }, ConsoleUpdateExecution.Json);
    }
}
