using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Application.TechnicalAccess;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Batch;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;
using SATAxis.Worker.QueueProcessing;
using Xunit.Abstractions;

namespace SATAxis.Application.Tests;

public sealed partial class TechnicalPartialUpdateSqlTests
{
    private readonly ITestOutputHelper assignedEvents194Output;

    public TechnicalPartialUpdateSqlTests(ITestOutputHelper output) => assignedEvents194Output = output;

    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData("RoleActivate", false), InlineData("RoleActivate", true)]
    [InlineData("RoleDeactivate", false), InlineData("RoleDeactivate", true)]
    [InlineData("PermissionActivate", false), InlineData("PermissionActivate", true)]
    [InlineData("PermissionDeactivate", false), InlineData("PermissionDeactivate", true)]
    [InlineData("RoleComposition", false), InlineData("RoleComposition", true)]
    public async Task AssignedTechnicalEvents194WaitForTheirPeopleAndPreserveOtherAccess(string operation, bool governed)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        await using var setup = fixture.CreateContext(); var actors = await TechnicalNoticeActors194Async(setup);
        var role = await setup.TechnicalRoles.SingleAsync(); var permission = await setup.TechnicalPermissions.SingleAsync();
        var connector = await setup.Connectors.SingleAsync(); var destination = await setup.BusinessApplicationConnectors.SingleAsync();
        var platform = await setup.TechnicalPlatforms.SingleAsync();
        var focus = new Person { EmployeeNumber = "ASIGNADA194", FirstName = "Persona", LastName = "Alcanzada" };
        var other = new Person { EmployeeNumber = "AJENA194", FirstName = "Persona", LastName = "Ajena" };
        var inherited = new LaborRole { Code = "ORIGEN194", Name = "Origen del Rol Técnico" };
        var shared = new LaborRole { Code = "COMPARTIDO194", Name = "Otra justificación del acceso" };
        var unrelated = new LaborRole { Code = "AJENO194", Name = "Origen ajeno" };
        var resource = new TechnicalAccessResource { Code = "AJENO194", ResourceType = TechnicalAccessResourceTypes.ActiveDirectoryGroup,
            ExternalReference = "GRUPO_FICTICIO_AJENO", ExternalReferenceType = "SamAccountName",
            BusinessApplicationId = permission.BusinessApplicationId, TechnicalConnectionId = connector.TechnicalConnectionId };
        setup.AddRange(focus, other, inherited, shared, unrelated, resource); await setup.SaveChangesAsync();
        var secondary = new TechnicalPermission { Code = "AJENO194", Name = "Acceso fuera del cambio de estado",
            BusinessApplicationId = permission.BusinessApplicationId, ConnectorId = connector.Id,
            TechnicalAccessResourceId = resource.Id, Action = "AdGroupMembership" };
        setup.Add(secondary); await setup.SaveChangesAsync();
        foreach (var action in new[] { "Query", "Grant", "Revoke", "Verify", "Rollback" })
            setup.Add(new TechnicalPermissionOperation { TechnicalPermissionId = secondary.Id, OperationType = action, ExecutionMode = "InheritConnector" });
        setup.AddRange(new TechnicalRolePermission { TechnicalRoleId = role.Id, TechnicalPermissionId = permission.Id },
            new LaborRoleTechnicalRoleRequirement { LaborRoleId = inherited.Id, TechnicalRoleId = role.Id },
            new LaborRoleTechnicalPermissionRequirement { LaborRoleId = shared.Id, TechnicalPermissionId = permission.Id },
            new LaborRoleTechnicalPermissionRequirement { LaborRoleId = shared.Id, TechnicalPermissionId = secondary.Id },
            new LaborRoleTechnicalPermissionRequirement { LaborRoleId = unrelated.Id, TechnicalPermissionId = secondary.Id },
            new PersonAdditionalLaborRoleAssignment { PersonId = focus.Id, LaborRoleId = inherited.Id },
            new PersonAdditionalLaborRoleAssignment { PersonId = focus.Id, LaborRoleId = shared.Id },
            new PersonAdditionalLaborRoleAssignment { PersonId = other.Id, LaborRoleId = unrelated.Id },
            new SysUser { Username = "persona-alcanzada194", Email = "alcanzada194@example.invalid", PersonId = focus.Id, IsActive = true });
        foreach (var person in new[] { focus, other })
        {
            var account = new Account { Username = person.EmployeeNumber, NormalizedUsername = person.EmployeeNumber,
                PersonId = person.Id, TechnicalPlatformId = platform.Id };
            setup.Add(account); await setup.SaveChangesAsync();
            var identity = new AccountTechnicalConnection { AccountId = account.Id, ConnectorId = connector.Id,
                TechnicalConnectionId = connector.TechnicalConnectionId, ResolutionStatus = AccountTechnicalConnectionResolutionStatuses.Verified,
                ExternalAccountId = Guid.NewGuid().ToString("D"), ExternalAccountIdType = "ObjectGuid", ExternalScope = "DC=fixture,DC=invalid" };
            setup.Add(identity); await setup.SaveChangesAsync();
            setup.Add(new ApplicationConnectorAccountRecipient { PersonId = person.Id,
                BusinessApplicationConnectorId = destination.Id, AccountTechnicalConnectionId = identity.Id });
        }
        var isRole = !operation.StartsWith("Permission", StringComparison.Ordinal);
        var activating = operation is "RoleActivate" or "PermissionActivate";
        if (activating) { if (isRole) role.Status = "Inactive"; else permission.Status = "Inactive"; }
        var entity = isRole ? nameof(TechnicalRole) : nameof(TechnicalPermission);
        await ExplicitGovernanceTestPolicies.ImmediateAsync(setup, entity);
        foreach (var policy in await setup.ActionGovernancePolicies.Where(p => p.EntityType == entity).ToArrayAsync())
        { policy.ExecutionMode = governed ? ActionExecutionModes.Governed : ActionExecutionModes.Immediate; policy.RequiredApprovalCount = 0; policy.ApprovalLevels = []; }
        await setup.SaveChangesAsync();

        await using var db = new SataxisDbContext(fixture.Options, new GovernanceActor(actors.Requester));
        var model = GovernanceService(db, actors.Requester); var queue = new ExecutionQueueService(db, new GovernanceActor(actors.Requester));
        var before = await new EffectiveAccessCalculationService(db).CalculateAsync(focus.Id, DateTimeOffset.UtcNow);
        Assert.Equal(operation != "PermissionActivate", before!.Permissions.Any(p => p.AccessId == permission.Id && p.Expected));
        if (isRole)
        {
            var current = (await model.GetTechnicalRoleAsync(seed.Role))!;
            var request = PutTechnicalRoleRequest.From(current).ToSaveRequest() with { Reason = "Motivo privado 194" };
            request = operation == "RoleComposition" ? request with { TechnicalPermissionIds = [secondary.PublicId] }
                : request with { Status = activating ? "Active" : "Inactive" };
            await model.SaveTechnicalRoleAsync(seed.Role, request);
        }
        else
            await model.SaveTechnicalPermissionAsync(seed.Permission,
                PutTechnicalPermissionRequest.From((await model.GetTechnicalPermissionAsync(seed.Permission))!).ToSaveRequest()
                    with { Status = activating ? "Active" : "Inactive", Reason = "Motivo privado 194" });
        var root = await db.ExecutionQueueItems.SingleAsync();
        Assert.Empty(await db.NotificationOccurrences.Where(n => n.SourceType == "Catalog").ToArrayAsync());
        var actions = new AccessChangeTaskApplicationService(db, new GovernanceActor(actors.Requester));
        if ((await actions.GetByIdAsync(root.PublicId))?.WorkerDispatch?.Status == WorkerDispatchStatuses.WaitingManual)
            Assert.Equal(UseCaseHttpStatus.Ok, (await actions.ApplyNowAsync(new([root.PublicId]))).Status);
        var work = Assert.IsType<ExecutionQueueItemDto>(await queue.ClaimNextAsync("worker-tecnico194", TimeSpan.FromMinutes(5)));
        Assert.Equal(root.Id, work.Id);
        var impact = new AccessImpactService(db, PartialUpdateSqlFixture.Audit(db), new EffectiveAccessCalculationService(db), null!,
            AgileGovernedLifecycleRuntimeTests.RecipientAccessWithoutExternalEffects());
        var handler = new AccessImpactQueueJobHandler(impact, new AccessImpactPopulationQuery(db), null!, null!, null!, null!, null!,
            executionQueue: queue, technicalModels: model, sodActivationGuard: new SoDActivationGuard(db));
        var applied = await handler.HandleAsync(new(work, QueuePayload.Parse(work.PayloadJson), new AssignedTechnicalRuntime194(fixture, root.Id)), default);
        await handler.HandleAsync(new((await queue.GetByInternalIdAsync(root.Id))!, QueuePayload.Parse(work.PayloadJson),
            new AssignedTechnicalRuntime194(fixture, root.Id)), default);
        var snapshot = await db.AccessChangeEntitySnapshots.AsNoTracking().SingleAsync(s => s.ExecutionQueueItemId == root.Id);
        var scope = PolicyAccessReconciliationCheckpoint.Read(snapshot.ApplicationCheckpointJson)!;
        Assert.Equal(new[] { focus.Id }, scope.PersonScopes.Keys);
        Assert.Contains(permission.Id, scope.PersonScopes[focus.Id].TechnicalPermissionIds);
        if (operation == "RoleComposition") Assert.Contains(secondary.Id, scope.PersonScopes[focus.Id].TechnicalPermissionIds);
        else Assert.DoesNotContain(secondary.Id, scope.PersonScopes[focus.Id].TechnicalPermissionIds);
        var start = Assert.Single(await db.NotificationOccurrences.Where(n => n.SourceId == root.PublicId && n.Kind == "ProcessStarted").ToArrayAsync());
        Assert.Empty(await db.NotificationOccurrences.Where(n => n.SourceId == root.PublicId && n.Kind == "ProcessResult").ToArrayAsync());
        var history = await db.UserNotifications.SingleAsync(n => n.NotificationOccurrenceId == start.Id && n.RecipientSysUserId == actors.Owner.Id);
        history.IsRead = true; history.ReadAt = DateTimeOffset.UtcNow; history.IsArchived = true; await db.SaveChangesAsync();
        await db.Entry(root).ReloadAsync();
        Assert.NotNull(await queue.CompleteOwnedByInternalIdAsync(root.Id, "worker-tecnico194", new(true, JsonSerializer.Serialize(applied))));
        Assert.Empty(await db.NotificationOccurrences.Where(n => n.SourceId == root.PublicId && n.Kind == "ProcessResult").ToArrayAsync());
        for (var step = 0; step < 8 && !await db.NotificationOccurrences.AnyAsync(n => n.SourceId == root.PublicId && n.Kind == "ProcessResult"); step++)
        {
            var child = Assert.IsType<ExecutionQueueItemDto>(await queue.ClaimNextAsync("worker-tecnico194", TimeSpan.FromMinutes(5)));
            var row = await db.ExecutionQueueItems.AsNoTracking().SingleAsync(t => t.Id == child.Id);
            Assert.Equal(focus.Id, row.EntityId); Assert.Equal(root.Id, row.ParentExecutionQueueItemId);
            var result = await handler.HandleAsync(new(child, QueuePayload.Parse(child.PayloadJson), new AssignedTechnicalRuntime194(fixture, child.Id)), default);
            Assert.NotNull(await queue.CompleteOwnedByInternalIdAsync(child.Id, "worker-tecnico194", new(true, JsonSerializer.Serialize(result))));
        }
        await using var verify = fixture.CreateContext();
        var facts = await verify.NotificationOccurrences.Where(n => n.SourceId == root.PublicId).ToArrayAsync();
        Assert.Equal(2, facts.Length); Assert.Single(facts, n => n.Kind == "ProcessStarted");
        Assert.Equal("Success", Assert.Single(facts, n => n.Kind == "ProcessResult").Severity);
        var recipients = new[] { actors.Requester.Id, actors.Owner.Id }.Order().ToArray();
        foreach (var fact in facts)
        {
            Assert.Equal(recipients, await verify.UserNotifications.Where(n => n.NotificationOccurrenceId == fact.Id)
                .OrderBy(n => n.RecipientSysUserId).Select(n => n.RecipientSysUserId).ToArrayAsync());
            Assert.DoesNotContain("Motivo privado", fact.Summary);
        }
        var saved = await verify.UserNotifications.SingleAsync(n => n.Id == history.Id); Assert.True(saved.IsRead); Assert.True(saved.IsArchived);
        var after = await new EffectiveAccessCalculationService(verify).CalculateAsync(focus.Id, DateTimeOffset.UtcNow);
        Assert.Equal(operation != "PermissionDeactivate", after!.Permissions.Any(p => p.AccessId == permission.Id && p.Expected));
        Assert.Contains(after.Permissions, p => p.AccessId == secondary.Id && p.Expected);
        var unmodified = await new EffectiveAccessCalculationService(verify).CalculateAsync(other.Id, DateTimeOffset.UtcNow);
        Assert.Contains(unmodified!.Permissions, p => p.AccessId == secondary.Id && p.Expected);
        Assert.Empty(await verify.NotificationOccurrences.Where(n => n.SourceType == "Model" && n.Kind == "ProcessResult").ToArrayAsync());
        if (operation == "RoleComposition")
            Assert.Single(await verify.TechnicalRolePermissions.Where(p => p.TechnicalRoleId == role.Id && p.TechnicalPermissionId == secondary.Id).ToArrayAsync());
        Assert.All(await verify.ExecutionQueueItems.ToArrayAsync(), job =>
        { Assert.Equal(ExecutionQueueStatuses.Completed, job.Status); Assert.Equal(1, job.Attempts); });
        var factIds = facts.Select(n => n.Id).ToArray();
        assignedEvents194Output.WriteLine(JsonSerializer.Serialize(new { operation, governed, root = root.PublicId,
            facts = facts.Select(n => new { n.Id, n.PublicId, n.Kind, n.Title, n.Severity }),
            copies = await verify.UserNotifications.Where(n => factIds.Contains(n.NotificationOccurrenceId))
                .Select(n => new { n.NotificationOccurrenceId, n.RecipientSysUserId, n.IsRead, n.IsArchived }).ToArrayAsync(),
            jobs = await verify.ExecutionQueueItems.Select(t => new { t.PublicId, t.ParentExecutionQueueItemId, t.EntityId, t.Status, t.Attempts }).ToArrayAsync() }));
    }

    private sealed class AssignedTechnicalRuntime194(PartialUpdateSqlFixture fixture, long taskId) : IExecutionQueueJobRuntime
    {
        public CancellationToken Token => default;
        public Task EnsureCanContinueAsync(CancellationToken cancellationToken)
        { cancellationToken.ThrowIfCancellationRequested(); return Task.CompletedTask; }
        public async Task UpdateProgressAsync(int? percent, long? current, long? total, string message,
            CancellationToken cancellationToken, string? checkpointToken = null)
        {
            await using var db = fixture.CreateContext();
            await new ExecutionQueueService(db).UpdateOwnedProgressByInternalIdAsync(taskId, "worker-tecnico194", TimeSpan.FromMinutes(5),
                new(percent, current, total, message, checkpointToken), cancellationToken);
        }
    }
}
