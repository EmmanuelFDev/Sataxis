using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.VisualBasic.FileIO;
using SATAxis.Application.Configuration;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class OrganizationUnitTableSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public async Task OptionsExcludeDeepDescendantsAndKeepInactiveSelectedTypes()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var type = new OrganizationUnitType { Code = "TIPO", Name = "Tipo activo" };
        var inactive = new OrganizationUnitType { Code = "INACTIVO", Name = "Tipo inactivo", Status = "Inactive" };
        var reserved = new OrganizationUnitType { Code = "BORRADOR", Name = "Borrador", CreationPending = true };
        db.AddRange(type,inactive,reserved); await db.SaveChangesAsync();
        var chain = Enumerable.Range(0,125).Select(i => new OrganizationUnit { Code = $"U{i:D3}",Name = $"Unidad {i:D3}",OrganizationUnitTypeId = type.Id }).ToArray();
        db.AddRange(chain); await db.SaveChangesAsync();
        for (var i=1;i<chain.Length;i++) chain[i].ParentOrganizationUnitId = chain[i-1].Id;
        var other = new OrganizationUnit { Code = "AJENA",Name = "Ajena",OrganizationUnitTypeId = type.Id,Status = "Inactive" };
        db.Add(other); await db.SaveChangesAsync();
        var service = new OrganizationTreeAdministrationService(db,null!,null!);
        var parents = await service.GetOptionsAsync("parents",1,100,null,chain[0].PublicId,null);
        Assert.Equal(other.PublicId,Assert.Single(parents.Items).Id);
        var allFirst = await service.GetOptionsAsync("parents",1,100,"Unidad",null,null);
        var allLast = await service.GetOptionsAsync("parents",2,100,"Unidad",null,null);
        Assert.Equal(125,allFirst.Total);
        Assert.Equal(chain.Select(x => x.PublicId),allFirst.Items.Concat(allLast.Items).Select(x => x.Id));
        Assert.Equal(type.PublicId,Assert.Single((await service.GetOptionsAsync("types",1,20,null,null,null)).Items).Id);
        Assert.Equal("Inactive",Assert.Single((await service.GetOptionsAsync("types",1,20,null,null,inactive.PublicId)).Items).Status);
        // Un ciclo dañado tampoco debe colgar el selector ni reintroducir nodos.
        chain[0].ParentOrganizationUnitId = chain[^1].Id; await db.SaveChangesAsync();
        Assert.Equal(other.PublicId,Assert.Single((await service.GetOptionsAsync("parents",1,100,null,chain[0].PublicId,null)).Items).Id);
    }

    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public async Task TableFiltersAndOrdersGloballyAndReturnsOnlyPageLookups()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        db.Add(new SystemParameter { Key = SystemTimeZoneParameter.Key, Value = "America/Argentina/Buenos_Aires" });
        var type = new OrganizationUnitType { Code = "TIPO", Name = "Tipo disponible" };
        var alternateType = new OrganizationUnitType { Code = "ALTERNO", Name = "Tipo alterno" };
        var removedType = new OrganizationUnitType { Code = "RETIRADO", Name = "Tipo eliminado", IsDeleted = true };
        var owner = new Person { EmployeeNumber = "RESPONSABLE", FirstName = "Ana", LastName = "Pérez" };
        var unrelated = new Person { EmployeeNumber = "AJENA", FirstName = "Persona", LastName = "Ajena" };
        db.AddRange(type,alternateType,removedType,owner,unrelated); await db.SaveChangesAsync();
        var units = Enumerable.Range(1,137).Select(i => new OrganizationUnit { Code = $"UNIDAD-{i:D3}", Name = $"Equipo {i / 2:D3}",
            OrganizationUnitTypeId = i % 3 == 0 ? alternateType.Id : type.Id, ResponsiblePersonId = i % 2 == 0 ? owner.Id : null, Status = i % 5 == 0 ? "Inactive" : "Active",
            Description = i % 2 == 0 ? "buscar" : "otro" }).ToArray();
        db.AddRange(units); db.Add(new OrganizationUnit { Code = "EXCLUIDA", Name = "No disponible", OrganizationUnitTypeId = removedType.Id });
        await db.SaveChangesAsync(); db.ChangeTracker.Clear();
        var service = new OrganizationTreeAdministrationService(db,null!,null!);
        var first = await service.GetTableAsync(new(Page:1,PageSize:100,SortBy:"name",SortDir:"desc"));
        var last = await service.GetTableAsync(new(Page:2,PageSize:100,SortBy:"name",SortDir:"desc"));
        var comparer = StringComparer.Create(CultureInfo.GetCultureInfo("es"),true);
        var expected = units.OrderByDescending(x => x.Name,comparer).ThenByDescending(x => x.Code,comparer).Select(x => x.PublicId);
        Assert.Equal(expected,first.Items.Concat(last.Items).Select(x => x.Id));
        Assert.Equal(137,first.Total); Assert.Equal(137,first.TotalCount);
        Assert.Equal(owner.PublicId,Assert.Single(first.Persons).Id); Assert.DoesNotContain(first.Persons,x => x.Id == unrelated.PublicId);
        var filtered = await service.GetTableAsync(new(PageSize:100,Search:"buscar",SortBy:"code",SortDir:"asc",Filters:new Dictionary<string,string>{{"status","Inactive"}}));
        Assert.Equal(units.Count(x => x.Description == "buscar" && x.Status == "Inactive"),filtered.Total);
        Assert.Equal(units.Where(x => x.Description == "buscar" && x.Status == "Inactive").OrderBy(x => x.Code).Select(x => x.PublicId),filtered.Items.Select(x => x.Id));
        var typeFiltered = await service.GetTableAsync(new(PageSize:200,Filters:new Dictionary<string,string>
            {{"organizationUnitTypeId",alternateType.PublicId.ToString()}}));
        Assert.Equal(units.Count(x => x.OrganizationUnitTypeId == alternateType.Id),typeFiltered.Total);
        Assert.All(typeFiltered.Items,x => Assert.Equal(alternateType.PublicId,x.OrganizationUnitTypeId));
        var responsibleFiltered = await service.GetTableAsync(new(PageSize:200,Filters:new Dictionary<string,string>
            {{"responsiblePersonId",owner.PublicId.ToString()}}));
        Assert.Equal(units.Count(x => x.ResponsiblePersonId == owner.Id),responsibleFiltered.Total);
        Assert.All(responsibleFiltered.Items,x => Assert.Equal(owner.PublicId,x.ResponsiblePersonId));
        var offPage = await service.GetItemAsync(units[0].PublicId);
        Assert.Equal(units[0].PublicId,offPage!.Id);
        var empty = await service.GetTableAsync(new(Search:"sin coincidencias",Page:100));
        Assert.Empty(empty.Items); Assert.Empty(empty.Persons); Assert.Equal(1,empty.Page);
    }

    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public async Task TableAndContextualExportKeepLegacyNameCodeCompanyPersonStatusAndDateOrdering()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var companies = new[] { "Zeta", "Álamo" }.Select((name, index) => new Company { Code = "C-" + index, Name = name }).ToArray();
        var types = new[] { "Zeta", "Álamo", "Beta" }.Select((name, index) => new OrganizationUnitType { Code = "T-" + index, Name = name }).ToArray();
        var people = new[] { "Z", "A" }.Select(code => new Person { EmployeeNumber = code, FirstName = "Sam", LastName = "" }).ToArray();
        db.Add(new SystemParameter { Key = SystemTimeZoneParameter.Key, Value = "UTC" });
        db.AddRange(companies); db.AddRange(types); db.AddRange(people); await db.SaveChangesAsync();
        var at = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var codes = new[] { "Z", "A", "B" };
        var units = codes.Select((code, index) => new OrganizationUnit { Code = code, Name = "  Igual  ",
            OrganizationUnitTypeId = types[index].Id, CompanyId = index < 2 ? companies[index].Id : null,
            ResponsiblePersonId = index < 2 ? people[index].Id : null, Status = index == 1 ? "Inactive" : "Active",
            Description = index == 0 ? "Ámbito" : index == 1 ? "Ambito" : "Sin descripción",
            CreatedAt = at.AddDays(index == 0 ? 1 : index == 1 ? 0 : 2),
            UpdatedAt = index == 1 ? null : at.AddDays(index == 0 ? 1 : 0) }).ToArray();
        db.AddRange(units); await db.SaveChangesAsync();
        db.Add(new ExecutionQueueItem { EntityType = nameof(OrganizationUnit), EntityId = units[2].Id,
            JobType = ExecutionQueueTypes.FormalOrganizationLifecycle, OperationType = ExecutionOperationTypes.Delete,
            Status = ExecutionQueueStatuses.Queued });
        await db.SaveChangesAsync(); db.ChangeTracker.Clear();
        // El contexto asigna CreatedAt al dar de alta. Establecer la historia
        // de fechas después del alta para probar los instantes almacenados.
        for (var index = 0; index < units.Length; index++)
        {
            var id = units[index].Id;
            var created = at.AddDays(index == 0 ? 1 : index == 1 ? 0 : 2);
            DateTimeOffset? updated = index == 1 ? null : at.AddDays(index == 0 ? 1 : 0);
            await db.OrganizationUnits.Where(row => row.Id == id).ExecuteUpdateAsync(set =>
                set.SetProperty(row => row.CreatedAt, created).SetProperty(row => row.UpdatedAt, updated));
        }
        var service = new OrganizationTreeAdministrationService(db, null!, null!);
        var accentSearch = await service.GetTableAsync(new(Search: "ambito"));
        Assert.Equal(units[1].PublicId, Assert.Single(accentSearch.Items).Id);
        // Orden esperado de las columnas de orderOrganizationUnits anterior:
        // valores vacíos al final, Código de Persona como segundo criterio,
        // y Código de Unidad en la misma dirección que Nombre.
        (string Field, int[] Asc, int[] Desc)[] cases = [
            ("name", [1, 2, 0], [0, 2, 1]), ("typeName", [1, 2, 0], [0, 2, 1]),
            ("companyId", [1, 0, 2], [0, 1, 2]), ("responsiblePersonId", [1, 0, 2], [0, 1, 2]),
            ("status", [0, 2, 1], [1, 2, 0]), ("createdAt", [1, 0, 2], [2, 0, 1]),
            ("updatedAt", [2, 0, 1], [0, 2, 1]) ];
        foreach (var (field, asc, desc) in cases)
        foreach (var direction in new[] { "asc", "desc" })
        {
            var expected = direction == "asc" ? asc : desc;
            var first = await service.GetTableAsync(new(Page: 1, PageSize: 2, SortBy: field, SortDir: direction));
            var last = await service.GetTableAsync(new(Page: 2, PageSize: 2, SortBy: field, SortDir: direction));
            Assert.Equal(expected.Select(index => $"{field}/{direction}: {units[index].Code}"),
                first.Items.Concat(last.Items).Select(row => $"{field}/{direction}: {row.Code}"));
            var filters = new Dictionary<string, string> { ["catalogScope"] = "table", ["sortBy"] = field,
                ["sortDir"] = direction, ["selectedColumns"] = "nombre,codigo" };
            var report = await new ReportService(db).QueryAsync(new("LIST_ORGANIZATION_UNITS",
                FiltersJson: JsonSerializer.Serialize(filters), PageSize: 100));
            Assert.Equal(expected.Select(index => units[index].Code), report.Items.Select(row => row["codigo"]));
        }
        var root = Path.Combine(Path.GetTempPath(), "sataxis-unit-table-export", Guid.NewGuid().ToString("N"));
        try
        {
            var store = new ReportArtifactStore(new ConfigurationBuilder().AddInMemoryCollection(
                new Dictionary<string, string?> { ["SATAxis:ReportExports:Path"] = root }).Build());
            var reports = new ReportService(db, artifactStore: store);
            var filters = new Dictionary<string, string> { ["catalogScope"] = "table", ["sortBy"] = "createdAt",
                ["sortDir"] = "desc", ["status"] = "Active", ["search"] = "Igual", ["selectedColumns"] = "nombre,codigo" };
            var page = await reports.QueryAsync(new("LIST_ORGANIZATION_UNITS", FiltersJson: JsonSerializer.Serialize(filters), PageSize: 1));
            Assert.Single(page.Items); Assert.Equal(2, page.Total);
            var generated = await reports.GenerateAsync(new("LIST_ORGANIZATION_UNITS", "CSV", FiltersJson: JsonSerializer.Serialize(filters)));
            var saved = await db.ReportRuns.AsNoTracking().SingleAsync(row => row.PublicId == generated.Id);
            Assert.True(generated.Status == "Completed", saved.Error);
            await using var content = await store.OpenReadAsync(saved.Content);
            Assert.NotNull(content);
            using var parser = new TextFieldParser(content) { HasFieldsEnclosedInQuotes = true, TrimWhiteSpace = false };
            parser.SetDelimiters(";"); Assert.Equal(2, parser.ReadFields()!.Length);
            var exportedCodes = new List<string>();
            while (!parser.EndOfData) exportedCodes.Add(parser.ReadFields()![1]);
            Assert.Equal(new[] { units[2].Code, units[0].Code }, exportedCodes);
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }
}
