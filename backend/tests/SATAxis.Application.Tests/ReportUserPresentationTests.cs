using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Configuration;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class ReportUserPresentationTests
{
    [Theory]
    [InlineData("aperez", "Ana Pérez", "aperez\nAna Pérez")]
    [InlineData("servicio", "", "servicio")]
    [InlineData("aperez", "aperez", "aperez")]
    [InlineData("", "Ana Pérez", "—")]
    public void FormatsOnlyUsernameAndTheLinkedPerson(string username, string personName, string expected) =>
        Assert.Equal(expected, ReportUserPresentation.Format(username, personName));

    [Fact]
    public async Task AuditAndLoadsUseTheSameActorBeforeFilteringAndSorting()
    {
        await using var db = new SataxisDbContext(new DbContextOptionsBuilder<SataxisDbContext>()
            .UseInMemoryDatabase("ReportUsers-" + Guid.NewGuid()).Options);
        db.Add(new SystemParameter { Key = SystemTimeZoneParameter.Key, Value = "America/Argentina/Buenos_Aires" });
        var person = new Person { EmployeeNumber = "USR-P", FirstName = "Ana", LastName = "Pérez", Email = "ana@example.test" };
        db.Add(person); await db.SaveChangesAsync();
        var linked = new SysUser { Username = "aperez", DisplayName = "Nombre ajeno", Email = person.Email, PersonId = person.Id };
        var serviceUser = new SysUser { Username = "servicio", DisplayName = "No es una Persona", Email = "servicio@example.test" };
        db.AddRange(linked, serviceUser); await db.SaveChangesAsync();
        db.AddRange(
            new AuditLog { Username = linked.Username, SysUserPublicId = linked.PublicId, Action = "Login", Module = "Carga", Message = "Importación", Result = "Success" },
            new AuditLog { Username = serviceUser.Username, SysUserPublicId = serviceUser.PublicId, Action = "Login", Module = "Carga", Message = "Importación", Result = "Success" },
            new AuditLog { Username = linked.Username, SysUserPublicId = Guid.NewGuid(), Action = "Login", Module = "Carga", Message = "Importación", Result = "Success" });
        await db.SaveChangesAsync();
        var report = new ReportService(db);
        foreach (var code in new[] { "AUD_LOGIN", "AUD_ACTIVITY", "LOAD_EVENTS" })
        {
            var all = await report.QueryAsync(new(code, FiltersJson: "{\"selectedColumns\":\"usuario\"}", SortBy: "usuario"));
            Assert.Equal(3, all.Total);
            Assert.Contains(all.Items, row => row["usuario"] == "aperez\nAna Pérez");
            Assert.Contains(all.Items, row => row["usuario"] == "servicio");
            // Un ID histórico distinto nunca se adjudica al usuario actual de igual nombre.
            Assert.Contains(all.Items, row => row["usuario"] == "aperez");
            var filtered = await report.QueryAsync(new(code, FiltersJson: "{\"selectedColumns\":\"usuario\",\"usuario\":\"Ana Pérez\"}"));
            Assert.Equal("aperez\nAna Pérez", Assert.Single(filtered.Items)["usuario"]);
        }
        var unknown = await ReportUserPresentation.ReadAsync(db, publicIds: [Guid.NewGuid()]);
        Assert.Empty(unknown);
    }
}
