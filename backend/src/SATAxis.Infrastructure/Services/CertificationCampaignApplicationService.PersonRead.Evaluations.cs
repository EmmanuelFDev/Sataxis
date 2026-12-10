using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Certification;
using SATAxis.Application.Connectors;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Services;

public sealed partial class CertificationCampaignApplicationService
{
    private async Task<Dictionary<long,CertificationEvaluation>> ReadPersonAccessEvaluationsAsync(PersonReadScope scope,
        long[] ids,bool metadata,CancellationToken ct,bool includeDiscovery=true)
    {
        var result=new Dictionary<long,CertificationEvaluation>();var cursor=0;var size=64;long characters=0;
        while(cursor<ids.Length)
        {
            using var ownedBudget=metadata?null:ReportReadBudget.Begin();
            var budget=ReportReadBudget.Current!;
            try
            {
                var batch=ids.Skip(cursor).Take(size).ToArray();
                var source=await ReadRunProjectionSourceBatchAsync(scope.Run,batch,scope.Contexts,scope.Applications,scope.Sources,ct,accessMetadata:metadata);
                var projected=CertificationRunItemViewProjector.Project(source).Evaluations.ToDictionary(value=>value.CertificationItemId!.Value);
                // Conservar las diferencias de presentación existentes: el detalle
                // nominal usa nombres actuales; la rama usa los nombres congelados.
                var connectors=scope.Branch is null?source.Items.Where(item=>string.IsNullOrWhiteSpace(projected[item.PublicId].ConnectorName))
                    .Select(CoverageConnectorId).Where(id=>id!=Guid.Empty).Distinct().ToArray():[];
                var names=connectors.Length==0?new Dictionary<Guid,string>():await _db.Connectors.IgnoreQueryFilters().AsNoTracking()
                    .Where(row=>connectors.Contains(row.PublicId)).ToDictionaryAsync(row=>row.PublicId,row=>row.Name,ct);
                var values=new Dictionary<long,CertificationEvaluation>(batch.Length);
                foreach(var item in source.Items)
                {
                    var value=projected[item.PublicId];
                    if(scope.Branch is null)
                    {
                        var discovery=CertificationDiscoveryPlatformResolver.Resolve(item,scope.Applications);
                        value=value with
                        {
                            TechnicalPlatformName=discovery?.TechnicalPlatformName??(item.TechnicalPlatformId.HasValue
                                ?source.TechnicalPlatforms.GetValueOrDefault(item.TechnicalPlatformId.Value)?.Name??"":""),
                            ApplicationName=item.BusinessApplicationId.HasValue?source.Applications.GetValueOrDefault(item.BusinessApplicationId.Value)?.Name??"":"",
                            ConnectorName=string.IsNullOrWhiteSpace(value.ConnectorName)?names.GetValueOrDefault(CoverageConnectorId(item),""):value.ConnectorName
                        };
                    }
                    values.Add(item.Id,value);
                }
                if(includeDiscovery&&scope.Branch?.BusinessApplicationId is not null) await AddPersonDiscoveryExplanationsAsync(scope,values,ct);
                var outputCharacters=values.Values.Sum(value=>(long)System.Text.Json.JsonSerializer.Serialize(value).Length);
                if(metadata) budget.Charge(outputCharacters*2L);
                else if(characters+outputCharacters>8_388_608) throw ReportReadBudget.Capacity();
                foreach(var value in values) result.Add(value.Key,value.Value);
                characters+=outputCharacters;cursor+=batch.Length;
            }
            catch(InvalidOperationException) when(!metadata&&budget.WindowExceeded&&size>1){size=Math.Max(1,size/2);}
        }
        return result;
    }

    private async Task AddPersonDiscoveryExplanationsAsync(PersonReadScope scope,Dictionary<long,CertificationEvaluation> values,CancellationToken ct)
    {
        var selected=values.Where(pair=>pair.Value.Expected&&pair.Value.AccessComparisonResult=="NotEvaluable"
            &&pair.Value.RecipientResolution is not null).Select(pair=>pair.Key).ToArray();
        if(selected.Length==0) return;
        // Acumular sólo la explicación de la ventana seleccionada. No retener
        // todas las evaluaciones de descubrimiento ni sus cuerpos de evidencia.
        var originals=selected.ToDictionary(id=>id,id=>values[id]);
        var seen=new Dictionary<long,HashSet<string>>();long cursor=0;var size=64;
        while(true)
        {
            using var budget=ReportReadBudget.Begin();
            try
            {
                var keys=new List<(long Id,long Ordinal)>(size);
                await using(var command=PersonQueryCommand($"""
                    SELECT TOP(@size) k.Id,k.Ordinal FROM {scope.Tables.AllItems} k
                    JOIN sataxis.CertificationItem i ON i.Id=k.Id
                    WHERE k.Ordinal>@cursor AND i.AccessKind=@kind AND i.BusinessApplicationId IS NULL ORDER BY k.Ordinal;
                    """,("@size",size),("@cursor",cursor),("@kind",CertificationAccessKinds.AccountDiscovery)))
                await using(var reader=await ReportReadBudget.ExecuteReaderAsync(command,ct))
                    while(await reader.ReadAsync(ct)) keys.Add((reader.GetInt64(0),reader.GetInt64(1)));
                if(keys.Count==0) break;
                var source=await ReadRunProjectionSourceBatchAsync(scope.Run,keys.Select(key=>key.Id).ToArray(),scope.Contexts,scope.Applications,scope.Sources,ct,accessMetadata:true);
                var discoveries=CertificationRunItemViewProjector.Project(source).Evaluations;
                var updates=new Dictionary<long,CertificationEvaluation>();
                foreach(var id in selected)
                {
                    var original=originals[id];var candidate=values[id];
                    foreach(var discovery in discoveries)
                    {
                        var cause=discovery.EvaluationExplanation;
                        if(string.IsNullOrWhiteSpace(cause)||original.EvaluationExplanation.Contains(cause,StringComparison.Ordinal)) continue;
                        if(seen.GetValueOrDefault(id)?.Contains(cause)==true) continue;
                        var expanded=CertificationHierarchyProjection.ExplainWithDiscovery(original,scope.Applications,[discovery]);
                        if(expanded==original.EvaluationExplanation) continue;
                        if(!seen.TryGetValue(id,out var causes)) seen[id]=causes=new(StringComparer.Ordinal);
                        causes.Add(cause);
                        candidate=candidate with{EvaluationExplanation=string.IsNullOrWhiteSpace(candidate.EvaluationExplanation)
                            ?cause:candidate.EvaluationExplanation+" "+cause};
                        if(candidate.EvaluationExplanation.Length*2L>ReportReadBudget.RowBytes) throw ReportReadBudget.Capacity();
                    }
                    if(candidate.EvaluationExplanation.Length*2L>ReportReadBudget.RowBytes) throw ReportReadBudget.Capacity();
                    updates[id]=candidate;
                }
                foreach(var pair in updates) values[pair.Key]=pair.Value;
                cursor=keys[^1].Ordinal;
            }
            catch(InvalidOperationException) when(budget.WindowExceeded&&size>1){size=Math.Max(1,size/2);}
        }
    }
}
