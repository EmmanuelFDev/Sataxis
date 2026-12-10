using System.Data;
using System.Text.Json;
using SATAxis.Application.Certification;
using SATAxis.Application.Connectors;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Services;

public sealed partial class CertificationCampaignApplicationService
{
    private sealed record PersonReadTables(string AllItems,string Items,string Classified,string Rows)
    {
        internal IEnumerable<string> All=>[Rows,Classified,Items,AllItems];
        internal static PersonReadTables Create()
        {
            var id=Guid.NewGuid().ToString("N");
            return new($"[#PersonReadAll_{id}]",$"[#PersonReadItems_{id}]",$"[#PersonReadClasses_{id}]",$"[#PersonReadRows_{id}]");
        }
    }

    private sealed record PersonReadScope(Guid RunPublicId,PersonRunHeader Run,CertificationPersonContextSnapshot Person,string NodeKey,
        CertificationHierarchyBranch? Branch,PersonQueryTables Contexts,PersonReadTables Tables,
        IReadOnlyList<CertificationHierarchyTechnicalApplication> Applications,IReadOnlyList<CertificationEvidenceSourceResult> Sources);

    // El llamador mantiene Snapshot y retira el alcance en finally.
    private async Task<PersonReadScope?> PreparePersonReadScopeAsync(Guid runId,Guid personPublicId,string? nodeKey,CancellationToken ct)
    {
        var header=await FindReadRunHeaderAsync(runId,ct);
        if(header is null||personPublicId==Guid.Empty) return null;
        var contexts=await PrepareRunContextLookupAsync(header,ct);var t=PersonReadTables.Create();
        async Task<PersonReadScope?> Missing()
        { await DropPersonReadTablesAsync(t);await DropPersonQueryTablesAsync(contexts);return null; }
        try
        {
            CertificationPersonContextSnapshot? person=null;
            using(var budget=ReportReadBudget.Begin())
            {
                await using var command=PersonQueryCommand($"""
                    WITH people AS(SELECT PersonId,MIN(Ordinal) Ordinal FROM {contexts.Keys} GROUP BY PersonId)
                    SELECT TOP(1) c.Body FROM people JOIN {contexts.Contexts} c ON c.Ordinal=people.Ordinal
                    WHERE EXISTS(SELECT 1 FROM OPENJSON(c.Body) j WHERE UPPER(j.[key]) COLLATE Latin1_General_100_BIN2=N'PERSONPUBLICID'
                        AND j.[type]=1 AND TRY_CONVERT(uniqueidentifier,j.[value])=@person) ORDER BY c.Ordinal;
                    """,("@person",personPublicId));
                await using var reader=await ReportReadBudget.ExecuteReaderAsync(command,ct);
                if(await reader.ReadAsync(ct)) person=JsonSerializer.Deserialize<CertificationPersonContextSnapshot>(reader.GetString(0),PersonQueryJson);
            }
            if(person is null) return await Missing();
            var applications=await ReadRunTechnicalApplicationsAsync(header.Id,ct);
            var sources=await ReadOverviewEvidenceSourcesAsync(header.Id,ct);
            var key=nodeKey?.Trim()??"";
            var branch=key.Length==0?null:await ResolveHierarchyPersonBranchAsync(header.Id,key,person,applications,ct);
            if(key.Length>0&&branch is null) return await Missing();
            // CREATE sin parámetros conserva las temporales en el ámbito de la
            // conexión; sp_executesql retiraría al terminar sus propias tablas.
            await using(var create=PersonQueryCommand($"""
                CREATE TABLE {t.AllItems}(Id bigint NOT NULL PRIMARY KEY,Ordinal bigint NOT NULL,INDEX IX_Ordinal NONCLUSTERED(Ordinal));
                CREATE TABLE {t.Items}(Id bigint NOT NULL PRIMARY KEY,Ordinal bigint NOT NULL,SortRank int NULL,
                    NameOrder varbinary(max) NULL,AccountOrder varbinary(max) NULL,INDEX IX_Ordinal NONCLUSTERED(Ordinal));
                CREATE TABLE {t.Classified}(Id bigint NOT NULL PRIMARY KEY,IsAccess bit NOT NULL,IsFinding bit NOT NULL);
                """)) await create.ExecuteNonQueryAsync(ct);
            await using(var select=PersonQueryCommand($"""
                INSERT INTO {t.AllItems}(Id,Ordinal) SELECT Id,ROW_NUMBER() OVER(ORDER BY SequenceNumber,Id)
                    FROM sataxis.CertificationItem WHERE CertificationCampaignRunId=@run AND PersonId=@person AND IsDeleted=0;
                """,("@run",header.Id),("@person",person.PersonId))) await select.ExecuteNonQueryAsync(ct);
            var result=new PersonReadScope(runId,header,person,key,branch,contexts,t,applications,sources);
            if(branch is null)
            {
                await using var copy=PersonQueryCommand($"INSERT INTO {t.Items}(Id,Ordinal) SELECT Id,Ordinal FROM {t.AllItems};");
                await copy.ExecuteNonQueryAsync(ct);
            }
            else await SelectPersonBranchItemsAsync(result,ct);
            await ClassifyPersonReadItemsAsync(t,ct);
            return result;
        }
        catch {await DropPersonReadTablesAsync(t);await DropPersonQueryTablesAsync(contexts);throw;}
    }

