using System.Data.Common;
using System.Text.Json;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Certification;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class OperationalCatalogGovernedProjectionSqlTests
{
    private const string Prefix = "SATAxisGovernedOperationalProjectionTest_";

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task OperationalCatalogsAndCertificationCampaignsUseBatchedGovernedProjections()
    {
        var database = Prefix + Guid.NewGuid().ToString("N");
        var created = false;
        try
        {
            await MasterAsync(database, $"CREATE DATABASE [{database}]");
            created = true;
            var options = new DbContextOptionsBuilder<SataxisDbContext>()
                .UseSqlServer(ConnectionString(database), sql => sql
                    .EnableRetryOnFailure()
                    .CommandTimeout(120)
                    .MigrationsHistoryTable("__EFMigrationsHistory", SataxisDbContext.DefaultSchema))
                .Options;

            Dictionary<long, Guid> scheduledTaskIds;
            Dictionary<long, Guid> reportTaskIds;
            Dictionary<long, Guid> campaignTaskIds;
            Dictionary<long, Guid> exceptionTaskIds;
            Dictionary<long, Guid> sodRuleTaskIds;
            Dictionary<long, Guid> sysUserTaskIds;
            Dictionary<long, Guid> sysGroupTaskIds;
            Dictionary<long, Guid> sysRoleTaskIds;
            await using (var db = new SataxisDbContext(options))
            {
                await new DatabaseLifecycleService(
                    db,
                    null!,
                    new ConfigurationBuilder().Build(),
                    NullLogger<DatabaseLifecycleService>.Instance).EnsureSchemaAsync();

                var jobs = Enumerable.Range(1, 121).Select(index => new ScheduledJob
                {
                    Code = $"JOB-{index:D3}",
                    Name = $"Proceso {index:D3}",
                    JobType = "Report",
                    ScheduleType = "Manual",
                    ParametersJson = "{}",
                    IsEnabled = true,
                    Status = "Idle"
                }).ToArray();
                var definitions = Enumerable.Range(1, 121).Select(index => new ReportDefinition
                {
                    Code = $"REPORT-{index:D3}",
                    Name = $"Reporte {index:D3}",
                    Description = "Prueba de proyección agrupada",
                    Category = "Pruebas",
                    DefaultFormat = "JSON",
                    QueryType = "BuiltIn",
                    IsActive = true
                }).ToArray();
                var campaigns = Enumerable.Range(1, 121).Select(index => new CertificationCampaign
                {
                    Code = $"CERT-{index:D3}",
                    Name = $"Campaña {index:D3}",
                    Description = "Prueba de proyección agrupada",
                    Type = "ByManager",
                    ScopeJson = "{}",
                    Status = CertificationCampaignStatuses.Draft,
                    Schedule = "Draft"
                }).ToArray();
                var exceptions = Enumerable.Range(1, 121).Select(index => new AccessPolicyException
                {
                    Justification = $"Excepción {index:D3}",
                    ExpiresAt = DateTimeOffset.UtcNow.AddDays(index + 1),
                    Status = "PendingApproval"
                }).ToArray();
                var sodRules = Enumerable.Range(1, 121).Select(index => new SoDRule
                {
                    Code = $"SOD-{index:D3}",
                    Name = $"Regla SoD {index:D3}",
                    Description = "Prueba de proyección agrupada",
                    IncompatibilityType = "MutuallyExclusive",
                    DefinitionSource = "Manual",
                    Severity = "High",
                    Status = "Active"
                }).ToArray();
                var sysUsers = Enumerable.Range(1, 121).Select(index => new SysUser
                {
                    Username = $"PROJECTION-USER-{index:D3}",
                    DisplayName = $"Usuario de proyección {index:D3}",
                    Email = $"projection-user-{index:D3}@example.test",
                    IsActive = true
                }).ToArray();
                var sysGroups = Enumerable.Range(1, 121).Select(index => new SysGroup
                {
                    Code = $"PROJECTION-GROUP-{index:D3}",
                    Name = $"Grupo de proyección {index:D3}",
                    IsActive = true
                }).ToArray();
                var sysRoles = Enumerable.Range(1, 121).Select(index => new SysRole
                {
                    Code = $"PROJECTION-ROLE-{index:D3}",
                    Name = $"Rol de proyección {index:D3}",
                    SysMenuPermissionsJson = "{}",
                    IsActive = true
                }).ToArray();
                db.ScheduledJobs.AddRange(jobs);
                db.ReportDefinitions.AddRange(definitions);
                db.CertificationCampaigns.AddRange(campaigns);
                db.AccessPolicyExceptions.AddRange(exceptions);
                db.SoDRules.AddRange(sodRules);
                db.SysUsers.AddRange(sysUsers);
                db.SysGroups.AddRange(sysGroups);
                db.SysRoles.AddRange(sysRoles);
                await db.SaveChangesAsync();

                var scheduledTasks = jobs.Select(job => QueueItem(
                    ModelActionExecutionPolicies.ScheduledJobEntityType,
                    job.Id)).ToArray();
                var reportTasks = definitions.Select(definition => QueueItem(
                    ModelActionExecutionPolicies.ReportDefinitionEntityType,
                    definition.Id)).ToArray();
                var campaignTasks = campaigns.Select(campaign => QueueItem(
                    ModelActionExecutionPolicies.CertificationCampaignEntityType,
                    campaign.Id)).ToArray();
                var exceptionTasks = exceptions.Select(exception => QueueItem(
                    ModelActionExecutionPolicies.AccessPolicyExceptionEntityType,
                    exception.Id,
                    ExecutionOperationTypes.Grant)).ToArray();
                var sodRuleTasks = sodRules.Select(rule => QueueItem(
                    ModelActionExecutionPolicies.SoDRuleEntityType,
                    rule.Id)).ToArray();
                var sysUserTasks = sysUsers.Select(user => QueueItem(
                    ModelActionExecutionPolicies.SysUserEntityType,
                    user.Id)).ToArray();
                var sysGroupTasks = sysGroups.Select(group => QueueItem(
                    ModelActionExecutionPolicies.SysGroupEntityType,
                    group.Id)).ToArray();
                var sysRoleTasks = sysRoles.Select(role => QueueItem(
                    ModelActionExecutionPolicies.SysRoleEntityType,
                    role.Id)).ToArray();
                db.ExecutionQueueItems.AddRange(scheduledTasks);
                db.ExecutionQueueItems.AddRange(reportTasks);
                db.ExecutionQueueItems.AddRange(campaignTasks);
                db.ExecutionQueueItems.AddRange(exceptionTasks);
                db.ExecutionQueueItems.AddRange(sodRuleTasks);
                db.ExecutionQueueItems.AddRange(sysUserTasks);
                db.ExecutionQueueItems.AddRange(sysGroupTasks);
                db.ExecutionQueueItems.AddRange(sysRoleTasks);
                await db.SaveChangesAsync();
                scheduledTaskIds = scheduledTasks.ToDictionary(task => task.EntityId!.Value, task => task.PublicId);
                reportTaskIds = reportTasks.ToDictionary(task => task.EntityId!.Value, task => task.PublicId);
                campaignTaskIds = campaignTasks.ToDictionary(task => task.EntityId!.Value, task => task.PublicId);
                exceptionTaskIds = exceptionTasks.ToDictionary(task => task.EntityId!.Value, task => task.PublicId);
                sodRuleTaskIds = sodRuleTasks.ToDictionary(task => task.EntityId!.Value, task => task.PublicId);
                sysUserTaskIds = sysUserTasks.ToDictionary(task => task.EntityId!.Value, task => task.PublicId);
                sysGroupTaskIds = sysGroupTasks.ToDictionary(task => task.EntityId!.Value, task => task.PublicId);
                sysRoleTaskIds = sysRoleTasks.ToDictionary(task => task.EntityId!.Value, task => task.PublicId);
            }

            var counter = new ExecutionQueueCommandCounter();
            var measuredOptions = new DbContextOptionsBuilder<SataxisDbContext>(options)
                .AddInterceptors(counter)
                .Options;
            await using var measuredDb = new SataxisDbContext(measuredOptions);
            var jobsPage = await measuredDb.ScheduledJobs.AsNoTracking()
                .OrderBy(job => job.Id)
                .Take(100)
                .ToArrayAsync();
            var definitionsPage = await measuredDb.ReportDefinitions.AsNoTracking()
                .OrderBy(definition => definition.Id)
                .Take(100)
                .ToArrayAsync();

            // Comparar el mismo contrato completo con una fila y con cien:
            // PendingOperations agrega relaciones, pero ninguna proyección puede crecer por fila.
            await new ScheduledJobService(measuredDb, new ExecutionQueueService(measuredDb))
                .ToResponsesAsync(jobsPage.Take(1).ToArray());
            await new ReportService(measuredDb).ToDefinitionResponsesAsync(definitionsPage.Take(1).ToArray());
            var singleRowReads = counter.ExecutionQueueReads;
            counter.Reset();
            var jobResponses = await new ScheduledJobService(
                measuredDb,
                new ExecutionQueueService(measuredDb)).ToResponsesAsync(jobsPage);
            var definitionResponses = await new ReportService(measuredDb)
                .ToDefinitionResponsesAsync(definitionsPage);

            Assert.Equal(100, jobResponses.Count);
            Assert.Equal(100, definitionResponses.Count);
            Assert.All(jobResponses, response =>
            {
                var entity = Assert.Single(jobsPage, job => job.PublicId == response.Id);
                Assert.Equal(scheduledTaskIds[entity.Id], Assert.Single(response.GovernedOperations).TaskId);
                Assert.True(response.DeletionPending);
            });
            Assert.All(definitionResponses, response =>
            {
                var entity = Assert.Single(definitionsPage, definition => definition.PublicId == response.Id);
                Assert.Equal(reportTaskIds[entity.Id], Assert.Single(response.GovernedOperations).TaskId);
                Assert.True(response.DeletionPending);
            });
            Assert.InRange(counter.ExecutionQueueReads, 2, singleRowReads);

            counter.Reset();
            var currentUser = new TestCurrentSysUserService();
            var campaignResponses = await new CertificationCampaignApplicationService(
                measuredDb,
                new CertificationEvaluationEngine(),
                new NullAuditWriter(),
                null!,
                null!,
                currentUser).ListOperationalAsync();

            Assert.Equal(121, campaignResponses.Count);
            Assert.All(campaignResponses, response =>
            {
                var operation = Assert.Single(response.GovernedOperations);
                Assert.Equal(response.DeletionTaskId, operation.TaskId);
                Assert.Contains(operation.TaskId, campaignTaskIds.Values);
                Assert.True(response.DeletionPending);
                Assert.False(response.CanEdit);
                Assert.False(response.CanDelete);
            });
            Assert.InRange(counter.ExecutionQueueReads, 2, 8);

            counter.Reset();
            var workbench = new CertificationWorkbenchApplicationService(
                new EfApplicationDataSession(measuredDb),
                null!,
                new ExecutionQueueService(measuredDb, currentUser),
                new CertificationScopeResolver(measuredDb, null!),
                new EffectiveAccessCalculationService(measuredDb),
                currentUser,
                new NullAuditWriter());
            var workbenchResponse = await workbench.GetCampaignsAsync(CancellationToken.None);
            var workbenchRows = JsonSerializer.SerializeToElement(
                workbenchResponse.Value,
                new JsonSerializerOptions(JsonSerializerDefaults.Web)).EnumerateArray().ToArray();

            Assert.Equal(121, workbenchRows.Length);
            Assert.All(workbenchRows, row =>
            {
                Assert.True(row.GetProperty("deletionPending").GetBoolean());
                Assert.False(row.GetProperty("canEdit").GetBoolean());
                Assert.False(row.GetProperty("canDelete").GetBoolean());
                var operation = Assert.Single(row.GetProperty("governedOperations").EnumerateArray().ToArray());
                Assert.Contains(operation.GetProperty("taskId").GetGuid(), campaignTaskIds.Values);
            });
            Assert.InRange(counter.ExecutionQueueReads, 2, 8);

            counter.Reset();
            var exceptionsPage = await measuredDb.AccessPolicyExceptions.AsNoTracking()
                .OrderBy(exception => exception.Id)
                .Take(100)
                .ToArrayAsync();
            var sodRulesPage = await measuredDb.SoDRules.AsNoTracking()
                .OrderBy(rule => rule.Id)
                .Take(100)
                .ToArrayAsync();
            var publicBoundary = new AccessCatalogPublicBoundaryService(measuredDb);
            var exceptionResponses = await publicBoundary.ToResponsesAsync(exceptionsPage);
            var sodRuleResponses = await publicBoundary.ToResponsesAsync(sodRulesPage);

            Assert.Equal(100, exceptionResponses.Count);
            Assert.Equal(100, sodRuleResponses.Count);
            Assert.All(exceptionResponses, response =>
            {
                var entity = Assert.Single(exceptionsPage, item => item.PublicId == response.Id);
                Assert.Equal(exceptionTaskIds[entity.Id], Assert.Single(response.GovernedOperations).TaskId);
                Assert.True(response.ChangePending);
                Assert.Equal(ExecutionOperationTypes.Grant, response.ChangeOperationType);
            });
            Assert.All(sodRuleResponses, response =>
            {
                var entity = Assert.Single(sodRulesPage, item => item.PublicId == response.Id);
                Assert.Equal(sodRuleTaskIds[entity.Id], Assert.Single(response.GovernedOperations).TaskId);
                Assert.True(response.DeletionPending);
            });
            Assert.InRange(counter.ExecutionQueueReads, 4, 12);

            counter.Reset();
            var userResponses = await new SysUserSecurityAssignmentService(
                new EfApplicationDataSession(measuredDb),
                new NullAuditWriter(),
                null!).SearchSysUsersAsync(new SecurityCatalogSearchRequest(
                    1, 100, "PROJECTION-USER", "name", "asc", null));
            var securityCatalog = new SysSecurityCatalogService(
                new EfApplicationDataSession(measuredDb),
                new NullAuditWriter());
            var groupResponses = await securityCatalog.SearchGroupsAsync(new SecurityCatalogSearchRequest(
                1, 100, "PROJECTION-GROUP", "name", "asc", null));
            var roleResult = await securityCatalog.SearchRolesAsync(new SecurityCatalogSearchRequest(
                1, 100, "PROJECTION-ROLE", "name", "asc", null));
            var roleResponses = Assert.IsType<PagedResult<SysRoleResponse>>(roleResult.Value);

            Assert.Equal(100, userResponses.Items.Count);
            Assert.Equal(100, groupResponses.Items.Count);
            Assert.Equal(100, roleResponses.Items.Count);
            Assert.All(userResponses.Items, response =>
            {
                var operation = Assert.Single(response.GovernedOperations);
                Assert.Contains(operation.TaskId, sysUserTaskIds.Values);
                Assert.Equal(response.DeletionTaskId, operation.TaskId);
                Assert.True(response.DeletionPending);
            });
            Assert.All(groupResponses.Items, response =>
            {
                var operation = Assert.Single(response.GovernedOperations);
                Assert.Contains(operation.TaskId, sysGroupTaskIds.Values);
                Assert.Equal(response.DeletionTaskId, operation.TaskId);
                Assert.True(response.DeletionPending);
            });
            Assert.All(roleResponses.Items, response =>
            {
                var operation = Assert.Single(response.GovernedOperations);
                Assert.Contains(operation.TaskId, sysRoleTaskIds.Values);
                Assert.Equal(response.DeletionTaskId, operation.TaskId);
                Assert.True(response.DeletionPending);
            });
            Assert.InRange(counter.ExecutionQueueReads, 6, 18);
        }
        finally
        {
            if (created)
            {
                using var pool = new SqlConnection(ConnectionString(database));
                SqlConnection.ClearPool(pool);
                await MasterAsync(
                    database,
                    $"ALTER DATABASE [{database}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{database}]");
            }
        }
    }

    private static ExecutionQueueItem QueueItem(
        string entityType,
        long entityId,
        string operationType = ExecutionOperationTypes.Delete) => new()
    {
        EntityType = entityType,
        EntityId = entityId,
        JobType = ExecutionQueueTypes.OperationalCatalogLifecycle,
        OperationType = operationType,
        QueueName = ExecutionQueueNames.IamAccess,
        Status = ExecutionQueueStatuses.Paused,
        PayloadJson = "{}",
        ResultJson = "{}",
        CorrelationId = Guid.NewGuid().ToString("N")
    };

    private static string ConnectionString(string database) => new SqlConnectionStringBuilder
    {
        DataSource = "localhost",
        InitialCatalog = database,
        IntegratedSecurity = true,
        Encrypt = false,
        ConnectTimeout = 10
    }.ConnectionString;

    private static async Task MasterAsync(string database, string sql)
    {
        if (!database.StartsWith(Prefix, StringComparison.Ordinal)
            || !Guid.TryParseExact(database[Prefix.Length..], "N", out _))
        {
            throw new InvalidOperationException("La prueba sólo puede operar sobre su base temporal identificada.");
        }
        await using var connection = new SqlConnection(ConnectionString("master"));
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.CommandTimeout = 120;
        await command.ExecuteNonQueryAsync();
    }

    private sealed class ExecutionQueueCommandCounter : DbCommandInterceptor
    {
        public int ExecutionQueueReads { get; private set; }

        public void Reset() => ExecutionQueueReads = 0;

        public override InterceptionResult<DbDataReader> ReaderExecuting(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result)
        {
            Count(command);
            return base.ReaderExecuting(command, eventData, result);
        }

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            Count(command);
            return base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
        }

        private void Count(DbCommand command)
        {
            if (command.CommandText.Contains("ExecutionQueueItem", StringComparison.OrdinalIgnoreCase))
            {
                ExecutionQueueReads++;
            }
        }
    }

    private sealed class TestCurrentSysUserService : ICurrentSysUserService
    {
        public Guid? SysUserPublicId => null;
        public string Username => "prueba-proyeccion-gobernada";
        public IReadOnlyList<string> Roles => new[] { SysRoleCodes.SuperAdministrator };
        public string IpAddress => "127.0.0.1";
        public string UserAgent => "Prueba automatizada";
        public string CorrelationId => "governed-operational-projection-test";
        public string RequestPath => "/tests/governed-operational-projection";
        public string HttpMethod => "GET";
    }

    private sealed class NullAuditWriter : IAuditWriter
    {
        public Task WriteAsync(
            string action,
            string targetEntityType,
            Guid? targetEntityPublicId,
            object? oldValues = null,
            object? newValues = null,
            string result = "Success",
            string justification = "",
            CancellationToken cancellationToken = default,
            string? module = null,
            string? category = null,
            string? severity = null,
            string? eventType = null,
            string? message = null,
            string? errorCode = null,
            string? source = null,
            Guid? sysUserPublicIdOverride = null,
            string? usernameOverride = null) => Task.CompletedTask;
    }
}
