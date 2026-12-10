using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Data;

public static class SecurityMatrixRowQueries
{
    /// <summary>El inicio se incluye; el fin coincide con el cierre de su fuente justificante.</summary>
    public static IQueryable<SecurityMatrixRow> OperationallyEffectiveAt(
        this IQueryable<SecurityMatrixRow> query, DateTimeOffset effectiveAt)
        => query.Where(row => !row.IsDeleted
            && (row.Status == "" || row.Status == "Active" || row.Status == "Activo")
            && (!row.ValidFrom.HasValue || row.ValidFrom <= effectiveAt)
            && (!row.ValidTo.HasValue || row.ValidTo > effectiveAt));
}
