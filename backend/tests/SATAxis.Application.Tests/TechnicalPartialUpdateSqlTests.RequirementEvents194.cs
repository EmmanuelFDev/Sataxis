using System.Data;
using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Application.Tests;

public sealed partial class TechnicalPartialUpdateSqlTests
{
    [LiveSqlServerTheory, InlineData(false, false), InlineData(true, false), InlineData(false, true), InlineData(true, true), Trait("Category", "LiveConnector")]
    public async Task RequirementNotice194KeepsOneInterventionPerActorAndCycleAfterRetention(bool retireFirstNotice, bool ambiguous)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync(); await SeedAsync(fixture);
        await using var setup = fixture.CreateContext(); var actors = await TechnicalNoticeActors194Async(setup);
        var adminRole = await setup.SysRoles.SingleAsync(x => x.Code == SysRoleCodes.SuperAdministrator);
        setup.Add(new SysUserRole { SysUserId = actors.Owner.Id, SysRoleId = adminRole.Id });
        var incident = new AccessDeviation { DeviationNumber = "EV194-REQ", DeviationType = ambiguous ? AccessDeviationTypes.AmbiguousRecipientAccount : AccessDeviationTypes.MissingRecipientAccount,
            Status = AccessDeviationStatuses.Open, PersonId = actors.Requester.PersonId, AssignedSysUserId = actors.Owner.Id,
            BusinessApplicationId = await setup.BusinessApplications.Select(x => (long?)x.Id).SingleAsync() };
        setup.Add(incident); await setup.SaveChangesAsync();
        var registration = new ExecutionQueueItem { JobType = ExecutionQueueTypes.LogicalAccountRequirement,
            RequestSource = FormalLogicalAccountCause.RegistrationSource, EntityType = nameof(AccessDeviation), EntityId = incident.Id,
            RequestedBySysUserId = actors.Requester.Id, Status = ExecutionQueueStatuses.Completed, PayloadJson = "{}", ResultJson = "{}",
            StartedAt = DateTimeOffset.UtcNow, FinishedAt = DateTimeOffset.UtcNow };
        setup.Add(registration); await setup.SaveChangesAsync();
        await using var db = new SataxisDbContext(fixture.Options, new GovernanceActor(actors.Requester));
        var strategy = db.Database.CreateExecutionStrategy();
        await strategy.ExecuteAsync(async () =>
        {
            await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
            var requirement = await db.AccessDeviations.SingleAsync(x => x.Id == incident.Id);
            await LogicalAccountRequirementNotice.CaptureAsync(db, requirement, default);
            await LogicalAccountRequirementNotice.CaptureAsync(db, requirement, default);
            var first = Assert.Single(await db.NotificationOccurrences.Where(x => x.SourceType == "LogicalAccountRequirement").ToArrayAsync());
            var applicationName = await db.BusinessApplications.Select(x => x.Name).SingleAsync();
            Assert.Equal("Cuenta pendiente para Ana Solicitante", first.Title);
            Assert.Equal($"Definí qué Cuenta de Ana Solicitante recibirá los accesos de {applicationName}.", first.Summary);
            var firstCopy = Assert.Single(await db.UserNotifications.Where(x => x.NotificationOccurrenceId == first.Id).ToArrayAsync());
            Assert.Equal(actors.Owner.Id, firstCopy.RecipientSysUserId);
            var detail194 = await new UserNotificationCenterService(db, new GovernanceActor(actors.Owner)).DetailAsync(firstCopy.PublicId, default);
            Assert.NotNull(detail194); Assert.True(detail194.CanOpenOrigin);
            Assert.True(detail194.Notification.RequiresAction);
            var ownerCenter = new UserNotificationCenterService(db, new GovernanceActor(actors.Owner));
            Assert.Equal(1, (await ownerCenter.SummaryAsync(default)).ActionRequiredCount);
            var actionableNotice = Assert.Single((await ownerCenter.ListAsync(new() { RequiresAction = true }, false, default)).Items);
            Assert.True(actionableNotice.RequiresAction);
            firstCopy.IsRead = true; firstCopy.IsArchived = true;
            if (retireFirstNotice)
            {
                firstCopy.ReadAt = DateTimeOffset.UtcNow.AddDays(-181);
                first.OccurredAt = DateTimeOffset.UtcNow.AddDays(-181);
            }
            await db.SaveChangesAsync();
            if (retireFirstNotice)
            {
                Assert.Equal(1, await new NotificationRetentionService(db).PurgeAsync(default));
                db.Entry(firstCopy).State = EntityState.Detached;
                db.Entry(first).State = EntityState.Detached;
            }
            requirement.Description = "Nueva evidencia privada del mismo bloqueo"; await db.SaveChangesAsync();
            await LogicalAccountRequirementNotice.CaptureAsync(db, requirement, default);
            Assert.Equal(retireFirstNotice ? 0 : 1, await db.NotificationOccurrences.CountAsync(x => x.SourceType == "LogicalAccountRequirement"));
            requirement.AssignedSysUserId = actors.Requester.Id; await db.SaveChangesAsync();
            if (!retireFirstNotice) Assert.False((await ownerCenter.DetailAsync(firstCopy.PublicId, default))!.Notification.RequiresAction);
            await LogicalAccountRequirementNotice.CaptureAsync(db, requirement, default);
            await LogicalAccountRequirementNotice.CaptureAsync(db, requirement, default);
            Assert.Equal(retireFirstNotice ? 1 : 2, await db.NotificationOccurrences.CountAsync(x => x.SourceType == "LogicalAccountRequirement" && x.Kind == "ProcessAttention"));
            requirement.AssignedSysUserId = actors.Owner.Id; await db.SaveChangesAsync();
            await LogicalAccountRequirementNotice.CaptureAsync(db, requirement, default);
            await LogicalAccountRequirementNotice.CaptureAsync(db, requirement, default);
            if (!retireFirstNotice) Assert.False((await ownerCenter.DetailAsync(firstCopy.PublicId, default))!.Notification.RequiresAction);
            Assert.Equal(1, (await ownerCenter.SummaryAsync(default)).ActionRequiredCount);
            Assert.Equal(retireFirstNotice ? 2 : 3, await db.NotificationOccurrences.CountAsync(x => x.SourceType == "LogicalAccountRequirement" && x.Kind == "ProcessAttention"));
            requirement.Status = AccessDeviationStatuses.Closed; await db.SaveChangesAsync();
            await LogicalAccountRequirementNotice.CaptureAsync(db, requirement, default);
            await LogicalAccountRequirementNotice.CaptureAsync(db, requirement, default);
            Assert.Empty(await db.NotificationOccurrences.Where(x => x.SourceType == "LogicalAccountRequirement" && x.Kind == "ProcessResult").ToArrayAsync());
            var resolution = Assert.Single(await db.NotificationFollowUps.Where(x => x.State == "RequirementResolved").ToArrayAsync());
            Assert.Null(resolution.EvidenceEventId); Assert.True(resolution.IsFinal);
            Assert.Equal(retireFirstNotice ? 2 : 3, await db.UserNotifications.CountAsync(x => x.Occurrence.SourceType == "LogicalAccountRequirement"));
            var resolvedCopy = await db.UserNotifications.SingleAsync(x => x.NotificationOccurrenceId == resolution.NotificationOccurrenceId);
            var resolvedDetail = await new UserNotificationCenterService(db, new GovernanceActor(actors.Owner)).DetailAsync(resolvedCopy.PublicId, default);
            Assert.NotNull(resolvedDetail); Assert.Equal("RequirementResolved", resolvedDetail.Notification.State!.Code);
            Assert.Equal("Requisito de Cuenta cerrado", resolvedDetail.Notification.State.Label);
            Assert.False(resolvedDetail.Notification.RequiresAction);
            Assert.Equal(0, (await ownerCenter.SummaryAsync(default)).ActionRequiredCount);
            // Una recurrencia necesita evidencia nueva; una edición operativa no reabre el caso.
            requirement.SourceDetectedAt = DateTimeOffset.UtcNow.AddSeconds(1);
            requirement.Status = AccessDeviationStatuses.Open; await db.SaveChangesAsync();
            await LogicalAccountRequirementNotice.CaptureAsync(db, requirement, default);
            var attentionCount = await db.NotificationOccurrences.CountAsync(x => x.SourceType == "LogicalAccountRequirement" && x.Kind == "ProcessAttention");
            Assert.True(attentionCount == (retireFirstNotice ? 3 : 4),
                $"Atenciones: {attentionCount}; estado de incidencia: {requirement.Status}; comprobante: {(await db.ExecutionQueueItems.SingleAsync(x => x.Id == registration.Id)).ResultJson}; claves: {string.Join(", ", await db.NotificationOccurrences.Where(x => x.SourceType == "LogicalAccountRequirement").Select(x => x.EventKey).ToArrayAsync())}");
            Assert.True(firstCopy.IsRead); Assert.True(firstCopy.IsArchived);
            var ownerRole = await db.SysUserRoles.SingleAsync(x => x.SysUserId == actors.Owner.Id && x.SysRoleId == adminRole.Id);
            db.Remove(ownerRole); await db.SaveChangesAsync();
            Assert.Equal(0, (await ownerCenter.SummaryAsync(default)).ActionRequiredCount);
            await transaction.CommitAsync();
        });
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task RequirementClosureEvent194IsSilentForAWholeBatchWithoutPreviousIntervention()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync(); await SeedAsync(fixture);
        await using var setup = fixture.CreateContext(); var actors = await TechnicalNoticeActors194Async(setup);
        var applicationId = await setup.BusinessApplications.Select(x => x.Id).SingleAsync();
        var incidents = Enumerable.Range(0, 50).Select(i => new AccessDeviation { DeviationNumber = "SILENT194-" + i,
            DeviationType = AccessDeviationTypes.MissingRecipientAccount, Status = AccessDeviationStatuses.Open,
            PersonId = actors.Requester.PersonId, AssignedSysUserId = actors.Owner.Id, BusinessApplicationId = applicationId }).ToArray();
        setup.AddRange(incidents); await setup.SaveChangesAsync();
        setup.AddRange(incidents.Select(incident => new ExecutionQueueItem { JobType = ExecutionQueueTypes.LogicalAccountRequirement,
            RequestSource = FormalLogicalAccountCause.RegistrationSource, EntityType = nameof(AccessDeviation), EntityId = incident.Id,
            RequestedBySysUserId = actors.Requester.Id, Status = ExecutionQueueStatuses.Completed, PayloadJson = "{}", ResultJson = "{}" }));
        await setup.SaveChangesAsync();
        await using var db = new SataxisDbContext(fixture.Options, new GovernanceActor(actors.Requester));
        foreach (var incident in await db.AccessDeviations.Where(x => x.DeviationNumber.StartsWith("SILENT194-")).ToArrayAsync())
        {
            await LogicalAccountRequirementNotice.CaptureAsync(db, incident, default, requiresAction: false);
            incident.Status = AccessDeviationStatuses.Closed; await db.SaveChangesAsync();
            await LogicalAccountRequirementNotice.CaptureAsync(db, incident, default);
            await LogicalAccountRequirementNotice.CaptureAsync(db, incident, default);
        }
        await using var verify = fixture.CreateContext();
        Assert.Empty(await verify.NotificationOccurrences.Where(x => x.SourceType == "LogicalAccountRequirement").ToArrayAsync());
        Assert.Empty(await verify.UserNotifications.ToArrayAsync()); Assert.Empty(await verify.NotificationFollowUps.ToArrayAsync());
    }
}
