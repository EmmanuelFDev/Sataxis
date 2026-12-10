using System.Net;
using System.Data.Common;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using SATAxis.Api.Controllers;
using SATAxis.Application.DynamicQueries;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class PersonOrganizationScopeSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public async Task OrganizationScopeStaysDeferredUntilSqlCountsOrReadsTheRequestedPage()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var company = new Company { Code="DEFER-A", Name="Empresa del alcance" };
        var otherCompany = new Company { Code="DEFER-B", Name="Otra empresa" };
        var type = new OrganizationUnitType { Code="DEFER-T", Name="Tipo" };
        var position = new Position { Code="DEFER-P", Name="Posición" };
        var instant = DateTimeOffset.UtcNow;
        Person[] people;
        OrganizationUnit root;
        await using (var setup=fixture.CreateContext())
        {
            setup.AddRange(company,otherCompany,type,position); await setup.SaveChangesAsync();
            root=new OrganizationUnit { Code="DEFER-R", Name="Raíz", CompanyId=company.Id, OrganizationUnitTypeId=type.Id };
            var other=new OrganizationUnit { Code="DEFER-O", Name="Ajena", CompanyId=otherCompany.Id, OrganizationUnitTypeId=type.Id };
            setup.AddRange(root,other); await setup.SaveChangesAsync();
            var child=new OrganizationUnit { Code="DEFER-C", Name="Descendiente", CompanyId=company.Id,
                OrganizationUnitTypeId=type.Id, ParentOrganizationUnitId=root.Id };
            setup.Add(child); await setup.SaveChangesAsync();
            var pairs=new[] { root,child,other }.Select(unit => new OrganizationUnitPosition { OrganizationUnitId=unit.Id,PositionId=position.Id }).ToArray();
            people=Enumerable.Range(0,140).Select(i => new Person { EmployeeNumber=$"DEFER-{i:D3}",FirstName="Persona",LastName=$"{i:D3}",
                EmploymentStatus="Active",CompanyId=i==137 ? otherCompany.Id : company.Id }).ToArray();
            setup.AddRange(pairs); setup.AddRange(people); await setup.SaveChangesAsync();
            for(var i=0;i<people.Length;i++)
                setup.Add(new PersonOrganizationalAssignment { PersonId=people[i].Id,
                    OrganizationUnitPositionId=pairs[i==137 ? 2 : i%2].Id,IsPrimary=true,
                    ValidFrom=i==138 ? instant.AddDays(1) : instant.AddDays(-1), ValidTo=i==139 ? instant : null });
            await setup.SaveChangesAsync();
        }
        var counter=new ScopeReadCounter();
        await using var db=new SataxisDbContext(new DbContextOptionsBuilder<SataxisDbContext>(fixture.Options).AddInterceptors(counter).Options);
        foreach(var (kind,id) in new[] { ("company",company.PublicId),("organizationUnit",root.PublicId) })
        {
            counter.Reads=0;
            var query=await PersonOrganizationScopeQueries.ApplyAsync(db.Persons.AsNoTracking(),db,
                new Dictionary<string,string> { [PersonOrganizationScopeQueries.TypeFilterName]=kind,
                    [PersonOrganizationScopeQueries.IdFilterName]=id.ToString() },instant,default);
            Assert.Equal(0,counter.Reads);
            Assert.Equal(137,await query.CountAsync());
            var page=await query.OrderBy(person => person.EmployeeNumber).Skip(100).Take(100).Select(person => person.PublicId).ToArrayAsync();
            Assert.Equal(people.Take(137).Skip(100).Select(person => person.PublicId),page);
            Assert.Equal(2,counter.Reads);
        }
        var onlyRoot=await PersonOrganizationScopeQueries.ApplyAsync(db.Persons.AsNoTracking(),db,
            new Dictionary<string,string> { [PersonOrganizationScopeQueries.TypeFilterName]="organizationUnit",
                [PersonOrganizationScopeQueries.IdFilterName]=root.PublicId.ToString(),
                [PersonOrganizationScopeQueries.IncludeDescendantsFilterName]="false" },instant,default);
        Assert.Equal(69,await onlyRoot.CountAsync());
    }

    private sealed class ScopeReadCounter : DbCommandInterceptor
    {
        internal int Reads;
        public override InterceptionResult<DbDataReader> ReaderExecuting(DbCommand command,CommandEventData eventData,InterceptionResult<DbDataReader> result)
        { Interlocked.Increment(ref Reads); return result; }
        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command,CommandEventData eventData,
            InterceptionResult<DbDataReader> result,CancellationToken cancellationToken=default)
        { Interlocked.Increment(ref Reads); return ValueTask.FromResult(result); }
    }

    [LiveSqlServerFact]
    [Trait("Category", "LiveConnector")]
    public async Task PersonCatalogScopesEffectiveAssignmentsBeforeFilteringSortingAndPaging()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var companies = new[] { new Company { Code = "SCOPE-A", Name = "Empresa A" }, new Company { Code = "SCOPE-B", Name = "Empresa B" } };
        var unitTypes = new[] { new OrganizationUnitType { Code = "SCOPE-T", Name = "Tipo" }, new OrganizationUnitType { Code = "SCOPE-DT", Name = "Tipo eliminado", IsDeleted = true } };
        var positions = new[] { new Position { Code = "SCOPE-P", Name = "Posición dentro del alcance" }, new Position { Code = "SCOPE-G", Name = "Posición global" }, new Position { Code = "SCOPE-DP", Name = "Posición eliminada", IsDeleted = true } };
        var names = new[] { "Ana", "Bruno", "Carla", "Daniela", "Vencida", "Programada", "Ajena", "Persona eliminada", "Combinación eliminada", "Unidad eliminada", "Tipo eliminado", "Posición eliminada", "Asignación eliminada", "Inactiva", "Sin empresa" };
        var people = names.Select((name, index) => new Person
        {
            FirstName = name, LastName = "Alcance", EmployeeNumber = $"SCOPE-{index:D2}",
            EmploymentStatus = index == 13 ? "Inactive" : "Active", IsDeleted = index == 7
        }).ToArray();
        var instant = DateTimeOffset.UtcNow;
        OrganizationUnit[] units;
        OrganizationUnitPosition[] pairs;
        await using (var setup = fixture.CreateContext())
        {
            setup.AddRange(companies);
            setup.AddRange(unitTypes);
            setup.AddRange(positions);
            setup.AddRange(people);
            await setup.SaveChangesAsync();
            units = Enumerable.Range(0, 7).Select(index => new OrganizationUnit
            {
                Code = $"SCOPE-U{index}", Name = $"Unidad {index}",
                CompanyId = index == 4 ? null : companies[index == 3 ? 1 : 0].Id,
                OrganizationUnitTypeId = unitTypes[index == 6 ? 1 : 0].Id,
                IsDeleted = index == 5,
                Status = index == 2 ? "Inactive" : "Active"
            }).ToArray();
            setup.AddRange(units);
            await setup.SaveChangesAsync();
            units[1].ParentOrganizationUnitId = units[0].Id;
            units[2].ParentOrganizationUnitId = units[1].Id;
            units[5].ParentOrganizationUnitId = units[0].Id;
            units[6].ParentOrganizationUnitId = units[0].Id;
            await setup.SaveChangesAsync();
            pairs = units.Select(unit => new OrganizationUnitPosition { OrganizationUnitId = unit.Id, PositionId = positions[0].Id })
                .Concat([
                    new OrganizationUnitPosition { OrganizationUnitId = units[3].Id, PositionId = positions[1].Id },
                    new OrganizationUnitPosition { OrganizationUnitId = units[0].Id, PositionId = positions[1].Id, IsDeleted = true },
                    new OrganizationUnitPosition { OrganizationUnitId = units[0].Id, PositionId = positions[2].Id }
                ]).ToArray();
            setup.AddRange(pairs);
            await setup.SaveChangesAsync();
            int[] pairIndexes = [0, 2, 1, 0, 0, 0, 3, 0, 8, 5, 6, 9, 0, 1, 4];
            setup.AddRange(people.Select((person, index) => new PersonOrganizationalAssignment
            {
                PersonId = person.Id, OrganizationUnitPositionId = pairs[pairIndexes[index]].Id,
                IsPrimary = index != 2, ValidFrom = index == 5 ? instant.AddDays(1) : instant.AddDays(-1),
                ValidTo = index == 4 ? instant : null, IsDeleted = index == 12
            }));
            setup.AddRange(
                new PersonOrganizationalAssignment { PersonId = people[2].Id, OrganizationUnitPositionId = pairs[7].Id, IsPrimary = true, ValidFrom = instant.AddDays(-1) },
                new PersonOrganizationalAssignment { PersonId = people[3].Id, OrganizationUnitPositionId = pairs[1].Id, IsPrimary = false, ValidFrom = instant });
            await setup.SaveChangesAsync();
        }
        await fixture.StartAsync(provider =>
        {
            var db = provider.GetRequiredService<SataxisDbContext>();
            return new PersonsController(crud: new CrudService<Person>(db, PartialUpdateSqlFixture.Audit(db)),
                dynamicQueries: null!, personBoundary: new PersonPublicBoundaryService(db), workspace: null!,
                impact: null!, agile: null!, accessTasks: null!, lifecycle: null!, integralCreation: null!, accessCatalogBoundary: null!);
        });
        fixture.SetRole(SysRoleCodes.SuperAdministrator);
        string Scope(string type, Guid id) => $"filter.organizationScopeType={type}&filter.organizationScopeId={id}";
        var rootScope = Scope("organizationUnit", units[0].PublicId);
        var expected = new[] { 0, 1, 2, 3, 13 }.Select(index => people[index].PublicId).ToArray();
        foreach (var direction in new[] { "asc", "desc" })
        {
            var ids = new List<Guid>();
            for (var page = 1; page <= 3; page++)
            {
                using var response = await fixture.Client.GetAsync($"api/persons?{rootScope}&page={page}&pageSize=2&sortBy=visibleName&sortDir={direction}");
                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
                using var payload = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
                Assert.Equal(5, payload.RootElement.GetProperty("total").GetInt32());
                ids.AddRange(payload.RootElement.GetProperty("items").EnumerateArray().Select(item => item.GetProperty("id").GetGuid()));
            }
            Assert.Equal(direction == "asc" ? expected : expected.Reverse(), ids);
        }
        foreach (var scope in new[] { rootScope, Scope("company", companies[0].PublicId) })
        {
            using var response = await fixture.Client.GetAsync($"api/persons?{scope}&filter.employmentStatus=Active&sortBy=visibleName&sortDir=asc");
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            using var payload = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            Assert.Equal(4, payload.RootElement.GetProperty("total").GetInt32());
            Assert.Equal(expected.Take(4), payload.RootElement.GetProperty("items").EnumerateArray().Select(item => item.GetProperty("id").GetGuid()));
        }
        using (var response = await fixture.Client.GetAsync($"api/persons?{rootScope}&search=Carla&filter.primaryPositionId={positions[1].PublicId}"))
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            using var payload = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            var person = Assert.Single(payload.RootElement.GetProperty("items").EnumerateArray());
            Assert.Equal(people[2].PublicId, person.GetProperty("id").GetGuid());
            Assert.Equal(positions[1].PublicId, person.GetProperty("primaryPosition").GetProperty("id").GetGuid());
        }
        foreach (var (scope, total) in new[] {
            (Scope("organizationUnit", units[2].PublicId), 1), (Scope("organizationUnit", units[4].PublicId), 1),
            (Scope("organizationUnit", units[5].PublicId), 0), (Scope("organizationUnit", Guid.NewGuid()), 0),
            (Scope("company", Guid.NewGuid()), 0) })
        {
            using var response = await fixture.Client.GetAsync($"api/persons?{scope}");
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            using var payload = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            Assert.Equal(total, payload.RootElement.GetProperty("total").GetInt32());
        }
        using (var response = await fixture.Client.GetAsync("api/persons?filter.isDeleted=false"))
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            using var payload = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            Assert.Equal(14, payload.RootElement.GetProperty("total").GetInt32());
        }
        foreach (var scope in new[] { "filter.organizationScopeType=organizationUnit", $"filter.organizationScopeId={units[0].PublicId}",
            "filter.organizationScopeType=organizationUnit&filter.organizationScopeId=123", Scope("invalid", units[0].PublicId), Scope("company", Guid.Empty) })
        {
            using var response = await fixture.Client.GetAsync($"api/persons?{scope}");
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }
        await using (var db = fixture.CreateContext())
        {
            var filtered = await PersonOrganizationScopeQueries.ApplyAsync(db.Persons.AsNoTracking(), db,
                new Dictionary<string, string> { [PersonOrganizationScopeQueries.TypeFilterName] = "organizationUnit", [PersonOrganizationScopeQueries.IdFilterName] = units[0].PublicId.ToString() },
                instant, default);
            Assert.Equal(expected.Order(), (await filtered.Select(person => person.PublicId).ToListAsync()).Order());
            var root = await db.OrganizationUnits.SingleAsync(unit => unit.Id == units[0].Id);
            root.ParentOrganizationUnitId = units[2].Id;
            await db.SaveChangesAsync();
        }
        using (var response = await fixture.Client.GetAsync($"api/persons?{rootScope}"))
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            using var payload = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            Assert.Equal(5, payload.RootElement.GetProperty("total").GetInt32());
        }
        fixture.SetRole(null);
        using var unauthorized = await fixture.Client.GetAsync($"api/persons?{rootScope}");
        Assert.Equal(HttpStatusCode.Unauthorized, unauthorized.StatusCode);
    }
}
