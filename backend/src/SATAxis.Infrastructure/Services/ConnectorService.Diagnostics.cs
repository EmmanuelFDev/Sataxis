using System.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using SATAxis.Application.Operations;

namespace SATAxis.Infrastructure.Services;

public sealed partial class ConnectorService
{
    public async Task<ConnectorRunDiagnosticView?> GetDiagnosticAsync(Guid runId, CancellationToken cancellationToken = default)
    {
        var connection = _db.Database.GetDbConnection();
        var opened = connection.State != ConnectionState.Open;
        if (opened) await _db.Database.OpenConnectionAsync(cancellationToken);
        try
        {
            await using var command = connection.CreateCommand();
            command.Transaction = _db.Database.CurrentTransaction?.GetDbTransaction();
            command.CommandTimeout = _db.Database.GetCommandTimeout() ?? 30;
            command.CommandText = """
                SELECT l.Level,l.DetailsJson
                FROM sataxis.ConnectorRunLog l
                JOIN sataxis.ConnectorRun r ON r.Id=l.ConnectorRunId
                WHERE r.PublicId=@runId AND r.IsDeleted=0 AND l.IsDeleted=0 AND l.Level=N'Error'
                ORDER BY l.Timestamp,l.Id;
                """;
            var parameter = command.CreateParameter(); parameter.ParameterName = "@runId";
            parameter.DbType = DbType.Guid; parameter.Value = runId; command.Parameters.Add(parameter);
            // El lector directo evita el búfer de resultados de la estrategia de
            // reintento EF. Sólo se mantiene el JSON del registro que se evalúa.
            await using var reader = await command.ExecuteReaderAsync(CommandBehavior.SequentialAccess, cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                if (reader.GetString(0) != "Error") continue;
                var diagnostic = ConnectorRunDiagnosticView.TryRead(reader.GetString(1), runId);
                if (diagnostic is not null)
                {
                    // Sin una transacción exterior, cortar el resultado pendiente
                    // evita que Dispose consuma todos los logs restantes.
                    if (command.Transaction is null) command.Cancel();
                    return diagnostic;
                }
            }
            return null;
        }
        finally { if (opened) await _db.Database.CloseConnectionAsync(); }
    }
}
