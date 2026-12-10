using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Services;

/// <summary>Datos de consulta y navegación del reporte, sin cargar su archivo ni la fotografía del PDF.</summary>
internal static class ReportRunMetadataQuery
{
    internal static IQueryable<ReportRun> Select(IQueryable<ReportRun> query) => query.Select(row => new ReportRun
    {
        Id = row.Id, PublicId = row.PublicId, RunNumber = row.RunNumber,
        ReportDefinitionId = row.ReportDefinitionId, ReportCode = row.ReportCode,
        Format = row.Format, Status = row.Status, ContentType = row.ContentType, ExportPurpose = row.ExportPurpose,
        RequestedAt = row.RequestedAt, CompletedAt = row.CompletedAt,
        DateFrom = row.DateFrom, DateTo = row.DateTo, FiltersJson = row.FiltersJson, Error = row.Error,
        CertificationRunPublicId = row.CertificationRunPublicId, ExportRequestId = row.ExportRequestId,
        ExportQueueItemPublicId = row.ExportQueueItemPublicId,
        ExportRequestedBySysUserPublicId = row.ExportRequestedBySysUserPublicId,
        IncludesRestrictedSections = row.IncludesRestrictedSections,
        CreatedAt = row.CreatedAt, UpdatedAt = row.UpdatedAt, DeletedAt = row.DeletedAt,
        CreatedBySysUserId = row.CreatedBySysUserId, UpdatedBySysUserId = row.UpdatedBySysUserId,
        DeletedBySysUserId = row.DeletedBySysUserId, IsDeleted = row.IsDeleted, RowVersion = row.RowVersion
    });
}
