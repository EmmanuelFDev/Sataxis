using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Common;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Services;

public sealed partial class ReportService
{
    private async Task<SqlProjectionSelection> PersonsNativeProjectionAsync(
        IReadOnlyDictionary<string,string> filters,bool exporting,CancellationToken ct)
    {
        var instant=ReportReadScope.EffectiveAt??DateTimeOffset.UtcNow;
        var listFilters=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase) { ["isDeleted"]="false" };
        var status=OptionalReportFilter(filters,"employmentStatus")??OptionalReportFilter(filters,"estado");
        if(!string.IsNullOrWhiteSpace(status)&&!status.Equals("all",StringComparison.OrdinalIgnoreCase))
            listFilters["employmentStatus"]=status;
        foreach(var filter in filters.Where(x=>PersonOrganizationScopeQueries.IsScopeFilter(x.Key)
            ||x.Key.Equals(PersonPrimaryPositionQueries.FilterName,StringComparison.OrdinalIgnoreCase)))
            listFilters[filter.Key]=filter.Value;
        var people=await CrudService<Person>.CreateFilteredListQueryAsync(_db,
            new PagedRequest(1,200,OptionalReportFilter(filters,"search"),Filters:listFilters),instant,ct);
        var assignments=PersonPrimaryPositionQueries.CurrentPrimaryAssignments(_db,instant);
        var projected=people.Select(person=>new {
            person.Id,person.PublicId,person.FirstName,person.LastName,person.EmployeeNumber,person.Notes,person.Email,person.EmploymentStatus,
            PrimaryPositionName=(from assignment in assignments
                join pair in _db.OrganizationUnitPositions.AsNoTracking() on assignment.OrganizationUnitPositionId equals pair.Id
                join position in _db.Positions.AsNoTracking() on pair.PositionId equals position.Id
                where assignment.PersonId==person.Id
                orderby assignment.ValidFrom descending,assignment.Id descending
                select position.Name).FirstOrDefault()
        });
        using var source=projected.CreateDbCommand();
        var parameters=source.Parameters.Cast<System.Data.Common.DbParameter>()
            .ToDictionary(x=>x.ParameterName,x=>(object?)x.Value);
        var firstBlank=ReportSqlTrim("e.FirstName")+"=N''";
        var lastBlank=ReportSqlTrim("e.LastName")+"=N''";
        var name=$"CASE WHEN {firstBlank} THEN CASE WHEN {lastBlank} THEN N'' ELSE e.LastName END WHEN {lastBlank} THEN e.FirstName ELSE e.FirstName+N' '+e.LastName END";
        var statusLabel="CASE "
            +string.Join(' ',new[] { "Active","Inactive","Terminated","Closed","Completed","Running","Pending" }
                .Select(value=>$"WHEN e.EmploymentStatus COLLATE Latin1_General_100_BIN2={ReportSqlLiteral(value)} AND DATALENGTH(e.EmploymentStatus)={value.Length*2} THEN {ReportSqlLiteral(StatusLabel(value))}"))
            +" ELSE e.EmploymentStatus END";
        var fields=new Dictionary<string,string> {
            ["__sort_id"]="CONVERT(nvarchar(32),e.Id)",["__public_id"]="LOWER(CONVERT(nvarchar(36),e.PublicId))",
            ["nombre"]=name,["notas"]="e.Notes",["posicion_principal"]="COALESCE(e.PrimaryPositionName,N'Sin posición principal')",
            ["legajo"]="e.EmployeeNumber",["email"]="e.Email",["estado"]=statusLabel,["tareas_pendientes"]="N''",["__sort_governance"]="N''",
            ["__first"]="e.FirstName",["__last"]="e.LastName",["__employee"]="e.EmployeeNumber",
            ["__position"]="e.PrimaryPositionName",["__status"]="e.EmploymentStatus"
        };
        var requested=(OptionalReportFilter(filters,"sortBy")??"nombre").Trim().ToLowerInvariant();
        var direction=OptionalReportFilter(filters,"sortDir")?.Equals("desc",StringComparison.OrdinalIgnoreCase)==true?"DESC":"ASC";
        string Text(string column)=>$"CASE WHEN {column} IS NULL OR {column}=N'' THEN 1 ELSE 0 END,{column} {direction}";
        var order=requested switch {
            "nombre" or "visiblename" or "fullname" or ""=>Text("__first")+","+Text("__last")+","+Text("__employee")+",TRY_CONVERT(bigint,__sort_id)",
            "posicion_principal" or "primaryposition"=>Text("__position")+$",__first {direction},__last {direction},__employee {direction},TRY_CONVERT(bigint,__sort_id)",
            "legajo" or "employeenumber"=>Text("legajo")+",TRY_CONVERT(bigint,__sort_id)",
            "email"=>Text("email")+",TRY_CONVERT(bigint,__sort_id)",
            "estado" or "employmentstatus"=>Text("__status")+",TRY_CONVERT(bigint,__sort_id)",
            "notas"=>CanonicalListSqlOrder("notas",filters),
            "tareas_pendientes" or "governance"=>CanonicalListSqlOrder("__sort_governance",filters),
            _=>throw new ArgumentException("La columna seleccionada no admite ordenamiento en el listado de Identidades.")
        };
        var query="SELECT "+string.Join(',',fields.Select(x=>x.Value+" AS "+ReportSqlName(x.Key)))+" FROM ("+source.CommandText+") e";
        var extra=filters.Where(x=>x.Key.StartsWith("column_",StringComparison.OrdinalIgnoreCase)||x.Key.StartsWith("field_",StringComparison.OrdinalIgnoreCase))
            .ToDictionary(x=>x.Key,x=>x.Value,StringComparer.OrdinalIgnoreCase);
        var selection=SelectProjection("LIST_PERSONS",new(query,fields.Keys.ToArray(),order,DefaultStagedListAggregates(fields.Keys.ToArray())),
            extra.Where(x=>!IsGovernanceColumnFilter(x.Key)).ToDictionary(x=>x.Key,x=>x.Value,StringComparer.OrdinalIgnoreCase),parameters);
        return await WithGovernanceProjectionAsync("LIST_PERSONS",nameof(Person),selection,filters,extra,exporting,ct);
    }
}
