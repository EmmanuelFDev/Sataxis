using System.Reflection;
using System.Text.Json;
using SATAxis.Application.Common;
using SATAxis.Application.Configuration;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class PersonNativeSqlReportTests
{
    [LiveSqlServerFact,Trait("Category","LiveSqlServer")]
    public async Task NativePagesMatchTheCanonicalPersonViewAndFilterColumnsBeforeCounting()
    {
        await using var fixture=new PartialUpdateSqlFixture();await fixture.InitializeAsync();
        await using var db=fixture.CreateContext();
        db.Add(new SystemParameter { Key=SystemTimeZoneParameter.Key,Value="UTC" });
        string[] names=["Ana","Ána","ana","","  ","Zoë","中"];
        string[] states=["Active","Inactive","Active ","active","Closed"];
        var people=Enumerable.Range(0,137).Select(i=>new Person { EmployeeNumber=$"N-{i:D3}",
            FirstName=names[i%names.Length],LastName=i%3==0?"":"Apellido "+(i%4),
            Email=i%4==0?"":$"n-{i:D3}@example.test",EmploymentStatus=states[i%states.Length],
            Notes=i%3==0?"Grupo sí":"Grupo no" }).ToArray();
        db.AddRange(people);await db.SaveChangesAsync();
        var company=new Company { Code="PN-COMP",Name="Empresa del alcance" };
        var type=new OrganizationUnitType { Code="PN-TYPE",Name="Tipo" };
        var position=new Position { Code="PN-POS",Name="Posición principal de prueba" };
        db.AddRange(company,type,position);await db.SaveChangesAsync();
        var unit=new OrganizationUnit { Code="PN-UNIT",Name="Unidad",OrganizationUnitTypeId=type.Id,CompanyId=company.Id };
        db.Add(unit);await db.SaveChangesAsync();
        var pair=new OrganizationUnitPosition { OrganizationUnitId=unit.Id,PositionId=position.Id };
        db.Add(pair);await db.SaveChangesAsync();
        db.AddRange(people.Take(30).Select((person,index)=>new PersonOrganizationalAssignment { PersonId=person.Id,
            OrganizationUnitPositionId=pair.Id,IsPrimary=true,ValidFrom=DateTimeOffset.UtcNow.AddDays(index<20?-1:1) }));
        await db.SaveChangesAsync();db.ChangeTracker.Clear();
        var reader = await PersonListReportTests.GrantReadAsync(db);
        var service=new ReportService(db,personCrud:new CrudService<Person>(db,null!),personBoundary:new PersonPublicBoundaryService(db),
            currentSysUser:reader);
        var canonical=typeof(ReportService).GetMethod("ReadPersonsListPageAsync",BindingFlags.NonPublic|BindingFlags.Instance)!;
        var presenter=typeof(ReportService).GetField("_valuePresenter",BindingFlags.NonPublic|BindingFlags.Instance)!.GetValue(service)!;
        var present=presenter.GetType().GetMethod("PresentRow")!;
        string[] columns=["nombre","notas","posicion_principal","legajo","email","tareas_pendientes","estado"];
        foreach(var sort in new[] { "nombre","legajo","email","estado","posicion_principal" })
        foreach(var direction in new[] { "asc","desc" })
        {
            var filters=new Dictionary<string,string> { ["sortBy"]=sort,["sortDir"]=direction,["selectedColumns"]=string.Join(',',columns) };
            var pending=(Task)canonical.Invoke(service,[filters,2,100,CancellationToken.None,true])!;
            await pending;
            var result=pending.GetType().GetProperty("Result")!.GetValue(pending)!;
            var rows=(IReadOnlyList<Dictionary<string,string>>)result.GetType().GetProperty("Rows")!.GetValue(result)!;
            var expected=rows.Select(row=>(IReadOnlyDictionary<string,string>)present.Invoke(presenter,["LIST_PERSONS",row,columns,TimeZoneInfo.Utc])!).ToArray();
            var actual=await service.QueryAsync(new("LIST_PERSONS",FiltersJson:JsonSerializer.Serialize(filters),Page:2,PageSize:100));
            Assert.Equal(137,actual.Total);Assert.Equal(37,actual.Items.Count);
            Assert.Equal(JsonSerializer.Serialize(expected),JsonSerializer.Serialize(actual.Items));
        }
        var filtered=await service.QueryAsync(new("LIST_PERSONS",FiltersJson:"""{"field_notas":"Grupo sí","sortBy":"legajo","sortDir":"desc","selectedColumns":"legajo,notas"}""",PageSize:100));
        Assert.Equal(46,filtered.Total);Assert.Equal(46,filtered.Items.Count);
        Assert.All(filtered.Items,row=>Assert.Equal("Grupo sí",row["notas"]));
        Assert.Equal("N-135",filtered.Items[0]["legajo"]);
        var exact=await service.QueryAsync(new("LIST_PERSONS",FiltersJson:"""{"column_legajo":"N-136","selectedColumns":"legajo"}""",PageSize:100));
        Assert.Equal(1,exact.Total);Assert.Equal("N-136",Assert.Single(exact.Items)["legajo"]);
        var empty=await service.QueryAsync(new("LIST_PERSONS",FiltersJson:"""{"field_notas":"Inexistente"}""",Page:99,PageSize:100));
        Assert.Equal(0,empty.Total);Assert.Empty(empty.Items);Assert.Equal(1,empty.Page);
        var scopeFilters=new Dictionary<string,string> { ["organizationScopeType"]="company",
            ["organizationScopeId"]=company.PublicId.ToString(),["selectedColumns"]="legajo,posicion_principal" };
        var scoped=await service.QueryAsync(new("LIST_PERSONS",FiltersJson:JsonSerializer.Serialize(scopeFilters),PageSize:100));
        Assert.Equal(20,scoped.Total);Assert.All(scoped.Items,row=>Assert.Equal(position.Name,row["posicion_principal"]));
        scopeFilters["organizationScopeId"]=Guid.NewGuid().ToString();
        Assert.Equal(0,(await service.QueryAsync(new("LIST_PERSONS",FiltersJson:JsonSerializer.Serialize(scopeFilters)))).Total);
        var byPosition=await service.QueryAsync(new("LIST_PERSONS",FiltersJson:JsonSerializer.Serialize(new {
            primaryPositionId=position.PublicId.ToString(),selectedColumns="legajo,posicion_principal" }),PageSize:100));
        Assert.Equal(20,byPosition.Total);
    }
}
