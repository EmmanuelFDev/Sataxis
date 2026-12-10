using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class EffectiveAccessAgileScopeSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public async Task CalculationReadsOnlyAssignedStructuresAndKeepsSquadParentValidity()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var setup = fixture.CreateContext();
        var now = DateTimeOffset.UtcNow;
        var person = new Person { EmployeeNumber = "AGILE-SCOPE", FirstName = "Persona", EmploymentStatus = "Active" };
        var role = new AgileRole { Code = "AGILE-SCOPE", Name = "Rol Agile", Status = "Activo" };
        var technicalRole = new TechnicalRole { Code = "AGILE-SCOPE", Name = "Acceso esperado", Status = "Active" };
        var tribe = new AgileTribe { Code = "SCOPE-T", Name = "Tribe asignada", EndDate = now.AddDays(5) };
        var parent = new AgileTribe { Code = "SCOPE-P", Name = "Tribe padre", EndDate = now.AddDays(7) };
        var chapter = new AgileChapter { Code = "SCOPE-C", Name = "Chapter asignado" };
        var guild = new AgileGuild { Code = "SCOPE-G", Name = "Guild asignado" };
        setup.AddRange(person, role, technicalRole, tribe, parent, chapter, guild);
        setup.AddRange(Enumerable.Range(0, 10_000).Select(index => new AgileTribe
            { Code = $"AJENA-{index:D5}", Name = $"Tribe ajena {index:D5}", Description = new string('x', 900) }));
        await setup.SaveChangesAsync();
        var squad = new AgileSquad { Code = "SCOPE-S", Name = "Squad asignado", TribeId = parent.Id, EndDate = now.AddDays(9) };
        setup.Add(squad); await setup.SaveChangesAsync();
        var configurations = new[]
        {
            new AgileStructureRoleConfiguration { StructureType = "Tribe", TribeId = tribe.Id, AgileRoleId = role.Id },
            new AgileStructureRoleConfiguration { StructureType = "Squad", SquadId = squad.Id, AgileRoleId = role.Id },
            new AgileStructureRoleConfiguration { StructureType = "Chapter", ChapterId = chapter.Id, AgileRoleId = role.Id },
            new AgileStructureRoleConfiguration { StructureType = "Guild", GuildId = guild.Id, AgileRoleId = role.Id }
        };
        var assignments = new[]
        {
            new PersonAgileRoleAssignment { PersonId = person.Id, StructureType = "Tribe", TribeId = tribe.Id, AgileRoleId = role.Id },
            new PersonAgileRoleAssignment { PersonId = person.Id, StructureType = "Squad", SquadId = squad.Id, AgileRoleId = role.Id },
            new PersonAgileRoleAssignment { PersonId = person.Id, StructureType = "Chapter", ChapterId = chapter.Id, AgileRoleId = role.Id },
            new PersonAgileRoleAssignment { PersonId = person.Id, StructureType = "Guild", GuildId = guild.Id, AgileRoleId = role.Id }
        };
        foreach (var assignment in assignments) { assignment.StartDate = now.AddDays(-1); assignment.EndDate = now.AddDays(30); }
        setup.AddRange(configurations); setup.AddRange(assignments); await setup.SaveChangesAsync();
        setup.AddRange(configurations.Select(configuration => new AgileStructureRoleTechnicalRole
            { AgileStructureRoleConfigurationId = configuration.Id, TechnicalRoleId = technicalRole.Id }));
        await setup.SaveChangesAsync();
        await using var db = fixture.CreateContext(); await db.Database.OpenConnectionAsync();
        var connection = (SqlConnection)db.Database.GetDbConnection(); connection.StatisticsEnabled = true;
        connection.ResetStatistics();
        using (ReportReadBudget.Begin())
        {
            var result = await new EffectiveAccessCalculationService(db).CalculateAsync(person.Id, now);
            var access = Assert.Single(result!.Roles, access => access.AccessId == technicalRole.Id);
            Assert.Equal(4, access.ExpectedOrigins.Count);
            Assert.Equal(now.AddDays(5), Assert.Single(access.ExpectedOrigins, origin => origin.StructureType == "Tribe").ValidTo);
            Assert.Equal(now.AddDays(7), Assert.Single(access.ExpectedOrigins, origin => origin.StructureType == "Squad").ValidTo);
            Assert.Equal(now.AddDays(30), Assert.Single(access.ExpectedOrigins, origin => origin.StructureType == "Chapter").ValidTo);
            Assert.Equal(now.AddDays(30), Assert.Single(access.ExpectedOrigins, origin => origin.StructureType == "Guild").ValidTo);
        }
        Assert.True(Assert.IsType<long>(connection.RetrieveStatistics()["BytesReceived"]) < 1_000_000,
            "El cálculo no debe transferir los cuerpos de estructuras ajenas a las asignaciones.");
        await ReportRootKeyParity.AssertAsync(new EffectiveAccessCalculationService(db), [person.Id], now);
        parent.Status = "Inactivo"; await setup.SaveChangesAsync();
        using (ReportReadBudget.Begin())
        {
            var result = await new EffectiveAccessCalculationService(db).CalculateAsync(person.Id, now);
            var access = Assert.Single(result!.Roles, access => access.AccessId == technicalRole.Id);
            Assert.Equal(3, access.ExpectedOrigins.Count);
            Assert.DoesNotContain(access.ExpectedOrigins, origin => origin.StructureType == "Squad");
        }
        await ReportRootKeyParity.AssertAsync(new EffectiveAccessCalculationService(db), [person.Id], now);
        tribe.Status = "Inactivo"; chapter.Status = "Inactivo"; guild.Status = "Inactivo";
        await setup.SaveChangesAsync();
        await ReportRootKeyParity.AssertAsync(new EffectiveAccessCalculationService(db), [person.Id], now);
        Assert.Empty(await new EffectiveAccessCalculationService(db).CalculateRootKeysForReportAsync([person.Id], now, CancellationToken.None));
    }
}
