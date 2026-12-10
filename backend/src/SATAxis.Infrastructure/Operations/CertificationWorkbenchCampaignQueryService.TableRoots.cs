using System.Text.Json;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Operations;

internal sealed partial class CertificationWorkbenchCampaignQueryService
{
    private async Task<IReadOnlyList<CertificationCampaign>> ReadCampaignTableRootsAsync(IQueryable<CertificationCampaign> query,CancellationToken ct)
    {
        var sql=_db is EfApplicationDataSession ef&&ef.Context.Database.IsSqlServer();
        var rows=await query.OrderByDescending(item=>item.CreatedAt).ThenBy(item=>item.Id).Select(item=>new CertificationCampaign
        {
            Id=item.Id,PublicId=item.PublicId,RowVersion=item.RowVersion,CreatedAt=item.CreatedAt,
            Code=item.Code,Name=item.Name,Status=item.Status,ScopeJson=sql?"{}":item.ScopeJson,
            StartDate=item.StartDate,EndDate=item.EndDate,CompanyId=item.CompanyId,OwnerPersonId=item.OwnerPersonId,
            VersionNumber=item.VersionNumber,Schedule=item.Schedule,RecurrenceFrequency=item.RecurrenceFrequency,
            RecurrenceWeekDay=item.RecurrenceWeekDay,RecurrenceDayMode=item.RecurrenceDayMode,
            RecurrenceDayOfMonth=item.RecurrenceDayOfMonth,RecurrenceWeekOrdinal=item.RecurrenceWeekOrdinal,
            RecurrenceMonthInterval=item.RecurrenceMonthInterval,RecurrenceMonth=item.RecurrenceMonth,
            RecurrenceStartLocal=item.RecurrenceStartLocal,RecurrenceEndLocalDate=item.RecurrenceEndLocalDate,
            RecurrenceMaxOccurrences=item.RecurrenceMaxOccurrences,RecurrenceRevision=item.RecurrenceRevision,
            RecurrenceGeneratedOccurrences=item.RecurrenceGeneratedOccurrences,RecurrenceStatus=item.RecurrenceStatus,
            NextOccurrenceAt=item.NextOccurrenceAt
        }).ToArrayAsync(ct);
        if(!sql||rows.Length==0) return rows;
        var context=((EfApplicationDataSession)_db).Context;
        if(context.Database.GetDbConnection().State!=System.Data.ConnectionState.Open) await context.Database.OpenConnectionAsync(ct);
        var byId=rows.ToDictionary(item=>item.Id);
        await using var command=new SqlCommand("""
            SELECT c.Id,JSON_VALUE(CASE WHEN ISJSON(c.ScopeJson)=1 THEN c.ScopeJson ELSE N'{}' END,'$.executionMode')
            FROM sataxis.CertificationCampaign c JOIN OPENJSON(@ids) WITH(Id bigint '$') selected ON selected.Id=c.Id;
            """,(SqlConnection)context.Database.GetDbConnection(),(SqlTransaction?)context.Database.CurrentTransaction?.GetDbTransaction())
            {CommandTimeout=context.Database.GetCommandTimeout()??120};
        command.Parameters.AddWithValue("@ids",JsonSerializer.Serialize(rows.Select(item=>item.Id)));
        await using var reader=await ReportReadBudget.ExecuteReaderAsync(command,ct);
        while(await reader.ReadAsync(ct))
            byId[reader.GetInt64(0)].ScopeJson=JsonSerializer.Serialize(new {executionMode=reader.IsDBNull(1)?null:reader.GetString(1)});
        return rows;
    }
}
