using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;
using SATAxis.Worker.QueueProcessing;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed partial class TestDataScenarioIntegrationTests
{
    [LiveSqlServerFact]
    [Trait("Category", "LiveConnector")]
    public Task ReconciliationExplainsEmptyScopeReusedTasksAndUnavailableRecipientsSql()
    {
        return WithAccessImpactSqlFixtureAsync(async fixture =>
        {
            await fixture.TestData.LoadAsync("Validar motivos y referencias públicas de la reconciliación");
            var db = fixture.Db;
            var account = await db.Accounts.FirstAsync(x => x.Username == "talvarez_pr1" && x.PersonId.HasValue);
            var person = await db.Persons.SingleAsync(x => x.Id == account.PersonId);
            var service = new ApplicationConnectorAccountRecipientAccessService(db,
                new EffectiveAccessCalculationService(db), new AccessGovernancePolicyService(db),
                new NullAuditWriter(), new ExecutionQueueService(db));
            var empty = await service.ReconcilePolicyAccountsByInternalIdAsync(person.Id, "Causa sin destinos",
                reconciliationScope: new PolicyAccessReconciliationScope([], [], []));
            Assert.Equal("NoAffectedTargets", empty.Outcome);
            Assert.Equal("NotApplicable", empty.PhysicalCoverage);
            Assert.Equal(0, empty.EvaluatedRecipients);
            Assert.Empty(empty.Tasks);

            var first = await service.ReconcilePolicyAccountsByInternalIdAsync(person.Id, "Evaluar el acceso esperado");
            Assert.Equal(person.PublicId, first.PersonId);
            Assert.Equal(person.FullName, first.PersonName);
            Assert.True(first.EvaluatedRecipients > 0);
            Assert.NotEmpty(first.Tasks);
            Assert.Equal(first.Tasks.Count(x => x.Created && x.Operation == "ResolveIdentity"), first.GeneratedIdentityTasks);
            Assert.Equal(first.Tasks.Count(x => x.Created && x.Operation != "ResolveIdentity"), first.GeneratedTasks);
            Assert.Equal("NotChecked", first.PhysicalCoverage);
            db.ChangeTracker.Clear();
            var repeated = await service.ReconcilePolicyAccountsByInternalIdAsync(person.Id, "Repetir la causa sin duplicar efectos");
            Assert.Equal(0, repeated.GeneratedTasks);
            Assert.Equal(0, repeated.GeneratedIdentityTasks);
            Assert.True(repeated.ReusedTasks > 0);
            Assert.Equal(first.Tasks.Select(x => x.TaskId).Order(), repeated.Tasks.Select(x => x.TaskId).Order());
            Assert.All(repeated.Tasks, task => Assert.False(task.Created));
            var publicTaskIds = repeated.Tasks.Select(x => x.TaskId).ToArray();
            Assert.Equal(publicTaskIds.Length, await db.AccessRemediationTasks.CountAsync(x => publicTaskIds.Contains(x.PublicId)));

            foreach (var recipient in await db.ApplicationConnectorAccountRecipients.Where(x => x.PersonId == person.Id).ToArrayAsync())
                recipient.Status = "Inactive";
            await db.SaveChangesAsync();
            db.ChangeTracker.Clear();
            var unavailable = await service.ReconcilePolicyAccountsByInternalIdAsync(person.Id, "Receptor no operable");
            Assert.Equal("NeedsAttention", unavailable.Outcome);
            Assert.True(unavailable.MissingRecipients > 0);
            Assert.Equal(0, unavailable.GeneratedTasks);
            Assert.Equal("NotChecked", unavailable.PhysicalCoverage);
            Assert.NotEmpty(unavailable.Issues);
            var impact = new AccessImpactService(db, new NullAuditWriter(), new EffectiveAccessCalculationService(db),
                new PassThroughSecretProtector(), service);
            var result = await impact.ReconcilePersonAccessByInternalIdAsync(person.Id,
                new AccessImpactRequest(true, false, "Resultado explicable", false));
            Assert.NotNull(result?.Reconciliation);
            Assert.Equal("NeedsAttention", result.Reconciliation.Outcome);
            Assert.Equal(person.PublicId, result.Details["personId"]);
            Assert.DoesNotContain("completada", result.Message, StringComparison.OrdinalIgnoreCase);
            Assert.Equal(person.PublicId, JsonSerializer.SerializeToElement(result).GetProperty("Reconciliation").GetProperty("PersonId").GetGuid());

            var queue = new ExecutionQueueService(db);
            var effective = (await new EffectiveAccessCalculationService(db).CalculateAsync(person.Id, DateTimeOffset.UtcNow))!;
            var scope = new PolicyAccessReconciliationScope([], effective.Roles.Where(x => x.Expected).Select(x => x.AccessId).ToArray(),
                effective.Permissions.Where(x => x.Expected).Select(x => x.AccessId).ToArray());
            const string workerName = "PruebaReconciliacionBloqueada";
            var work = new ExecutionQueueItem
            {
                QueueName = ExecutionQueueNames.IamAccess,
                JobType = ExecutionQueueTypes.AccessModelPersonReconciliation,
                OperationType = ExecutionOperationTypes.Reconcile,
                EntityType = nameof(Person), EntityId = person.Id, Status = ExecutionQueueStatuses.Queued,
                MaxAttempts = 3,
                PayloadJson = JsonSerializer.Serialize(new AccessModelPersonReconciliationRequest(person.Id,
                    AccessModelPersonReconciliationOperations.ReconcileAccess, null, true, false,
                    "Resultado de la reconciliación bloqueada", string.Empty, ReconciliationScope: scope,
                    ReasonContext: new OperationReasonContext("SystemGenerated", "System", null, "System", null, null, false)))
            };
            db.Add(work);
            await db.SaveChangesAsync();
            var physicalScope = await new PolicyAccessReconciliationScopeMaterializer(db).MaterializeAsync(scope, default);
            work.ResultJson = new PolicyAccessReconciliationCheckpoint(nameof(Person), person.Id,
                new Dictionary<long, PolicyAccessReconciliationScope> { [person.Id] = physicalScope }).Write(work.ResultJson);
            await db.SaveChangesAsync();
            work.Status = ExecutionQueueStatuses.Running;
            work.Attempts = 1;
            work.LockedByWorkerName = workerName;
            work.LockedUntil = DateTimeOffset.UtcNow.AddMinutes(10);
            await db.SaveChangesAsync();
            var options = new DbContextOptionsBuilder<SataxisDbContext>().UseSqlServer(db.Database.GetConnectionString()!).Options;
            await using var services = CreateReconciliationRuntimeServices(options);
            await using var runtime = CreateReconciliationRuntime(services, work.Id, workerName);
            var handler = new AccessImpactQueueJobHandler(impact, null!, null!, null!, null!, null!, null!);
            var dispatcher = new ExecutionQueueJobDispatcher([handler], new ExecutionFailureClassifier(),
                NullLogger<ExecutionQueueJobDispatcher>.Instance);
            var completion = await dispatcher.ProcessAsync((await queue.GetByInternalIdAsync(work.Id))!, runtime, default);
            Assert.False(completion.Success);
            Assert.False(completion.Retryable);
            Assert.Equal("ACCESS_MODEL_PERSON_RECONCILIATION_FAILED", completion.ErrorCode);
            db.ChangeTracker.Clear();
            var finished = await queue.CompleteOwnedByInternalIdAsync(work.Id, workerName, completion);
            Assert.NotNull(finished);
            Assert.Equal(ExecutionQueueStatuses.Failed, finished.Status);
            using var savedResult = JsonDocument.Parse(finished.ResultJson);
            var reconciliation = savedResult.RootElement.GetProperty("reconciliation");
            Assert.True(reconciliation.GetProperty("MissingRecipients").GetInt32() > 0);
            Assert.Contains(reconciliation.GetProperty("Issues").Deserialize<string[]>()!,
                issue => issue.Contains("Cuenta receptora", StringComparison.Ordinal));
        });
    }
}
