using System.Diagnostics;
using System.Text.Json;
using System.Transactions;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Logging;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Infrastructure.Diagnostics;

internal static class CertificationPerformanceWriter
{
    internal const string EventStage = "PerformanceMeasured";

    internal static async Task<bool> TryWriteAsync(SataxisDbContext sourceDb, long campaignId, long runId,
        CertificationPerformanceReport report, ILogger logger)
    {
        var watch = Stopwatch.StartNew();
        try
        {
            // Nunca esperar una escritura independiente mientras el llamador mantiene
            // una transacción. Tampoco guardar entidades de negocio pendientes por medir.
            if (Transaction.Current is not null
                || sourceDb.Database.IsRelational() && sourceDb.Database.CurrentTransaction is not null)
            {
                Warn(logger, report.RunId, "Transacción de negocio todavía abierta");
                return false;
            }

            DbContextOptions<SataxisDbContext> options;
            if (sourceDb.Database.IsSqlServer())
            {
                // Conexión nueva, sin compartir DbConnection, transacción ni reintentos
                // del contexto de negocio. El diagnóstico tiene un presupuesto acotado.
                var connection = new SqlConnectionStringBuilder(sourceDb.Database.GetConnectionString())
                {
                    ConnectTimeout = 3
                };
                options = new DbContextOptionsBuilder<SataxisDbContext>()
                    .UseSqlServer(connection.ConnectionString, sql => sql.CommandTimeout(3)).Options;
            }
            else
            {
                options = (DbContextOptions<SataxisDbContext>)sourceDb.GetService<IDbContextOptions>();
            }

            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            await using var db = new SataxisDbContext(options);
            db.CertificationCampaignEvents.Add(new CertificationCampaignEvent
            {
                CertificationCampaignId = campaignId,
                CertificationCampaignRunId = runId,
                Stage = EventStage,
                Level = "Information",
                Message = "Medición de etapas de certificación registrada.",
                DetailsJson = JsonSerializer.Serialize(report)
            });
            await db.SaveChangesAsync(deadline.Token);
            try
            {
                logger.LogInformation("Medición de certificación {RunId} guardada en {ElapsedMilliseconds} ms.",
                    report.RunId, watch.Elapsed.TotalMilliseconds);
            }
            catch (Exception) { /* Un proveedor de logs no cambia el resultado del negocio. */ }
            return true;
        }
        catch (Exception error)
        {
            // Sin mensaje de excepción ni SQL: puede contener configuración sensible.
            Warn(logger, report.RunId, error.GetType().Name);
            return false;
        }
    }

    private static void Warn(ILogger logger, Guid runId, string reason)
    {
        try
        {
            logger.LogWarning("No se pudo guardar la medición de certificación {RunId}. Motivo: {Reason}. El resultado funcional se conserva.",
                runId, reason);
        }
        catch (Exception) { /* El diagnóstico nunca reemplaza el error original. */ }
    }
}
