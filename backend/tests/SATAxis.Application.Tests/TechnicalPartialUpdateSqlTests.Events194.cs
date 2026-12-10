using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Application.TechnicalAccess;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Batch;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class TechnicalPartialUpdateSqlTests
{
    [LiveSqlServerTheory, InlineData(true, false), InlineData(false, false), InlineData(true, true), InlineData(false, true), Trait("Category", "LiveConnector")]
    public async Task TechnicalCatalogFactsStartAtApplicationAndDeduplicateTheDestinationResponsibilities(bool role, bool creating)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        await using var setup = fixture.CreateContext();
        var actors = await TechnicalNoticeActors194Async(setup);
        var originalRole = await setup.TechnicalRoles.SingleAsync();
        if (role) setup.Add(new TechnicalRolePermission { TechnicalRoleId = originalRole.Id, TechnicalPermissionId = await setup.TechnicalPermissions.Select(row => row.Id).SingleAsync() });
        await ExplicitGovernanceTestPolicies.ImmediateAsync(setup, nameof(TechnicalRole), nameof(TechnicalPermission));
        await setup.SaveChangesAsync();
        await using var db = new SataxisDbContext(fixture.Options, new GovernanceActor(actors.Requester));
        var model = GovernanceService(db, actors.Requester);
        if (role)
        {
            var before = (await model.GetTechnicalRoleAsync(seed.Role))!;
            var request = PutTechnicalRoleRequest.From(before).ToSaveRequest() with
            { Code = creating ? "EV194-ALTA-ROL" : before.Code, Name = creating ? "Rol nuevo" : before.Name,
                Description = "Descripción privada", Reason = "Motivo privado", RowVersion = creating ? null : before.RowVersion };
            await model.SaveTechnicalRoleAsync(creating ? null : seed.Role, request);
        }
        else
        {
            var before = (await model.GetTechnicalPermissionAsync(seed.Permission))!;
            var request = PutTechnicalPermissionRequest.From(before).ToSaveRequest() with
            { Code = creating ? "EV194-ALTA-PERM" : before.Code, Name = creating ? "Permiso nuevo" : before.Name,
                Description = "Descripción privada", Reason = "Motivo privado", RowVersion = creating ? null : before.RowVersion };
            await model.SaveTechnicalPermissionAsync(creating ? null : seed.Permission, request);
        }
        Assert.Empty(await TechnicalFacts194(db).ToArrayAsync());
        var task = await db.ExecutionQueueItems.SingleAsync();
        task.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        await model.ApplyProposedModelByInternalTaskIdAsync(task.Id);
        await model.ApplyProposedModelByInternalTaskIdAsync(task.Id);
        await FinishTechnicalNotice194Async(db, task);
        var fact = Assert.Single(await TechnicalFacts194(db).ToArrayAsync());
        Assert.DoesNotContain("Descripción privada", fact.Summary); Assert.DoesNotContain("Motivo privado", fact.Summary);
        var copies = await db.UserNotifications.Where(row => row.NotificationOccurrenceId == fact.Id).ToArrayAsync();
        Assert.Equal(2, copies.Length);
        Assert.Contains(copies, row => row.RecipientSysUserId == actors.Requester.Id && row.ReceiptReason.Contains("Solicitante"));
        var ownerCopy = Assert.Single(copies.Where(row => row.RecipientSysUserId == actors.Owner.Id));
        Assert.Contains("Responsable técnico de Aplicación", ownerCopy.ReceiptReason);
        Assert.Contains("Responsable técnico de Conector", ownerCopy.ReceiptReason);
        Assert.Contains("Responsable de seguridad de Plataforma", ownerCopy.ReceiptReason);
        var detail = await new UserNotificationCenterService(db, new GovernanceActor(actors.Owner)).DetailAsync(ownerCopy.PublicId, default);
        Assert.NotNull(detail); Assert.Null(detail.Context); Assert.Empty(detail.Resources!); Assert.False(detail.CanOpenOrigin);
        Assert.Contains("Responsable técnico de Conector", detail.Notification.ReceiptReason);
        Assert.DoesNotContain(await db.NotificationOccurrences.ToArrayAsync(), row => row.SourceType == "Model" && row.Kind == "ProcessResult");
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task TechnicalContainerRemovalKeepsItsFormerDestinationsAndAppliedAudienceWhilePending()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        await using var setup = fixture.CreateContext(); var actors = await TechnicalNoticeActors194Async(setup);
        var role = await setup.TechnicalRoles.SingleAsync(); var permission = await setup.TechnicalPermissions.SingleAsync();
        var affected = new Person { EmployeeNumber = "EV194-AFECTADO", FirstName = "Persona", LastName = "Afectada" };
        var labor = new LaborRole { Code = "EV194", Name = "Rol Laboral" };
        setup.AddRange(affected, labor, new TechnicalRolePermission { TechnicalRoleId = role.Id, TechnicalPermissionId = permission.Id });
        await setup.SaveChangesAsync();
        setup.AddRange(new SysUser { Username = "afectado", Email = "afectado@example.invalid", PersonId = affected.Id, IsActive = true },
            new LaborRoleTechnicalRoleRequirement { LaborRoleId = labor.Id, TechnicalRoleId = role.Id },
            new PersonAdditionalLaborRoleAssignment { PersonId = affected.Id, LaborRoleId = labor.Id });
        await ExplicitGovernanceTestPolicies.ImmediateAsync(setup, nameof(TechnicalRole)); await setup.SaveChangesAsync();
        await using var db = new SataxisDbContext(fixture.Options, new GovernanceActor(actors.Requester));
        var model = GovernanceService(db, actors.Requester);
        var before = (await model.GetTechnicalRoleAsync(seed.Role))!;
        await model.SaveTechnicalRoleAsync(seed.Role, PutTechnicalRoleRequest.From(before).ToSaveRequest() with
            { TechnicalPermissionIds = [], Reason = "Retirar contenido" });
        var root = await db.ExecutionQueueItems.SingleAsync(); root.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        Assert.Contains(affected.Id, await model.ApplyProposedModelByInternalTaskIdAsync(root.Id));
        Assert.Empty(await TechnicalFacts194(db).ToArrayAsync());
        var start = Assert.Single(await db.NotificationOccurrences.Where(row => row.SourceType == "Catalog" && row.Kind == "ProcessStarted").ToArrayAsync());
        var firstCopy = await db.UserNotifications.SingleAsync(row => row.NotificationOccurrenceId == start.Id && row.RecipientSysUserId == actors.Owner.Id);
        firstCopy.IsRead = true; firstCopy.ReadAt = DateTimeOffset.UtcNow; firstCopy.IsArchived = true; await db.SaveChangesAsync();
        // Cambiar responsables después de aplicar no reescribe la audiencia de este comando.
        var application = await db.BusinessApplications.SingleAsync(); application.TechnicalOwnerPersonId = null;
        (await db.Connectors.SingleAsync()).TechnicalOwnerPersonId = null;
        (await db.TechnicalPlatforms.SingleAsync()).SecurityOwnerPersonId = null; await db.SaveChangesAsync();
        await FinishTechnicalNotice194Async(db, root);
        var final = Assert.Single(await TechnicalFacts194(db).ToArrayAsync()); Assert.Equal(start.SourceId, final.SourceId);
        Assert.Equal(2, await db.UserNotifications.CountAsync(row => row.NotificationOccurrenceId == final.Id));
        Assert.True(firstCopy.IsRead); Assert.True(firstCopy.IsArchived);
        Assert.DoesNotContain(await db.UserNotifications.Include(row => row.Occurrence).ToArrayAsync(),
            row => row.RecipientSysUserId != actors.Requester.Id && row.RecipientSysUserId != actors.Owner.Id && row.Occurrence.SourceType == "Catalog");
        Assert.Contains(await db.UserNotifications.Where(row => row.NotificationOccurrenceId == final.Id).ToArrayAsync(), row => row.RecipientSysUserId == actors.Owner.Id);
    }

    [LiveSqlServerTheory, InlineData(true, false), InlineData(false, false), InlineData(true, true), InlineData(false, true), Trait("Category", "LiveConnector")]
    public async Task TechnicalDeletionFactsCoverAutomaticAndManualDispatchWithoutInventingAnOwner(bool role, bool manualDispatch)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync(); var seed = await SeedAsync(fixture);
        await using var setup = fixture.CreateContext(); var actors = await TechnicalNoticeActors194Async(setup);
        setup.Add(new SystemParameter { Key = WorkerDispatchParameterKeys.AccessModelChange,
            Value = manualDispatch ? WorkerDispatchModes.Manual : WorkerDispatchModes.AutomaticAfterApproval });
        await setup.SaveChangesAsync();
        await using var db = new SataxisDbContext(fixture.Options, new GovernanceActor(actors.Requester));
        var service = new TechnicalCatalogLifecycleService(db, PartialUpdateSqlFixture.Audit(db),
            new AccessChangeTaskApplicationService(db, new GovernanceActor(actors.Requester)), new AccessImpactPopulationQuery(db));
        var response = role ? await service.DeleteTechnicalRoleAsync(seed.Role, operationReason: "Retirar el catálogo")
            : await service.DeleteTechnicalPermissionAsync(seed.Permission, operationReason: "Retirar el catálogo");
        Assert.True(response.Status is UseCaseHttpStatus.Ok or UseCaseHttpStatus.Created);
        Assert.Empty(await TechnicalFacts194(db).ToArrayAsync());
        var task = await db.ExecutionQueueItems.SingleAsync();
        Assert.Equal(manualDispatch ? ExecutionQueueStatuses.Paused : ExecutionQueueStatuses.Queued, task.Status);
        task.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        var internalId = role ? await db.TechnicalRoles.Select(row => row.Id).SingleAsync() : await db.TechnicalPermissions.Select(row => row.Id).SingleAsync();
        Assert.Equal(UseCaseHttpStatus.Ok, (await ApplyDeletionAsync(service, role ? nameof(TechnicalRole) : nameof(TechnicalPermission), internalId, task.Id)).Status);
        Assert.Equal(UseCaseHttpStatus.Ok, (await ApplyDeletionAsync(service, role ? nameof(TechnicalRole) : nameof(TechnicalPermission), internalId, task.Id)).Status);
        await FinishTechnicalNotice194Async(db, task);
        var fact = Assert.Single(await TechnicalFacts194(db).ToArrayAsync());
        Assert.Equal(role ? 1 : 2, await db.UserNotifications.CountAsync(row => row.NotificationOccurrenceId == fact.Id));
        Assert.DoesNotContain(await db.NotificationOccurrences.ToArrayAsync(), row => row.SourceType == "Model" && row.Kind == "ProcessResult");
    }

    private static async Task<(SysUser Requester, SysUser Owner)> TechnicalNoticeActors194Async(SataxisDbContext db)
    {
        var (requester, _) = await SeedGovernanceActorsAsync(db);
        var requesterPerson = new Person { EmployeeNumber = "EV194-SOL", FirstName = "Ana", LastName = "Solicitante" };
        var ownerPerson = new Person { EmployeeNumber = "EV194-RESP", FirstName = "Luis", LastName = "Responsable" };
        db.AddRange(requesterPerson, ownerPerson); await db.SaveChangesAsync(); requester.PersonId = requesterPerson.Id;
        var owner = new SysUser { Username = "responsable", Email = "responsable@example.invalid", PersonId = ownerPerson.Id, IsActive = true };
        db.Add(owner);
        var application = await db.BusinessApplications.SingleAsync();
        application.FunctionalOwnerPersonId = requesterPerson.Id; application.TechnicalOwnerPersonId = ownerPerson.Id;
        (await db.Connectors.SingleAsync()).TechnicalOwnerPersonId = ownerPerson.Id;
        (await db.TechnicalPlatforms.SingleAsync()).SecurityOwnerPersonId = ownerPerson.Id;
        await db.SaveChangesAsync(); return (requester, owner);
    }

    private static IQueryable<NotificationOccurrence> TechnicalFacts194(SataxisDbContext db)
        => db.NotificationOccurrences.Where(row => row.SourceType == "Catalog" && row.Kind == "ProcessResult"
            && (row.ResourceType == nameof(TechnicalRole) || row.ResourceType == nameof(TechnicalPermission)));

    private static async Task FinishTechnicalNotice194Async(SataxisDbContext db, ExecutionQueueItem root)
    { root.Status = ExecutionQueueStatuses.Completed; root.FinishedAt = DateTimeOffset.UtcNow; await db.SaveChangesAsync(); }
}
