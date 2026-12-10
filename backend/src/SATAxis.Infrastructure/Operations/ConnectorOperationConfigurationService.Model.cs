using SATAxis.Infrastructure.Operations.ModelDefinitions;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Operations;

public sealed partial class ConnectorOperationConfigurationService
{
    internal const string ModelOperationVariant = "ConnectorOperationsModel";

    public async Task ApplyModelChangeByInternalTaskIdAsync(long taskId, CancellationToken ct = default)
    {
        var task = await ExecutionQueueDependencyQuery.ReadCommitted(_db).AsNoTracking().SingleAsync(x => x.Id == taskId && !x.IsDeleted, ct);
        var snapshot = await _db.AccessChangeEntitySnapshots.AsNoTracking().SingleAsync(x => x.ExecutionQueueItemId == taskId && !x.IsDeleted, ct);
        var id = await _db.Connectors.AsNoTracking().Where(x => x.Id == task.EntityId).Select(x => x.PublicId).SingleAsync(ct);
        var definition = GovernedModelDefinitionJson.Read<ConnectorOperationsDefinition>(snapshot.AfterJson, "Falta la configuración aprobada de las operaciones del Conector.", ConsoleUpdateExecution.Json);
        var after = definition.ToRequest(GovernedModelUpdateIntent.ReadVersionForApplication(task, snapshot), GovernedModelUpdateIntent.ReadReason(task));
        var result = await ReplaceCoreAsync(id, after, taskId, ct);
        if ((int)result.Status >= 400) throw new InvalidOperationException("No se pudo aplicar el cambio aprobado de operaciones del Conector. Revise su versión y dependencias.");
    }

    private static string OperationsJson(PutConnectorOperationsRequest value)
        => JsonSerializer.Serialize(ConnectorOperationsDefinition.From(value), ConsoleUpdateExecution.Json);

    internal async Task<string> ApplyLocalOperationsAsync(ModelChangeRequest request, CancellationToken ct)
    {
        var evidence = ModelDefinitionApplication.FromRequest(request);
        var id = await _db.Connectors.AsNoTracking().Where(x => x.Id == request.EntityId).Select(x => x.PublicId).SingleAsync(ct);
        var definition = GovernedModelDefinitionJson.Read<ConnectorOperationsDefinition>(evidence.AfterJson,
            "Falta la configuración aprobada de las operaciones del Conector.", ConsoleUpdateExecution.Json);
        var after = definition.ToRequest(Convert.FromBase64String(evidence.Version), evidence.OperationReason.Reason);
        var result = await ReplaceCoreAsync(id, after, null, ct, request);
        if (result.Status != UseCaseHttpStatus.Ok)
            throw new InvalidOperationException("No se pudo aplicar la configuración. Revise la versión y los trabajos activos del Conector.");
        var effective = await GetAsync(id, ct);
        return OperationsJson(new PutConnectorOperationsRequest { RowVersion = after.RowVersion,
            Operations = effective.Select(PutConnectorOperationRequest.From).OrderBy(x => x.OperationType).ToArray() });
    }

    private async Task<string> ModelContextAsync(Connector connector, CancellationToken ct)
    {
        var connection = await _db.TechnicalConnections.AsNoTracking().SingleAsync(x => x.Id == connector.TechnicalConnectionId, ct);
        return JsonSerializer.Serialize(new { ConnectionId = connection.PublicId, ConnectionVersion = Convert.ToBase64String(connection.RowVersion) }, ConsoleUpdateExecution.Json);
    }
}
