using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Application.Tests;

public sealed partial class TechnicalPartialUpdateSqlTests
{
    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData("attributes", false), InlineData("attributes", true)]
    [InlineData("extend", false), InlineData("extend", true)]
    [InlineData("revoke", false), InlineData("revoke", true)]
    public async Task ExceptionLifecycleEvents194WaitForTheirOwnReconciliationAndPreserveTheAudience(string change, bool governed)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync(); await SeedAsync(fixture);
        await using var setup = fixture.CreateContext(); var actors = await TechnicalNoticeActors194Async(setup);
        await ExplicitGovernanceTestPolicies.ImmediateAsync(setup, nameof(AccessPolicyException));
        if (governed)
        {
            foreach (var policy in await setup.ActionGovernancePolicies.Where(x => x.EntityType == nameof(AccessPolicyException)).ToArrayAsync())
            { policy.ExecutionMode = ActionExecutionModes.Governed; policy.RequiredApprovalCount = 0; policy.ApprovalLevels = []; }
        }
        var permission = await setup.TechnicalPermissions.SingleAsync();
        var account = new Account { Username = "excepcion194", PersonId = actors.Requester.PersonId,
            TechnicalPlatformId = await setup.TechnicalPlatforms.Select(x => x.Id).SingleAsync(), Status = "Active" };
        setup.Add(account); await setup.SaveChangesAsync();
        var deviation = new AccessDeviation { DeviationNumber = "EX-CRUD194", PersonId = actors.Requester.PersonId, AccountId = account.Id,
            TechnicalPermissionId = permission.Id, DeviationType = AccessDeviationTypes.UnauthorizedAccess, Status = AccessDeviationStatuses.Open };
        setup.Add(deviation); await setup.SaveChangesAsync();
        var exception = new AccessPolicyException { AccessDeviationId = deviation.Id, Status = "Active", Justification = "Justificación original",
            ExpiresAt = DateTimeOffset.UtcNow.AddDays(2), ApprovedBySysUserId = actors.Requester.Id };
        setup.Add(exception); await setup.SaveChangesAsync();
        await using var db = new SataxisDbContext(fixture.Options, new GovernanceActor(actors.Requester));
        var service = new AccessPolicyExceptionLifecycleService(db, new AccessChangeTaskApplicationService(db, new GovernanceActor(actors.Requester)), PartialUpdateSqlFixture.Audit(db));
        var response = change == "revoke" ? await service.RevokeAsync(exception.PublicId, "Revocación privada")
            : await service.SaveAsync(exception.PublicId, new AccessPolicyException { AccessDeviationId = deviation.Id, Status = "Active",
                RowVersion = exception.RowVersion.ToArray(), Justification = change == "attributes" ? "Justificación privada actualizada" : exception.Justification,
                ExpiresAt = change == "extend" ? exception.ExpiresAt.AddDays(3) : exception.ExpiresAt }, operationReason: "Cambio privado");
        Assert.True((int)response.Status < 400);
        // La edición de una Excepción conserva su solicitud de aplicación incluso con
        // política inmediata; se prueba el recorrido real, sin suponer una baja en línea.
        var roots = await db.ExecutionQueueItems.Where(x => x.EntityType == nameof(AccessPolicyException) && x.EntityId == exception.Id
            && x.JobType != ExecutionQueueTypes.AccessModelReconciliation).ToArrayAsync();
        if (roots.Length > 0)
        {
            Assert.Empty(await db.NotificationOccurrences.Where(x => x.SourceType == "Catalog").ToArrayAsync());
            var root = Assert.Single(roots); root.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
            var applied = change == "revoke" ? await service.ApplyRevokeByInternalIdAsync(exception.Id, root.Id)
                : await service.ApplyChangeByInternalIdAsync(exception.Id, root.Id);
            Assert.True((int)applied.Status < 400);
            var repeated = change == "revoke" ? await service.ApplyRevokeByInternalIdAsync(exception.Id, root.Id)
                : await service.ApplyChangeByInternalIdAsync(exception.Id, root.Id);
            Assert.True((int)repeated.Status < 400);
            root.Status = ExecutionQueueStatuses.Completed; root.FinishedAt = DateTimeOffset.UtcNow; await db.SaveChangesAsync();
        }
        var first = Assert.Single(await db.NotificationOccurrences.Where(x => x.SourceType == "Catalog").ToArrayAsync());
        Assert.Equal(change == "attributes" ? "ProcessResult" : "ProcessStarted", first.Kind); Assert.Equal(exception.PublicId, first.ResourceId);
        var reconciliations = await db.ExecutionQueueItems.Where(x => x.JobType == ExecutionQueueTypes.AccessModelReconciliation
            && !x.EntityType.StartsWith("AccessPolicyExceptionExpiration:") && x.FinishedAt == null).ToArrayAsync();
        if (change == "attributes") Assert.Empty(reconciliations);
        else
        {
            Assert.NotEmpty(reconciliations);
            foreach (var task in reconciliations)
            { task.Status = ExecutionQueueStatuses.Completed; task.FinishedAt = DateTimeOffset.UtcNow; await db.SaveChangesAsync(); }
        }
        var facts = await db.NotificationOccurrences.Where(x => x.SourceType == "Catalog").ToArrayAsync();
        Assert.Equal(change == "attributes" ? 1 : 2, facts.Length); var final = Assert.Single(facts, x => x.Kind == "ProcessResult");
        Assert.Equal(first.SourceId, final.SourceId);
        foreach (var fact in facts)
        {
            Assert.DoesNotContain("privad", fact.Summary, StringComparison.OrdinalIgnoreCase);
            var recipients = await db.UserNotifications.Where(x => x.NotificationOccurrenceId == fact.Id).Select(x => x.RecipientSysUserId).OrderBy(x => x).ToArrayAsync();
            Assert.Equal(new[] { actors.Requester.Id, actors.Owner.Id }.OrderBy(x => x), recipients);
        }
        Assert.Empty(await db.NotificationOccurrences.Where(x => x.SourceType == "Model" && x.Kind == "ProcessResult").ToArrayAsync());
    }
}
