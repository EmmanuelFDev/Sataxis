using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class TechnicalPartialUpdateSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task LogicalContainerCannotBeRemediatedAsPhysicalAccountAccess()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await SeedAsync(fixture);
        await using var db = fixture.CreateContext();
        var root = await db.TechnicalRoles.SingleAsync();
        var platform = await db.TechnicalPlatforms.SingleAsync();
        var person = new Person { EmployeeNumber = "DIRECT", FirstName = "Persona", LastName = "Cuenta" };
        db.Add(person);
        await db.SaveChangesAsync();
        var account = new Account { PersonId = person.Id, Username = "cuenta_ficticia", TechnicalPlatformId = platform.Id };
        db.Add(account);
        await db.SaveChangesAsync();
        var deviation = new AccessDeviation { PersonId = person.Id, AccountId = account.Id, TechnicalRoleId = root.Id,
            DeviationType = AccessDeviationTypes.MissingRequiredAccess, RecommendedAction = "Grant" };
        db.Add(deviation);
        await db.SaveChangesAsync();
        var service = new AccessRemediationTaskService(db, PartialUpdateSqlFixture.Audit(db), null!, PartialUpdateSqlFixture.CurrentUser());
        foreach (var automatic in new[] { true, false })
        {
            var error = await Assert.ThrowsAsync<InvalidOperationException>(() => service.CreateAsync(new CreateAccessRemediationRequest(
                deviation.PublicId, null, null, "GovernedRoleGrant", "Grant", IsAutomatic: automatic)));
            Assert.Contains("contenedor lógico", error.Message, StringComparison.Ordinal);
        }
        Assert.Empty(await db.AccessRemediationTasks.ToArrayAsync());
        Assert.Empty(await db.AccountTechnicalRoleAssignments.ToArrayAsync());
        Assert.Equal(account.Id, (await db.AccessDeviations.SingleAsync()).AccountId);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task CompositionChangesPreserveAncestorSoDAndGovernanceScopes()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await SeedAsync(fixture);
        await using var db = fixture.CreateContext();
        var child = await db.TechnicalRoles.SingleAsync();
        var local = await db.TechnicalPermissions.SingleAsync();
        var parent = new TechnicalRole { Code = "PARENT", Name = "Contenedor padre" };
        var remoteApplication = new BusinessApplication { Code = "REMOTE", Name = "Aplicación remota" };
        db.AddRange(parent, remoteApplication);
        await db.SaveChangesAsync();
        var remote = new TechnicalPermission { Code = "REMOTE", Name = "Permiso remoto", BusinessApplicationId = remoteApplication.Id,
            ConnectorId = local.ConnectorId, TechnicalAccessResourceId = local.TechnicalAccessResourceId, Action = local.Action };
        db.AddRange(remote, new BusinessApplicationConnector { BusinessApplicationId = remoteApplication.Id, ConnectorId = local.ConnectorId },
            new TechnicalRoleComposition { ReceivingTechnicalRoleId = parent.Id, ContributingTechnicalRoleId = child.Id },
            new TechnicalRolePermission { TechnicalRoleId = child.Id, TechnicalPermissionId = local.Id });
        await db.SaveChangesAsync();
        var rule = new SoDRule { Code = "LOCAL_ONLY", Name = "Conflicto local", FirstTechnicalRoleId = parent.Id,
            SecondTechnicalPermissionId = local.Id, BusinessApplicationId = local.BusinessApplicationId };
        db.Add(rule);
        await db.SaveChangesAsync();
        var graph = new TechnicalRoleGraphResolutionService(db);
        await graph.ValidateCompositionAsync(child, [local.Id], []);
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => graph.ValidateCompositionAsync(child, [local.Id, remote.Id], []));
        Assert.Contains(rule.Code, error.Message, StringComparison.Ordinal);
        Assert.Single(await db.TechnicalRolePermissions.Where(link => link.TechnicalRoleId == child.Id).ToArrayAsync());
        await Assert.ThrowsAsync<InvalidOperationException>(() => graph.ValidateCompositionAsync(child, [], []));
        rule.BusinessApplicationId = null;
        await db.SaveChangesAsync();
        Assert.Equal(2, (await graph.ValidateCompositionAsync(child, [local.Id, remote.Id], [])).Count);

        var physical = new TechnicalRole { Code = "PHYSICAL", Name = "Rol físico", MaterializationMode = TechnicalRoleMaterializationModes.PlatformEntitlement,
            BusinessApplicationId = local.BusinessApplicationId, ConnectorId = local.ConnectorId, TechnicalAccessResourceId = local.TechnicalAccessResourceId };
        db.Add(physical);
        await db.SaveChangesAsync();
        var policy = new AccessGovernancePolicy { Name = "Política del destino", TechnicalRoleId = physical.Id, BusinessApplicationId = local.BusinessApplicationId };
        db.Add(policy);
        await db.SaveChangesAsync();
        var logicalProposal = new TechnicalRole { Id = physical.Id, Code = physical.Code, Name = physical.Name };
        error = await Assert.ThrowsAsync<InvalidOperationException>(() => graph.ValidateCompositionAsync(logicalProposal, [local.Id], []));
        Assert.Contains(policy.Name, error.Message, StringComparison.Ordinal);
        policy.BusinessApplicationId = null;
        await db.SaveChangesAsync();
        Assert.Single(await graph.ValidateCompositionAsync(logicalProposal, [local.Id], []));

        var empty = new TechnicalRole { Code = "EMPTY", Name = "Contenedor vacío" };
        db.Add(empty);
        await db.SaveChangesAsync();
        Assert.NotNull(await new AccessCatalogPublicBoundaryService(db).ValidateSoDRuleScopeAsync(new SoDRule
            { FirstTechnicalRoleId = empty.Id, SecondTechnicalPermissionId = local.Id, BusinessApplicationId = local.BusinessApplicationId }));
    }
}
