using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using SATAxis.Application.Access;
using SATAxis.Application.Auth;
using SATAxis.Infrastructure.Data;
using SATAxis.Worker.QueueProcessing;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Application.Positions;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Batch;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class PositionModelApplicationSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task UnitWorkerDerivesThePermissionVoteAndRechecksTheOtherPositionBeforeRevoking()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var seed = await SeedAsync(db);
        var actors = await ActorsAsync(db);
        var person = seed.People[0];
        var permission = seed.Permissions[0];
        var actor = new Actor(actors.Requester);
        var voters = new Actor(actors.Approver);
        var operatorRole = new SysRole { Code = "OPERAR_DERIVADOS", Name = "Operar trabajos derivados", IsActive = true };
        var approverRole = new SysRole { Code = "VOTAR_DERIVADOS", Name = "Aprobar trabajos derivados", IsActive = true };
        db.AddRange(operatorRole, approverRole);
        await db.SaveChangesAsync();
        db.AddRange(new SysUserRole { SysUserId = actors.Requester.Id, SysRoleId = operatorRole.Id },
            new SysUserRole { SysUserId = actors.Approver.Id, SysRoleId = approverRole.Id },
            new SysRoleResourcePermission { SysRoleId = operatorRole.Id, PermissionKey = AccessOperationPermissions.Execute });
        db.Add(new PersonOrganizationalAssignment { PersonId = person.Id, OrganizationUnitPositionId = seed.Pairs[0].Id,
            ValidFrom = DateTimeOffset.UtcNow.AddDays(-1) });
        db.Add(new SystemParameter { Key = "WorkerDispatch.TechnicalAccessChange", Value = "AutomaticAfterApproval" });
        db.Add(new SystemParameter { Key = "WorkerDispatch.AccessModelChange", Value = "AutomaticAfterApproval" });
        db.Add(Policy(nameof(Position), ExecutionOperationTypes.RemoveLaborRole, actors.Approver));
        db.Add(new AccessGovernancePolicy
        {
            Code = "PT1", Name = "Revocación PT1", TechnicalPermissionId = permission.Id, RequiredApprovalCount = 1,
            Status = "Active", AppliesToGrant = false,
            ApprovalLevels = [new() { Approvers = [new() { UserId = actors.Approver.PublicId }], DecisionMode = ApprovalDecisionModes.Any }]
        });
        await db.SaveChangesAsync();
        var account = await PreparePositionAccountAsync(db, person, permission);
        var units = new OrganizationTreeAdministrationService(db, null!, new AccessChangeTaskApplicationService(db, actor), PartialUpdateSqlFixture.Audit(db));
        var unit = await db.OrganizationUnits.SingleAsync(x => x.Id == seed.Pairs[0].OrganizationUnitId);
        await units.UpdateAsync("unit", unit.PublicId, await FormalUnitRequestAsync(db, seed, status: "Inactive"));
        var root = await db.ExecutionQueueItems.SingleAsync();
        await using var provider = new ServiceCollection().AddScoped(_ => fixture.CreateContext())
            .AddScoped<IExecutionQueueService>(sp => new ExecutionQueueService(sp.GetRequiredService<SataxisDbContext>()))
            .BuildServiceProvider();
        async Task RunJob(string expected)
        {
            const string worker = "worker-p195";
            await using var session = fixture.CreateContext();
            var queue = new ExecutionQueueService(session);
            var claimed = await queue.ClaimNextAsync(worker, TimeSpan.FromMinutes(5));
            if (claimed is null)
            {
                var pending = await session.ExecutionQueueItems.AsNoTracking().Select(x => new { x.JobType, x.Status, x.Attempts }).ToListAsync();
                Assert.Fail($"Falta el reclamo de {expected}. {string.Join(", ", pending)}");
            }
            Assert.Equal(expected, claimed.JobType);
            var audit = PartialUpdateSqlFixture.Audit(session);
            var policies = new AccessGovernancePolicyService(session);
            var effective = new EffectiveAccessCalculationService(session);
            var recipients = new ApplicationConnectorAccountRecipientAccessService(session, effective, policies, audit, queue);
            var impact = new AccessImpactService(session, audit, effective, null!, recipients, governancePolicies: policies);
            var tree = new OrganizationTreeAdministrationService(session, null!, new AccessChangeTaskApplicationService(session, actor), audit);
            var handler = new AccessImpactQueueJobHandler(impact, new AccessImpactPopulationQuery(session), null!, null!, null!, null!, null!,
                executionQueue: queue, sodActivationGuard: new SoDActivationGuard(session), organizationUnits: tree);
            var dispatcher = new ExecutionQueueJobDispatcher([handler], new ExecutionFailureClassifier(), NullLogger<ExecutionQueueJobDispatcher>.Instance);
            await using var runtime = new ExecutionQueueJobRuntime(provider.GetRequiredService<IServiceScopeFactory>(),
                NullLogger<ExecutionQueueJobRuntime>.Instance, claimed.Id, worker, TimeSpan.FromMinutes(5), 1, 1, default);
            await runtime.StartAsync(default);
            var result = await dispatcher.ProcessAsync(claimed, runtime, runtime.Token);
            await using var finish = fixture.CreateContext();
            await new ExecutionQueueService(finish).CompleteOwnedByInternalIdAsync(claimed.Id, worker, result);
            Assert.True(result.Success, $"{expected}: {result.ErrorCode} {result.ErrorMessage}");
        }
        await RunJob(ExecutionQueueTypes.AccessModelReconciliation);
        db.ChangeTracker.Clear();
        var child = await db.ExecutionQueueItems.AsNoTracking().SingleAsync(x => x.ParentExecutionQueueItemId == root.Id);
        Assert.Equal(person.Id, child.EntityId);
        await RunJob(ExecutionQueueTypes.AccessModelPersonReconciliation);
        var revoke = await db.AccessRemediationTasks.AsNoTracking().SingleAsync(x => x.TechnicalPermissionId == permission.Id);
        // La baja se pidió sin Motivo. La aprobación de PT1 requiere completar esa captura.
        if (revoke.Status == AccessRemediationStatuses.Created)
        {
            await using var reason = fixture.CreateContext();
            var input = new SupplyOperationReasonRequest { RowVersion = revoke.RowVersion, OperationReason = "La Unidad dejó de otorgar PT1" };
            var approvalOnly = new AccessRemediationTaskService(reason, PartialUpdateSqlFixture.Audit(reason), null!, voters,
                new ExecutionQueueService(reason));
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => approvalOnly.SupplyOperationReasonAsync(revoke.PublicId, input));
            var service = new AccessRemediationTaskService(reason, PartialUpdateSqlFixture.Audit(reason), null!, actor,
                new ExecutionQueueService(reason));
            await service.SupplyOperationReasonAsync(revoke.PublicId, input);
            revoke = await db.AccessRemediationTasks.AsNoTracking().SingleAsync(x => x.Id == revoke.Id);
        }
        Assert.True(revoke.Status == AccessRemediationStatuses.PendingApproval,
            $"{revoke.RemediationType}: {revoke.Status}, automático={revoke.IsAutomatic}, votos={revoke.RequiredApprovalCount}, {revoke.ErrorMessage}");
        Assert.Equal("GovernedPermissionRevoke", revoke.RemediationType);
        Assert.Equal(account.Id, revoke.AccountId);
        Assert.Equal(child.Id, (await db.Set<AccessRemediationTaskOrigin>().SingleAsync(x => x.AccessRemediationTaskId == revoke.Id)).ExecutionQueueItemId);
        Assert.False(await db.ExecutionQueueItems.AnyAsync(x => x.JobType == ExecutionQueueTypes.AccessRemediationExecution));
        async Task RemoveRoleAsync()
        {
            var models = Models(db, actor);
            var before = (await models.GetAsync(seed.Position.PublicId))!;
            await models.SaveAsync(seed.Position.PublicId, PutPositionLaborRoleModelRequest.From(before).ToSaveRequest() with
            { LaborRoleIds = [], Reason = "Retirar RL1 de P1" });
        }
        await RemoveRoleAsync();
        var position = await db.ExecutionQueueItems.SingleAsync(x => x.EntityType == nameof(Position));
        var workflow = await db.ApprovalWorkflows.SingleAsync(x => x.SourceId == revoke.PublicId && x.IsCurrent);
        await using (var approve = fixture.CreateContext())
        {
            await new AccessRemediationTaskService(approve, PartialUpdateSqlFixture.Audit(approve), null!, voters, new ExecutionQueueService(approve))
                .ApproveAsync(revoke.PublicId, "Revocar PT1", default, workflow.PublicId, 1, Assert.Single(workflow.Resolution!.Obligations).Id,
                    workflow.ReportCycleId, Convert.ToBase64String(workflow.RowVersion));
        }

        // La segunda Unidad sigue activa. P1 conserva RL1 hasta que se vote su propia propuesta.
        db.Add(new PersonOrganizationalAssignment { PersonId = person.Id, OrganizationUnitPositionId = seed.Pairs[1].Id,
            ValidFrom = DateTimeOffset.UtcNow.AddMinutes(-1) });
        await db.SaveChangesAsync();
        await RunJob(ExecutionQueueTypes.AccessRemediationExecution);
        await using var check = fixture.CreateContext();
        Assert.Equal(AccessRemediationStatuses.Cancelled, (await check.AccessRemediationTasks.SingleAsync(x => x.Id == revoke.Id)).Status);
        Assert.Single(await check.AccessRemediationApprovals.Where(x => x.AccessRemediationTaskId == revoke.Id).ToArrayAsync());
        var other = await check.ApprovalWorkflows.SingleAsync(x => x.SourceId == position.PublicId && x.IsCurrent);
        Assert.False(await check.ApprovalWorkflowDecisions.AnyAsync(x => x.ApprovalWorkflowId == other.Id));
        Assert.Equal(seed.Roles[0].Id, (await check.PositionLaborRoles.SingleAsync()).LaborRoleId);
        Assert.False(await check.Set<PlatformAccessChangeEvidence>().AnyAsync(x => x.Operation == "Revoke"));
        Assert.Equal(1, await check.Database.SqlQueryRaw<int>("SELECT IS_ROLEMEMBER(N'pt1', N'cuenta_p1') AS [Value]").SingleAsync());
    }

    private static async Task<Account> PreparePositionAccountAsync(SataxisDbContext db, Person person, TechnicalPermission permission)
    {
        await db.Database.ExecuteSqlRawAsync("CREATE USER [cuenta_p1] WITHOUT LOGIN; CREATE ROLE [pt1]; ALTER ROLE [pt1] ADD MEMBER [cuenta_p1];");
        await using var sql = new SqlConnection(db.Database.GetConnectionString());
        await sql.OpenAsync();
        await using var command = new SqlCommand($"SELECT {SqlNativeAccessReader.PrincipalIdentitySql} FROM sys.database_principals WHERE name=N'cuenta_p1'", sql);
        var identity = (string)(await command.ExecuteScalarAsync())!;
        var connector = await db.Connectors.Include(x => x.TechnicalConnection).SingleAsync();
        connector.ReadOnlyMode = false;
        connector.SupportsRemediation = true;
        connector.TechnicalConnection.Type = TechnicalConnectionTypes.SqlServer;
        connector.TechnicalConnection.ConfigurationJson = JsonSerializer.Serialize(new { connectionString = db.Database.GetConnectionString(), accountSource = "Native" });
        var mechanism = new ConnectorAccessMechanismConfiguration { Id = Guid.NewGuid(), Name = "Rol SQL", Kind = "SqlDatabaseRole" };
        connector.OperationalConfigurationJson = JsonSerializer.Serialize(new { mechanisms = new[] { mechanism }, accountSource = "Native" }, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        foreach (var target in await db.TechnicalPermissions.ToListAsync())
        {
            target.Action = "SqlDatabaseRole";
            target.AccessMechanismId = mechanism.Id;
        }
        var resource = await db.TechnicalAccessResources.SingleAsync();
        resource.ResourceType = TechnicalAccessResourceTypes.Function;
        resource.ExternalReference = "pt1";
        resource.ExternalReferenceType = "SqlDatabaseRole";
        var account = new Account { PersonId = person.Id, TechnicalPlatformId = (await db.TechnicalPlatforms.SingleAsync()).Id, Username = "cuenta_p1" };
        db.Add(account);
        db.Add(new TechnicalPermissionOperation { TechnicalPermissionId = permission.Id, OperationType = "Revoke", ExecutionMode = "Automatic" });
        await db.SaveChangesAsync();
        var link = await db.BusinessApplicationConnectors.SingleAsync();
        var relation = new AccountTechnicalConnection
        {
            AccountId = account.Id, ConnectorId = connector.Id, TechnicalConnectionId = connector.TechnicalConnectionId,
            ExternalAccountId = identity, ExternalAccountIdType = "SqlDatabasePrincipal", ObservedAccountName = account.Username,
            ExternalScope = ConnectorAccountIdentification.From(connector, permission.BusinessApplicationId).ExternalAccountScope,
            ResolutionStatus = AccountTechnicalConnectionResolutionStatuses.Verified
        };
        db.Add(relation);
        await db.SaveChangesAsync();
        var recipient = new ApplicationConnectorAccountRecipient
        {
            PersonId = person.Id, BusinessApplicationConnectorId = link.Id, AccountTechnicalConnectionId = relation.Id
        };
        db.Add(recipient);
        await db.SaveChangesAsync();
        var actual = await new EffectiveAccessCalculationService(db).CalculateAsync(person.Id, DateTimeOffset.UtcNow);
        var origin = Assert.Single(actual!.Permissions.Where(x => x.AccessId == permission.Id));
        Assert.Single(origin.ExpectedOrigins);
        await new TechnicalAccessAssignmentStateService(db).RecordVerifiedPermissionStateAsync(account.Id, recipient.Id, permission.Id,
            true, TechnicalAccessAssignmentSourceMapper.FromEffectiveOrigins(origin.ExpectedOrigins), "Posición activa");
        await db.SaveChangesAsync();
        return account;
    }
}
