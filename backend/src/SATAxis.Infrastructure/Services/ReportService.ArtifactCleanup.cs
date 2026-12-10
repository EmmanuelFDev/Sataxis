using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using SATAxis.Application.Abstractions;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Infrastructure.Services;

public sealed partial class ReportService
{
    private async Task DiscardUnpublishedArtifactAsync(Guid reportId, string reference)
        => await UnpublishedReportArtifact.DiscardAsync(_db, _artifactStore!, reportId, reference, _logger);
}

internal static class UnpublishedReportArtifact
{
    internal static async Task DiscardAsync(SataxisDbContext db, IReportArtifactStore store, Guid reportId, string reference, ILogger? logger)
    {
        try
        {
            // Una respuesta de escritura puede haberse perdido después del commit.
            // Nunca borrar sin confirmar que el archivo no quedó referenciado.
            if (!await db.ReportRuns.AsNoTracking().IgnoreQueryFilters().AnyAsync(
                    row => row.PublicId == reportId && row.Content == reference, CancellationToken.None))
                await store.DeleteAsync(reference, CancellationToken.None);
        }
        catch (Exception error)
        {
            logger?.LogWarning(error, "No se pudo confirmar o retirar el archivo de un intento no publicado del reporte {ReportId}.", reportId);
        }
    }
}
