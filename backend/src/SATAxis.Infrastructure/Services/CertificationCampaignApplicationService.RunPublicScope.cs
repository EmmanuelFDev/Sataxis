using Microsoft.EntityFrameworkCore;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Services;

public sealed partial class CertificationCampaignApplicationService
{
    private async Task<string> ReadPublicRunScopeAsync(long runId,CancellationToken ct,bool executionModeOnly)
    {
        if(!_db.Database.IsSqlServer())
            return CertificationScopeSnapshotProjector.ToPublicJson(await _db.CertificationCampaignRuns.AsNoTracking()
                .Where(run=>run.Id==runId).Select(run=>run.ScopeSnapshotJson).SingleAsync(ct));

        // Mismo contrato público: retirar sólo las dos propiedades privadas,
        // sin descargar ni analizar todos los contextos históricos en .NET.
        // El cursor recorre dos nombres de propiedades, nunca las Personas.
        var sql=executionModeOnly?"""
            SELECT (SELECT JSON_VALUE(CASE WHEN ISJSON(ScopeSnapshotJson)=1 THEN ScopeSnapshotJson ELSE N'{}' END,
                '$.executionMode') executionMode FOR JSON PATH,WITHOUT_ARRAY_WRAPPER)
            FROM sataxis.CertificationCampaignRun WHERE Id=@run AND IsDeleted=0;
            """:"""
            DECLARE @scope nvarchar(max),@key nvarchar(4000);
            SELECT @scope=ScopeSnapshotJson FROM sataxis.CertificationCampaignRun WHERE Id=@run AND IsDeleted=0;
            IF ISJSON(@scope)=1 AND LEFT(LTRIM(@scope),1)=N'{' BEGIN
                DECLARE privateKeys CURSOR LOCAL FAST_FORWARD FOR
                    SELECT [key] FROM OPENJSON(@scope)
                    WHERE UPPER([key]) COLLATE Latin1_General_100_BIN2 IN(N'PERSONCONTEXTS',N'PERSONCONTEXTSCAPTUREDAT');
                OPEN privateKeys;
                FETCH NEXT FROM privateKeys INTO @key;
                WHILE @@FETCH_STATUS=0 BEGIN
                    SET @scope=JSON_MODIFY(@scope,N'$."'+STRING_ESCAPE(@key,'json')+N'"',NULL);
                    FETCH NEXT FROM privateKeys INTO @key;
                END;
                CLOSE privateKeys;
                DEALLOCATE privateKeys;
            END;
            SELECT COALESCE(NULLIF(LTRIM(RTRIM(@scope)),N''),N'{}');
            """;
        await using var command=PersonQueryCommand(sql,("@run",runId));
        await using var reader=await ReportReadBudget.ExecuteReaderAsync(command,ct);
        return await reader.ReadAsync(ct)?reader.GetString(0):"{}";
    }
}
