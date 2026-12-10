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
    [InlineData(false), InlineData(true)]
    public async Task AssignedAdditionalRoleEvent194KeepsOneResultForEachChangeAndProtectsAnotherOrigin(bool governed)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var setup = fixture.CreateContext(); var (requester, _) = await ActorsAsync(setup);
        var focus = new Person { EmployeeNumber = "ADICIONAL-ALCANZADA194", FirstName = "Persona", LastName = "Alcanzada" };
        var other = new Person { EmployeeNumber = "ADICIONAL-AJENA194", FirstName = "Persona", LastName = "Ajena" };
        setup.AddRange(focus, other); await setup.SaveChangesAsync();
        var access = await AssignedCatalogEvent194Sql.SeedAccessAsync(setup, focus, other);
        var addedRole = new LaborRole { Code = "ADICIONAL-NUEVO194", Name = "Otra justificación del mismo acceso" };
        setup.Add(addedRole); await setup.SaveChangesAsync();
        setup.Add(new LaborRoleTechnicalPermissionRequirement { LaborRoleId = addedRole.Id, TechnicalPermissionId = access.Shared.Id });
        await IdentityNoticePolicies194Async(setup, false);
        foreach (var policy in await setup.ActionGovernancePolicies.Where(x => x.EntityType == nameof(Person)
                     && (x.OperationType == ExecutionOperationTypes.AddAdditionalLaborRole || x.OperationType == ExecutionOperationTypes.RemoveAdditionalLaborRole)).ToArrayAsync())
            policy.ExecutionMode = governed ? ActionExecutionModes.Governed : ActionExecutionModes.Immediate;
        await setup.SaveChangesAsync();
        var actor = new Actor(requester); await using var db = new SataxisDbContext(fixture.Options, actor);
        var actions = new AccessChangeTaskApplicationService(db, actor, audit: PartialUpdateSqlFixture.Audit(db));
        var queue = new ExecutionQueueService(db, actor);
        var impact = new AccessImpactService(db, PartialUpdateSqlFixture.Audit(db), new EffectiveAccessCalculationService(db), null!,
            AgileGovernedLifecycleRuntimeTests.RecipientAccessWithoutExternalEffects(), modelTasks: actions);
        var handler = new AccessImpactQueueJobHandler(impact, new AccessImpactPopulationQuery(db), null!, null!, RemovalLifecycle(db, requester), null!, null!, executionQueue: queue);
        async Task Finish(int expected)
        {
            for (var step = 0; step < 24 && await db.NotificationOccurrences.CountAsync(x => x.SourceType == "Catalog") < expected; step++)
            {
                var root = await db.ExecutionQueueItems.Where(x => x.ParentExecutionQueueItemId == null && x.FinishedAt == null)
                    .OrderBy(x => x.Id).FirstOrDefaultAsync();
                if (root is not null && (await actions.GetByIdAsync(root.PublicId))?.WorkerDispatch?.Status == WorkerDispatchStatuses.WaitingManual)
                    Assert.Equal(UseCaseHttpStatus.Ok, (await actions.ApplyNowAsync(new([root.PublicId]))).Status);
                var work = Assert.IsType<ExecutionQueueItemDto>(await queue.ClaimNextAsync("adicional-asignado194", TimeSpan.FromMinutes(5)));
                var result = await handler.HandleAsync(new(work, QueuePayload.Parse(work.PayloadJson), new AssignedAdditionalRuntime194(fixture, work.Id)), default);
                await handler.HandleAsync(new((await queue.GetByInternalIdAsync(work.Id))!, QueuePayload.Parse(work.PayloadJson), new AssignedAdditionalRuntime194(fixture, work.Id)), default);
                db.ChangeTracker.Clear();
                Assert.NotNull(await queue.CompleteOwnedByInternalIdAsync(work.Id, "adicional-asignado194", new(true, JsonSerializer.Serialize(result))));
            }
            var facts = await db.NotificationOccurrences.Where(x => x.SourceType == "Catalog").ToArrayAsync();
            Assert.Equal(expected, facts.Length); Assert.Single(facts, x => x.Kind == "ProcessStarted");
            Assert.Equal(expected == 2 ? 1 : 2, facts.Count(x => x.Kind == "ProcessResult" && x.Severity == "Success"));
            Assert.Equal(expected == 2 ? 1 : 2, facts.Select(x => x.SourceId).Distinct().Count());
            foreach (var fact in facts)
                Assert.Equal(requester.Id, Assert.Single(await db.UserNotifications.Where(x => x.NotificationOccurrenceId == fact.Id).ToArrayAsync()).RecipientSysUserId);
            Assert.Equal(expected, await db.NotificationOccurrences.CountAsync());
        }
        Assert.True((await impact.AssignLaborRoleAsync(focus.PublicId, addedRole.PublicId, new(Reason: "Agregar otra fuente del acceso")))!.Success);
        await Finish(2);
        var assignment = await db.PersonAdditionalLaborRoleAssignments.SingleAsync(x => x.PersonId == focus.Id && x.LaborRoleId == addedRole.Id);
        var beforeRemoval = await new EffectiveAccessCalculationService(db).CalculateAsync(focus.Id, DateTimeOffset.UtcNow);
        var shared = Assert.Single(beforeRemoval!.Permissions, x => x.AccessId == access.Shared.Id && x.Expected);
        Assert.True(shared.ExpectedOrigins.Count >= 2);
        Assert.Contains(shared.ExpectedOrigins, x => x.PersonAdditionalLaborRoleAssignmentId == assignment.Id);
        var personal = await db.UserNotifications.OrderBy(x => x.Id).FirstAsync();
        personal.IsRead = true; personal.IsArchived = true; await db.SaveChangesAsync(); var personalId = personal.Id;
        Assert.True((await impact.RemoveLaborRoleAssignmentByInternalIdAsync(focus.Id, assignment.Id, new(Reason: "Retirar sólo la fuente nueva")))!.Success);
        // El acceso sigue esperado por otra fuente: la baja no necesita un
        // segundo proceso de acceso y entrega solamente su resultado aplicado.
        await Finish(3);
        await using var verify = fixture.CreateContext();
        Assert.False(await verify.PersonAdditionalLaborRoleAssignments.IgnoreQueryFilters().AnyAsync(x => x.Id == assignment.Id));
        var after = await new EffectiveAccessCalculationService(verify).CalculateAsync(focus.Id, DateTimeOffset.UtcNow);
        var remaining = Assert.Single(after!.Permissions, x => x.AccessId == access.Shared.Id && x.Expected);
        Assert.DoesNotContain(remaining.ExpectedOrigins, x => x.PersonAdditionalLaborRoleAssignmentId == assignment.Id);
        var unaffected = await new EffectiveAccessCalculationService(verify).CalculateAsync(other.Id, DateTimeOffset.UtcNow);
        Assert.Contains(unaffected!.Permissions, x => x.AccessId == access.Unrelated.Id && x.Expected);
        var saved = await verify.UserNotifications.SingleAsync(x => x.Id == personalId); Assert.True(saved.IsRead); Assert.True(saved.IsArchived);
        Assert.All(await verify.ExecutionQueueItems.ToArrayAsync(), x => { Assert.Equal(ExecutionQueueStatuses.Completed, x.Status); Assert.InRange(x.Attempts, 0, 1); });
    }

    private sealed class AssignedAdditionalRuntime194(PartialUpdateSqlFixture fixture, long id) : IExecutionQueueJobRuntime
    {
        public CancellationToken Token => default;
        public Task EnsureCanContinueAsync(CancellationToken cancellationToken) { cancellationToken.ThrowIfCancellationRequested(); return Task.CompletedTask; }
        public async Task UpdateProgressAsync(int? percent, long? current, long? total, string message, CancellationToken cancellationToken, string? checkpointToken = null)
        {
            await using var db = fixture.CreateContext();
            Assert.NotNull(await new ExecutionQueueService(db).UpdateOwnedProgressByInternalIdAsync(id, "adicional-asignado194", TimeSpan.FromMinutes(5),
                new(percent, current, total, message, checkpointToken), cancellationToken));
        }
    }
}
