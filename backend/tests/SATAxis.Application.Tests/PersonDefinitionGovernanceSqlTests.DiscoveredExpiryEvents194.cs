using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Batch;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;
using SATAxis.Worker.QueueProcessing;

namespace SATAxis.Application.Tests;

public sealed partial class PersonDefinitionGovernanceSqlTests
{
    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData("Empty", false), InlineData("Shared", false)]
    [InlineData("Sole", false), InlineData("Sole", true)]
    public async Task DiscoveredAdditionalRoleExpiryEvent194KeepsItsExactAccessAndOneFinal(string composition, bool failed)
        => await AdditionalRoleExpiry194Async(composition, failed, false);

    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData("Empty", false), InlineData("Sole", false), InlineData("Sole", true)]
    public async Task DiscoveredAdditionalRoleExpiryEvent194KeepsItsAvailableOriginalRequester(string composition, bool failed)
        => await AdditionalRoleExpiry194Async(composition, failed, true);

    private static async Task AdditionalRoleExpiry194Async(string composition, bool failed, bool knownRequester)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        SysUser? requester = null;
        if (knownRequester) (requester, _) = await ActorsAsync(db);
        var focus = new Person { EmployeeNumber = "FECHA-ADICIONAL194", FirstName = "Persona", LastName = "Vencimiento" };
        var other = new Person { EmployeeNumber = "FECHA-AJENA194", FirstName = "Persona", LastName = "Ajena" };
        db.AddRange(focus, other); await db.SaveChangesAsync();
        var graph = await AssignedCatalogEvent194Sql.SeedAccessAsync(db, focus, other);
        var now = DateTimeOffset.UtcNow;
        PersonAdditionalLaborRoleAssignment assignment;
        if (composition == "Sole")
            assignment = await db.PersonAdditionalLaborRoleAssignments.SingleAsync(x => x.PersonId == focus.Id
                && db.LaborRoleTechnicalPermissionRequirements.Any(r => r.LaborRoleId == x.LaborRoleId && r.TechnicalPermissionId == graph.Shared.Id));
        else
        {
            var role = new LaborRole { Code = "FIN-ADICIONAL194", Name = "Rol adicional con fin" };
            db.Add(role); await db.SaveChangesAsync();
            if (composition == "Shared") db.Add(new LaborRoleTechnicalPermissionRequirement { LaborRoleId = role.Id, TechnicalPermissionId = graph.Shared.Id });
            assignment = new() { PersonId = focus.Id, LaborRoleId = role.Id };
            db.Add(assignment);
        }
        assignment.ValidFrom = now.AddDays(-2); assignment.ValidTo = now.AddMinutes(-1);
        assignment.CreatedBySysUserId = requester?.Id;
        var account = await db.Accounts.SingleAsync(x => x.PersonId == focus.Id);
        var recipient = await db.ApplicationConnectorAccountRecipients.SingleAsync(x => x.PersonId == focus.Id);
        db.Add(new AccountTechnicalPermissionAssignment { AccountId = account.Id, ApplicationConnectorAccountRecipientId = recipient.Id,
            TechnicalPermissionId = graph.Shared.Id, ObservedState = TechnicalAccessAssignmentStates.Present,
            DesiredState = TechnicalAccessAssignmentStates.Present, LastObservedAt = now.AddHours(-1), LastVerifiedAt = now.AddHours(-1) });
        await db.SaveChangesAsync();
        var accounts = await db.Accounts.AsNoTracking().OrderBy(x => x.Id).Select(x => x.RowVersion).ToArrayAsync();
        var discovery = new PersonAdditionalLaborRoleExpirationService(db);
        Assert.Equal(1, await discovery.DiscoverDueAsync(now)); Assert.Equal(0, await discovery.DiscoverDueAsync(now));
        Assert.Empty(await db.NotificationOccurrences.ToArrayAsync());
        var root = await db.ExecutionQueueItems.SingleAsync();
        Assert.Equal(requester?.Id, root.RequestedBySysUserId);
        var frozen = PolicyAccessReconciliationCheckpoint.Read(root.ResultJson)!;
        Assert.Equal(new[] { focus.Id }, frozen.PersonScopes.Keys);
        Assert.DoesNotContain(graph.Unrelated.Id, frozen.PersonScopes[focus.Id].TechnicalPermissionIds);
        Assert.Empty(frozen.PersonScopes[focus.Id].GrantTechnicalPermissionIds!);
        var queue = new ExecutionQueueService(db);
        var recipients = new ApplicationConnectorAccountRecipientAccessService(db, new EffectiveAccessCalculationService(db),
            new AccessGovernancePolicyService(db), PartialUpdateSqlFixture.Audit(db), queue);
        var impact = new AccessImpactService(db, PartialUpdateSqlFixture.Audit(db), new EffectiveAccessCalculationService(db), null!, recipients,
            modelTasks: new AccessChangeTaskApplicationService(db, PartialUpdateSqlFixture.CurrentUser()));
        var handler = new AccessImpactQueueJobHandler(impact, new AccessImpactPopulationQuery(db), null!, null!, null!, null!, null!, executionQueue: queue);
        var work = Assert.IsType<ExecutionQueueItemDto>(await queue.ClaimNextAsync("adicional-asignado194", TimeSpan.FromMinutes(5)));
        var runtime = new AssignedAdditionalRuntime194(fixture, work.Id);
        var result = await handler.HandleAsync(new(work, QueuePayload.Parse(work.PayloadJson), runtime), default);
        await handler.HandleAsync(new((await queue.GetByInternalIdAsync(work.Id))!, QueuePayload.Parse(work.PayloadJson), runtime), default);
        db.ChangeTracker.Clear();
        Assert.NotNull(await queue.CompleteOwnedByInternalIdAsync(work.Id, "adicional-asignado194", new(true, JsonSerializer.Serialize(result))));
        var access = await db.AccessRemediationTasks.ToArrayAsync();
        if (composition == "Sole")
        {
            Assert.NotEmpty(access);
            Assert.All(access, task => { Assert.Equal(focus.Id, task.PersonId); Assert.Equal(account.Id, task.AccountId);
                Assert.Equal(graph.Shared.Id, task.TechnicalPermissionId); Assert.Contains("Revoke", task.RemediationType); });
            Assert.DoesNotContain(await db.NotificationOccurrences.ToArrayAsync(), x => x.Kind == "ProcessResult");
            foreach (var task in access)
            {
                // Resultado controlado de plataforma: se prueba la espera del aviso,
                // no una escritura o verificación externa que aquí no se ejecuta.
                task.Status = failed ? AccessRemediationStatuses.Failed : AccessRemediationStatuses.Verified;
                task.IsDryRunOnly = false;
                if (!failed) { task.ExecutedAt = now; task.VerifiedAt = now; }
                await db.SaveChangesAsync();
                foreach (var job in await db.ExecutionQueueItems.Where(x => x.EntityType == nameof(AccessRemediationTask) && x.EntityId == task.Id).ToArrayAsync())
                { job.Status = failed ? ExecutionQueueStatuses.Failed : ExecutionQueueStatuses.Completed; job.FinishedAt = now; await db.SaveChangesAsync(); }
            }
        }
        else Assert.Empty(access);
        var facts = await db.NotificationOccurrences.ToArrayAsync();
        Assert.Equal(composition == "Sole" ? 2 : 1, facts.Length);
        var final = Assert.Single(facts, x => x.Kind == "ProcessResult");
        Assert.True(final.Severity == (failed ? "Error" : "Success"), JsonSerializer.Serialize(new { final.Title, final.Severity, final.Summary }));
        Assert.All(facts, x => Assert.Equal(root.PublicId, x.SourceId));
        // Si la fila importada no conserva solicitante, no se inventa uno ni se
        // amplía la audiencia a la Persona para compensar esa ausencia.
        if (requester is null) Assert.Empty(await db.UserNotifications.ToArrayAsync());
        else foreach (var fact in facts)
            Assert.Equal(requester.Id, Assert.Single(await db.UserNotifications.Where(x => x.NotificationOccurrenceId == fact.Id).ToArrayAsync()).RecipientSysUserId);
        Assert.False(await db.PersonAdditionalLaborRoleAssignments.IgnoreQueryFilters().AnyAsync(x => x.Id == assignment.Id));
        Assert.Equal(0, await discovery.DiscoverDueAsync(now.AddMinutes(1)));
        var expected = await new EffectiveAccessCalculationService(db).CalculateAsync(focus.Id, now);
        Assert.Equal(composition != "Sole", expected!.Permissions.Any(x => x.AccessId == graph.Shared.Id && x.Expected));
        Assert.Contains(expected.Permissions, x => x.AccessId == graph.Unrelated.Id && x.Expected);
        var unaffected = await new EffectiveAccessCalculationService(db).CalculateAsync(other.Id, now);
        Assert.Contains(unaffected!.Permissions, x => x.AccessId == graph.Unrelated.Id && x.Expected);
        var currentAccounts = await db.Accounts.AsNoTracking().OrderBy(x => x.Id).Select(x => x.RowVersion).ToArrayAsync();
        Assert.Equal(accounts.Select(Convert.ToBase64String), currentAccounts.Select(Convert.ToBase64String));
    }
}
