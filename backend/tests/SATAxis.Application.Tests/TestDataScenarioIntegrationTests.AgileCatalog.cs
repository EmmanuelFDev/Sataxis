using Microsoft.EntityFrameworkCore;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Services;
using SATAxis.Infrastructure.TestData.Sets.Shared;

namespace SATAxis.Application.Tests;

public sealed partial class TestDataScenarioIntegrationTests
{
    private static async Task AssertAgileCatalogAndRecipientsAsync(SataxisDbContext db, string groupSuffix)
    {
        var configurations = await db.AgileStructureRoleConfigurations.AsNoTracking()
            .Select(x => new
            {
                x.Id, x.StructureType, x.StructureId, x.AgileRoleId,
                StructureCode = x.Tribe!.Code ?? x.Squad!.Code ?? x.Chapter!.Code ?? x.Guild!.Code,
                RoleCode = x.AgileRole!.Code
            }).ToArrayAsync();
        Assert.Equal(43, configurations.Length);
        Assert.Equal(7, configurations.Select(x => x.AgileRoleId).Distinct().Count());
        Assert.All(configurations.GroupBy(x => (x.StructureType, x.StructureId)), group =>
            Assert.Equal(group.Key.StructureType == "Guild" ? 1 : 3, group.Count()));
        Assert.Empty(await db.AgileStructureRoleTechnicalRoles.AsNoTracking().ToArrayAsync());

        var links = await (from link in db.AgileStructureRoleTechnicalPermissions.AsNoTracking()
            join permission in db.TechnicalPermissions.AsNoTracking() on link.TechnicalPermissionId equals permission.Id
            select new
            {
                link.AgileStructureRoleConfigurationId, PermissionId = permission.Id, permission.Code, permission.Name,
                Application = permission.BusinessApplication!.Code, Connector = permission.Connector!.Code,
                Group = permission.TechnicalAccessResource!.ExternalReference
            }).ToDictionaryAsync(x => x.AgileStructureRoleConfigurationId);
        Assert.Equal(43, links.Count);
        Assert.Equal(43, links.Values.Select(x => x.PermissionId).Distinct().Count());
        foreach (var access in AgileTestDataCatalog.Accesses)
        {
            var configuration = Assert.Single(configurations, x => x.StructureType == access.Structure.Type
                && x.StructureCode == "SATAXIS-TEST-" + access.Structure.Code
                && x.RoleCode == "SATAXIS-TEST-AGILE-" + access.Role.Code);
            var link = links[configuration.Id];
            Assert.Equal(AgileTestDataCatalog.ApplicationCode, link.Application);
            Assert.Equal(AgileTestDataCatalog.ConnectorCode, link.Connector);
            Assert.Equal(access.PermissionCode, link.Code);
            Assert.Equal(access.Name, link.Name);
            Assert.Equal(access.GroupName(groupSuffix), link.Group);
        }

        var assignments = await db.PersonAgileRoleAssignments.AsNoTracking().ToArrayAsync();
        Assert.Equal(64, assignments.Length);
        var recipients = await db.ApplicationConnectorAccountRecipients.AsNoTracking()
            .Where(x => x.BusinessApplicationConnector!.BusinessApplication!.Code == AgileTestDataCatalog.ApplicationCode
                && x.BusinessApplicationConnector.Connector!.Code == AgileTestDataCatalog.ConnectorCode)
            .Select(x => new { x.PersonId, x.Status, Account = x.AccountTechnicalConnection!.Account! })
            .ToArrayAsync();
        var calculationService = new EffectiveAccessCalculationService(db);
        var allAgilePermissionIds = links.Values.Select(x => x.PermissionId).ToHashSet();
        foreach (var assignment in assignments)
        {
            var structureId = assignment.TribeId ?? assignment.SquadId ?? assignment.ChapterId ?? assignment.GuildId;
            var configuration = Assert.Single(configurations, x => x.StructureType == assignment.StructureType
                && x.StructureId == structureId && x.AgileRoleId == assignment.AgileRoleId);
            var recipient = Assert.Single(recipients, x => x.PersonId == assignment.PersonId);
            Assert.Equal("Active", recipient.Status);
            Assert.True(recipient.Account.IsMainAccount);
            Assert.Equal(assignment.PersonId, recipient.Account.PersonId);
            var calculation = await calculationService.CalculateAsync(assignment.PersonId, DateTimeOffset.UtcNow);
            Assert.NotNull(calculation);
            var permission = Assert.Single(calculation.Permissions, x => allAgilePermissionIds.Contains(x.AccessId) && x.Expected);
            Assert.Equal(links[configuration.Id].PermissionId, permission.AccessId);
            Assert.Contains(permission.ExpectedOrigins, x => x.PersonAgileRoleAssignmentId == assignment.Id);
            Assert.False(permission.Observed);
        }
    }
}
