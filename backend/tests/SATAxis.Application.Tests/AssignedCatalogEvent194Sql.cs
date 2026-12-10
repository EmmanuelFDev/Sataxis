using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;
using SATAxis.Worker.QueueProcessing;
using Xunit.Abstractions;

namespace SATAxis.Application.Tests;

internal static class AssignedCatalogEvent194Sql
{
    internal sealed record AccessGraph(TechnicalPermission Shared, TechnicalPermission Unrelated);

    internal static async Task<AccessGraph> SeedAccessAsync(SataxisDbContext db, Person focus, Person other)
    {
        var app = new BusinessApplication { Code = "APP-ESTADO194", Name = "Aplicación del alcance probado" };
        var platform = new TechnicalPlatform { Code = "PLAT-ESTADO194", Name = "Plataforma del alcance probado" };
        var source = new LaborRole { Code = "OTRA-FUENTE194", Name = "Justificación independiente" };
        var unrelatedSource = new LaborRole { Code = "FUERA194", Name = "Origen ajeno al cambio" };
        db.AddRange(app, platform, source, unrelatedSource); await db.SaveChangesAsync();
        var connection = new TechnicalConnection { Code = "CON-ESTADO194", Name = "Conexión del fixture",
            Type = TechnicalConnectionTypes.ActiveDirectoryLdap, TechnicalPlatformId = platform.Id };
        db.Add(connection); await db.SaveChangesAsync();
        var connector = new Connector { Code = "CONECTOR-ESTADO194", Name = "Conector del fixture", TechnicalConnectionId = connection.Id };
        db.Add(connector); await db.SaveChangesAsync();
        var permissions = new List<TechnicalPermission>();
        foreach (var code in new[] { "COMPARTIDO194", "AJENO194" })
        {
            var resource = new TechnicalAccessResource { Code = code, ResourceType = TechnicalAccessResourceTypes.ActiveDirectoryGroup,
                ExternalReference = code, ExternalReferenceType = "SamAccountName", BusinessApplicationId = app.Id, TechnicalConnectionId = connection.Id };
            db.Add(resource); await db.SaveChangesAsync();
            var permission = new TechnicalPermission { Code = code, Name = code, BusinessApplicationId = app.Id,
                ConnectorId = connector.Id, TechnicalAccessResourceId = resource.Id, Action = "AdGroupMembership" };
            db.Add(permission); await db.SaveChangesAsync(); permissions.Add(permission);
            foreach (var operation in new[] { "Query", "Grant", "Revoke", "Verify", "Rollback" })
                db.Add(new TechnicalPermissionOperation { TechnicalPermissionId = permission.Id, OperationType = operation, ExecutionMode = "InheritConnector" });
        }
        var destination = new BusinessApplicationConnector { BusinessApplicationId = app.Id, ConnectorId = connector.Id };
        db.Add(destination); await db.SaveChangesAsync();
        foreach (var person in new[] { focus, other })
        {
            var account = new Account { Username = person.EmployeeNumber, NormalizedUsername = person.EmployeeNumber.ToUpperInvariant(),
                PersonId = person.Id, TechnicalPlatformId = platform.Id };
            db.Add(account); await db.SaveChangesAsync();
            var identity = new AccountTechnicalConnection { AccountId = account.Id, TechnicalConnectionId = connection.Id,
                ConnectorId = connector.Id, ResolutionStatus = AccountTechnicalConnectionResolutionStatuses.Verified,
                ExternalAccountId = Guid.NewGuid().ToString("D"), ExternalAccountIdType = "ObjectGuid", ExternalScope = "DC=fixture,DC=invalid" };
            db.Add(identity); await db.SaveChangesAsync();
            db.Add(new ApplicationConnectorAccountRecipient { PersonId = person.Id, BusinessApplicationConnectorId = destination.Id, AccountTechnicalConnectionId = identity.Id });
            db.Add(new PersonAdditionalLaborRoleAssignment { PersonId = person.Id, LaborRoleId = unrelatedSource.Id, ValidFrom = DateTimeOffset.UtcNow.AddYears(-1) });
        }
        db.AddRange(new LaborRoleTechnicalPermissionRequirement { LaborRoleId = source.Id, TechnicalPermissionId = permissions[0].Id },
            new LaborRoleTechnicalPermissionRequirement { LaborRoleId = unrelatedSource.Id, TechnicalPermissionId = permissions[1].Id },
            new PersonAdditionalLaborRoleAssignment { PersonId = focus.Id, LaborRoleId = source.Id, ValidFrom = DateTimeOffset.UtcNow.AddYears(-1) },
            new SysUser { Username = "persona-alcanzada194", Email = "alcanzada194@example.invalid", PersonId = focus.Id, IsActive = true },
            new SysUser { Username = "persona-ajena194", Email = "ajena194@example.invalid", PersonId = other.Id, IsActive = true });
        await db.SaveChangesAsync(); return new(permissions[0], permissions[1]);
    }

