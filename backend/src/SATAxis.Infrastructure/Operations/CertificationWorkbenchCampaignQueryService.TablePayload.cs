using System.Text;
using System.Text.Json;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using SATAxis.Application.Certification;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Operations;

internal sealed partial class CertificationWorkbenchCampaignQueryService
{
    private static async Task<IReadOnlyList<CertificationCampaignTableRow>> ReadCampaignTablePayloadsAsync(
        SataxisDbContext context,string payload,SqlCommand command,CancellationToken ct)
    {
        using var budget=ReportReadBudget.Begin();
        var order=new List<long>();var bodies=new Dictionary<long,StringBuilder>();
        await using(var reader=await ReportReadBudget.ExecuteReaderAsync(command,ct))
            while(await reader.ReadAsync(ct))
            {
                var id=reader.GetInt64(0);order.Add(id);bodies.Add(id,new StringBuilder(reader.GetString(1)));
            }
        if(order.Count==0) return [];
        await using(var parts=new SqlCommand($"""
            SELECT p.Id,p.Body FROM {payload} p JOIN OPENJSON(@ids) WITH(Id bigint '$') s ON s.Id=p.Id ORDER BY p.Id,p.Part;
            """,(SqlConnection)context.Database.GetDbConnection(),(SqlTransaction?)context.Database.CurrentTransaction?.GetDbTransaction())
            {CommandTimeout=context.Database.GetCommandTimeout()??120})
        {
            parts.Parameters.AddWithValue("@ids",JsonSerializer.Serialize(order));
            await using var reader=await ReportReadBudget.ExecuteReaderAsync(parts,ct);
            while(await reader.ReadAsync(ct)) bodies[reader.GetInt64(0)].Append(reader.GetString(1));
        }
        return order.Select(id=>JsonSerializer.Deserialize<CertificationCampaignTableRow>(bodies[id].ToString(),TableJson)!).ToArray();
    }
}
