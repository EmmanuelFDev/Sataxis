using System.Data;
using System.Text.Json;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using SATAxis.Application.Certification;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Services;

public sealed partial class CertificationCampaignApplicationService
{
    private static readonly JsonSerializerOptions PersonQueryJson=new() { PropertyNameCaseInsensitive=true };
    private static readonly CertificationPersonResultMetrics EmptyPersonMetrics=new CertificationPersonResultSemantics.Accumulator().Build();
    private sealed record PersonRunHeader(long Id,long? CompanyId,DateTimeOffset StartedAt);
    private sealed record PersonQueryTables(string Contexts,string Groups,string Metrics,string Keys)
    {
        internal bool Historical {get;init;}
        internal IEnumerable<string> All=>[Keys,Metrics,Groups,Contexts];
        internal static PersonQueryTables Create()
        {
            var suffix=Guid.NewGuid().ToString("N");
            return new($"[#CertPersonContexts_{suffix}]",$"[#CertPersonGroups_{suffix}]",
                $"[#CertPersonMetrics_{suffix}]",$"[#CertPersonKeys_{suffix}]");
        }
    }

    private SqlCommand PersonQueryCommand(string sql,params (string Name,object? Value)[] parameters)
    {
        var command=new SqlCommand(sql,(SqlConnection)_db.Database.GetDbConnection(),
            (SqlTransaction?)_db.Database.CurrentTransaction?.GetDbTransaction())
            { CommandTimeout=_db.Database.GetCommandTimeout()??120 };
        foreach(var (name,value) in parameters) command.Parameters.AddWithValue(name,value??DBNull.Value);
        return command;
    }

    private Task<CertificationPersonResultPage?> GetPersonResultsSqlAsync(Guid runId,CertificationPersonResultQuery query,CancellationToken ct)
        =>SataxisEfTransaction.ExecuteReadOnlyAsync<CertificationPersonResultPage?>(_db,async token=>
        {
            var administrator=await CanReadAcrossCompaniesAsync(token);
            var companyId=administrator ? null : await ResolveActorCompanyIdAsync(token);
            if(!administrator && !companyId.HasValue) return null;
            var header=await (from run in _db.CertificationCampaignRuns.AsNoTracking()
                join campaign in _db.CertificationCampaigns.AsNoTracking().IgnoreQueryFilters() on run.CertificationCampaignId equals campaign.Id
                where !run.IsDeleted && run.PublicId==runId && (administrator || campaign.CompanyId==companyId)
                select new PersonRunHeader(run.Id,campaign.CompanyId,run.StartedAt)).FirstOrDefaultAsync(token);
            if(header is null) return null;
            var tables=PersonQueryTables.Create();
            try
            {
                await CreatePersonQueryTablesAsync(tables,token);
                var historical=await PreparePersonContextsAsync(tables,header,token);
                await PreparePersonOutcomeGroupsAsync(tables,header.Id,token);
                await PreparePersonMetricRowsAsync(tables,token);
                historical=await PreparePersonQueryKeysAsync(tables,header,query,historical,token);
                return await ReadPersonQueryPageAsync(tables,runId,query,historical,token);
            }
            finally { await DropPersonQueryTablesAsync(tables); }
        },ct,_db.Database.CurrentTransaction?.GetDbTransaction().IsolationLevel??IsolationLevel.Snapshot);

    private async Task CreatePersonQueryTablesAsync(PersonQueryTables tables,CancellationToken ct)
    {
        await using var command=PersonQueryCommand($"""
            CREATE TABLE {tables.Contexts}(Ordinal bigint NOT NULL PRIMARY KEY,Body nvarchar(max) NOT NULL);
            CREATE TABLE {tables.Groups}(Ordinal bigint NOT NULL PRIMARY KEY,PersonId bigint NOT NULL,
                ComparisonResult nvarchar(max) NULL,AccessKind nvarchar(max) NULL,Reason nvarchar(max) NULL,ReasonType int NOT NULL,Amount bigint NOT NULL);
            CREATE TABLE {tables.Metrics}(PersonId bigint NOT NULL PRIMARY KEY,Body nvarchar(max) NOT NULL);
            CREATE TABLE {tables.Keys}(Ordinal bigint NOT NULL PRIMARY KEY,PersonId bigint NOT NULL,Status nvarchar(64) NOT NULL,
                Matches bit NOT NULL,Rank int NOT NULL,MissingA bit NOT NULL,A varbinary(max) NULL,
                MissingB bit NOT NULL,B varbinary(max) NULL,Instant datetimeoffset NULL);
            """);
        await command.ExecuteNonQueryAsync(ct);
    }

    private async Task DropPersonQueryTablesAsync(PersonQueryTables tables)
    {
        foreach(var table in tables.All)
        {
            try
            {
                await using var command=PersonQueryCommand("DROP TABLE IF EXISTS "+table+";");
                command.CommandTimeout=5; await command.ExecuteNonQueryAsync(CancellationToken.None);
            }
            catch { /* Un rollback o cierre también elimina las temporales; conservar el error original. */ }
        }
    }

    private async Task WritePersonQueryBatchAsync(string table,DataTable rows,CancellationToken ct)
    {
        if(rows.Rows.Count==0) return;
        using var copy=new SqlBulkCopy((SqlConnection)_db.Database.GetDbConnection(),SqlBulkCopyOptions.Default,
            (SqlTransaction?)_db.Database.CurrentTransaction?.GetDbTransaction()) { DestinationTableName=table,BulkCopyTimeout=120 };
        foreach(DataColumn column in rows.Columns) copy.ColumnMappings.Add(column.ColumnName,column.ColumnName);
        await copy.WriteToServerAsync(rows,ct);
        rows.Clear();
    }
}
