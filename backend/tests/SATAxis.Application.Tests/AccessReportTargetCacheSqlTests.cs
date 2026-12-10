using System.Data.Common;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using SATAxis.Application.Operations;
using SATAxis.Domain.Common;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class AccessReportTargetCacheSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public async Task WindowsReuseTargetsKeepUnselectedFiltersAndRefreshNamesOnTheNextRequest()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        long permissionId;
        await using (var setup = fixture.CreateContext())
        {
            var platform = new TechnicalPlatform { Code = "CACHE-PL", Name = "Plataforma compartida" };
            var app = new BusinessApplication { Code = "CACHE-APP", Name = "Aplicación compartida" };
            setup.AddRange(platform, app, new SystemParameter { Key = "SystemTimeZoneId", Value = "UTC" });
            await setup.SaveChangesAsync();
            var connection = new TechnicalConnection { Code = "CACHE-CN", Name = "Conexión", TechnicalPlatformId = platform.Id };
            setup.Add(connection); await setup.SaveChangesAsync();
            var connector = new Connector { Code = "CACHE-CT", Name = "Conector", TechnicalConnectionId = connection.Id };
            var resource = new TechnicalAccessResource { Code = "CACHE-RE", TechnicalConnectionId = connection.Id };
            setup.AddRange(connector, resource); await setup.SaveChangesAsync();
            var permission = new TechnicalPermission { Code = "CACHE-PE", Name = "Permiso compartido",
                BusinessApplicationId = app.Id, ConnectorId = connector.Id, TechnicalAccessResourceId = resource.Id };
            setup.Add(permission); await setup.SaveChangesAsync(); permissionId = permission.Id;
            var people = Enumerable.Range(0, 101).Select(i => new Person
            { FirstName = $"Persona {i:D3}", EmployeeNumber = $"CACHE-{i:D3}" }).ToArray();
            setup.AddRange(people); await setup.SaveChangesAsync();
            var accounts = people.Select((person, i) => new Account { PersonId = person.Id,
                TechnicalPlatformId = platform.Id, Username = $"cuenta-{i:D3}", Domain = i % 2 == 0 ? "sector-par" : "sector-impar" }).ToArray();
            setup.AddRange(accounts); await setup.SaveChangesAsync();
            setup.AddRange(accounts.Select(account => new AccountTechnicalPermissionAssignment
            { AccountId = account.Id, TechnicalPermissionId = permission.Id, ObservedState = TechnicalAccessAssignmentStates.Present }));
            await setup.SaveChangesAsync();
        }
        var counter = new TargetReads();
        var options = new DbContextOptionsBuilder<SataxisDbContext>(fixture.Options).AddInterceptors(counter).Options;
        await using var db = new SataxisDbContext(options);
        var service = new ReportService(db);
        var filters = new Dictionary<string, string> { ["selectedColumns"] = "persona,cuenta,permisos_observados", ["reportTimeZone"] = "UTC" };
        var request = new ReportQueryRequest("ACCESS_BY_PERSON", FiltersJson: JsonSerializer.Serialize(filters),
            PageSize: 200, SortBy: "legajo", SortDir: "asc");
        var all = await service.QueryAsync(request);
        Assert.Equal(101, all.Total); Assert.Equal(101, all.Items.Count);
        Assert.Equal(1, counter.Permissions);
        Assert.All(all.Items, row => Assert.Contains("Permiso compartido", row["permisos_observados"]));
        Assert.Equal(Enumerable.Range(0, 101).Select(i => $"cuenta-{i:D3}"), all.Items.Select(row => row["cuenta"]));
        Assert.Contains(all.AvailableColumns, column => column.Key == "dominio");
        Assert.DoesNotContain(all.Columns, column => column.Key == "dominio" || column.Key == "legajo");
        Assert.Equal("101", all.Kpis["Cuentas"]);

        await db.TechnicalPermissions.Where(row => row.Id == permissionId)
            .ExecuteUpdateAsync(update => update.SetProperty(row => row.Name, "Nombre actualizado"));
        filters["column_dominio"] = "sector-par";
        var filtered = await service.QueryAsync(request with { FiltersJson = JsonSerializer.Serialize(filters) });
        Assert.Equal(51, filtered.Total); Assert.Equal("51", filtered.Kpis["Cuentas"]);
        Assert.Equal(2, counter.Permissions);
        Assert.All(filtered.Items, row => Assert.Contains("Nombre actualizado", row["permisos_observados"]));
        Assert.Equal(Enumerable.Range(0, 101).Where(i => i % 2 == 0).Select(i => $"cuenta-{i:D3}"), filtered.Items.Select(row => row["cuenta"]));
    }

    private sealed class TargetReads : DbCommandInterceptor
    {
        internal int Permissions;
        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command,
            CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            if (command.CommandText.Contains("FROM [sataxis].[TechnicalPermission] AS", StringComparison.Ordinal)
                && command.CommandText.Contains("AS [ConnectorId]", StringComparison.Ordinal)) Permissions++;
            return ValueTask.FromResult(result);
        }
    }
}
