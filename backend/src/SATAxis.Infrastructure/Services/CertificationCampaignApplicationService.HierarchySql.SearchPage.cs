using System.Data;
using SATAxis.Application.Certification;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Services;

public sealed partial class CertificationCampaignApplicationService
{
    private async Task WriteHierarchyRouteOrderKeysAsync(HierarchyReadTables t,HierarchyRouteTables routes,CancellationToken ct)
    {
        string cursor="";
        while(true)
        {
            using var output=new DataTable();output.Columns.Add("PathKey",typeof(string));output.Columns.Add("ParentKey",typeof(string));
            output.Columns.Add("NameOrder",typeof(byte[]));output.Columns.Add("EmployeeOrder",typeof(byte[]));
            using var budget=ReportReadBudget.Begin();
            await using(var command=PersonQueryCommand($"""
                WITH paths AS(SELECT PathKey,ParentPath,Type,Name,Code,ROW_NUMBER() OVER(PARTITION BY PathKey ORDER BY Ordinal) firstPath
                    FROM {t.Placements})
                SELECT TOP(512) PathKey,ParentPath,Type,Name,Code FROM paths
                WHERE firstPath=1 AND PathKey>@cursor ORDER BY PathKey;
                """,("@cursor",cursor)))
            await using(var reader=await ReportReadBudget.ExecuteReaderAsync(command,ct))
            {
                while(await reader.ReadAsync(ct))
                {
                    var key=reader.GetString(0);var parent=reader.GetString(1);var person=reader.GetString(2)==CertificationHierarchyNodeTypes.Person;
                    output.Rows.Add(key,parent.Length==0?DBNull.Value:CertificationHierarchyProjection.NodeKey(parent),
                        person?HierarchyOrder(reader.GetString(3)):DBNull.Value,person?HierarchyOrder(reader.GetString(4)):DBNull.Value);
                    cursor=key;
                }
            }
            if(output.Rows.Count==0) break;
            await WritePersonQueryBatchAsync(routes.Orders,output,ct);
        }
    }

    private async Task<long> SelectHierarchyRouteNameGroupsAsync(HierarchyRouteTables routes,long offset,int size,CancellationToken ct)
    {
        // Nombre/legajo encabezan el orden canónico. Seleccionar sólo los grupos
        // que cruzan la página antes de armar cuerpos y órdenes de rutas completas.
        // Los empates conservan todas sus rutas: PathOrder/TraversalOrder deciden
        // después, sin aproximar la colación ni usar IDs como nuevo desempate.
        await using var command=PersonQueryCommand($"""
            DECLARE @selected TABLE(NameOrder varbinary(max) NOT NULL,EmployeeOrder varbinary(max) NOT NULL,BeforeRows bigint NOT NULL);
            WITH amounts AS(SELECT o.NameOrder,o.EmployeeOrder,COUNT_BIG(*) Amount
                FROM {routes.Pairs} r JOIN {routes.Orders} o ON o.PathKey=r.LeafKey GROUP BY o.NameOrder,o.EmployeeOrder),
            ranked AS(SELECT *,SUM(Amount) OVER(ORDER BY NameOrder,EmployeeOrder ROWS UNBOUNDED PRECEDING)-Amount BeforeRows FROM amounts)
            INSERT INTO @selected SELECT NameOrder,EmployeeOrder,BeforeRows FROM ranked
            WHERE BeforeRows<@offset+@size AND BeforeRows+Amount>@offset;
            DECLARE @before bigint=(SELECT COALESCE(MIN(BeforeRows),0) FROM @selected);
            DELETE r FROM {routes.Pairs} r JOIN {routes.Orders} o ON o.PathKey=r.LeafKey
            WHERE NOT EXISTS(SELECT 1 FROM @selected s WHERE s.NameOrder=o.NameOrder AND s.EmployeeOrder=o.EmployeeOrder);
            WITH leaves AS(SELECT LeafKey FROM {routes.Pairs} GROUP BY LeafKey),
            ancestors AS(SELECT leaves.LeafKey,o.PathKey,o.ParentKey FROM leaves JOIN {routes.Orders} o ON o.PathKey=leaves.LeafKey
                UNION ALL SELECT a.LeafKey,o.PathKey,o.ParentKey FROM ancestors a JOIN {routes.Orders} o ON o.PathKey=a.ParentKey)
            INSERT INTO {routes.Ancestors}(LeafKey,PathKey) SELECT LeafKey,PathKey FROM ancestors OPTION(MAXRECURSION 32767);
            SELECT @before;
            """,("@offset",offset),("@size",size));
        return (long)(await command.ExecuteScalarAsync(ct))!;
    }
}
