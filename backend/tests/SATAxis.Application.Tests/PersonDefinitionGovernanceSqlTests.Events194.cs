using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Application.Tests;

public sealed partial class PersonDefinitionGovernanceSqlTests
{
    [LiveSqlServerTheory, InlineData(false), InlineData(true), Trait("Category", "LiveConnector")]
    public async Task BasicIdentityFactsNotifyOnlyTheRequesterAfterTheirWholeApplication(bool queued)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var seed = fixture.CreateContext(); var (requester, _) = await ActorsAsync(seed);
        await IdentityNoticePolicies194Async(seed, queued);
        await using var db = new SataxisDbContext(fixture.Options, new Actor(requester));
        var created = await Creation(db, requester).CreateAsync(new(Input("AVISO-BASICO"), [], [], [], "Motivo privado"));
        Assert.Equal(UseCaseHttpStatus.Created, created.Status);
        if (queued)
        {
            Assert.Empty(await IdentityFacts194(db).ToArrayAsync());
            var task = await db.ExecutionQueueItems.SingleAsync();
            await RunningIdentity194Async(db, task);
            await Creation(db, requester).ApplyByInternalTaskIdAsync(task.Id);
            await Creation(db, requester).ApplyByInternalTaskIdAsync(task.Id);
            await CompleteIdentity194Async(db, task);
        }
        var person = await db.Persons.SingleAsync();
        var initialCopy = await db.UserNotifications.SingleAsync(row => row.Occurrence.SourceType == "Catalog");
        initialCopy.IsRead = true; initialCopy.ReadAt = DateTimeOffset.UtcNow; initialCopy.IsArchived = true;
        await db.SaveChangesAsync();
        var readAt = initialCopy.ReadAt;
        var updated = new Person { EmployeeNumber = person.EmployeeNumber, FirstName = "Nombre corregido", LastName = person.LastName,
            Email = "privado@example.invalid", EmploymentStatus = person.EmploymentStatus, EmploymentType = person.EmploymentType,
            Notes = "Notas privadas de Identidad", RowVersion = person.RowVersion };
        var update = await Tasks(db, requester).UpdatePersonByInternalIdAsync(person.Id, updated,
            operationReason: "Motivo privado de edición");
        Assert.True((int)update.Status < 400, System.Text.Json.JsonSerializer.Serialize(update.Value));
        if (queued)
        {
            Assert.Single(await IdentityFacts194(db).ToArrayAsync());
            var task = await db.ExecutionQueueItems.OrderByDescending(row => row.Id).FirstAsync();
            await RunningIdentity194Async(db, task);
            var lifecycle = new FormalOrganizationLifecycleService(db, PartialUpdateSqlFixture.Audit(db), null!, Tasks(db, requester));
            await lifecycle.ApplyPersonProfileByInternalTaskIdAsync(task.Id);
            await lifecycle.ApplyPersonProfileByInternalTaskIdAsync(task.Id);
            await CompleteIdentity194Async(db, task);
        }
        person = await db.Persons.SingleAsync(); updated.RowVersion = person.RowVersion;
        await Tasks(db, requester).UpdatePersonByInternalIdAsync(person.Id, updated, operationReason: "No-op");
        Assert.Equal(2, await IdentityFacts194(db).CountAsync());
        var deletion = await new FormalOrganizationLifecycleService(db, PartialUpdateSqlFixture.Audit(db), null!, Tasks(db, requester))
            .DeletePersonAsync(person.PublicId, operationReason: "Baja privada");
        Assert.True((int)deletion.Status < 400);
        var deletionTask = await db.ExecutionQueueItems.OrderByDescending(row => row.Id).FirstAsync();
        await RunningIdentity194Async(db, deletionTask);
        var deletionService = new FormalOrganizationLifecycleService(db, PartialUpdateSqlFixture.Audit(db), null!, Tasks(db, requester));
        Assert.True((int)(await deletionService.ApplyDeletePersonByInternalIdAsync(person.Id, deletionTask.Id)).Status < 400);
        await deletionService.ApplyDeletePersonByInternalIdAsync(person.Id, deletionTask.Id);
        await CompleteIdentity194Async(db, deletionTask);
        Assert.Equal(3, await IdentityFacts194(db).CountAsync());
        Assert.Equal(3, await db.UserNotifications.CountAsync(row => row.Occurrence.SourceType == "Catalog"));
        Assert.All(await db.UserNotifications.Where(row => row.Occurrence.SourceType == "Catalog").ToArrayAsync(),
            row => Assert.Equal(requester.Id, row.RecipientSysUserId));
        Assert.DoesNotContain(await db.NotificationOccurrences.ToArrayAsync(), row => row.Kind == "ProcessStarted");
        Assert.All(await IdentityFacts194(db).ToArrayAsync(), row =>
        {
            Assert.DoesNotContain("privado@example.invalid", row.Summary);
            Assert.DoesNotContain("Notas privadas", row.Summary); Assert.DoesNotContain("Motivo privado", row.Summary);
        });
        var retained = await db.UserNotifications.AsNoTracking().SingleAsync(row => row.Id == initialCopy.Id);
        Assert.Equal(readAt, retained.ReadAt); Assert.True(retained.IsRead); Assert.True(retained.IsArchived);
    }

    [LiveSqlServerTheory, InlineData(false), InlineData(true), Trait("Category", "LiveConnector")]
    public async Task IntegralIdentityNoticeWaitsForAllExistingContinuationsWithoutAddingAnEmptyTask(bool queued)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var seed = fixture.CreateContext(); var (requester, _) = await ActorsAsync(seed);
        var (pair, _, role) = await CatalogAsync(seed); await IdentityNoticePolicies194Async(seed, queued);
        await using var db = new SataxisDbContext(fixture.Options, new Actor(requester));
        var created = await Creation(db, requester).CreateAsync(new(Input("AVISO-INTEGRAL"),
            [new(pair.PublicId, true, DateTimeOffset.UtcNow.AddMinutes(-1), null)], [role.PublicId], [], "Alta privada"));
        Assert.Equal(UseCaseHttpStatus.Created, created.Status);
        ExecutionQueueItem? root = null;
        if (queued)
        {
            Assert.Empty(await IdentityFacts194(db).ToArrayAsync()); root = await db.ExecutionQueueItems.SingleAsync();
            await RunningIdentity194Async(db, root);
            await Creation(db, requester).ApplyByInternalTaskIdAsync(root.Id);
            await Creation(db, requester).ApplyByInternalTaskIdAsync(root.Id);
            await CompleteIdentity194Async(db, root);
        }
        Assert.Equal(queued ? 3 : 2, await db.ExecutionQueueItems.CountAsync());
        Assert.Empty(await IdentityFacts194(db).ToArrayAsync());
        var start = Assert.Single(await db.NotificationOccurrences.Where(row => row.SourceType == "Catalog" && row.Kind == "ProcessStarted").ToArrayAsync());
        Assert.Equal("Person", start.ResourceType);
        var rootId = root?.Id ?? 0;
        var continuations = await db.ExecutionQueueItems.Where(row => row.Id != rootId).OrderBy(row => row.Id).ToArrayAsync();
        await CompleteIdentity194Async(db, continuations[0]);
        Assert.Empty(await IdentityFacts194(db).ToArrayAsync());
        await CompleteIdentity194Async(db, continuations[1]);
        var final = Assert.Single(await IdentityFacts194(db).ToArrayAsync()); Assert.Equal(start.SourceId, final.SourceId);
        var copies = await db.UserNotifications.Where(row => row.Occurrence.SourceType == "Catalog").ToArrayAsync();
        Assert.Equal(2, copies.Length); Assert.All(copies, row => Assert.Equal(requester.Id, row.RecipientSysUserId));
        Assert.DoesNotContain(await db.NotificationOccurrences.ToArrayAsync(), row => row.SourceType == "Model" && row.Kind == "ProcessResult");
        // Los tramos organizativos conservan sus propios hechos y su audiencia.
        Assert.Contains(await db.NotificationOccurrences.ToArrayAsync(), row => row.SourceType == "Organization");
        continuations[1].ProgressMessage = "Progreso enriquecido después del cierre"; await db.SaveChangesAsync();
        Assert.Single(await IdentityFacts194(db).ToArrayAsync());
    }

    private static IQueryable<NotificationOccurrence> IdentityFacts194(SataxisDbContext db)
        => db.NotificationOccurrences.Where(row => row.SourceType == "Catalog" && row.ResourceType == nameof(Person) && row.Kind == "ProcessResult");

    [LiveSqlServerTheory, InlineData(false), InlineData(true), Trait("Category", "LiveConnector")]
    public async Task IdentityStateNoticesBeginAfterApplicationAndFinishOnlyWithTheirWork(bool activating)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var seed = fixture.CreateContext(); var (requester, _) = await ActorsAsync(seed);
        var original = Existing("ESTADO-AVISO"); original.EmploymentStatus = activating ? "Inactive" : "Active";
        seed.Add(original); await ExplicitGovernanceTestPolicies.ImmediateAsync(seed, nameof(Person)); await seed.SaveChangesAsync();
        await using var db = new SataxisDbContext(fixture.Options, new Actor(requester));
        var person = await db.Persons.SingleAsync();
        var input = new Person { EmployeeNumber = person.EmployeeNumber, FirstName = person.FirstName, LastName = person.LastName,
            Email = person.Email, EmploymentType = person.EmploymentType, EmploymentStatus = activating ? "Active" : "Inactive",
            Notes = person.Notes, RowVersion = person.RowVersion };
        var response = await Tasks(db, requester).UpdatePersonByInternalIdAsync(person.Id, input, operationReason: "Estado privado");
        Assert.True((int)response.Status < 400);
        var task = await db.ExecutionQueueItems.SingleAsync(); Assert.Empty(await IdentityFacts194(db).ToArrayAsync());
        await RunningIdentity194Async(db, task);
        for (var attempt = 0; attempt < 2; attempt++)
            if (activating)
            {
                using var payload = System.Text.Json.JsonDocument.Parse(task.PayloadJson);
                var applied = await new FormalOrganizationLifecycleService(db, PartialUpdateSqlFixture.Audit(db), null!, Tasks(db, requester))
                    .ApplyPersonStateChangeByInternalIdAsync(person.Id, payload.RootElement.GetProperty("afterJson").GetString()!, task.Id);
                Assert.True((int)applied.Status < 400);
            }
            else await RemovalImpact(db, requester).ApplyPersonAgileLifecycleByInternalIdAsync(person.Id, "Deactivate", task.Id);
        var started = Assert.Single(await db.NotificationOccurrences.Where(row => row.SourceType == "Catalog" && row.Kind == "ProcessStarted").ToArrayAsync());
        Assert.Empty(await IdentityFacts194(db).ToArrayAsync()); await CompleteIdentity194Async(db, task);
        var final = Assert.Single(await IdentityFacts194(db).ToArrayAsync()); Assert.Equal(started.SourceId, final.SourceId);
        Assert.Equal(2, await db.UserNotifications.CountAsync(row => row.Occurrence.SourceType == "Catalog"));
        Assert.All(await db.UserNotifications.Where(row => row.Occurrence.SourceType == "Catalog").ToArrayAsync(),
            row => Assert.Equal(requester.Id, row.RecipientSysUserId));
    }

    [LiveSqlServerTheory, InlineData(false), InlineData(true), Trait("Category", "LiveConnector")]
    public async Task IndependentAdditionalRoleFactsKeepOneCauseWithoutNotifyingTheAffectedPerson(bool queued)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var seed = fixture.CreateContext(); var (requester, _) = await ActorsAsync(seed);
        var person = Existing("ROL-AVISO"); var role = new LaborRole { Code = "COBRANZA", Name = "Cobranza" };
        seed.AddRange(person, role); await seed.SaveChangesAsync();
        seed.Add(new SysUser { Username = "titular-del-rol", PersonId = person.Id, IsActive = true });
        await ExplicitGovernanceTestPolicies.ImmediateAsync(seed, nameof(Person));
        if (queued)
            foreach (var policy in await seed.ActionGovernancePolicies.Where(row => row.EntityType == nameof(Person)
                         && (row.OperationType == ExecutionOperationTypes.AddAdditionalLaborRole || row.OperationType == ExecutionOperationTypes.RemoveAdditionalLaborRole)).ToArrayAsync())
                policy.ExecutionMode = ActionExecutionModes.Governed;
        await seed.SaveChangesAsync();
        await using var db = new SataxisDbContext(fixture.Options, new Actor(requester)); var impact = RemovalImpact(db, requester);
        var assignmentResult = await impact.AssignLaborRoleAsync(person.PublicId, role.PublicId, new(Reason: "Motivo privado del Rol"));
        Assert.True(assignmentResult!.Success);
        if (queued)
        {
            Assert.Empty(await db.NotificationOccurrences.Where(row => row.SourceType == "Catalog").ToArrayAsync());
            var root = await db.ExecutionQueueItems.SingleAsync(); await RunningIdentity194Async(db, root);
            await impact.ApplyAdditionalLaborRoleDefinitionByInternalTaskIdAsync(root.Id);
            await impact.ApplyAdditionalLaborRoleDefinitionByInternalTaskIdAsync(root.Id); await CompleteIdentity194Async(db, root);
        }
        var continuation = await db.ExecutionQueueItems.SingleAsync(row => row.RequestSource == "SATAxis.PersonDefinition");
        Assert.Empty(await IdentityFacts194(db).ToArrayAsync());
        await RunRemovalHandlerAsync(db, continuation.Id, requester); await CompleteIdentity194Async(db, continuation);
        Assert.Single(await IdentityFacts194(db).ToArrayAsync());
        var assignment = await db.PersonAdditionalLaborRoleAssignments.SingleAsync();
        var removal = await impact.RemoveLaborRoleAssignmentByInternalIdAsync(person.Id, assignment.Id, new(Reason: "Motivo privado de baja"));
        Assert.True(removal!.Success);
        if (queued)
        {
            var root = await db.ExecutionQueueItems.OrderByDescending(row => row.Id).FirstAsync();
            await RunRemovalHandlerAsync(db, root.Id, requester); await RunRemovalHandlerAsync(db, root.Id, requester); await CompleteIdentity194Async(db, root);
        }
        Assert.Empty(await db.PersonAdditionalLaborRoleAssignments.ToArrayAsync()); Assert.Equal(2, await IdentityFacts194(db).CountAsync());
        Assert.Equal(3, await db.NotificationOccurrences.CountAsync(row => row.SourceType == "Catalog"));
        Assert.Equal(3, await db.UserNotifications.CountAsync(row => row.Occurrence.SourceType == "Catalog"));
        Assert.All(await db.UserNotifications.Where(row => row.Occurrence.SourceType == "Catalog").ToArrayAsync(),
            copy => Assert.Equal(requester.Id, copy.RecipientSysUserId));
        Assert.All(await db.NotificationOccurrences.Where(row => row.SourceType == "Catalog").ToArrayAsync(),
            fact => Assert.DoesNotContain("Motivo privado", fact.Summary));
        Assert.DoesNotContain(await db.NotificationOccurrences.ToArrayAsync(), row => row.Kind == "ProcessResult" && row.SourceType == "Model");
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ImmediateAdditionalRemovalOwnsItsExistingReconciliationWithoutAnEarlierGenericResult()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var seed = fixture.CreateContext(); var (requester, _) = await ActorsAsync(seed);
        var assignment = await RemovalSourceAsync(seed); var permission = await AddAgileLogicalAccountDestinationAsync(seed);
        seed.Add(new LaborRoleTechnicalPermissionRequirement { LaborRoleId = assignment.LaborRoleId, TechnicalPermissionId = permission.Id });
        await ExplicitGovernanceTestPolicies.ImmediateAsync(seed, nameof(PersonAdditionalLaborRoleAssignment)); await seed.SaveChangesAsync();
        await using var db = new SataxisDbContext(fixture.Options, new Actor(requester));
        var result = await RemovalImpact(db, requester).RemoveLaborRoleAssignmentByInternalIdAsync(assignment.PersonId, assignment.Id, new(Reason: "Baja de prueba"));
        Assert.True(result!.Success); Assert.NotNull(result.Reconciliation!.InternalOriginExecutionQueueItemId);
        Assert.Single(await db.ExecutionQueueItems.ToArrayAsync()); Assert.Single(await IdentityFacts194(db).ToArrayAsync());
        Assert.DoesNotContain(await db.NotificationOccurrences.ToArrayAsync(), row => row.Kind == "ProcessResult" && row.SourceType != "Catalog");
        Assert.Equal(requester.Id, (await db.UserNotifications.SingleAsync(row => row.Occurrence.SourceType == "Catalog")).RecipientSysUserId);
        Assert.DoesNotContain("InternalOriginExecutionQueueItemId", System.Text.Json.JsonSerializer.Serialize(result.Reconciliation));
    }

    private static async Task IdentityNoticePolicies194Async(SataxisDbContext db, bool queued)
    {
        await ExplicitGovernanceTestPolicies.ImmediateAsync(db, nameof(Person), nameof(PersonOrganizationalAssignment), nameof(PersonAdditionalLaborRoleAssignment));
        if (!queued) return;
        foreach (var policy in await db.ActionGovernancePolicies.Where(row => row.EntityType == nameof(Person)
                     && (row.OperationType == ExecutionOperationTypes.Create || row.OperationType == ExecutionOperationTypes.UpdateAttributes)).ToArrayAsync())
            policy.ExecutionMode = ActionExecutionModes.Governed;
        await db.SaveChangesAsync();
    }

    private static async Task RunningIdentity194Async(SataxisDbContext db, ExecutionQueueItem task)
    { task.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync(); }

    private static async Task CompleteIdentity194Async(SataxisDbContext db, ExecutionQueueItem task)
    { task.Status = ExecutionQueueStatuses.Completed; task.FinishedAt = DateTimeOffset.UtcNow; await db.SaveChangesAsync(); }
}
