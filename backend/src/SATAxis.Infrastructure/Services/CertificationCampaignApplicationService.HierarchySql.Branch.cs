using System.Data;
using System.Text.Json;
using Microsoft.EntityFrameworkCore.Storage;
using SATAxis.Application.Certification;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Services;

public sealed partial class CertificationCampaignApplicationService
{
    // Resolver una rama no requiere sus evaluaciones, métricas ni árbol completo.
    // El llamador ya autorizó la ejecución y obtuvo la Persona histórica.
    private Task<CertificationHierarchyBranch?> ResolveHierarchyPersonBranchAsync(long runId,string nodeKey,
        CertificationPersonContextSnapshot person,IReadOnlyList<CertificationHierarchyTechnicalApplication> scope,CancellationToken ct)
        => SataxisEfTransaction.ExecuteReadOnlyAsync<CertificationHierarchyBranch?>(_db,async token=>
        {
            if(string.IsNullOrWhiteSpace(nodeKey)) return null;
            var t=HierarchyReadTables.Create();var empty=PersonQueryTables.Create();
            try
            {
                await CreateHierarchyTablesAsync(t,token);await CreatePersonQueryTablesAsync(empty,token);
                await WriteHierarchyBranchCatalogAsync(t,runId,scope,token);
                await ConsolidateHierarchyFactsAsync(t,empty,token);
                var suffixes=new List<string>();long characters=0;
                foreach(var placement in CertificationHierarchyProjection.DescribePlacementNodes(person))
                {
                    if(placement.Type!=CertificationHierarchyNodeTypes.Person) continue;
                    characters+=placement.Path.Length;
                    if(characters>1_048_576) throw ReportReadBudget.Capacity();
                    suffixes.Add(placement.Path);
                }
                long cursor=0;var size=128;
                while(true)
                {
                    var branches=new List<(long Ordinal,CertificationHierarchyBranch Branch,CertificationHierarchyBranch Platform)>(size);
                    using var budget=ReportReadBudget.Begin();
                    try
                    {
                        await using var command=PersonQueryCommand($"SELECT TOP(@size) Ordinal,Body,PlatformBody FROM {t.Branches} WHERE Ordinal>@cursor ORDER BY Ordinal;",
                            ("@size",size),("@cursor",cursor));
                        await using var reader=await ReportReadBudget.ExecuteReaderAsync(command,token);
                        while(await reader.ReadAsync(token)) branches.Add((reader.GetInt64(0),
                            JsonSerializer.Deserialize<CertificationHierarchyBranch>(reader.GetString(1),PersonQueryJson)
                                ??throw new InvalidOperationException("La rama no contiene una Aplicación válida."),
                            JsonSerializer.Deserialize<CertificationHierarchyBranch>(reader.GetString(2),PersonQueryJson)
                                ??throw new InvalidOperationException("La rama no contiene una Plataforma válida.")));
                    }
                    catch(InvalidOperationException) when(budget.WindowExceeded&&size>1){size=Math.Max(1,size/2);continue;}
                    if(branches.Count==0) return null;
                    foreach(var (_,branch,platform) in branches)
                        foreach(var suffix in suffixes)
                            if(CertificationHierarchyProjection.NodeKey(branch.ApplicationPath+"/"+suffix).Equals(nodeKey.Trim(),StringComparison.OrdinalIgnoreCase))
                                return branch with{TechnicalPlatformCode=platform.TechnicalPlatformCode,TechnicalPlatformName=platform.TechnicalPlatformName};
                    cursor=branches[^1].Ordinal;
                }
            }
            finally {await DropHierarchyTablesAsync(t);await DropPersonQueryTablesAsync(empty);}
        },ct,_db.Database.CurrentTransaction?.GetDbTransaction().IsolationLevel??IsolationLevel.Snapshot);

