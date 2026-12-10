using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Configuration;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Services;

public sealed partial class EnterpriseConfigurationService
{
    public async Task<IReadOnlyList<ExternalDirectoryConnectionOptionDto>> GetExternalDirectoryConnectionsAsync(CancellationToken cancellationToken = default)
    {
        var pending = ExecutionQueueDependencyQuery.ReadCommitted(_db).Where(x => x.EntityType == nameof(TechnicalConnection)
            && x.OperationType == ExecutionOperationTypes.Delete && !x.IsDeleted
            && (x.Status == ExecutionQueueStatuses.Queued || x.Status == ExecutionQueueStatuses.Scheduled
                || x.Status == ExecutionQueueStatuses.Running || x.Status == ExecutionQueueStatuses.Paused || x.Status == ExecutionQueueStatuses.Retry));
        var connections = await _db.TechnicalConnections.AsNoTracking().Where(x => x.Type == TechnicalConnectionTypes.ActiveDirectoryLdap
            && x.Status == "Active" && !pending.Any(task => task.EntityId == x.Id)).OrderBy(x => x.Name).ThenBy(x => x.Code).ToListAsync(cancellationToken);
        var options = new List<ExternalDirectoryConnectionOptionDto>();
        foreach (var connection in connections)
        {
            try
            {
                var resolved = await ExternalDirectoryConfiguration.LoadOptionsAsync(_db, _secretProtector,
                    new(connection.PublicId, false, "", true, false, ""), cancellationToken, connection, includeSecrets: false);
                options.Add(new(connection.PublicId, connection.Code, connection.Name, resolved.Server, resolved.Port,
                    resolved.UseSsl, resolved.AuthenticationType, resolved.Domain, resolved.BindCredentialConfigured));
            }
            catch (ValidationException) { /* Una conexión incompleta no es elegible para autenticación. */ }
        }
        return options;
    }
}
