using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Services;

public sealed partial class ReportService
{
    private sealed record CertificationSqlState(string Prefix, IReadOnlyDictionary<string, object?> Parameters)
    {
        internal string Table(string suffix) => ReportSqlName(Prefix + "_" + suffix);
        internal static readonly string[] Tables = ["Campaigns", "RequestedRun", "Items", "Runs", "Sources", "RawScopes", "Contexts", "Applications", "RunMetadata", "IdentityKeys", "SortKeys"];
    }

    // Preparación del proveedor especializado: claves y fuentes intermedias
    // comparten la conexión de la consulta de Certificación y sus hojas de detalle.
    private async Task<CertificationSqlState> PrepareCertificationKeysAsync(IReadOnlyDictionary<string, string> filters,
        DateTimeOffset? from, DateTimeOffset? to, CancellationToken ct)
    {
        var state = new CertificationSqlState("#Certification_" + Guid.NewGuid().ToString("N"), new Dictionary<string, object?>
        {
            ["@dateFrom"] = from, ["@dateTo"] = to,
            ["@campaignPublicId"] = TryGuidFilter(filters, "campaignId", "certificationCampaignId"),
            ["@runPublicId"] = TryGuidFilter(filters, "runId", "certificationCampaignRunId", "run")
        });
        try
        {
            var sql = $$"""
                CREATE TABLE {{state.Table("Campaigns")}}(Id bigint NOT NULL PRIMARY KEY);
                CREATE TABLE {{state.Table("RequestedRun")}}(Id bigint NOT NULL PRIMARY KEY,CampaignId bigint NOT NULL);
                CREATE TABLE {{state.Table("Items")}}(Id bigint NOT NULL PRIMARY KEY,RunId bigint NOT NULL,
                    PersonId bigint NULL,ApplicationId bigint NULL,PlatformId bigint NULL,DeviationId bigint NULL,RemediationId bigint NULL,
                    INDEX IX_CertificationCoverage NONCLUSTERED(RunId,PersonId,ApplicationId,PlatformId));
                CREATE TABLE {{state.Table("Runs")}}(Id bigint NOT NULL PRIMARY KEY);
                CREATE TABLE {{state.Table("Sources")}}(RunId bigint NOT NULL,Ordinal int NOT NULL,SourceKind int NOT NULL,RawJson nvarchar(max) NOT NULL,
                    MetaJson nvarchar(max) NOT NULL,ConnectorId uniqueidentifier NULL,Name nvarchar(max) NULL,
                    LooseAvailable bit NOT NULL DEFAULT(0),StrictAvailable bit NOT NULL DEFAULT(0),
                    PRIMARY KEY(RunId,Ordinal),INDEX IX_CertificationSource NONCLUSTERED(RunId,ConnectorId,Ordinal));
                CREATE TABLE {{state.Table("RawScopes")}}(RunId bigint NOT NULL,Kind int NOT NULL,Ordinal int NOT NULL,RawJson nvarchar(max) NOT NULL,
                    PRIMARY KEY(RunId,Kind,Ordinal));
                CREATE TABLE {{state.Table("Contexts")}}(RunId bigint NOT NULL,Ordinal int NOT NULL,PersonId bigint NOT NULL,
                    PersonName nvarchar(max) NOT NULL,EmployeeNumber nvarchar(max) NOT NULL,Organizations nvarchar(max) NOT NULL,
                    PrimaryPosition nvarchar(max) NOT NULL,Positions nvarchar(max) NOT NULL,LaborRoles nvarchar(max) NOT NULL,Hierarchies nvarchar(max) NOT NULL,IdentityKey nvarchar(max) NOT NULL,
                    PRIMARY KEY(RunId,Ordinal),INDEX IX_CertificationContext NONCLUSTERED(RunId,PersonId,Ordinal));
                CREATE TABLE {{state.Table("Applications")}}(RunId bigint NOT NULL,Ordinal int NOT NULL,ApplicationId bigint NOT NULL,PlatformId bigint NULL,
                    ApplicationName nvarchar(max) NOT NULL,PlatformName nvarchar(max) NOT NULL,ConnectorIdsJson nvarchar(max) NOT NULL,Available bit NOT NULL DEFAULT(0),
                    PRIMARY KEY(RunId,Ordinal),INDEX IX_CertificationApplication NONCLUSTERED(RunId,ApplicationId,PlatformId,Ordinal));
                CREATE TABLE {{state.Table("RunMetadata")}}(Id bigint NOT NULL PRIMARY KEY,PublicId uniqueidentifier NOT NULL,CampaignId bigint NOT NULL,
                    CampaignName nvarchar(max) NOT NULL,CampaignCode nvarchar(max) NOT NULL,Status nvarchar(64) NOT NULL,StatusLabel nvarchar(max) NOT NULL,
                    EvaluationVersion nvarchar(max) NOT NULL,StartedAt datetimeoffset NOT NULL,FinishedAt datetimeoffset NULL,CreatedAt datetimeoffset NOT NULL,
                    StartedLabel nvarchar(max) NOT NULL,FinishedLabel nvarchar(max) NOT NULL,CreatedLabel nvarchar(max) NOT NULL,
                    CampaignPublicId uniqueidentifier NULL,SourceNames nvarchar(max) NOT NULL DEFAULT(N''));
                """;
            // Un CREATE parametrizado se ejecutaría en sp_executesql: sus
            // temporales desaparecerían al volver. Crearlas en el ámbito de la
            // conexión y parametrizar sólo la carga posterior.
            await using (var create = ProjectionCommand(sql, new Dictionary<string, object?>())) await create.ExecuteNonQueryAsync(ct);
            sql = $$"""

                INSERT INTO {{state.Table("RequestedRun")}}(Id,CampaignId)
                SELECT r.Id,r.CertificationCampaignId FROM {{ReportSqlTable<CertificationCampaignRun>("r")}}
                WHERE @runPublicId IS NOT NULL AND r.PublicId=@runPublicId AND r.IsDeleted=0
                    AND(@campaignPublicId IS NULL OR EXISTS(SELECT 1 FROM {{ReportSqlTable<CertificationCampaign>("c")}}
                        WHERE c.Id=r.CertificationCampaignId AND c.PublicId=@campaignPublicId));

                INSERT INTO {{state.Table("Campaigns")}}(Id)
                SELECT c.Id FROM {{ReportSqlTable<CertificationCampaign>("c")}}
                WHERE(@runPublicId IS NOT NULL AND EXISTS(SELECT 1 FROM {{state.Table("RequestedRun")}} r WHERE r.CampaignId=c.Id))
                    OR(@runPublicId IS NULL AND @campaignPublicId IS NOT NULL AND c.PublicId=@campaignPublicId)
                    OR(@runPublicId IS NULL AND @campaignPublicId IS NULL AND(@dateFrom IS NULL OR c.CreatedAt>=@dateFrom) AND(@dateTo IS NULL OR c.CreatedAt<=@dateTo));

                INSERT INTO {{state.Table("Items")}}(Id,RunId,PersonId,ApplicationId,PlatformId,DeviationId,RemediationId)
                SELECT i.Id,i.CertificationCampaignRunId,COALESCE(i.PersonId,d.PersonId,r.PersonId,a.PersonId),
                    COALESCE(i.BusinessApplicationId,d.BusinessApplicationId,r.BusinessApplicationId),
                    COALESCE(i.TechnicalPlatformId,d.TechnicalPlatformId,r.TechnicalPlatformId),d.Id,r.Id
                FROM {{ReportSqlTable<CertificationItem>("i")}}
                LEFT JOIN {{ReportSqlTable<Account>("a")}} ON a.Id=i.AccountId
                OUTER APPLY(SELECT TOP(1) d.Id,d.PersonId,d.BusinessApplicationId,d.TechnicalPlatformId
                    FROM {{ReportSqlTable<AccessDeviation>("d")}} WHERE d.IsDeleted=0 AND d.CertificationItemId=i.Id
                        AND(@dateFrom IS NULL OR d.CreatedAt>=@dateFrom) AND(@dateTo IS NULL OR d.CreatedAt<=@dateTo)
                    ORDER BY d.CreatedAt DESC,d.Id DESC) d
                OUTER APPLY(SELECT TOP(1) r.Id,r.PersonId,r.BusinessApplicationId,r.TechnicalPlatformId
                    FROM {{ReportSqlTable<AccessRemediationTask>("r")}} WHERE r.IsDeleted=0 AND r.CertificationItemId=i.Id
                        AND(@dateFrom IS NULL OR r.CreatedAt>=@dateFrom) AND(@dateTo IS NULL OR r.CreatedAt<=@dateTo)
                    ORDER BY r.CreatedAt DESC,r.Id DESC) r
                WHERE i.IsDeleted=0 AND((@runPublicId IS NOT NULL AND EXISTS(SELECT 1 FROM {{state.Table("RequestedRun")}} q WHERE q.Id=i.CertificationCampaignRunId))
                    OR(@runPublicId IS NULL AND EXISTS(SELECT 1 FROM {{state.Table("Campaigns")}} c WHERE c.Id=i.CertificationCampaignId))
                    OR(@runPublicId IS NULL AND @campaignPublicId IS NULL AND NOT EXISTS(SELECT 1 FROM {{state.Table("Campaigns")}})
                        AND(@dateFrom IS NULL OR i.CreatedAt>=@dateFrom) AND(@dateTo IS NULL OR i.CreatedAt<=@dateTo)));

                INSERT INTO {{state.Table("Runs")}}(Id)
                SELECT r.Id FROM {{ReportSqlTable<CertificationCampaignRun>("r")}}
                WHERE EXISTS(SELECT 1 FROM {{state.Table("Items")}} i WHERE i.RunId=r.Id)
                    OR EXISTS(SELECT 1 FROM {{state.Table("RequestedRun")}} q WHERE q.Id=r.Id);

                INSERT INTO {{state.Table("Sources")}}(RunId,Ordinal,SourceKind,RawJson,MetaJson)
                SELECT r.Id,CONVERT(int,source.[key]),source.type,CASE WHEN source.type=0 THEN N'null' ELSE source.value END,
                    CASE WHEN source.type=5 THEN JSON_MODIFY(JSON_MODIFY(JSON_MODIFY(JSON_MODIFY(source.value,
                        '$.AbsenceAccountIds',NULL),'$.absenceAccountIds',NULL),'$.ConfirmedAbsentAccounts',NULL),'$.confirmedAbsentAccounts',NULL)
                        ELSE N'null' END
                FROM {{state.Table("Runs")}} selected JOIN {{ReportSqlTable<CertificationCampaignRun>("r")}} ON r.Id=selected.Id
                CROSS APPLY OPENJSON(CASE WHEN ISJSON(r.EvidenceSourcesJson)=1 AND LEFT(LTRIM(REPLACE(REPLACE(REPLACE(r.EvidenceSourcesJson,
                    NCHAR(9),N''),NCHAR(10),N''),NCHAR(13),N'')),1)=N'[' THEN r.EvidenceSourcesJson ELSE N'[]' END) source;

                INSERT INTO {{state.Table("RawScopes")}}(RunId,Kind,Ordinal,RawJson)
                SELECT r.Id,CASE WHEN property.[key] COLLATE Latin1_General_100_CI_AS=N'personContexts' THEN 0 ELSE 1 END,
                    CONVERT(int,element.[key]),CASE WHEN element.type=0 THEN N'null' ELSE element.value END
                FROM {{state.Table("Runs")}} selected JOIN {{ReportSqlTable<CertificationCampaignRun>("r")}} ON r.Id=selected.Id
                CROSS APPLY OPENJSON(CASE WHEN ISJSON(r.ScopeSnapshotJson)=1 THEN r.ScopeSnapshotJson ELSE N'{}' END) property
                CROSS APPLY OPENJSON(CASE WHEN property.type=4 THEN property.value ELSE N'[]' END) element
                WHERE property.[key] COLLATE Latin1_General_100_CI_AS IN(N'personContexts',N'technicalScopeApplications');
                """;
            await using var command = ProjectionCommand(sql, state.Parameters);
            await command.ExecuteNonQueryAsync(ct);
            return state;
        }
        catch { await DropCertificationTablesAsync(state); throw; }
    }

    private async ValueTask DropCertificationTablesAsync(CertificationSqlState state)
    {
        try
        {
            await using var command = ProjectionCommand(string.Join(";", CertificationSqlState.Tables.Reverse().Select(name => "DROP TABLE IF EXISTS " + state.Table(name))) + ";",
                new Dictionary<string, object?>());
            command.CommandTimeout = 5;
            await command.ExecuteNonQueryAsync(CancellationToken.None);
        }
        catch { /* El rollback o cierre de la conexión elimina las temporales restantes. */ }
    }
}
