using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;
using SATAxis.Worker.QueueProcessing;

namespace SATAxis.Application.Tests;

public sealed partial class AccountModelGovernanceSqlTests
{
    [LiveSqlServerTheory, InlineData(false), InlineData(true), Trait("Category", "LiveConnector")]
    public async Task AccountScopeDoesNotInventAuthorityForMissingEvidenceOrHistoricalApplications(bool historical)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var seed = fixture.CreateContext(); var data = await SeedAsync(seed, false);
        await using var db = new SataxisDbContext(fixture.Options, new Actor(data.Requester));
        var account = await db.Accounts.SingleAsync(row => row.Id == data.Account.Id);
        var originalNotes = account.Notes;
        var response = await Model(db, data.Requester).SaveModelAsync(data.Person.PublicId, account.PublicId, AccountNoticeRequest194(account));
        Assert.Equal(UseCaseHttpStatus.Ok, response.Status);
        var task = await db.ExecutionQueueItems.SingleAsync();
        task.Status = ExecutionQueueStatuses.Running;
        var snapshot = await db.AccessChangeEntitySnapshots.SingleAsync();
        snapshot.ApplicationCheckpointJson = null;
        if (historical) snapshot.AppliedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync();
        Assert.Null(await ModelReconciliationCheckpointReader.ReadAsync(db, task, default));
        if (historical)
            await Model(db, data.Requester).ApplyModelByInternalIdAsync(task.Id);
        else
            await Assert.ThrowsAsync<InvalidOperationException>(() => Model(db, data.Requester).ApplyModelByInternalIdAsync(task.Id));
        db.ChangeTracker.Clear();
        Assert.Equal(originalNotes, (await db.Accounts.SingleAsync(row => row.Id == account.Id)).Notes);
        Assert.Empty(await AccountFacts194(db).ToArrayAsync());
        Assert.Empty(await db.AccessRemediationTasks.ToArrayAsync());
    }

    [LiveSqlServerTheory, InlineData(false), InlineData(true), Trait("Category", "LiveConnector")]
    public async Task AccountAttributeNoticeIsBriefAndDoesNotNotifyItsHolder(bool queued)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var seed = fixture.CreateContext(); var data = await SeedAsync(seed, false);
        if (!queued)
        {
            var policy = await seed.ActionGovernancePolicies.SingleAsync(row => row.EntityType == nameof(Account) && row.OperationType == ExecutionOperationTypes.UpdateAttributes);
            policy.ExecutionMode = ActionExecutionModes.Immediate; await seed.SaveChangesAsync();
        }
        seed.Add(new SysUser { Username = "titular", PersonId = data.Person.Id, IsActive = true }); await seed.SaveChangesAsync();
        await using var db = new SataxisDbContext(fixture.Options, new Actor(data.Requester));
        var account = await db.Accounts.SingleAsync(row => row.Id == data.Account.Id);
        var response = await Model(db, data.Requester).SaveModelAsync(data.Person.PublicId, account.PublicId, AccountNoticeRequest194(account));
        Assert.Equal(UseCaseHttpStatus.Ok, response.Status);
        if (queued)
        {
            Assert.Empty(await AccountFacts194(db).ToArrayAsync());
            var task = await db.ExecutionQueueItems.SingleAsync();
            await ApplyAccountNotice194Async(db, data.Requester, task);
            await FinishAccountNotice194Async(db, task);
        }
        var fact = Assert.Single(await AccountFacts194(db).ToArrayAsync());
        Assert.DoesNotContain("Nota privada", fact.Summary); Assert.DoesNotContain("Motivo privado", fact.Summary);
        Assert.DoesNotContain(await db.NotificationOccurrences.ToArrayAsync(), row => row.Kind == "ProcessStarted");
        Assert.Equal(data.Requester.Id, (await db.UserNotifications.SingleAsync(row => row.Occurrence.SourceType == "Catalog")).RecipientSysUserId);
        account = await db.Accounts.SingleAsync(row => row.Id == account.Id);
        var noop = await Model(db, data.Requester).SaveModelAsync(data.Person.PublicId, account.PublicId, AccountNoticeRequest194(account));
        Assert.Equal(UseCaseHttpStatus.Ok, noop.Status); Assert.False(Assert.IsType<AccountModelSaveResponse>(noop.Value).Changed);
        Assert.Single(await AccountFacts194(db).ToArrayAsync());
    }

    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData(false, false), InlineData(false, true)]
    [InlineData(true, false), InlineData(true, true)]
    public async Task LegacyImmediatePolicyKeepsAccountActiveUntilWorkerAndWaitsOnlyForFrozenAccesses(bool withAccess, bool changeNotes)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var seed = fixture.CreateContext(); var data = await SeedAsync(seed, false);
        await ExplicitGovernanceTestPolicies.ImmediateAsync(seed, nameof(Account));
        foreach (var policy in await seed.ActionGovernancePolicies.Where(row => row.EntityType == nameof(Account)).ToArrayAsync())
        { policy.ExecutionMode = ActionExecutionModes.Immediate; policy.RequiredApprovalCount = 0; policy.ApprovalLevels = []; }
        data.Account.Status = "Active";
        var identity = await seed.AccountTechnicalConnections.SingleAsync();
        var role = await seed.TechnicalRoles.SingleAsync();
        if (withAccess)
        {
            data.OldRecipient.Status = "Active"; data.OldRecipient.BusinessApplicationConnectorId = data.NewRelation.Id;
            identity.ConnectorId = data.NewConnector.Id; identity.ResolutionStatus = AccountTechnicalConnectionResolutionStatuses.Verified;
            identity.ExternalAccountId = "identidad-sintetica"; identity.ExternalAccountIdType = "Prueba";
            var resource = new TechnicalAccessResource { Code = "AVISO-RECURSO", BusinessApplicationId = role.BusinessApplicationId,
                TechnicalConnectionId = identity.TechnicalConnectionId, ExternalReference = "rol_sintetico" };
            seed.Add(resource); await seed.SaveChangesAsync(); role.TechnicalAccessResourceId = resource.Id;
            seed.Add(new AccountTechnicalRoleAssignment { AccountId = data.Account.Id, ApplicationConnectorAccountRecipientId = data.OldRecipient.Id,
                TechnicalRoleId = role.Id, ObservedState = TechnicalAccessAssignmentStates.Present, LastObservedAt = DateTimeOffset.UtcNow });
        }
        seed.Add(new SysUser { Username = "titular", PersonId = data.Person.Id, IsActive = true }); await seed.SaveChangesAsync();
        await using var db = new SataxisDbContext(fixture.Options, new Actor(data.Requester));
        var account = await db.Accounts.SingleAsync(row => row.Id == data.Account.Id);
        var request = changeNotes ? AccountNoticeRequest194(account, "Inactive") : new SaveAccountModelRequest
        {
            RowVersion = account.RowVersion, Username = account.Username, Domain = account.Domain, IsPrivileged = account.IsPrivileged,
            Notes = account.Notes, Status = "Inactive", OperationReason = "Motivo privado"
        };
        var response = await Model(db, data.Requester).SaveModelAsync(data.Person.PublicId, account.PublicId, request);
        Assert.Equal(UseCaseHttpStatus.Ok, response.Status);
        // La política antigua sin votos también espera al Worker para una baja.
        var root = Assert.Single(await db.ExecutionQueueItems.ToArrayAsync());
        Assert.Equal(changeNotes ? ExecutionOperationTypes.UpdateAttributes : ExecutionOperationTypes.Deactivate, root.OperationType);
        var pending = await db.Accounts.AsNoTracking().SingleAsync(row => row.Id == account.Id);
        Assert.Equal("Active", pending.Status);
        Assert.Equal("Original", pending.Notes);
        Assert.Empty(await db.AccessRemediationTasks.ToArrayAsync());
        Assert.Empty(await AccountFacts194(db).ToArrayAsync());
        await ApplyAccountNotice194Async(db, data.Requester, root);
        var applied = await db.Accounts.AsNoTracking().SingleAsync(row => row.Id == account.Id);
        Assert.Equal("Inactive", applied.Status);
        Assert.Equal(request.Notes, applied.Notes);
        if (!withAccess)
        {
            await FinishAccountNotice194Async(db, root);
            Assert.Empty(await db.AccessRemediationTasks.ToArrayAsync());
            Assert.Single(await db.ExecutionQueueItems.ToArrayAsync());
            Assert.Single(await AccountFacts194(db).ToArrayAsync());
            Assert.DoesNotContain(await db.NotificationOccurrences.ToArrayAsync(), row => row.Kind == "ProcessStarted"); return;
        }
        Assert.Empty(await AccountFacts194(db).ToArrayAsync());
        var start = Assert.Single(await db.NotificationOccurrences.Where(row => row.SourceType == "Catalog" && row.Kind == "ProcessStarted").ToArrayAsync());
        var first = await db.UserNotifications.SingleAsync(row => row.NotificationOccurrenceId == start.Id);
        first.IsRead = true; first.ReadAt = DateTimeOffset.UtcNow; first.IsArchived = true; await db.SaveChangesAsync();
        // Una observación posterior no amplía los destinos autorizados de esta operación.
        var lateRole = new TechnicalRole { Code = "FUERA-DEL-ALCANCE", Name = "Rol observado después", BusinessApplicationId = role.BusinessApplicationId,
            ConnectorId = role.ConnectorId, TechnicalAccessResourceId = role.TechnicalAccessResourceId,
            MaterializationMode = TechnicalRoleMaterializationModes.PlatformEntitlement, DefaultTargetScope = TechnicalRoleOperationTargetScopes.RoleOnly };
        db.Add(lateRole); await db.SaveChangesAsync();
        db.Add(new AccountTechnicalRoleAssignment { AccountId = account.Id, ApplicationConnectorAccountRecipientId = data.OldRecipient.Id,
            TechnicalRoleId = lateRole.Id, ObservedState = TechnicalAccessAssignmentStates.Present, LastObservedAt = DateTimeOffset.UtcNow });
        await db.SaveChangesAsync();
        await ApplyAccountNotice194Async(db, data.Requester, root);
        var access = Assert.Single(await db.AccessRemediationTasks.ToArrayAsync());
        Assert.Equal(role.Id, access.TechnicalRoleId); Assert.Contains("Revoke", access.RemediationType);
        Assert.True(await db.Set<AccessRemediationTaskOrigin>().AnyAsync(origin => origin.ExecutionQueueItemId == root.Id && origin.AccessRemediationTaskId == access.Id));
        await FinishAccountNotice194Async(db, root); Assert.Empty(await AccountFacts194(db).ToArrayAsync());
        access.Status = AccessRemediationStatuses.Executed; access.ExecutedAt = DateTimeOffset.UtcNow; await db.SaveChangesAsync();
        foreach (var job in await db.ExecutionQueueItems.Where(row => row.EntityType == nameof(AccessRemediationTask) && row.EntityId == access.Id).ToArrayAsync())
            await FinishAccountNotice194Async(db, job);
        Assert.Empty(await AccountFacts194(db).ToArrayAsync());
        access.Status = AccessRemediationStatuses.Verified; access.VerifiedAt = DateTimeOffset.UtcNow; await db.SaveChangesAsync();
        var final = Assert.Single(await AccountFacts194(db).ToArrayAsync()); Assert.Equal(start.SourceId, final.SourceId);
        Assert.All(await db.UserNotifications.Where(row => row.Occurrence.SourceType == "Catalog").ToArrayAsync(),
            copy => Assert.Equal(data.Requester.Id, copy.RecipientSysUserId));
        Assert.Equal(2, await db.UserNotifications.CountAsync(row => row.Occurrence.SourceType == "Catalog"));
        var retained = await db.UserNotifications.AsNoTracking().SingleAsync(row => row.Id == first.Id);
        Assert.True(retained.IsRead); Assert.True(retained.IsArchived); Assert.Equal(first.ReadAt, retained.ReadAt);
        Assert.DoesNotContain(await db.NotificationOccurrences.ToArrayAsync(), row => row.SourceType == "Model" && row.Kind == "ProcessResult");
    }

    private static SaveAccountModelRequest AccountNoticeRequest194(Account account, string? status = null)
        => new() { RowVersion = account.RowVersion, Username = account.Username, Domain = account.Domain,
            IsPrivileged = account.IsPrivileged, Notes = "Nota privada", Status = status ?? account.Status, OperationReason = "Motivo privado" };

    [LiveSqlServerTheory, InlineData(false), InlineData(true), Trait("Category", "LiveConnector")]
    public async Task CompoundAccountSaveWaitsForWorkerAndKeepsOneAppliedCauseAndItsAccessVerification(bool deactivating)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var seed = fixture.CreateContext(); var data = await SeedAsync(seed, false);
        await ExplicitGovernanceTestPolicies.ImmediateAsync(seed, nameof(Account));
        foreach (var policy in await seed.ActionGovernancePolicies.Where(row => row.EntityType == nameof(Account)).ToArrayAsync())
        { policy.ExecutionMode = ActionExecutionModes.Immediate; policy.RequiredApprovalCount = 0; policy.ApprovalLevels = []; }
        if (deactivating)
        {
            data.Account.Status = "Active"; data.OldRecipient.Status = "Active";
            var identity = await seed.AccountTechnicalConnections.SingleAsync();
            identity.ResolutionStatus = AccountTechnicalConnectionResolutionStatuses.Verified;
            identity.ExternalAccountId = "identidad-sintetica"; identity.ExternalAccountIdType = "Prueba";
            var resource = new TechnicalAccessResource { Code = "RETIRO-RECURSO", BusinessApplicationId = data.OldApplication.Id,
                TechnicalConnectionId = identity.TechnicalConnectionId, ExternalReference = "rol_retirado" };
            seed.Add(resource); await seed.SaveChangesAsync();
            var retiredRole = new TechnicalRole { Code = "RETIRO", Name = "Rol del receptor retirado", BusinessApplicationId = data.OldApplication.Id,
                ConnectorId = data.OldConnector.Id, TechnicalAccessResourceId = resource.Id,
                MaterializationMode = TechnicalRoleMaterializationModes.PlatformEntitlement, DefaultTargetScope = TechnicalRoleOperationTargetScopes.RoleOnly };
            seed.Add(retiredRole); await seed.SaveChangesAsync();
            seed.Add(new AccountTechnicalRoleAssignment { AccountId = data.Account.Id, ApplicationConnectorAccountRecipientId = data.OldRecipient.Id,
                TechnicalRoleId = retiredRole.Id, ObservedState = TechnicalAccessAssignmentStates.Present, LastObservedAt = DateTimeOffset.UtcNow });
        }
        await seed.SaveChangesAsync();
        await using var db = new SataxisDbContext(fixture.Options, new Actor(data.Requester));
        var request = CompleteRequest(data);
        if (deactivating) { request.Status = "Inactive"; request.AddedConnectorIds = []; request.MainAccountChange = null; }
        var response = await Model(db, data.Requester).SaveModelAsync(data.Person.PublicId, data.Account.PublicId, request);
        Assert.True(response.Status == UseCaseHttpStatus.Ok, System.Text.Json.JsonSerializer.Serialize(response.Value));
        var returnedTask = Assert.IsType<AccountModelSaveResponse>(response.Value).Task;
        Assert.NotNull(returnedTask);
        var root = await db.ExecutionQueueItems.SingleAsync(row => row.EntityType == nameof(Account) && row.EntityId == data.Account.Id);
        Assert.Equal(root.PublicId, returnedTask.Id);
        Assert.Equal(ExecutionQueueStatuses.Paused, root.Status);
        var before = await db.Accounts.AsNoTracking().SingleAsync(row => row.Id == data.Account.Id);
        Assert.Equal(data.Account.RowVersion, before.RowVersion);
        Assert.Empty(await db.AccessRemediationTasks.ToArrayAsync());
        await ApplyAccountNotice194Async(db, data.Requester, root);
        await FinishAccountNotice194Async(db, root);
        var account = await db.Accounts.AsNoTracking().SingleAsync(row => row.Id == data.Account.Id);
        Assert.Equal(deactivating ? "Inactive" : "Active", account.Status); Assert.Equal(!deactivating, account.IsMainAccount); Assert.True(account.IsPrivileged);
        Assert.Equal(ExecutionQueueStatuses.Completed, root.Status);
        var start = Assert.Single(await db.NotificationOccurrences.Where(row => row.SourceType == "Catalog" && row.Kind == "ProcessStarted").ToArrayAsync());
        Assert.Empty(await AccountFacts194(db).ToArrayAsync());
        var work = await db.AccessRemediationTasks.Where(row => row.AccountId == account.Id).ToArrayAsync(); Assert.NotEmpty(work);
        foreach (var task in work)
        {
            Assert.True(await db.AccessRemediationTaskOrigins.AnyAsync(origin => origin.ExecutionQueueItemId == root.Id && origin.AccessRemediationTaskId == task.Id));
            foreach (var job in await db.ExecutionQueueItems.Where(row => row.EntityType == nameof(AccessRemediationTask) && row.EntityId == task.Id).ToArrayAsync())
                await FinishAccountNotice194Async(db, job);
            task.Status = AccessRemediationStatuses.Verified; task.VerifiedAt = DateTimeOffset.UtcNow; task.IsDryRunOnly = false;
            await db.SaveChangesAsync();
        }
        if (deactivating)
        {
            Assert.Empty(await AccountFacts194(db).ToArrayAsync());
            var retired = await db.ApplicationConnectorAccountRecipients.SingleAsync(row => row.Id == data.OldRecipient.Id);
            Assert.Equal("Retiring", retired.Status);
            foreach (var observation in await db.AccountTechnicalRoleAssignments.Where(row => row.ApplicationConnectorAccountRecipientId == retired.Id).ToArrayAsync())
            {
                observation.ObservedState = TechnicalAccessAssignmentStates.Absent;
                observation.LastVerifiedAt = DateTimeOffset.UtcNow; observation.LastObservedAt = DateTimeOffset.UtcNow;
            }
            await db.SaveChangesAsync();
            await Model(db, data.Requester).CompleteRetirementByInternalIdAsync(work[0].Id);
            Assert.True((await db.ApplicationConnectorAccountRecipients.IgnoreQueryFilters().SingleAsync(row => row.Id == retired.Id)).IsDeleted);
        }
        var final = Assert.Single(await AccountFacts194(db).ToArrayAsync()); Assert.Equal(start.SourceId, final.SourceId);
        Assert.Equal(2, await db.UserNotifications.CountAsync(row => row.Occurrence.SourceType == "Catalog"));
        Assert.DoesNotContain(await db.NotificationOccurrences.ToArrayAsync(), row => row.Kind == "ProcessResult" && row.SourceType == "Model");
    }
    private static IQueryable<NotificationOccurrence> AccountFacts194(SataxisDbContext db)
        => db.NotificationOccurrences.Where(row => row.SourceType == "Catalog" && row.ResourceType == nameof(Account) && row.Kind == "ProcessResult");
    private static async Task ApplyAccountNotice194Async(SataxisDbContext db, SysUser requester, ExecutionQueueItem task)
    {
        task.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        var item = (await new ExecutionQueueService(db).GetByInternalIdAsync(task.Id))!;
        var handler = new AccessImpactQueueJobHandler(null!, null!, null!, null!, null!, null!, null!, accountModels: Model(db, requester));
        await handler.HandleAsync(new(item, QueuePayload.Parse(item.PayloadJson), new Runtime()), default);
        await handler.HandleAsync(new(item, QueuePayload.Parse(item.PayloadJson), new Runtime()), default);
    }
    private static async Task FinishAccountNotice194Async(SataxisDbContext db, ExecutionQueueItem task)
    { task.Status = ExecutionQueueStatuses.Completed; task.FinishedAt = DateTimeOffset.UtcNow; await db.SaveChangesAsync(); }
}
