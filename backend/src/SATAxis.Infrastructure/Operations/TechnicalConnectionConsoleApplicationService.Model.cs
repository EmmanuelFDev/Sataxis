using SATAxis.Infrastructure.Operations.ModelDefinitions;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Infrastructure.Operations;

public sealed partial class TechnicalConnectionConsoleApplicationService
{
    internal const string ModelOperationVariant = "TechnicalConnectionModel";

    public async Task ApplyModelChangeByInternalTaskIdAsync(long taskId, CancellationToken ct = default)
    {
        var task = await ExecutionQueueDependencyQuery.ReadCommitted(_db).AsNoTracking().SingleAsync(x => x.Id == taskId && !x.IsDeleted, ct);
        var snapshot = await _db.AccessChangeEntitySnapshots.AsNoTracking().SingleAsync(x => x.ExecutionQueueItemId == taskId && !x.IsDeleted, ct);
        var id = await _db.TechnicalConnections.IgnoreQueryFilters().AsNoTracking().Where(x => x.Id == task.EntityId && !x.IsDeleted).Select(x => x.PublicId).SingleAsync(ct);
        var definition = GovernedModelDefinitionJson.Read<TechnicalConnectionDefinition>(snapshot.AfterJson, "Falta la definición aprobada de la Conexión Técnica.", ConsoleUpdateExecution.Json);
        var after = definition.ToRequest(GovernedModelUpdateIntent.ReadVersionForApplication(task, snapshot));
        var protectedCredentials = TechnicalConfigurationModelCommand.ReadProtectedCredentials(snapshot);
        if (protectedCredentials is not null)
            after = WithCredentials(after, JsonSerializer.Deserialize<Dictionary<string, string>>(_secrets.Unprotect(protectedCredentials))
                ?? throw new InvalidOperationException("Falta la propuesta protegida de credenciales."));
        var result = await UpdateCoreAsync(id, _ => after, ct, taskId);
        if ((int)result.Status >= 400) throw new InvalidOperationException("No se pudo aplicar el cambio aprobado de la Conexión Técnica. Revise su versión y dependencias.");
    }

    private async Task<string> ModelContextAsync(long connectionId, Guid connectionPublicId, long platformId, string? protectedCredentials, CancellationToken ct)
    {
        var platform = await _db.TechnicalPlatforms.AsNoTracking().SingleAsync(x => x.Id == platformId, ct);
        var directory = await ExternalDirectoryConfiguration.ReadStateAsync(_db, ct);
        var parameters = await _db.TechnicalConnectionParameters.AsNoTracking().Where(x => x.TechnicalConnectionId == connectionId)
            .OrderBy(x => x.Key).Select(x => new { x.Key, x.RowVersion }).ToArrayAsync(ct);
        return JsonSerializer.Serialize(new { PlatformId = platform.PublicId, PlatformVersion = Convert.ToBase64String(platform.RowVersion),
            DirectorySelected = directory.ConnectionId == connectionPublicId,
            ParameterVersions = parameters.Select(x => new { x.Key, RowVersion = Convert.ToBase64String(x.RowVersion) }),
            ProtectedCredentialsHash = protectedCredentials is null ? null : Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(protectedCredentials))) }, ConsoleUpdateExecution.Json);
    }
}
