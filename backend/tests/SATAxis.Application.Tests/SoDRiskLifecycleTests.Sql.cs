using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Application.Tests;

public sealed partial class SoDRiskLifecycleTests
{
    private const string SqlPrefix = "SATAxisSoDRiskTest_";

    [LiveSqlServerFact]
    [Trait("Category", "LiveConnector")]
    public async Task GovernedRuleDeletionKeepsRuleEffectiveUntilWorkerApplicationAndPreservesViolations()
    {
        // FK, versión, transacción y checkpoint reales; nunca usa la base instalada.
        var database = SqlPrefix + Guid.NewGuid().ToString("N");
        var created = false;
        try
        {
            await ExecuteMasterAsync(database, $"CREATE DATABASE [{database}]");
            created = true;
            var options = new DbContextOptionsBuilder<SataxisDbContext>()
                .UseSqlServer(ConnectionString(database), sql => sql.EnableRetryOnFailure()
                    .CommandTimeout(120).MigrationsHistoryTable("__EFMigrationsHistory", SataxisDbContext.DefaultSchema)).Options;
            Guid rulePublicId;
            long ruleId, violationId, taskId;
            await using (var db = new SataxisDbContext(options))
            {
                await new DatabaseLifecycleService(db, null!, new ConfigurationBuilder().Build(),
                    NullLogger<DatabaseLifecycleService>.Instance).EnsureSchemaAsync();
                var rule = new SoDRule
                {
                    Code = "SOD-LIFECYCLE-001", Name = "Administrar y auditar",
                    Description = "Regla usada para probar su ciclo de vida", Status = "Active"
                };
                db.SoDRules.Add(rule);
                await db.SaveChangesAsync();
                ruleId = rule.Id;
                rulePublicId = rule.PublicId;
                Assert.True(ruleId > 0);
                Assert.Equal(8, rule.RowVersion.Length);
                var violation = new SoDViolation
                {
                    SoDRuleId = ruleId, Status = "Open", Severity = rule.Severity,
                    Details = "Hallazgo histórico de prueba"
                };
                db.SoDViolations.Add(violation);
                await db.SaveChangesAsync();
                violationId = violation.Id;
                var service = CreateLifecycleService(db);
                Assert.Equal(UseCaseHttpStatus.Created, (await service.DeleteAsync(rulePublicId)).Status);
                db.ChangeTracker.Clear();
                var current = await db.SoDRules.SingleAsync(x => x.Id == ruleId);
                Assert.False(current.IsDeleted);
                Assert.Equal("Active", current.Status);
                Assert.Equal(UseCaseHttpStatus.Conflict, (await service.ValidateMutationAsync(rulePublicId))!.Status);
                Assert.Equal(UseCaseHttpStatus.Conflict, (await service.DeleteAsync(rulePublicId)).Status);
                var response = await new AccessCatalogPublicBoundaryService(db).ToResponseAsync(current);
                Assert.True(response.DeletionPending);
                Assert.NotNull(response.DeletionTaskId);
                var pending = Assert.Single(response.GovernedOperations);
                Assert.Equal(response.DeletionTaskId, pending.TaskId);
                Assert.Equal(ExecutionOperationTypes.Delete, pending.OperationType);
                var state = Assert.Single(await service.GetGovernedStatesAsync());
                Assert.Equal(rulePublicId, state.EntityId);
                Assert.True(Assert.Single(state.GovernedOperations).IsPending);
                taskId = (await db.ExecutionQueueItems.SingleAsync(x => x.EntityType == nameof(SoDRule))).Id;
            }
            foreach (var status in new[] { ExecutionQueueStatuses.Queued, ExecutionQueueStatuses.Paused,
                ExecutionQueueStatuses.Rejected, ExecutionQueueStatuses.Cancelled, ExecutionQueueStatuses.Failed,
                ExecutionQueueStatuses.Completed })
            {
                await using var db = new SataxisDbContext(options);
                var task = await db.ExecutionQueueItems.SingleAsync(x => x.Id == taskId);
                task.Status = status;
                await db.SaveChangesAsync();
                await Assert.ThrowsAsync<InvalidOperationException>(() =>
                    CreateLifecycleService(db).ApplyDeleteByInternalIdAsync(ruleId, taskId));
                db.ChangeTracker.Clear();
                Assert.False((await db.SoDRules.SingleAsync(x => x.Id == ruleId)).IsDeleted);
                Assert.Null((await db.AccessChangeEntitySnapshots.SingleAsync(x => x.ExecutionQueueItemId == taskId)).AppliedAt);
            }
            await using (var db = new SataxisDbContext(options))
            {
                var task = await db.ExecutionQueueItems.SingleAsync(x => x.Id == taskId);
                task.Status = ExecutionQueueStatuses.Running;
                await db.SaveChangesAsync();
                var service = CreateLifecycleService(db);
                Assert.Equal(UseCaseHttpStatus.Ok, (await service.ApplyDeleteByInternalIdAsync(ruleId, taskId)).Status);
                Assert.Equal(UseCaseHttpStatus.Ok, (await service.ApplyDeleteByInternalIdAsync(ruleId, taskId)).Status);
            }
            await using (var verify = new SataxisDbContext(options))
            {
                var deleted = await verify.SoDRules.IgnoreQueryFilters().SingleAsync(x => x.Id == ruleId);
                var preserved = await verify.SoDViolations.IgnoreQueryFilters().SingleAsync(x => x.Id == violationId);
                Assert.True(deleted.IsDeleted);
                Assert.Equal("Active", deleted.Status);
                Assert.False(preserved.IsDeleted);
                Assert.Equal(ruleId, preserved.SoDRuleId);
                Assert.Equal("Open", preserved.Status);
                Assert.Equal("Hallazgo histórico de prueba", preserved.Details);
                Assert.NotNull((await verify.AccessChangeEntitySnapshots.SingleAsync(x => x.ExecutionQueueItemId == taskId)).AppliedAt);
            }
        }
        finally
        {
            if (created)
            {
                using var pool = new SqlConnection(ConnectionString(database));
                Microsoft.Data.SqlClient.SqlConnection.ClearPool(pool);
                await ExecuteMasterAsync(database,
                    $"ALTER DATABASE [{database}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{database}]");
            }
        }
    }

    private static string ConnectionString(string database) => new SqlConnectionStringBuilder
    {
        DataSource = "localhost", InitialCatalog = database, IntegratedSecurity = true, Encrypt = false, ConnectTimeout = 10
    }.ConnectionString;

    private static async Task ExecuteMasterAsync(string database, string sql)
    {
        if (!database.StartsWith(SqlPrefix, StringComparison.Ordinal)
            || !Guid.TryParseExact(database[SqlPrefix.Length..], "N", out _))
            throw new InvalidOperationException("La prueba sólo puede operar sobre su base temporal identificada.");
        await using var connection = new Microsoft.Data.SqlClient.SqlConnection(ConnectionString("master"));
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.CommandTimeout = 120;
        await command.ExecuteNonQueryAsync();
    }
}
