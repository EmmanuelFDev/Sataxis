using System.Data;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using SATAxis.Application.AccountDiscovery;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.AccountDiscovery;

public sealed partial class AccountDiscoveryService
{
    public Task<AccountDiscoveryCoveragePage> ReadCoveragePageAsync(Guid executionId,int page,int pageSize,string sortBy="",string sortDir="asc",CancellationToken cancellationToken=default)
    {
        if(page<1||pageSize is <1 or >100||sortBy is not("" or "personName" or "status" or "includedAccounts" or "message")
            ||sortDir is not("asc" or "desc")) throw new AccountNamePolicyException("La página u orden de Cobertura no son válidos.");
        return SataxisEfTransaction.ExecuteReadOnlyAsync(db,ct=>ReadDiscoveryCoverageCoreAsync(executionId,page,pageSize,sortBy,sortDir,ct),cancellationToken,
            db.Database.CurrentTransaction?.GetDbTransaction().IsolationLevel??IsolationLevel.Snapshot);
    }

    private async Task<AccountDiscoveryCoveragePage> ReadDiscoveryCoverageCoreAsync(Guid executionId,int page,int size,string sortBy,string sortDir,CancellationToken ct)
    {
        using var budget=ReportReadBudget.Begin();
        var id=await db.AccountDiscoveryExecutions.AsNoTracking().Where(row=>row.PublicId==executionId)
            .Select(row=>(long?)row.Id).SingleOrDefaultAsync(ct)??throw new KeyNotFoundException("No se encontró el descubrimiento solicitado.");
        int total;
        await using(var count=DiscoveryCommand("""
            SELECT CONVERT(bit,CASE WHEN ISJSON(e.PersonCoverageJson)=1 AND LEFT(LTRIM(e.PersonCoverageJson),1)=N'[' THEN 1 ELSE 0 END),
              (SELECT COUNT_BIG(*) FROM OPENJSON(CASE WHEN ISJSON(e.PersonCoverageJson)=1 THEN e.PersonCoverageJson ELSE N'[]' END))
            FROM sataxis.AccountDiscoveryExecution e WHERE e.Id=@id;
            """))
        {
            count.Parameters.AddWithValue("@id",id);
            await using var reader=await ReportReadBudget.ExecuteReaderAsync(count,ct);await reader.ReadAsync(ct);
            if(!reader.GetBoolean(0)) throw new AccountNamePolicyException("La captura de cobertura del descubrimiento no contiene una lista válida.");
            total=checked((int)reader.GetInt64(1));
        }
        page=Math.Min(page,Math.Max(1,(int)Math.Ceiling(total/(double)size)));
        var field=sortBy switch{"personName"=>"f.PersonName COLLATE Modern_Spanish_100_CI_AI","status"=>"f.Status COLLATE Modern_Spanish_100_CI_AI",
            "includedAccounts"=>"COALESCE(f.IncludedAccounts,0)","message"=>"f.Message COLLATE Modern_Spanish_100_CI_AI",_=>null};
        var order=field is null?"CONVERT(bigint,j.[key])":field+(sortDir=="desc"?" DESC":" ASC")+",CONVERT(bigint,j.[key])";
        await using var command=DiscoveryCommand($"""
            SELECT j.value FROM sataxis.AccountDiscoveryExecution e CROSS APPLY OPENJSON(e.PersonCoverageJson) j
              CROSS APPLY OPENJSON(j.value) WITH(PersonName nvarchar(max) '$.PersonName',Status nvarchar(max) '$.Status',
                IncludedAccounts int '$.IncludedAccounts',Message nvarchar(max) '$.Message') f
            WHERE e.Id=@id ORDER BY {order} OFFSET @offset ROWS FETCH NEXT @size ROWS ONLY;
            """);
        command.Parameters.AddWithValue("@id",id);command.Parameters.AddWithValue("@offset",checked((page-1)*size));command.Parameters.AddWithValue("@size",size);
        var rows=new List<AccountDiscoveryCoverage>(size);
        await using(var reader=await ReportReadBudget.ExecuteReaderAsync(command,ct))
            while(await reader.ReadAsync(ct)) rows.Add(Deserialize<AccountDiscoveryCoverage>(reader.GetString(0)));
        return new(rows,total,page,size);
    }

    private async Task<Dictionary<Guid,AccountDiscoveryPersonInput>> ReadDiscoveryPageInputsAsync(long executionId,Guid[] people,CancellationToken ct)
    {
        if(people.Length==0) return [];
        if(!db.Database.IsSqlServer())
        {
            var json=await db.AccountDiscoveryExecutions.AsNoTracking().Where(row=>row.Id==executionId).Select(row=>row.PersonInputsJson).SingleAsync(ct);
            return Deserialize<AccountDiscoveryPersonInput[]>(json).Where(row=>people.Contains(row.PersonId)).ToDictionary(row=>row.PersonId);
        }
        if(db.Database.GetDbConnection().State!=ConnectionState.Open) await db.Database.OpenConnectionAsync(ct);
        await using var command=DiscoveryCommand("""
            SELECT j.value FROM sataxis.AccountDiscoveryExecution e CROSS APPLY OPENJSON(e.PersonInputsJson) j
              JOIN OPENJSON(@people) WITH(Id uniqueidentifier '$') p ON p.Id=TRY_CONVERT(uniqueidentifier,JSON_VALUE(j.value,'$.PersonId'))
            WHERE e.Id=@id;
            """);
        command.Parameters.AddWithValue("@id",executionId);command.Parameters.AddWithValue("@people",JsonSerializer.Serialize(people));
        var rows=new Dictionary<Guid,AccountDiscoveryPersonInput>();
        await using var reader=await ReportReadBudget.ExecuteReaderAsync(command,ct);
        while(await reader.ReadAsync(ct))
        {
            var row=Deserialize<AccountDiscoveryPersonInput>(reader.GetString(0));
            if(!rows.TryAdd(row.PersonId,row)) throw new AccountNamePolicyException("La captura histórica contiene insumos repetidos para una Identidad candidata.");
        }
        return rows;
    }
}