    private async Task WriteHierarchyBranchCatalogAsync(HierarchyReadTables t,long runId,
        IReadOnlyList<CertificationHierarchyTechnicalApplication> scope,CancellationToken ct)
    {
        using var output=new DataTable();output.Columns.Add("Ordinal",typeof(long));
        foreach(var name in new[]{"AppKey","PlatformKey","Body"}) output.Columns.Add(name,typeof(string));
        output.Columns.Add("AppOrder",typeof(byte[]));output.Columns.Add("PlatformOrder",typeof(byte[]));output.Columns.Add("Seed",typeof(bool));
        long seeded=0;
        void Add(CertificationHierarchyBranch branch,long ordinal)=>output.Rows.Add(ordinal,branch.ApplicationKey,branch.PlatformKey,
            JsonSerializer.Serialize(branch),HierarchyOrder(branch.ApplicationName),HierarchyOrder(branch.TechnicalPlatformName),true);
        foreach(var branch in CertificationHierarchyProjection.DescribeBranches(scope)) Add(branch,++seeded);
        await WritePersonQueryBatchAsync(t.Candidates,output,ct);
        // Sólo una clave por pareja de referencias. No leer el cuerpo del primer
        // Ítem para conocer el nombre o la existencia de una rama histórica.
        await using(var keys=PersonQueryCommand($"""
            WITH candidates AS(SELECT Id,ROW_NUMBER() OVER(ORDER BY SequenceNumber,Id) Ordinal,
                ROW_NUMBER() OVER(PARTITION BY TechnicalPlatformId,BusinessApplicationId ORDER BY SequenceNumber,Id) firstPair
                FROM sataxis.CertificationItem WHERE CertificationCampaignRunId=@run AND IsDeleted=0)
            INSERT INTO {t.ItemKeys}(Id,Ordinal) SELECT Id,Ordinal FROM candidates WHERE firstPair=1;
            """,("@run",runId))) await keys.ExecuteNonQueryAsync(ct);
        var platformNames=scope.Where(value=>value.TechnicalPlatformId.HasValue).GroupBy(value=>value.TechnicalPlatformId!.Value)
            .ToDictionary(group=>group.Key,group=>group.Select(value=>value.TechnicalPlatformName).FirstOrDefault(value=>!string.IsNullOrWhiteSpace(value))??"");
        var appNames=scope.GroupBy(value=>value.BusinessApplicationId)
            .ToDictionary(group=>group.Key,group=>group.Select(value=>value.ApplicationName).FirstOrDefault(value=>!string.IsNullOrWhiteSpace(value))??"");
        long cursor=0;var size=256;
        while(true)
        {
            var branches=new List<(long Ordinal,CertificationHierarchyBranch Branch)>();long next=cursor;
            using var budget=ReportReadBudget.Begin();
            try
            {
                await using var command=PersonQueryCommand($"""
                    SELECT TOP(@size) k.Ordinal,i.TechnicalPlatformId,i.BusinessApplicationId,p.Name,a.Name
                    FROM {t.ItemKeys} k INNER LOOP JOIN sataxis.CertificationItem i WITH(FORCESEEK) ON i.Id=k.Id
                    LEFT JOIN sataxis.TechnicalPlatform p ON p.Id=i.TechnicalPlatformId AND p.IsDeleted=0
                    LEFT JOIN sataxis.BusinessApplication a ON a.Id=i.BusinessApplicationId AND a.IsDeleted=0
                    WHERE k.Ordinal>@cursor ORDER BY k.Ordinal;
                    """,("@size",size),("@cursor",cursor));
                await using var reader=await ReportReadBudget.ExecuteReaderAsync(command,ct);
                while(await reader.ReadAsync(ct))
                {
                    next=reader.GetInt64(0);
                    var item=new CertificationItem{TechnicalPlatformId=reader.IsDBNull(1)?null:reader.GetInt64(1),
                        BusinessApplicationId=reader.IsDBNull(2)?null:reader.GetInt64(2)};
                    var evaluation=CertificationEvaluationProjector.Project(item) with
                    {
                        TechnicalPlatformName=CertificationRunItemViewProjector.HistoricalTechnicalPlatformName(item,
                            reader.IsDBNull(3)?null:new TechnicalPlatform{Name=reader.GetString(3)},platformNames),
                        ApplicationName=CertificationRunItemViewProjector.HistoricalApplicationName(item,
                            reader.IsDBNull(4)?null:new BusinessApplication{Name=reader.GetString(4)},appNames)
                    };
                    foreach(var target in CertificationHierarchyProjection.EvaluationTargets(evaluation,scope)) branches.Add((seeded+next,target.Branch));
                }
            }
            catch(InvalidOperationException) when(budget.WindowExceeded&&size>1){size=Math.Max(1,size/2);continue;}
            if(next==cursor) break;
            long characters=0;
            foreach(var (ordinal,branch) in branches)
            {
                Add(branch,ordinal);characters+=branch.ApplicationPath.Length+branch.ApplicationName.Length+branch.TechnicalPlatformName.Length;
                if(output.Rows.Count>=256||characters>=1_048_576){await WritePersonQueryBatchAsync(t.Candidates,output,ct);characters=0;}
            }
            await WritePersonQueryBatchAsync(t.Candidates,output,ct);cursor=next;
        }
    }
}
