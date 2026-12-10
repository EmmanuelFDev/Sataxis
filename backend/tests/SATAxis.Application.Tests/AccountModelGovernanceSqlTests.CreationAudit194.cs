using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Application.Tests;

public sealed partial class AccountModelGovernanceSqlTests
{
    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData(false, false), InlineData(false, true), InlineData(true, false), InlineData(true, true)]
    public async Task AccountCreationEvent194HasOneFinalWhenNoPermissionsAreApplied(bool queued, bool hasExpectedAccess)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var setup = fixture.CreateContext(); var creation = await CreationSeedAsync(setup, false);
        if (!hasExpectedAccess) setup.Remove(await setup.PersonAdditionalLaborRoleAssignments.SingleAsync(x => x.PersonId == creation.Person.Id));
        if (!queued) (await setup.ActionGovernancePolicies.SingleAsync(x => x.EntityType == nameof(Account) && x.OperationType == ExecutionOperationTypes.Create)).ExecutionMode = ActionExecutionModes.Immediate;
        await setup.SaveChangesAsync();
        await using var db = new SataxisDbContext(fixture.Options, new Actor(creation.Data.Requester));
        var model = Model(db, creation.Data.Requester);
        var response = await model.CreateAccountsByConnectorAsync(creation.Person.PublicId, creation.Request with {
            PreparationApplicationIds = [creation.Data.NewRelation.BusinessApplication.PublicId] });
        Assert.Equal(UseCaseHttpStatus.Ok, response.Status);
        var root = await db.ExecutionQueueItems.SingleAsync(x => x.EntityType == nameof(Person) && x.EntityId == creation.Person.Id);
        if (queued)
        {
            Assert.Empty(await db.NotificationOccurrences.Where(x => x.SourceType == "Catalog").ToArrayAsync());
            root.Status = ExecutionQueueStatuses.Running; root.StartedAt = DateTimeOffset.UtcNow; await db.SaveChangesAsync();
            await model.ApplyCreationPlanByInternalIdAsync(root.Id); await model.ApplyCreationPlanByInternalIdAsync(root.Id);
            await FinishAccountNotice194Async(db, root);
        }
        var account = await db.Accounts.SingleAsync(x => x.PersonId == creation.Person.Id);
        var consequences = await db.AccessRemediationTasks.Where(x => x.AccountId == account.Id).ToArrayAsync();
        Assert.NotEmpty(consequences);
        Assert.All(consequences, task => { Assert.Null(task.TechnicalRoleId); Assert.Null(task.TechnicalPermissionId); });
        Assert.Empty(await db.NotificationOccurrences.Where(x => x.SourceType == "Catalog" && x.ResourceId == creation.Person.PublicId).ToArrayAsync());
        foreach (var task in consequences)
        {
            foreach (var job in await db.ExecutionQueueItems.Where(x => x.EntityType == nameof(AccessRemediationTask) && x.EntityId == task.Id).ToArrayAsync())
                await FinishAccountNotice194Async(db, job);
            task.Status = AccessRemediationStatuses.Verified; task.VerifiedAt = DateTimeOffset.UtcNow; await db.SaveChangesAsync();
        }
        await using var verify = fixture.CreateContext();
        var fact = Assert.Single(await verify.NotificationOccurrences.Where(x => x.SourceType == "Catalog" && x.ResourceId == creation.Person.PublicId).ToArrayAsync());
        Assert.Equal("ProcessResult", fact.Kind); Assert.Equal("Cuenta creada", fact.Title);
        Assert.DoesNotContain("creación física", fact.Summary);
        var copy = Assert.Single(await verify.UserNotifications.Where(x => x.NotificationOccurrenceId == fact.Id).ToArrayAsync());
        Assert.Equal(creation.Data.Requester.Id, copy.RecipientSysUserId);
        Assert.Empty(await verify.NotificationOccurrences.Where(x => x.SourceType == "Model" && x.Kind == "ProcessResult").ToArrayAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task AccountPreparationFailureNoticeSeparatesLogicalCreationFromExternalVerification()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var setup = fixture.CreateContext(); var creation = await CreationSeedAsync(setup, false);
        setup.Remove(await setup.PersonAdditionalLaborRoleAssignments.SingleAsync(x => x.PersonId == creation.Person.Id));
        await setup.SaveChangesAsync();
        await using var db = new SataxisDbContext(fixture.Options, new Actor(creation.Data.Requester));
        var model = Model(db, creation.Data.Requester);
        var response = await model.CreateAccountsByConnectorAsync(creation.Person.PublicId, creation.Request with {
            PreparationApplicationIds = [creation.Data.NewRelation.BusinessApplication.PublicId] });
        Assert.Equal(UseCaseHttpStatus.Ok, response.Status);
        var root = await db.ExecutionQueueItems.SingleAsync(x => x.EntityType == nameof(Person) && x.EntityId == creation.Person.Id);
        root.Status = ExecutionQueueStatuses.Running; root.StartedAt = DateTimeOffset.UtcNow; await db.SaveChangesAsync();
        await model.ApplyCreationPlanByInternalIdAsync(root.Id); await FinishAccountNotice194Async(db, root);
        var account = await db.Accounts.SingleAsync(x => x.PersonId == creation.Person.Id);
        var checks = await db.AccessRemediationTasks.Where(x => x.AccountId == account.Id).ToArrayAsync();
        Assert.NotEmpty(checks);
        Assert.Empty(await db.NotificationOccurrences.Where(x => x.SourceType == "Catalog").ToArrayAsync());
        foreach (var check in checks)
        {
            Assert.Equal("GovernedAccountResolveOrLink", check.RemediationType);
            Assert.Null(check.TechnicalRoleId); Assert.Null(check.TechnicalPermissionId);
            check.Status = AccessRemediationStatuses.Failed; await db.SaveChangesAsync();
            foreach (var job in await db.ExecutionQueueItems.Where(x => x.EntityType == nameof(AccessRemediationTask) && x.EntityId == check.Id).ToArrayAsync())
            {
                job.Status = ExecutionQueueStatuses.Failed; job.FinishedAt = DateTimeOffset.UtcNow;
                await db.SaveChangesAsync();
            }
        }
        await using var verify = fixture.CreateContext();
        var final = Assert.Single(await verify.NotificationOccurrences.Where(x => x.ResourceId == creation.Person.PublicId).ToArrayAsync());
        Assert.Equal("Cuenta creada: comprobación finalizada con errores", final.Title); Assert.Equal("Error", final.Severity);
        Assert.Contains("La Cuenta lógica quedó creada en SATAxis.", final.Summary);
        Assert.Contains("No se pudo completar la comprobación de identidad externa.", final.Summary);
        Assert.Contains("Comprobaciones de identidad externa:", final.Summary); Assert.DoesNotContain("Tareas de acceso:", final.Summary);
        Assert.Equal(creation.Data.Requester.Id, (await verify.UserNotifications.SingleAsync(x => x.NotificationOccurrenceId == final.Id)).RecipientSysUserId);
        Assert.DoesNotContain(await verify.NotificationOccurrences.ToArrayAsync(), x => x.Kind == "ProcessAttention");
        var frozen = final.Summary;
        root.ProgressMessage = "Otro diagnóstico posterior"; await db.SaveChangesAsync();
        Assert.Equal(frozen, (await verify.NotificationOccurrences.AsNoTracking().SingleAsync(x => x.Id == final.Id)).Summary);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task AccountCreationPluralEvent194KeepsOneCauseForEveryCreatedAccount()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var setup = fixture.CreateContext(); var creation = await CreationSeedAsync(setup, false);
        var second = await AddCreationConnectorAsync(setup, creation.Data, "SECOND194");
        await using var db = new SataxisDbContext(fixture.Options, new Actor(creation.Data.Requester));
        var model = Model(db, creation.Data.Requester);
        var response = await model.CreateAccountsByConnectorAsync(creation.Person.PublicId, creation.Request with {
            Replicate = true, IsMainAccount = false, Decisions = [new(creation.Data.NewConnector.PublicId, "Create"), new(second.PublicId, "Create")] });
        Assert.Equal(UseCaseHttpStatus.Ok, response.Status);
        var root = await db.ExecutionQueueItems.SingleAsync(x => x.EntityType == nameof(Person) && x.EntityId == creation.Person.Id);
        root.Status = ExecutionQueueStatuses.Running; root.StartedAt = DateTimeOffset.UtcNow; await db.SaveChangesAsync();
        await model.ApplyCreationPlanByInternalIdAsync(root.Id); await FinishAccountNotice194Async(db, root);
        var accounts = await db.Accounts.Where(x => x.PersonId == creation.Person.Id).Select(x => x.Id).ToArrayAsync();
        Assert.Equal(2, accounts.Length);
        var frozenNames = await db.Accounts.Where(x => accounts.Contains(x.Id)).Select(x => x.Username).ToArrayAsync();
        var frozenApplication = creation.Data.NewRelation.BusinessApplication.Name;
        (await db.BusinessApplications.SingleAsync(x => x.Id == creation.Data.NewRelation.BusinessApplication.Id)).Name = "Aplicación renombrada194";
        foreach (var account in await db.Accounts.Where(x => accounts.Contains(x.Id)).ToArrayAsync()) account.Username = "renombrada194-" + account.Id;
        await db.SaveChangesAsync();
        Assert.Equal("Cuentas creadas: revisión de accesos pendiente de completar", (await db.NotificationOccurrences.SingleAsync(x => x.SourceType == "Catalog" && x.Kind == "ProcessStarted")).Title);
        foreach (var task in await db.AccessRemediationTasks.Where(x => x.AccountId.HasValue && accounts.Contains(x.AccountId.Value)).ToArrayAsync())
        {
            foreach (var job in await db.ExecutionQueueItems.Where(x => x.EntityType == nameof(AccessRemediationTask) && x.EntityId == task.Id).ToArrayAsync())
                await FinishAccountNotice194Async(db, job);
            task.Status = AccessRemediationStatuses.Verified; task.VerifiedAt = DateTimeOffset.UtcNow; await db.SaveChangesAsync();
        }
        await using var verify = fixture.CreateContext();
        var facts = await verify.NotificationOccurrences.Where(x => x.SourceType == "Catalog" && x.ResourceId == creation.Person.PublicId).ToArrayAsync();
        Assert.Equal(2, facts.Length); Assert.Equal("Cuentas creadas: revisión de accesos finalizada", Assert.Single(facts, x => x.Kind == "ProcessResult").Title);
        Assert.All(facts, fact => Assert.Equal(root.PublicId, fact.SourceId));
        var final = Assert.Single(facts, fact => fact.Kind == "ProcessResult");
        Assert.All(frozenNames, name => Assert.Contains(name, final.Summary));
        Assert.Contains(frozenApplication, final.Summary); Assert.DoesNotContain("renombrada194", final.Summary);
        Assert.Contains("Cuentas del alcance: 2", final.Summary); Assert.Contains("Tareas de acceso:", final.Summary);
        var copy = await verify.UserNotifications.SingleAsync(x => x.NotificationOccurrenceId == final.Id);
        var detail = (await new UserNotificationCenterService(verify, new Actor(creation.Data.Requester)).DetailAsync(copy.PublicId, default))!;
        Assert.Equal(2, detail.Resources!.Count(x => x.Kind == "account"));
        Assert.DoesNotContain(detail.Resources!, x => x.Label.Contains("renombrada194", StringComparison.Ordinal));
        Assert.Equal(final.Summary, detail.Context!.EventSummary);
    }
}