    internal static async Task PoliciesAsync(SataxisDbContext db, string entity, bool governed)
    {
        await ExplicitGovernanceTestPolicies.ImmediateAsync(db, entity);
        foreach (var policy in await db.ActionGovernancePolicies.ToArrayAsync())
        { policy.ExecutionMode = governed ? ActionExecutionModes.Governed : ActionExecutionModes.Immediate; policy.RequiredApprovalCount = 0; policy.ApprovalLevels = []; }
        await db.SaveChangesAsync();
    }

    internal static async Task FinishAsync(SataxisDbContext db, PartialUpdateSqlFixture fixture, ExecutionQueueService queue,
        AccessImpactQueueJobHandler handler, AccessChangeTaskApplicationService actions, ExecutionQueueItem root,
        Person focus, Person other, AccessGraph access, long[] recipients, ITestOutputHelper output, string kind, bool activating, bool governed,
        bool expectedShared = true)
    {
        Assert.Empty(await db.NotificationOccurrences.Where(n => n.SourceId == root.PublicId).ToArrayAsync());
        if ((await actions.GetByIdAsync(root.PublicId))?.WorkerDispatch?.Status == WorkerDispatchStatuses.WaitingManual)
            Assert.Equal(UseCaseHttpStatus.Ok, (await actions.ApplyNowAsync(new([root.PublicId]))).Status);
        var work = Assert.IsType<ExecutionQueueItemDto>(await queue.ClaimNextAsync("worker-amplio194", TimeSpan.FromMinutes(5)));
        Assert.Equal(root.Id, work.Id);
        var result = await handler.HandleAsync(new(work, QueuePayload.Parse(work.PayloadJson), new Runtime(fixture, work.Id)), default);
        await handler.HandleAsync(new((await queue.GetByInternalIdAsync(root.Id))!, QueuePayload.Parse(work.PayloadJson), new Runtime(fixture, root.Id)), default);
        var snapshot = await db.AccessChangeEntitySnapshots.AsNoTracking().SingleAsync(x => x.ExecutionQueueItemId == root.Id);
        var checkpointJson = kind is "Unit" or "Position" or "LaborRole" ? snapshot.ApplicationCheckpointJson
            : (await queue.GetByInternalIdAsync(root.Id))!.ResultJson;
        var scope = PolicyAccessReconciliationCheckpoint.Read(checkpointJson);
        Assert.NotNull(scope);
        Assert.Equal(new[] { focus.Id }, scope.PersonScopes.Keys);
        Assert.Contains(access.Shared.Id, scope.PersonScopes[focus.Id].TechnicalPermissionIds);
        Assert.DoesNotContain(access.Unrelated.Id, scope.PersonScopes[focus.Id].TechnicalPermissionIds);
        var start = Assert.Single(await db.NotificationOccurrences.Where(n => n.SourceId == root.PublicId).ToArrayAsync());
        Assert.Equal("ProcessStarted", start.Kind);
        var receipt = await db.UserNotifications.SingleAsync(n => n.NotificationOccurrenceId == start.Id && n.RecipientSysUserId == recipients[0]);
        receipt.IsRead = true; receipt.ReadAt = DateTimeOffset.UtcNow; receipt.IsArchived = true; await db.SaveChangesAsync();
        await db.Entry(root).ReloadAsync();
        Assert.NotNull(await queue.CompleteOwnedByInternalIdAsync(root.Id, "worker-amplio194", new(true, JsonSerializer.Serialize(result))));
        Assert.Empty(await db.NotificationOccurrences.Where(n => n.SourceId == root.PublicId && n.Kind == "ProcessResult").ToArrayAsync());
        for (var step = 0; step < 8 && !await db.NotificationOccurrences.AnyAsync(n => n.SourceId == root.PublicId && n.Kind == "ProcessResult"); step++)
        {
            var child = Assert.IsType<ExecutionQueueItemDto>(await queue.ClaimNextAsync("worker-amplio194", TimeSpan.FromMinutes(5)));
            var row = await db.ExecutionQueueItems.AsNoTracking().SingleAsync(x => x.Id == child.Id);
            var parent = row.ParentExecutionQueueItemId;
            for (var depth = 0; depth < 8 && parent.HasValue && parent != root.Id; depth++)
                parent = await db.ExecutionQueueItems.Where(x => x.Id == parent).Select(x => x.ParentExecutionQueueItemId).SingleAsync();
            Assert.Equal(root.Id, parent);
            if (row.JobType == ExecutionQueueTypes.AccessModelPersonReconciliation) Assert.Equal(focus.Id, row.EntityId);
            var childResult = await handler.HandleAsync(new(child, QueuePayload.Parse(child.PayloadJson), new Runtime(fixture, child.Id)), default);
            Assert.NotNull(await queue.CompleteOwnedByInternalIdAsync(child.Id, "worker-amplio194", new(true, JsonSerializer.Serialize(childResult))));
        }
        await using var verify = fixture.CreateContext();
        var facts = await verify.NotificationOccurrences.Where(n => n.SourceId == root.PublicId).ToArrayAsync();
        Assert.Equal(2, facts.Length); Assert.Single(facts, n => n.Kind == "ProcessStarted");
        Assert.Equal("Success", Assert.Single(facts, n => n.Kind == "ProcessResult").Severity);
        foreach (var fact in facts)
        {
            Assert.Equal(recipients.Order(), await verify.UserNotifications.Where(n => n.NotificationOccurrenceId == fact.Id)
                .OrderBy(n => n.RecipientSysUserId).Select(n => n.RecipientSysUserId).ToArrayAsync());
            Assert.DoesNotContain("Motivo privado", fact.Summary);
        }
        var saved = await verify.UserNotifications.SingleAsync(n => n.Id == receipt.Id); Assert.True(saved.IsRead); Assert.True(saved.IsArchived);
        var expected = await new EffectiveAccessCalculationService(verify).CalculateAsync(focus.Id, DateTimeOffset.UtcNow);
        Assert.Equal(expectedShared, expected!.Permissions.Any(p => p.AccessId == access.Shared.Id && p.Expected));
        Assert.Contains(expected.Permissions, p => p.AccessId == access.Unrelated.Id && p.Expected);
        var unaffected = await new EffectiveAccessCalculationService(verify).CalculateAsync(other.Id, DateTimeOffset.UtcNow);
        Assert.Contains(unaffected!.Permissions, p => p.AccessId == access.Unrelated.Id && p.Expected);
        Assert.Empty(await verify.NotificationOccurrences.Where(n => n.SourceType == "Model" && n.Kind == "ProcessResult").ToArrayAsync());
        var jobs = await verify.ExecutionQueueItems.ToArrayAsync();
        Assert.All(jobs, job => { Assert.Equal(ExecutionQueueStatuses.Completed, job.Status); Assert.Equal(1, job.Attempts); });
        var ids = facts.Select(n => n.Id).ToArray();
        output.WriteLine(JsonSerializer.Serialize(new { kind, activating, governed, root = root.PublicId, focus = focus.PublicId,
            facts = facts.Select(n => new { n.Id, n.PublicId, n.SourceId, n.Kind, n.Title, n.Severity }),
            copies = await verify.UserNotifications.Where(n => ids.Contains(n.NotificationOccurrenceId))
                .Select(n => new { n.NotificationOccurrenceId, n.RecipientSysUserId, n.IsRead, n.IsArchived }).ToArrayAsync(),
            jobs = jobs.Select(t => new { t.Id, t.PublicId, t.ParentExecutionQueueItemId, t.EntityId, t.JobType, t.Status, t.Attempts }),
            scope = scope.PersonScopes.Select(s => new { person = s.Key, s.Value.TechnicalPermissionIds }) }));
    }

    private sealed class Runtime(PartialUpdateSqlFixture fixture, long taskId) : IExecutionQueueJobRuntime
    {
        public CancellationToken Token => default;
        public Task EnsureCanContinueAsync(CancellationToken cancellationToken)
        { cancellationToken.ThrowIfCancellationRequested(); return Task.CompletedTask; }
        public async Task UpdateProgressAsync(int? percent, long? current, long? total, string message, CancellationToken cancellationToken, string? checkpointToken = null)
        {
            await using var db = fixture.CreateContext();
            await new ExecutionQueueService(db).UpdateOwnedProgressByInternalIdAsync(taskId, "worker-amplio194", TimeSpan.FromMinutes(5),
                new(percent, current, total, message, checkpointToken), cancellationToken);
        }
    }
}
