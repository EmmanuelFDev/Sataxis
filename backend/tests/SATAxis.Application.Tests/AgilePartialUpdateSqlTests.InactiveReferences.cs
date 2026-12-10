using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Agile;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class AgilePartialUpdateSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task AgileConfigurationRetainsInactiveTechnicalRoleOnValidityEdit()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seeds = await SeedAsync(fixture);
        var chapter = seeds.Single(seed => seed.Kind == "Chapter");
        var agileRole = seeds.Single(seed => seed.Kind == "Role");
        await using var db = fixture.CreateContext();
        var technicalRole = new TechnicalRole { Code = "CONT", Name = "Contenedor", Status = "Inactive" };
        db.Add(technicalRole);
        await db.SaveChangesAsync();
        var configuration = new AgileStructureRoleConfiguration
        {
            AgileRoleId = agileRole.Id, StructureType = "Chapter", ChapterId = chapter.Id, Status = "Activo"
        };
        db.Add(configuration);
        await db.SaveChangesAsync();
        db.Add(new AgileStructureRoleTechnicalRole
        {
            AgileStructureRoleConfigurationId = configuration.Id, TechnicalRoleId = technicalRole.Id
        });
        await db.SaveChangesAsync();

        var until = DateTimeOffset.UtcNow.AddDays(3);
        var request = new SaveAgileStructureRoleConfigurationRequest("Chapter", chapter.PublicId, agileRole.PublicId,
            null, until, [technicalRole.PublicId], [], "Ajuste de vigencia")
        { RowVersion = Convert.ToBase64String(configuration.RowVersion) };
        var saved = await Service(db).UpdateStructureRoleConfigurationAsync(configuration.PublicId, request);
        Assert.Equal(configuration.PublicId, saved.Id);
        var task = await db.ExecutionQueueItems.SingleAsync();
        task.Status = ExecutionQueueStatuses.Running;
        await db.SaveChangesAsync();
        var after = (await db.AccessChangeEntitySnapshots.SingleAsync()).AfterJson;
        await new AccessImpactService(db, PartialUpdateSqlFixture.Audit(db), null!, null!)
            .ApplyAgileStructureRoleConfigurationChangeByInternalIdAsync(configuration.Id, after, task.Id);

        await using var verify = fixture.CreateContext();
        Assert.Equal(technicalRole.Id, (await verify.AgileStructureRoleTechnicalRoles.SingleAsync()).TechnicalRoleId);
        Assert.Equal(until.ToUniversalTime(), (await verify.AgileStructureRoleConfigurations.SingleAsync()).ValidTo);
    }
}
