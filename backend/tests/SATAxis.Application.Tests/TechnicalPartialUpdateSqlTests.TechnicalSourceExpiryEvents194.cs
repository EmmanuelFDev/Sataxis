using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Access;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class TechnicalPartialUpdateSqlTests
{
    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData(false, false, false), InlineData(false, false, true)]
    [InlineData(false, true, false), InlineData(false, true, true)]
    [InlineData(true, false, false), InlineData(true, false, true)]
    [InlineData(true, true, false), InlineData(true, true, true)]
    public async Task DiscoveredTechnicalSourceExpiryEvent194WaitsForItsOnlyFinalAndKeepsTheOriginalAudience(bool role, bool keepOtherOrigin, bool failed)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync(); await SeedAsync(fixture);
        await using var setup = fixture.CreateContext(); var actors = await TechnicalNoticeActors194Async(setup);
        var person = new Person { EmployeeNumber = "FUENTE-VENCIDA194", FirstName = "Persona", LastName = "Fuente temporal" };
        var other = new Person { EmployeeNumber = "FUENTE-AJENA194", FirstName = "Persona", LastName = "Fuente ajena" };
        setup.AddRange(person, other); await setup.SaveChangesAsync();
        var graph = await AssignedCatalogEvent194Sql.SeedAccessAsync(setup, person, other);
        var account = await setup.Accounts.SingleAsync(x => x.PersonId == person.Id);
        var recipient = await setup.ApplicationConnectorAccountRecipients.SingleAsync(x => x.PersonId == person.Id);
        var original = await setup.PersonAdditionalLaborRoleAssignments.SingleAsync(x => x.PersonId == person.Id
            && setup.LaborRoleTechnicalPermissionRequirements.Any(r => r.LaborRoleId == x.LaborRoleId && r.TechnicalPermissionId == graph.Shared.Id));
        long accessId = graph.Shared.Id;
        if (role)
        {
            var technical = new TechnicalRole { Code = "ROL-FUENTE194", Name = "Rol con fuente temporal",
                MaterializationMode = TechnicalRoleMaterializationModes.PlatformEntitlement,
                BusinessApplicationId = graph.Shared.BusinessApplicationId, ConnectorId = graph.Shared.ConnectorId,
                TechnicalAccessResourceId = graph.Shared.TechnicalAccessResourceId, DefaultTargetScope = TechnicalRoleOperationTargetScopes.RoleOnly };
            setup.Add(technical); await setup.SaveChangesAsync(); accessId = technical.Id;
            if (keepOtherOrigin) setup.Add(new LaborRoleTechnicalRoleRequirement { LaborRoleId = original.LaborRoleId, TechnicalRoleId = accessId });
        }
        else if (!keepOtherOrigin) setup.Remove(original);
        var labor = new LaborRole { Code = "FUENTE-SIN-COMPOSICION194", Name = "Fuente importada con fin" };
        setup.Add(labor); await setup.SaveChangesAsync();
        var now = DateTimeOffset.UtcNow; var due = now.AddMinutes(-1);
        var sourceAssignment = new PersonAdditionalLaborRoleAssignment { PersonId = person.Id, LaborRoleId = labor.Id,
            ValidFrom = now.AddDays(-2), ValidTo = now.AddDays(1), CreatedBySysUserId = actors.Requester.Id };
        setup.Add(sourceAssignment); await setup.SaveChangesAsync();
        var state = new TechnicalAccessAssignmentStateService(setup);
        var source = TechnicalAccessAssignmentSourceContext.Justification(nameof(PersonAdditionalLaborRoleAssignment),
            sourceAssignment.Id.ToString(System.Globalization.CultureInfo.InvariantCulture), "Justificación temporal propia", validUntil: now.AddDays(1));
        if (role) await state.RecordVerifiedRoleStateAsync(account.Id, recipient.Id, accessId, true, [source], "Observación controlada del fixture");
        else await state.RecordVerifiedPermissionStateAsync(account.Id, recipient.Id, accessId, true, [source], "Observación controlada del fixture");
        await setup.SaveChangesAsync(); sourceAssignment.ValidTo = due;
        if (role)
        {
            var row = await setup.AccountTechnicalRoleAssignmentSources.SingleAsync(x => x.SourceReference == source.SourceReference);
            row.ValidUntil = due; row.CreatedAt = due.AddDays(-1); row.ValidFrom = row.CreatedAt;
        }
        else
        {
            var row = await setup.AccountTechnicalPermissionAssignmentSources.SingleAsync(x => x.SourceReference == source.SourceReference);
            row.ValidUntil = due; row.CreatedAt = due.AddDays(-1); row.ValidFrom = row.CreatedAt;
        }
        await setup.SaveChangesAsync();
        await using var db = fixture.CreateContext();
        var queue = new ExecutionQueueService(db);
        var recipients = new ApplicationConnectorAccountRecipientAccessService(db, new EffectiveAccessCalculationService(db),
            new AccessGovernancePolicyService(db), PartialUpdateSqlFixture.Audit(db), queue);
        var scheduler = new AccountTechnicalPermissionAssignmentExpirationService(db, recipients);
        await scheduler.DiscoverDueAsync(now);
        var root = await db.ExecutionQueueItems.SingleAsync(x => x.RequestSource == TechnicalAccessExpirationRegistration.Source);
        var scope = PolicyAccessReconciliationCheckpoint.Read(root.ResultJson)!.PersonScopes[person.Id];
        Assert.Equal(new[] { account.Id }, scope.AccountIds);
        Assert.Equal(new[] { accessId }, role ? scope.TechnicalRoleIds : scope.TechnicalPermissionIds);
        Assert.Empty(scope.GrantTechnicalRoleIds!); Assert.Empty(scope.GrantTechnicalPermissionIds!);
        var accesses = await db.AccessRemediationTasks.ToArrayAsync();
        if (keepOtherOrigin) Assert.Empty(accesses);
        else
        {
            Assert.NotEmpty(accesses);
            Assert.DoesNotContain(await db.NotificationOccurrences.ToArrayAsync(), x => x.SourceId == root.PublicId && x.Kind == "ProcessResult");
            foreach (var access in accesses)
            {
                Assert.Equal(account.Id, access.AccountId); Assert.Equal(person.Id, access.PersonId);
                Assert.Contains("Revoke", access.RemediationType);
                Assert.Equal(accessId, role ? access.TechnicalRoleId : access.TechnicalPermissionId);
                access.Status = failed ? AccessRemediationStatuses.Failed : AccessRemediationStatuses.Verified;
                access.IsDryRunOnly = false;
                if (!failed) { access.ExecutedAt = now; access.VerifiedAt = now; }
                await db.SaveChangesAsync();
                foreach (var job in await db.ExecutionQueueItems.Where(x => x.EntityType == nameof(AccessRemediationTask) && x.EntityId == access.Id).ToArrayAsync())
                { job.Status = failed ? ExecutionQueueStatuses.Failed : ExecutionQueueStatuses.Completed; job.FinishedAt = now; await db.SaveChangesAsync(); }
            }
        }
        var facts = await db.NotificationOccurrences.ToArrayAsync();
        Assert.Equal(keepOtherOrigin ? 1 : 2, facts.Length);
        var final = Assert.Single(facts, x => x.Kind == "ProcessResult");
        Assert.Equal(!keepOtherOrigin && failed ? "Error" : "Success", final.Severity);
        Assert.Contains("venc", final.Title, StringComparison.OrdinalIgnoreCase);
        Assert.All(facts, fact => { Assert.Equal(root.PublicId, fact.SourceId); Assert.Equal(account.PublicId, fact.ResourceId); Assert.Equal(nameof(Account), fact.ResourceType); });
        foreach (var fact in facts)
            Assert.Equal(actors.Requester.Id, Assert.Single(await db.UserNotifications.Where(x => x.NotificationOccurrenceId == fact.Id).ToArrayAsync()).RecipientSysUserId);
        var count = await db.ExecutionQueueItems.CountAsync();
        Assert.Equal(0, await scheduler.DiscoverDueAsync(now.AddMinutes(1)));
        Assert.Equal(count, await db.ExecutionQueueItems.CountAsync());
        Assert.Equal(facts.Length, await db.NotificationOccurrences.CountAsync());
        var unaffected = await new EffectiveAccessCalculationService(db).CalculateAsync(other.Id, now);
        Assert.Contains(unaffected!.Permissions, x => x.AccessId == graph.Unrelated.Id && x.Expected);
    }
}
