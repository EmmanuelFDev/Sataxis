using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Agile;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Batch;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;
using SATAxis.Worker.QueueProcessing;

namespace SATAxis.Application.Tests;

public sealed partial class AgilePartialUpdateSqlTests
{
    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData("Tribe", false), InlineData("Tribe", true)]
    [InlineData("Squad", false), InlineData("Squad", true)]
    [InlineData("Chapter", false), InlineData("Chapter", true)]
    [InlineData("Guild", false), InlineData("Guild", true)]
    public async Task AssignedAgileEvents194KeepTheirCauseAudienceAndSharedAccessThroughTheWorker(string kind, bool queued)
        => await VerifyAssignedAgileEvents194Async(kind, queued, null);

    private async Task VerifyAssignedAgileEvents194Async(string kind, bool queued, string? aliasEntry)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seeds = await SeedAsync(fixture);
        await using var setup = fixture.CreateContext();
        var (requester, _) = await DecisionActorsAsync(setup);
        var structure = seeds.Single(x => x.Kind == kind); var role = seeds.Single(x => x.Kind == "Role");
        var owners = await setup.Persons.OrderBy(x => x.EmployeeNumber).ToArrayAsync();
        var person = new Person { EmployeeNumber = "ASIGNADA194", FirstName = "Persona", LastName = "Asignada" };
        var labor = new LaborRole { Code = "OTRA-FUENTE194", Name = "Otra justificación vigente" };
        var configuration = new AgileStructureRoleConfiguration { StructureType = kind, AgileRoleId = role.Id, Status = "Activo",
            TribeId = kind == "Tribe" ? structure.Id : null, SquadId = kind == "Squad" ? structure.Id : null,
            ChapterId = kind == "Chapter" ? structure.Id : null, GuildId = kind == "Guild" ? structure.Id : null };
        var app = new BusinessApplication { Code = "APP194", Name = "Aplicación de trabajo" };
        var platform = new TechnicalPlatform { Code = "PLAT194", Name = "Plataforma de prueba" };
        setup.AddRange(person, labor, configuration, app, platform); await setup.SaveChangesAsync();
        var connection = new TechnicalConnection { Code = "CON194", Name = "Conexión ficticia",
            Type = TechnicalConnectionTypes.ActiveDirectoryLdap, TechnicalPlatformId = platform.Id };
        setup.Add(connection); await setup.SaveChangesAsync();
        var connector = new Connector { Code = "CONECTOR194", Name = "Conector de prueba", TechnicalConnectionId = connection.Id };
        var resource = new TechnicalAccessResource { Code = "RECURSO194", ResourceType = TechnicalAccessResourceTypes.ActiveDirectoryGroup,
            ExternalReference = "FICTICIO194", ExternalReferenceType = "SamAccountName", BusinessApplicationId = app.Id, TechnicalConnectionId = connection.Id };
        var account = new Account { Username = "asignada194", NormalizedUsername = "ASIGNADA194", PersonId = person.Id, TechnicalPlatformId = platform.Id };
        setup.AddRange(connector, resource, account); await setup.SaveChangesAsync();
        var permission = new TechnicalPermission { Code = "COMPARTIDO194", Name = "Permiso de trabajo compartido",
            BusinessApplicationId = app.Id, ConnectorId = connector.Id, TechnicalAccessResourceId = resource.Id, Action = "AdGroupMembership" };
        setup.Add(permission); await setup.SaveChangesAsync();
        var destination = new BusinessApplicationConnector { BusinessApplicationId = app.Id, ConnectorId = connector.Id };
        var externalAccount = new AccountTechnicalConnection { AccountId = account.Id, TechnicalConnectionId = connection.Id,
            ConnectorId = connector.Id, ResolutionStatus = AccountTechnicalConnectionResolutionStatuses.Verified,
            ExternalAccountId = Guid.NewGuid().ToString("D"), ExternalAccountIdType = "ObjectGuid", ExternalScope = "DC=fixture,DC=invalid" };
        setup.AddRange(destination, externalAccount); await setup.SaveChangesAsync();
        setup.Add(new ApplicationConnectorAccountRecipient { PersonId = person.Id,
            BusinessApplicationConnectorId = destination.Id, AccountTechnicalConnectionId = externalAccount.Id });
        setup.AddRange(new AgileStructureRoleTechnicalPermission { AgileStructureRoleConfigurationId = configuration.Id, TechnicalPermissionId = permission.Id },
            new LaborRoleTechnicalPermissionRequirement { LaborRoleId = labor.Id, TechnicalPermissionId = permission.Id },
            new PersonAdditionalLaborRoleAssignment { PersonId = person.Id, LaborRoleId = labor.Id, ValidFrom = DateTimeOffset.UtcNow.AddYears(-1) });
        var notifiedPeople = owners.Append(person).ToArray();
        var users = notifiedPeople.Select((p, i) => new SysUser { Username = "participante194-" + i, Email = "participante194-" + i + "@example.invalid",
            PersonId = p.Id, IsActive = true }).ToArray();
        setup.AddRange(users); await setup.SaveChangesAsync();
        var systemRole = await setup.SysRoles.SingleAsync();
        setup.AddRange(users.Select(u => new SysUserRole { SysUserId = u.Id, SysRoleId = systemRole.Id }));
        await ExplicitGovernanceTestPolicies.ImmediateAsync(setup, nameof(Person));
        foreach (var policy in await setup.ActionGovernancePolicies.Where(p => p.EntityType == nameof(Person)).ToArrayAsync())
        { policy.ExecutionMode = queued ? ActionExecutionModes.Governed : ActionExecutionModes.Immediate; policy.RequiredApprovalCount = 0; policy.ApprovalLevels = []; }
        await setup.SaveChangesAsync();
        if (aliasEntry is not null)
        {
            var aliasPolicies = new AccessChangeTaskApplicationService(setup, new DecisionActor(requester));
            foreach (var (alias, canonical) in new[]
                {
                    (aliasEntry == "Structure" ? "AssignIdentity" : "AssignAgileRoleIn" + kind, "AssignAgileRoleIn" + kind),
                    (aliasEntry == "Structure" ? "ExtendAgileAssignment" : "ExtendAgileAssignmentIn" + kind, "ExtendAgileAssignmentIn" + kind),
                    (aliasEntry == "Structure" ? "RemoveIdentityAssignment" : "RemoveAgileAssignmentIn" + kind, "RemoveAgileAssignmentIn" + kind)
                })
            {
                setup.RemoveRange(await setup.ActionGovernancePolicies.Where(x => x.EntityType == nameof(Person) && x.OperationType == canonical).ToArrayAsync());
                await setup.SaveChangesAsync();
                // Prórroga y retiro sólo admiten gobierno; no fabricar una política Immediate inválida.
                var mode = !queued && ModelActionExecutionPolicies.Find(nameof(Person), canonical)!.AllowedModes.Contains(ActionExecutionModes.Immediate)
                    ? ActionExecutionModes.Immediate : ActionExecutionModes.Governed;
                var saved = await aliasPolicies.CreateActionGovernancePolicyAsync(new("ENTRADA194-" + canonical, "Política del alias concreto",
                    aliasEntry == "Structure" ? "Agile" + kind : nameof(AgileRole), alias,
                    mode, 0, GovernancePolicyStatuses.Active, []));
                Assert.Equal(nameof(Person), saved.EntityType); Assert.Equal(canonical, saved.OperationType);
            }
        }
        var ownerIndexes = kind switch { "Tribe" => new[] { 0 }, "Squad" => [1, 2, 5], "Chapter" => [3], _ => [4] };
        var recipients = ownerIndexes.Select(i => users[i].Id).Append(users[^1].Id).Append(requester.Id).Order().ToArray();

        await using var db = new SataxisDbContext(fixture.Options, new DecisionActor(requester));
        var model = DecisionService(db, requester); var queue = new ExecutionQueueService(db, new DecisionActor(requester));
        var impact = new AccessImpactService(db, PartialUpdateSqlFixture.Audit(db), new EffectiveAccessCalculationService(db), null!,
            AgileGovernedLifecycleRuntimeTests.RecipientAccessWithoutExternalEffects(),
            modelTasks: new AccessChangeTaskApplicationService(db, new DecisionActor(requester), audit: PartialUpdateSqlFixture.Audit(db)));
        var handler = new AccessImpactQueueJobHandler(impact, new AccessImpactPopulationQuery(db), null!, null!, null!, null!, null!,
            executionQueue: queue, agileEnterprise: model, sodActivationGuard: new SoDActivationGuard(db));
        var starts = DateTimeOffset.UtcNow.AddDays(-2); var ends = DateTimeOffset.UtcNow.AddMonths(2);
        var created = await model.CreatePersonAgileRoleAssignmentAsync(new(person.PublicId, kind, structure.PublicId, role.PublicId,
            "Temporal", starts, ends, "Motivo privado 194"));
        var assignment = await db.PersonAgileRoleAssignments.SingleAsync(x => x.PublicId == created.Id);
        Assert.False(await AgileEffectiveAssignmentQuery.At(db, DateTimeOffset.UtcNow).AnyAsync(a => a.Id == assignment.Id));
        Assert.Empty(await db.NotificationOccurrences.Where(n => n.SourceType == "Catalog" && n.ResourceType != nameof(ActionGovernancePolicy)).ToArrayAsync());
        var applied = await FinishAssignedAgile194Async(db, fixture, queue, handler, assignment.Id, recipients, requester);
        var expected = await new EffectiveAccessCalculationService(db).CalculateAsync(person.Id, DateTimeOffset.UtcNow);
        var shared = Assert.Single(expected!.Permissions, p => p.AccessId == permission.Id && p.Expected);
        Assert.Contains(shared.ExpectedOrigins, o => o.PersonAgileRoleAssignmentId == assignment.Id);
        Assert.True(shared.ExpectedOrigins.Count >= 2);
        var firstReceipt = await db.UserNotifications.SingleAsync(n => n.NotificationOccurrenceId == applied.Id && n.RecipientSysUserId == requester.Id);
        firstReceipt.IsRead = true; firstReceipt.ReadAt = DateTimeOffset.UtcNow; firstReceipt.IsArchived = true; await db.SaveChangesAsync();

        await db.Entry(assignment).ReloadAsync(); var newEnd = ends.AddMonths(1);
        var extended = await model.PlanAssignmentAsync(assignment.PublicId, AgileAssignmentPlanOperations.ExtendValidity,
            new(Convert.ToBase64String(assignment.RowVersion), "Motivo privado 194", newEnd));
        Assert.Equal(UseCaseHttpStatus.Created, extended.Status);
        await FinishAssignedAgile194Async(db, fixture, queue, handler, assignment.Id, recipients, requester);
        await db.Entry(assignment).ReloadAsync(); Assert.Equal(newEnd, assignment.EndDate);

        await model.RemovePersonAgileRoleAssignmentAsync(assignment.PublicId, "Motivo privado 194", rowVersion: Convert.ToBase64String(assignment.RowVersion));
        await FinishAssignedAgile194Async(db, fixture, queue, handler, assignment.Id, recipients, requester);
        await using var verify = fixture.CreateContext();
        Assert.True((await verify.PersonAgileRoleAssignments.IgnoreQueryFilters().SingleAsync(x => x.Id == assignment.Id)).IsDeleted);
        var after = await new EffectiveAccessCalculationService(verify).CalculateAsync(person.Id, DateTimeOffset.UtcNow);
        var remaining = Assert.Single(after!.Permissions, p => p.AccessId == permission.Id && p.Expected);
        Assert.DoesNotContain(remaining.ExpectedOrigins, o => o.PersonAgileRoleAssignmentId == assignment.Id);
        var savedReceipt = await verify.UserNotifications.SingleAsync(n => n.Id == firstReceipt.Id);
        Assert.True(savedReceipt.IsRead); Assert.True(savedReceipt.IsArchived);
        Assert.Empty(await verify.NotificationOccurrences.Where(n => n.SourceType == "Model" && n.Kind == "ProcessResult").ToArrayAsync());
        var facts = await verify.NotificationOccurrences.Where(n => n.SourceType == "Catalog" && n.ResourceType != nameof(ActionGovernancePolicy)).ToArrayAsync();
        Assert.Equal(3, facts.Count(n => n.Kind == "ProcessResult"));
        Assert.All(facts, n => Assert.DoesNotContain("Motivo privado", n.Summary));
        var factIds = facts.Select(n => n.Id).ToArray(); var rootIds = facts.Select(n => n.SourceId).Distinct().ToArray();
        _registrationOutput.WriteLine(JsonSerializer.Serialize(new { kind, queued, assignment = assignment.PublicId,
            facts = facts.Select(n => new { n.Id, n.PublicId, n.SourceId, n.Kind, n.Title, n.Severity }),
            copies = await verify.UserNotifications.Where(n => factIds.Contains(n.NotificationOccurrenceId))
                .Select(n => new { n.NotificationOccurrenceId, n.RecipientSysUserId, n.IsRead, n.IsArchived }).ToArrayAsync(),
            jobs = await verify.ExecutionQueueItems.Where(t => rootIds.Contains(t.PublicId))
                .Select(t => new { t.Id, t.PublicId, t.OperationType, t.Status, t.Attempts }).ToArrayAsync(),
            sharedPermissionPreserved = remaining.Expected, firstReceiptPreserved = savedReceipt.IsRead && savedReceipt.IsArchived }));
    }

    private static async Task<NotificationOccurrence> FinishAssignedAgile194Async(SataxisDbContext db, PartialUpdateSqlFixture fixture,
        ExecutionQueueService queue, AccessImpactQueueJobHandler handler, long assignmentId, long[] recipients, SysUser requester)
    {
        var root = await db.ExecutionQueueItems.OrderByDescending(t => t.Id).FirstAsync(t => t.EntityType == nameof(PersonAgileRoleAssignment)
            && t.EntityId == assignmentId && t.Status != ExecutionQueueStatuses.Completed && t.Status != ExecutionQueueStatuses.Cancelled);
        var actions = new AccessChangeTaskApplicationService(db, new DecisionActor(requester));
        if ((await actions.GetByIdAsync(root.PublicId))?.WorkerDispatch?.Status == WorkerDispatchStatuses.WaitingManual)
            Assert.Equal(UseCaseHttpStatus.Ok, (await actions.ApplyNowAsync(new([root.PublicId]))).Status);
        var claimed = Assert.IsType<ExecutionQueueItemDto>(await queue.ClaimNextAsync("worker-agile194", TimeSpan.FromMinutes(5)));
        Assert.Equal(root.Id, claimed.Id);
        var result = await handler.HandleAsync(new(claimed, QueuePayload.Parse(claimed.PayloadJson), new AssignedAgileRuntime194(fixture, claimed.Id)), default);
        await handler.HandleAsync(new((await queue.GetByInternalIdAsync(root.Id))!, QueuePayload.Parse(claimed.PayloadJson),
            new AssignedAgileRuntime194(fixture, root.Id)), default);
        Assert.Empty(await db.NotificationOccurrences.Where(n => n.SourceId == root.PublicId && n.Kind == "ProcessResult").ToArrayAsync());
        await db.Entry(root).ReloadAsync();
        Assert.NotNull(await queue.CompleteOwnedByInternalIdAsync(root.Id, "worker-agile194", new(true, JsonSerializer.Serialize(result))));
        var children = await db.ExecutionQueueItems.Where(t => t.ParentExecutionQueueItemId == root.Id
            && (t.JobType == ExecutionQueueTypes.AccessModelReconciliation || t.JobType == ExecutionQueueTypes.AccessModelPersonReconciliation)).ToArrayAsync();
        if (children.Length > 0)
            Assert.Empty(await db.NotificationOccurrences.Where(n => n.SourceId == root.PublicId && n.Kind == "ProcessResult").ToArrayAsync());
        for (var step = 0; step < 8 && !await db.NotificationOccurrences.AnyAsync(n => n.SourceId == root.PublicId && n.Kind == "ProcessResult"); step++)
        {
            var work = Assert.IsType<ExecutionQueueItemDto>(await queue.ClaimNextAsync("worker-agile194", TimeSpan.FromMinutes(5)));
            var current = await db.ExecutionQueueItems.AsNoTracking().SingleAsync(t => t.Id == work.Id);
            var parentId = current.ParentExecutionQueueItemId;
            for (var depth = 0; depth < 8 && parentId.HasValue && parentId != root.Id; depth++)
                parentId = await db.ExecutionQueueItems.Where(t => t.Id == parentId).Select(t => t.ParentExecutionQueueItemId).SingleAsync();
            Assert.Equal(root.Id, parentId);
            var childResult = await handler.HandleAsync(new(work, QueuePayload.Parse(work.PayloadJson), new AssignedAgileRuntime194(fixture, work.Id)), default);
            Assert.NotNull(await queue.CompleteOwnedByInternalIdAsync(work.Id, "worker-agile194", new(true, JsonSerializer.Serialize(childResult))));
        }
        var facts = await db.NotificationOccurrences.Where(n => n.SourceType == "Catalog" && n.SourceId == root.PublicId).ToArrayAsync();
        Assert.Single(facts, n => n.Kind == "ProcessStarted");
        var final = Assert.Single(facts, n => n.Kind == "ProcessResult"); Assert.Equal("Success", final.Severity);
        Assert.Equal(2, facts.Length);
        foreach (var fact in facts)
            Assert.Equal(recipients, await db.UserNotifications.Where(n => n.NotificationOccurrenceId == fact.Id)
                .OrderBy(n => n.RecipientSysUserId).Select(n => n.RecipientSysUserId).ToArrayAsync());
        return final;
    }

    private sealed class AssignedAgileRuntime194(PartialUpdateSqlFixture fixture, long taskId) : IExecutionQueueJobRuntime
    {
        public CancellationToken Token => default;
        public Task EnsureCanContinueAsync(CancellationToken cancellationToken)
        { cancellationToken.ThrowIfCancellationRequested(); return Task.CompletedTask; }
        public async Task UpdateProgressAsync(int? percent, long? current, long? total, string message,
            CancellationToken cancellationToken, string? checkpointToken = null)
        {
            await using var progress = fixture.CreateContext();
            await new ExecutionQueueService(progress).UpdateOwnedProgressByInternalIdAsync(taskId, "worker-agile194", TimeSpan.FromMinutes(5),
                new(percent, current, total, message, checkpointToken), cancellationToken);
        }
    }
}
