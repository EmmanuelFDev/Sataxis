using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using SATAxis.Application.Certification;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Services;

public sealed partial class CertificationCampaignApplicationService
{
    public Task<CertificationRunFindingPage?> GetRunFindingsAsync(Guid runId,CertificationRunFindingQuery query,
        CancellationToken cancellationToken=default)
        => SataxisEfTransaction.ExecuteReadOnlyAsync<CertificationRunFindingPage?>(_db,async ct=>
        {
            ValidateFindingQuery(query);
            var header=await FindReadRunHeaderAsync(runId,ct);
            if(header is null) return null;
            var contexts=await PrepareRunContextLookupAsync(header,ct);
            var rows=$"[#CertificationFindings_{Guid.NewGuid():N}]";
            try
            {
                var scope=await ReadRunTechnicalApplicationsAsync(header.Id,ct);
                await CreateRunFindingRowsAsync(rows,ct);
                await PrepareRunFindingRowsAsync(rows,header,contexts,scope,[],ct);
                return await ReadRunFindingPageAsync(rows,runId,query,ct);
            }
            finally
            {
                try { await using var drop=PersonQueryCommand("DROP TABLE IF EXISTS "+rows);drop.CommandTimeout=5;
                    await drop.ExecuteNonQueryAsync(CancellationToken.None); }
                catch(Exception error) when(error is DbException or InvalidOperationException) { }
                await DropPersonQueryTablesAsync(contexts);
            }
        },cancellationToken,_db.Database.CurrentTransaction?.GetDbTransaction().IsolationLevel??System.Data.IsolationLevel.Snapshot);

    private async Task CreateRunFindingRowsAsync(string rows,CancellationToken ct)
    {
        await using var create=PersonQueryCommand($"""
            CREATE TABLE {rows}(Ordinal bigint NOT NULL PRIMARY KEY,Id varchar(36) COLLATE Latin1_General_100_BIN2 NOT NULL,
                Body nvarchar(max) NOT NULL,Category nvarchar(20) COLLATE Latin1_General_100_BIN2 NOT NULL,
                CategoryOrder int NOT NULL,Criticality nvarchar(20) COLLATE Latin1_General_100_BIN2 NOT NULL,
                CriticalityLabel nvarchar(30) COLLATE Latin1_General_100_BIN2 NOT NULL,
                ApplicationId uniqueidentifier NULL,PersonId uniqueidentifier NULL,
                PersonLabel nvarchar(300) NOT NULL,PersonEmployeeNumber nvarchar(100) NOT NULL,StatusGroup int NOT NULL,
                SearchText nvarchar(max) COLLATE Latin1_General_100_BIN2 NOT NULL,
                PersonOrder varbinary(max) NOT NULL,ApplicationOrder varbinary(max) NOT NULL,
                ResultOrder varbinary(max) NOT NULL,RecommendationOrder varbinary(max) NOT NULL,
                CriticalityOrder varbinary(max) NOT NULL,StatusOrder varbinary(max) NOT NULL,
                CreatedOrder bigint NOT NULL,UpdatedOrder bigint NOT NULL,DueOrder bigint NOT NULL);
            """);
        await create.ExecuteNonQueryAsync(ct);
    }

    public Task<CertificationRunFindingPage?> GetPersonFindingsPageAsync(Guid runId,Guid personId,
        CertificationRunFindingQuery query,string? nodeKey=null,CancellationToken cancellationToken=default)
        =>SataxisEfTransaction.ExecuteReadOnlyAsync<CertificationRunFindingPage?>(_db,async ct=>
        {
            ValidateFindingQuery(query);
            var person=await PreparePersonReadScopeAsync(runId,personId,nodeKey,ct);
            if(person is null) return null;
            try
            {
                await CreateRunFindingRowsAsync(person.Tables.Rows,ct);
                await PrepareRunFindingRowsAsync(person.Tables.Rows,person.Run,person.Contexts,person.Applications,person.Sources,ct,
                    selectedItemsTable:person.Tables.Classified);
                return await ReadRunFindingPageAsync(person.Tables.Rows,runId,query,ct);
            }
            finally {await DropPersonReadScopeAsync(person);}
        },cancellationToken,_db.Database.CurrentTransaction?.GetDbTransaction().IsolationLevel??System.Data.IsolationLevel.Snapshot);

    private static void ValidateFindingQuery(CertificationRunFindingQuery query)
    {
        if(query.Category is not("all" or "access" or "account" or "unresolved"))
            throw new ArgumentException("El filtro de tipo de Desvío no es válido.");
        if(query.Criticality is not("all" or "Low" or "Medium" or "High" or "Critical"))
            throw new ArgumentException("El filtro de criticidad del Desvío no es válido.");
        if(query.Status is not("all" or "open" or "closed"))
            throw new ArgumentException("El filtro de estado del Desvío no es válido.");
        if(query.Grouping is not("type" or "criticality" or "person" or "none"))
            throw new ArgumentException("La agrupación de Desvíos no es válida.");
    }
}
