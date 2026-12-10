using SATAxis.Application.Certification;

namespace SATAxis.Infrastructure.Services;

public sealed partial class CertificationCampaignApplicationService
{
    private async Task<CertificationFindingSeverityCounts> ReadRunFindingSeveritiesAsync(long runId,CancellationToken ct)
    {
        // Misma prioridad y fallback que severityDistribution: casos existentes;
        // si no hay casos, accesos con hallazgo. No descargar cuerpos para cuatro conteos.
        await using var command=PersonQueryCommand("""
            DECLARE @hasCases bit=CASE WHEN EXISTS(SELECT 1 FROM sataxis.AccessDeviation d
                JOIN sataxis.CertificationItem i ON i.Id=d.CertificationItemId
                WHERE i.CertificationCampaignRunId=@run AND i.IsDeleted=0 AND d.IsDeleted=0) THEN 1 ELSE 0 END;
            WITH source AS(
                SELECT d.Severity Classification FROM sataxis.AccessDeviation d
                JOIN sataxis.CertificationItem i ON i.Id=d.CertificationItemId
                WHERE @hasCases=1 AND i.CertificationCampaignRunId=@run AND i.IsDeleted=0 AND d.IsDeleted=0
                UNION ALL
                SELECT i.Criticality FROM sataxis.CertificationItem i
                WHERE @hasCases=0 AND i.CertificationCampaignRunId=@run AND i.IsDeleted=0
                    AND CONVERT(varbinary(max),i.AccessKind) IN(CONVERT(varbinary(max),N'TechnicalRole'),CONVERT(varbinary(max),N'TechnicalPermission'))
                    AND CONVERT(varbinary(max),LOWER(i.AccessComparisonResult)) IN(CONVERT(varbinary(max),N'missing'),
                        CONVERT(varbinary(max),N'excess'),CONVERT(varbinary(max),N'forbidden'),
                        CONVERT(varbinary(max),N'orphan'),CONVERT(varbinary(max),N'unmapped'))
            ), normalized AS(SELECT LOWER(COALESCE(Classification,N'')) COLLATE Latin1_General_100_BIN2 Value FROM source),
            ranked AS(SELECT CASE WHEN Value LIKE N'%critical%' OR Value LIKE N'%crític%' THEN 4
                WHEN Value LIKE N'%high%' OR Value LIKE N'%alto%' OR Value LIKE N'%alta%' THEN 3
                WHEN Value LIKE N'%medium%' OR Value LIKE N'%medio%' OR Value LIKE N'%media%' THEN 2 ELSE 1 END Rank FROM normalized)
            SELECT COUNT_BIG(CASE WHEN Rank=4 THEN 1 END),COUNT_BIG(CASE WHEN Rank=3 THEN 1 END),
                COUNT_BIG(CASE WHEN Rank=2 THEN 1 END),COUNT_BIG(CASE WHEN Rank=1 THEN 1 END) FROM ranked;
            """,("@run",runId));
        await using var reader=await command.ExecuteReaderAsync(ct);
        await reader.ReadAsync(ct);
        return new(checked((int)reader.GetInt64(0)),checked((int)reader.GetInt64(1)),checked((int)reader.GetInt64(2)),checked((int)reader.GetInt64(3)));
    }
}
