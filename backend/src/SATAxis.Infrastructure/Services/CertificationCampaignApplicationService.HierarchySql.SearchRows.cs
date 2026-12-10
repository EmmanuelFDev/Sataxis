using System.Data;
using System.Globalization;
using System.Text;
using System.Text.Json;
using SATAxis.Application.Certification;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Services;

public sealed partial class CertificationCampaignApplicationService
{
    private sealed record HierarchyRoutePart(long PairId,CertificationHierarchyBranch Branch,CertificationHierarchyBranch Platform,
        long AppOrdinal,long PlatformOrdinal,Guid PersonPublicId,string Suffix,string ParentSuffix,string Type,string Code,string Name,
        bool Additional,bool Children,long? PersonId,long? FirstPersonOrdinal,long ContextOrdinal,long PlacementOrdinal);

    private async Task WriteHierarchyRouteRowsAsync(HierarchyReadTables t,HierarchyRouteTables routes,PersonQueryTables contexts,CancellationToken ct)
    {
        using var output=new DataTable();output.Columns.Add("Id",typeof(long));output.Columns.Add("Body",typeof(string));
        foreach(var name in new[]{"NameOrder","EmployeeOrder","PathOrder"}) output.Columns.Add(name,typeof(byte[]));
        output.Columns.Add("TraversalOrder",typeof(string));
        long cursor=0;var size=128;
        while(true)
        {
            var parts=new List<HierarchyRoutePart>();
            using var budget=ReportReadBudget.Begin();
            try
            {
                await using var command=PersonQueryCommand($"""
                    WITH selected AS(SELECT TOP(@size) * FROM {routes.Pairs} WHERE Id>@cursor ORDER BY Id),
                    people AS(SELECT PersonId,MIN(Ordinal) Ordinal FROM {contexts.Keys} GROUP BY PersonId)
                    SELECT r.Id,b.Body,b.PlatformBody,b.Ordinal,b.PlatformOrdinal,p.PersonPublicId,p.Path,p.ParentPath,
                        p.Type,p.Code,p.Name,p.Additional,p.HasChildren,CASE WHEN p.Type='Person' THEN p.PersonId END,
                        p.FirstPersonOrdinal,p.ContextOrdinal,p.Ordinal
                    FROM selected r JOIN {t.Branches} b ON b.AppKey=r.AppKey
                    JOIN {routes.Ancestors} path ON path.LeafKey=r.LeafKey
                    CROSS APPLY(SELECT TOP(1) place.*,s.FirstOrdinal FirstPersonOrdinal,people.Ordinal ContextOrdinal
                        FROM {t.Placements} place JOIN people ON people.PersonId=place.PersonId
                        LEFT JOIN {t.States} s ON s.PersonId=place.PersonId AND s.AppKey=r.AppKey
                        WHERE place.PathKey=path.PathKey ORDER BY CASE WHEN s.FirstOrdinal IS NULL THEN 1 ELSE 0 END,
                            s.FirstOrdinal,people.Ordinal,place.Ordinal) p
                    ORDER BY r.Id,LEN(p.Path),p.Ordinal;
                    """,("@size",size),("@cursor",cursor));
                await using var reader=await ReportReadBudget.ExecuteReaderAsync(command,ct);
                while(await reader.ReadAsync(ct)) parts.Add(new(reader.GetInt64(0),
                    JsonSerializer.Deserialize<CertificationHierarchyBranch>(reader.GetString(1),PersonQueryJson)
                        ??throw new InvalidOperationException("La ruta no contiene su Aplicación."),
                    JsonSerializer.Deserialize<CertificationHierarchyBranch>(reader.GetString(2),PersonQueryJson)
                        ??throw new InvalidOperationException("La ruta no contiene su Plataforma."),
                    reader.GetInt64(3),reader.GetInt64(4),reader.GetGuid(5),reader.GetString(6),reader.GetString(7),reader.GetString(8),
                    reader.GetString(9),reader.GetString(10),reader.GetBoolean(11),reader.GetBoolean(12),reader.IsDBNull(13)?null:reader.GetInt64(13),
                    reader.IsDBNull(14)?null:reader.GetInt64(14),reader.GetInt64(15),reader.GetInt64(16)));
            }
            catch(InvalidOperationException) when(budget.WindowExceeded && size>1)
            { size=Math.Max(1,size/2);continue; }
            if(parts.Count==0) break;
            output.Clear();long characters=0;var retry=false;
            foreach(var group in parts.GroupBy(part=>part.PairId))
            {
                var first=group.First();var branch=first.Branch;var platform=first.Platform;
                var path=new List<HierarchyRouteNode>
                {
                    new(branch.PlatformKey,"",null,branch.PlatformKey,"",CertificationHierarchyNodeTypes.TechnicalPlatform,
                        platform.TechnicalPlatformCode,platform.TechnicalPlatformName,false,true,null,first.PlatformOrdinal),
                    new(branch.ApplicationKey,branch.PlatformKey,branch.ApplicationKey,branch.PlatformKey,"",CertificationHierarchyNodeTypes.Application,
                        branch.ApplicationCode,branch.ApplicationName,false,true,null,first.AppOrdinal)
                };
                var traversal=new StringBuilder();
                static string Number(long value)=>value.ToString("D20",CultureInfo.InvariantCulture);
                void Visit(bool additional,string name,string insertion)
                    =>traversal.Append(additional?'1':'0').Append(Convert.ToHexString(HierarchyOrder(name))).Append(insertion).Append(';');
                Visit(false,platform.TechnicalPlatformName,Number(first.PlatformOrdinal));
                Visit(false,branch.ApplicationName,Number(first.AppOrdinal));
                foreach(var part in group)
                {
                    path.Add(new(CertificationHierarchyProjection.NodeKey(branch.ApplicationPath+"/"+part.Suffix),
                        part.ParentSuffix.Length==0?branch.ApplicationKey:CertificationHierarchyProjection.NodeKey(branch.ApplicationPath+"/"+part.ParentSuffix),
                        branch.ApplicationKey,branch.PlatformKey,part.Suffix,part.Type,part.Code,part.Name,part.Additional,part.Children,part.PersonId,part.PlacementOrdinal));
                    Visit(part.Additional,part.Name,(part.FirstPersonOrdinal.HasValue?"0":"1")+Number(part.FirstPersonOrdinal??0)
                        +Number(part.ContextOrdinal)+Number(part.PlacementOrdinal));
                }
                var leaf=path[^1];
                if(leaf.Type!=CertificationHierarchyNodeTypes.Person) throw new InvalidOperationException("La ruta histórica no termina en una Persona.");
                var text=string.Join(" > ",path.Select(part=>part.Name));
                if(text.Length+path.Sum(part=>part.Suffix.Length+part.Code.Length)>1_048_576) throw ReportReadBudget.Capacity();
                var body=JsonSerializer.Serialize(new HierarchyRouteSeed(group.Last().PersonPublicId,path));
                characters+=body.Length+traversal.Length;
                if(characters>4_194_304)
                {
                    if(size==1) throw ReportReadBudget.Capacity();
                    size=Math.Max(1,size/2);retry=true;break;
                }
                output.Rows.Add(group.Key,body,HierarchyOrder(leaf.Name),HierarchyOrder(leaf.Code),HierarchyOrder(text),traversal.ToString());
            }
            if(retry) continue;
            await WritePersonQueryBatchAsync(routes.Rows,output,ct);
            cursor=parts[^1].PairId;
        }
    }
}
