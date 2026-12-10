using System.Reflection;
using System.Text.Json;
using SATAxis.Application.Configuration;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class SecurityNativeSqlReportTests
{
    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public async Task SystemUserPagesMatchCurrentCanonicalPresentationMembershipFiltersAndOrdering()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        db.Add(new SystemParameter { Key = SystemTimeZoneParameter.Key, Value = "UTC" });
        var people = Enumerable.Range(0, 137).Select(i => new Person {
            EmployeeNumber = $"US-{i:D3}", FirstName = i % 2 == 0 ? "Ana" : "Zoë", LastName = $"Persona {i:D3}" }).ToArray();
        var roles = Enumerable.Range(0, 3).Select(i => new SysRole { Code = $"US-ROL-{i}", Name = $"Rol {i}" }).ToArray();
        var group = new SysGroup { Code = "US-GRUPO", Name = "Grupo de pruebas", GroupSource = "Internal" };
        db.AddRange(people); db.AddRange(roles); db.Add(group);
        await db.SaveChangesAsync();
        var users = Enumerable.Range(0, 137).Select(i => new SysUser {
            Username = $"usuario-{i:D3}", Email = $"u-{i:D3}@example.test", PersonId = i % 5 == 0 ? null : people[i].Id,
            DisplayName = "Etiqueta obsoleta", IsActive = i % 7 != 0, UserType = i % 2 == 0 ? "Internal" : "ExternalAd" }).ToArray();
        db.AddRange(users); await db.SaveChangesAsync();
        db.AddRange(users.Select((user, i) => new SysUserRole { SysUserId = user.Id, SysRoleId = roles[i % roles.Length].Id }));
        db.Add(new SysGroupRole { SysGroupId = group.Id, SysRoleId = roles[0].Id });
        db.AddRange(users.Where((_, i) => i % 3 == 0).Select(user => new SysUserGroup { SysUserId = user.Id, SysGroupId = group.Id }));
        await db.SaveChangesAsync();
        var reports = new ReportService(db);
        var builder = typeof(ReportService).GetMethod("BuildSysUsersListRowsAsync", BindingFlags.NonPublic | BindingFlags.Instance)!;
        var presenter = typeof(ReportService).GetField("_valuePresenter", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(reports)!;
        var present = presenter.GetType().GetMethod("PresentRow")!;
        string[] columns = ["nombre", "usuario", "email", "roles_asignados", "tipo", "tareas_pendientes", "estado"];

        async Task Verify(Dictionary<string, string> filters, int page)
        {
            filters["selectedColumns"] = string.Join(',', columns);
            var pending = (Task<List<Dictionary<string, string>>>)builder.Invoke(reports,
                [filters, int.MaxValue, CancellationToken.None, null])!;
            var all = await pending;
            var expected = all.Skip((page - 1) * 100).Take(100)
                .Select(row => (IReadOnlyDictionary<string, string>)present.Invoke(presenter,
                    ["LIST_SYS_USERS", row, columns, TimeZoneInfo.Utc])!).ToArray();
            var actual = await reports.QueryAsync(new("LIST_SYS_USERS", FiltersJson: JsonSerializer.Serialize(filters), Page: page, PageSize: 100));
            Assert.Equal(all.Count, actual.Total);
            Assert.Equal(JsonSerializer.Serialize(expected), JsonSerializer.Serialize(actual.Items));
            Assert.All(actual.Items, row => {
                Assert.Equal(row["nombre"], row["usuario"]);
                Assert.DoesNotContain("Etiqueta obsoleta", row["nombre"]);
            });
        }

        foreach (var sort in new[] { "nombre", "email", "tipo", "estado" })
        foreach (var direction in new[] { "asc", "desc" })
            await Verify(new() { ["sortBy"] = sort, ["sortDir"] = direction }, 2);
        await Verify(new() { ["status"] = "active", ["roleIds"] = roles[0].PublicId.ToString(),
            ["search"] = "Persona", ["sortBy"] = "nombre", ["sortDir"] = "desc" }, 1);
    }
}