    private async Task SelectPersonBranchItemsAsync(PersonReadScope scope,CancellationToken ct)
    {
        using var output=new DataTable();output.Columns.Add("Id",typeof(long));output.Columns.Add("Ordinal",typeof(long));
        output.Columns.Add("SortRank",typeof(int));output.Columns.Add("NameOrder",typeof(byte[]));output.Columns.Add("AccountOrder",typeof(byte[]));
        long cursor=0;var size=64;
        while(true)
        {
            output.Clear();using var budget=ReportReadBudget.Begin();
            try
            {
                var keys=new List<(long Id,long Ordinal)>(size);
                await using(var command=PersonQueryCommand($"SELECT TOP(@size) Id,Ordinal FROM {scope.Tables.AllItems} WHERE Ordinal>@cursor ORDER BY Ordinal;",
                    ("@size",size),("@cursor",cursor)))
                await using(var reader=await ReportReadBudget.ExecuteReaderAsync(command,ct))
                    while(await reader.ReadAsync(ct)) keys.Add((reader.GetInt64(0),reader.GetInt64(1)));
                if(keys.Count==0) break;
                var values=await ReadRunEvaluationBatchAsync(scope.Run,keys.Select(key=>key.Id).ToArray(),scope.Contexts,
                    scope.Applications,scope.Sources,ct,identityOnly:true);
                foreach(var key in keys)
                    if(CertificationHierarchyProjection.MatchesPersonBranch(values[key.Id].Evaluation,scope.Branch!,scope.Applications))
                    {
                        var value=values[key.Id].Evaluation;
                        output.Rows.Add(key.Id,key.Ordinal,CertificationHierarchyProjection.ComparisonRank(value.AccessComparisonResult),
                            OrphanTextKey(value.AccessDisplayName,false),OrphanTextKey(value.AccountName,false));
                    }
                await WritePersonQueryBatchAsync(scope.Tables.Items,output,ct);cursor=keys[^1].Ordinal;
            }
            catch(InvalidOperationException) when(budget.WindowExceeded&&size>1){size=Math.Max(1,size/2);}
        }
        // El proyector jerárquico anterior resuelve raíces causales en este
        // orden. Conservarlo evita cambiar IDs cuando varias causas empatan.
        await using var order=PersonQueryCommand($"""
            WITH ordered AS(SELECT Id,ROW_NUMBER() OVER(ORDER BY SortRank,NameOrder,AccountOrder,Ordinal) Position FROM {scope.Tables.Items})
            UPDATE target SET Ordinal=ordered.Position FROM {scope.Tables.Items} target JOIN ordered ON ordered.Id=target.Id;
            """);
        await order.ExecuteNonQueryAsync(ct);
    }

    private async Task ClassifyPersonReadItemsAsync(PersonReadTables t,CancellationToken ct)
    {
        using var output=new DataTable();output.Columns.Add("Id",typeof(long));output.Columns.Add("IsAccess",typeof(bool));output.Columns.Add("IsFinding",typeof(bool));
        long cursor=0;var size=1024;
        while(true)
        {
            output.Clear();long next=cursor;using var budget=ReportReadBudget.Begin();
            try
            {
                await using(var command=PersonQueryCommand($"""
                    SELECT TOP(@size) k.Id,k.Ordinal,i.AccessKind,i.AccessComparisonResult FROM {t.Items} k
                    INNER LOOP JOIN sataxis.CertificationItem i WITH(FORCESEEK) ON i.Id=k.Id
                    WHERE k.Ordinal>@cursor ORDER BY k.Ordinal;
                    """,("@size",size),("@cursor",cursor)))
                await using(var reader=await ReportReadBudget.ExecuteReaderAsync(command,ct))
                    while(await reader.ReadAsync(ct))
                    {
                        next=reader.GetInt64(1);output.Rows.Add(reader.GetInt64(0),
                            CertificationPersonIncidentProjector.IsAccess(reader.GetString(2)),CertificationPersonResultSemantics.IsFinding(reader.GetString(3)));
                    }
            }
            catch(InvalidOperationException) when(budget.WindowExceeded&&size>1){size=Math.Max(1,size/2);continue;}
            if(next==cursor) break;
            await WritePersonQueryBatchAsync(t.Classified,output,ct);cursor=next;
        }
    }

    private async Task DropPersonReadTablesAsync(PersonReadTables t)
    {
        foreach(var table in t.All)
            try
            {
                await using var command=PersonQueryCommand("DROP TABLE IF EXISTS "+table);command.CommandTimeout=5;
                await command.ExecuteNonQueryAsync(CancellationToken.None);
            }
            catch { /* Conservar el error original; el cierre de la conexión retira las temporales. */ }
    }

    private async Task DropPersonReadScopeAsync(PersonReadScope scope)
    {await DropPersonReadTablesAsync(scope.Tables);await DropPersonQueryTablesAsync(scope.Contexts);}
}
