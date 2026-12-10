using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class AccountModelGovernanceSqlTests
{
    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData(false, false), InlineData(false, true), InlineData(true, false), InlineData(true, true)]
    public async Task IndependentRecipientRetirementEvents194KeepTheAccountAndWaitOnlyWhenAccessRemains(bool governed, bool hasAccess)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var setup = fixture.CreateContext(); var data = await SeedAsync(setup, false);
        if (!governed)
            foreach (var policy in await setup.ActionGovernancePolicies.ToArrayAsync()) policy.ExecutionMode = ActionExecutionModes.Immediate;
        var identity = await setup.AccountTechnicalConnections.SingleAsync();
        if (hasAccess)
        {
            data.Account.Status = "Active"; data.OldRecipient.Status = "Active";
            identity.ResolutionStatus = AccountTechnicalConnectionResolutionStatuses.Verified;
            identity.ExternalAccountId = "identidad-sintetica-retiro194"; identity.ExternalAccountIdType = "Prueba";
            var resource = new TechnicalAccessResource { Code = "RETIRO194", BusinessApplicationId = data.OldApplication.Id,
                TechnicalConnectionId = identity.TechnicalConnectionId, ExternalReference = "rol_retirado194" };
            setup.Add(resource); await setup.SaveChangesAsync();
            var role = new TechnicalRole { Code = "RETIRO194", Name = "Acceso del receptor", BusinessApplicationId = data.OldApplication.Id,
                ConnectorId = data.OldConnector.Id, TechnicalAccessResourceId = resource.Id,
                MaterializationMode = TechnicalRoleMaterializationModes.PlatformEntitlement, DefaultTargetScope = TechnicalRoleOperationTargetScopes.RoleOnly };
            setup.Add(role); await setup.SaveChangesAsync();
            setup.Add(new AccountTechnicalRoleAssignment { AccountId = data.Account.Id, ApplicationConnectorAccountRecipientId = data.OldRecipient.Id,
                TechnicalRoleId = role.Id, ObservedState = TechnicalAccessAssignmentStates.Present, LastObservedAt = DateTimeOffset.UtcNow });
        }
        await setup.SaveChangesAsync();
        await using var db = new SataxisDbContext(fixture.Options, new Actor(data.Requester)); var service = Model(db, data.Requester);
        var response = await service.UnlinkAsync(data.Person.PublicId, data.Account.PublicId, data.OldApplication.PublicId,
            data.OldConnector.PublicId, new("Retiro privado del vínculo"));
        Assert.True((int)response.Status < 400, System.Text.Json.JsonSerializer.Serialize(response));
        var root = await db.ExecutionQueueItems.SingleOrDefaultAsync(x => x.EntityType == nameof(Account) && x.EntityId == data.Account.Id && x.FinishedAt == null);
        if (root is not null)
        {
            root.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
            await service.ApplyModelByInternalIdAsync(root.Id);
            await new ExecutionQueueService(db).CompleteByInternalIdAsync(root.Id, new(true));
        }
        var work = await db.AccessRemediationTasks.Where(x => x.AccountId == data.Account.Id).ToArrayAsync();
        if (hasAccess)
        {
            var start = Assert.Single(await db.NotificationOccurrences.Where(x => x.SourceType == "Catalog").ToArrayAsync());
            Assert.Equal("ProcessStarted", start.Kind); Assert.NotEmpty(work);
            Assert.False((await db.ApplicationConnectorAccountRecipients.IgnoreQueryFilters().SingleAsync(x => x.Id == data.OldRecipient.Id)).IsDeleted);
            foreach (var task in work)
            {
                foreach (var job in await db.ExecutionQueueItems.Where(x => x.EntityType == nameof(AccessRemediationTask) && x.EntityId == task.Id).ToArrayAsync())
                    await new ExecutionQueueService(db).CompleteByInternalIdAsync(job.Id, new(true));
                task.Status = AccessRemediationStatuses.Verified; task.VerifiedAt = DateTimeOffset.UtcNow; task.IsDryRunOnly = false;
            }
            foreach (var observed in await db.AccountTechnicalRoleAssignments.Where(x => x.ApplicationConnectorAccountRecipientId == data.OldRecipient.Id).ToArrayAsync())
            { observed.ObservedState = TechnicalAccessAssignmentStates.Absent; observed.LastObservedAt = DateTimeOffset.UtcNow; observed.LastVerifiedAt = DateTimeOffset.UtcNow; }
            await db.SaveChangesAsync(); await service.CompleteRetirementByInternalIdAsync(work[0].Id);
        }
        else Assert.Empty(work);
        var facts = await db.NotificationOccurrences.Where(x => x.SourceType == "Catalog").ToArrayAsync();
        Assert.Equal(hasAccess ? 2 : 1, facts.Length); Assert.Single(facts, x => x.Kind == "ProcessResult");
        foreach (var fact in facts)
        {
            Assert.Equal(data.Account.PublicId, fact.ResourceId); Assert.DoesNotContain("privado", fact.Summary);
            Assert.Equal(data.Requester.Id, Assert.Single(await db.UserNotifications.Where(x => x.NotificationOccurrenceId == fact.Id).ToArrayAsync()).RecipientSysUserId);
        }
        Assert.True(await db.Accounts.AnyAsync(x => x.Id == data.Account.Id));
        Assert.True(await db.Accounts.AnyAsync(x => x.Id == data.Previous.Id && x.IsMainAccount));
        Assert.True(await db.ApplicationConnectorAccountRecipients.IgnoreQueryFilters().AnyAsync(x => x.Id == data.OldRecipient.Id && x.IsDeleted));
        Assert.Empty(await db.NotificationOccurrences.Where(x => x.Kind == "ProcessAttention" || x.Kind == "AccessVerificationResult"
            || x.SourceType == "Model" && x.Kind == "ProcessResult").ToArrayAsync());
    }
}
