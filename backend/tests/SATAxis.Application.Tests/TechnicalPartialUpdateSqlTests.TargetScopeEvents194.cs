using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Application.TechnicalAccess;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Batch;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;
using SATAxis.Worker.QueueProcessing;

namespace SATAxis.Application.Tests;

public sealed partial class TechnicalPartialUpdateSqlTests
{
    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData(false, false), InlineData(false, true)]
    [InlineData(true, false), InlineData(true, true)]
    public async Task AssignedTargetScopeEvent194ChangesOnlyItsMaterializedContentsAndKeepsOneFinal(bool includeContents, bool governed)
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        await using var setup = fixture.CreateContext();
        var actors = await TechnicalNoticeActors194Async(setup);
        var focus = new Person { EmployeeNumber = "ALCANCE194", FirstName = "Persona", LastName = "Asignada" };
        var other = new Person { EmployeeNumber = "OTRA194", FirstName = "Persona", LastName = "Ajena" };
        var source = new LaborRole { Code = "FUENTE-ALCANCE194", Name = "Consume el Rol físico" };
        setup.AddRange(focus, other, source);
        await setup.SaveChangesAsync();
        var access = await AssignedCatalogEvent194Sql.SeedAccessAsync(setup, focus, other);
        var subject = await setup.TechnicalRoles.SingleAsync(x => x.PublicId == seed.Role);
        subject.MaterializationMode = TechnicalRoleMaterializationModes.PlatformEntitlement;
        subject.DefaultTargetScope = includeContents ? TechnicalRoleOperationTargetScopes.RoleOnly : TechnicalRoleOperationTargetScopes.RoleAndContents;
        subject.BusinessApplicationId = access.Shared.BusinessApplicationId;
        subject.ConnectorId = access.Shared.ConnectorId;
        subject.TechnicalAccessResourceId = access.Shared.TechnicalAccessResourceId;
        subject.Action = "AdGroupMembership";
        setup.AddRange(new TechnicalRolePermission { TechnicalRoleId = subject.Id, TechnicalPermissionId = access.Shared.Id },
            new LaborRoleTechnicalRoleRequirement { LaborRoleId = source.Id, TechnicalRoleId = subject.Id },
            new PersonAdditionalLaborRoleAssignment { PersonId = focus.Id, LaborRoleId = source.Id, ValidFrom = DateTimeOffset.UtcNow.AddYears(-1) });
        foreach (var operation in new[] { "Query", "Grant", "Revoke", "Verify", "Rollback" })
            setup.Add(new TechnicalRoleOperation { TechnicalRoleId = subject.Id, OperationType = operation,
                ConfigurationSource = TechnicalRoleOperationConfigurationSources.Inherited });
        var app = await setup.BusinessApplications.SingleAsync(x => x.Id == access.Shared.BusinessApplicationId);
        app.FunctionalOwnerPersonId = actors.Requester.PersonId;
        app.TechnicalOwnerPersonId = actors.Owner.PersonId;
        var connector = await setup.Connectors.SingleAsync(x => x.Id == access.Shared.ConnectorId);
        connector.TechnicalOwnerPersonId = actors.Owner.PersonId;
        await setup.SaveChangesAsync();
        await AssignedCatalogEvent194Sql.PoliciesAsync(setup, nameof(TechnicalRole), governed);
        await using var db = new SataxisDbContext(fixture.Options, new GovernanceActor(actors.Requester));
        var actions = new AccessChangeTaskApplicationService(db, new GovernanceActor(actors.Requester));
        var queue = new ExecutionQueueService(db, new GovernanceActor(actors.Requester));
        var model = GovernanceService(db, actors.Requester);
        var impact = new AccessImpactService(db, PartialUpdateSqlFixture.Audit(db), new EffectiveAccessCalculationService(db), null!,
            AgileGovernedLifecycleRuntimeTests.RecipientAccessWithoutExternalEffects(), modelTasks: actions);
        var handler = new AccessImpactQueueJobHandler(impact, new AccessImpactPopulationQuery(db), null!, null!, null!, null!, null!,
            executionQueue: queue, technicalModels: model, sodActivationGuard: new SoDActivationGuard(db));
        var before = (await model.GetTechnicalRoleAsync(subject.PublicId))!;
        var targetScope = includeContents ? TechnicalRoleOperationTargetScopes.RoleAndContents : TechnicalRoleOperationTargetScopes.RoleOnly;
        await model.SaveTechnicalRoleAsync(before.Id, PutTechnicalRoleRequest.From(before).ToSaveRequest() with
            { DefaultTargetScope = targetScope, Reason = "Motivo privado 194" });
        var root = await db.ExecutionQueueItems.SingleAsync();
        Assert.Equal(ExecutionOperationTypes.UpdateAttributes, root.OperationType);
        await AssignedCatalogEvent194Sql.FinishAsync(db, fixture, queue, handler, actions, root, focus, other, access,
            [actors.Requester.Id, actors.Owner.Id], assignedEvents194Output, "TechnicalRole", includeContents, governed);
        await using var verify = fixture.CreateContext();
        var after = await verify.TechnicalRoles.SingleAsync(x => x.Id == subject.Id);
        Assert.Equal(targetScope, after.DefaultTargetScope);
        Assert.Equal(subject.TechnicalAccessResourceId, after.TechnicalAccessResourceId);
        Assert.Equal(subject.MaterializationMode, after.MaterializationMode);
        Assert.Contains(await verify.TechnicalRolePermissions.Where(x => x.TechnicalRoleId == subject.Id).ToArrayAsync(),
            x => x.TechnicalPermissionId == access.Shared.Id);
    }
}
