using System.Reflection;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using SATAxis.Application.Configuration;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class SecurityListSqlReportTests
{
    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public async Task WindowsKeepInheritedRolesGlobalOrderingAndCompleteCsvAcrossTheBatchBoundary()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        db.Add(new SystemParameter { Key = SystemTimeZoneParameter.Key, Value = "UTC" });
        string Name(int index) => index == 4 ? "—" : (index % 2 == 0 ? "Ámbito " : "Equipo ") + (104 - index) / 2;
        var users = Enumerable.Range(0, 105).Select(index => new SysUser { Username = $"usuario-{index:D3}",
            DisplayName = Name(index), Email = $"user-{index}@example.test", IsActive = index % 5 != 0 }).ToArray();
        var groups = Enumerable.Range(0, 105).Select(index => new SysGroup { Code = $"GRP-{index:D3}", Name = Name(index),
            IsActive = index % 5 != 0 }).ToArray();
        var roles = Enumerable.Range(0, 105).Select(index => new SysRole { Code = $"ROLE-{index:D3}", Name = Name(index),
            IsActive = index % 5 != 0 }).ToArray();
        db.AddRange(users); db.AddRange(groups); db.AddRange(roles); await db.SaveChangesAsync();
        db.AddRange(new SysUserRole { SysUserId = users[0].Id, SysRoleId = roles[0].Id },
            new SysUserGroup { SysUserId = users[1].Id, SysGroupId = groups[1].Id },
            new SysGroupRole { SysGroupId = groups[1].Id, SysRoleId = roles[0].Id });
        await db.SaveChangesAsync();
        var root = Path.Combine(Path.GetTempPath(), "sataxis-security-reports", Guid.NewGuid().ToString("N"));
        try
        {
            var store = new ReportArtifactStore(new ConfigurationBuilder().AddInMemoryCollection(
                new Dictionary<string, string?> { ["SATAxis:ReportExports:Path"] = root }).Build());
            var service = new ReportService(db, artifactStore: store);
            var presenter = new ReportValuePresenter();
            foreach (var (code, builder, columns) in new[]
            {
                ("LIST_SYS_USERS", "BuildSysUsersListRowsAsync", "nombre,usuario,email,roles_asignados,tipo,tareas_pendientes,estado"),
                ("LIST_SYS_GROUPS", "BuildSysGroupsListRowsAsync", "nombre,codigo,origen,creado,modificado,tareas_pendientes,estado"),
                ("LIST_SYS_ROLES", "BuildSysRolesListRowsAsync", "nombre,codigo,tipo,asignaciones,tareas_pendientes,estado")
            })
            {
                foreach (var direction in new[] { "asc", "desc" })
                {
                    var filters = new Dictionary<string, string> { ["selectedColumns"] = columns, ["sortBy"] = "estado", ["sortDir"] = direction };
                    // El constructor anterior acota aquí sólo 105 raíces de prueba.
                    // Comparar ventanas comprueba un orden global, no órdenes por lote.
                    var method = typeof(ReportService).GetMethod(builder, BindingFlags.Instance | BindingFlags.NonPublic)!;
                    var expected = await (Task<List<Dictionary<string, string>>>)method.Invoke(service, [filters, int.MaxValue, CancellationToken.None, null])!;
                    var page = await service.QueryAsync(new(code, FiltersJson: JsonSerializer.Serialize(filters), Page: 99999, PageSize: 25));
                    Assert.Equal(105, page.Total); Assert.Equal(5, page.Page); Assert.Equal(5, page.Items.Count);
                    Assert.Equal("105", page.Kpis["Filas"]);
                    var keys = columns.Split(',');
                    var tail = expected.Skip(100).Select(row => presenter.PresentRow(code, row, keys, TimeZoneInfo.Utc)).ToArray();
                    Assert.Equal(tail.SelectMany(row => keys.Select(key => row[key])), page.Items.SelectMany(row => keys.Select(key => row[key])));
                }
                var generated = await service.GenerateAsync(new(code, "CSV", FiltersJson: JsonSerializer.Serialize(new { selectedColumns = columns })));
                var run = await db.ReportRuns.AsNoTracking().SingleAsync(row => row.PublicId == generated.Id);
                Assert.True(generated.Status == "Completed", run.Error);
                await using var file = await store.OpenReadAsync(run.Content); using var reader = new StreamReader(file!);
                var csv = await reader.ReadToEndAsync(); Assert.Equal(106, csv.Split('\n', StringSplitOptions.RemoveEmptyEntries).Length);
            }
            var inherited = await service.QueryAsync(new("LIST_SYS_USERS", FiltersJson: JsonSerializer.Serialize(new { roleIds = roles[0].PublicId })));
            Assert.Equal(2, inherited.Total);
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }
}
