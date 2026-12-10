using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class AccountDiscoveryServiceSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ApprovedRemediationKeepsApprovalAfterConnectionMaintenanceBeforeExternalExecution()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        await ConfigureCertificationAsync(fixture, seed);
        long taskId;
        string approvedHash;
        await using (var setup = fixture.CreateContext())
        {
            var connector = await setup.Connectors.SingleAsync();
            connector.SupportsRemediation = true;
            var account = new Account { PersonId = seed.Person, Username = "nova\\jperez",
                TechnicalPlatformId = connector.TechnicalConnection.TechnicalPlatformId, Status = "Active" };
            setup.Add(account);
            await setup.SaveChangesAsync();
            var definition = ConnectorAccountIdentification.From(connector, seed.Application);
            var identity = new AccountTechnicalConnection { AccountId = account.Id,
                ConnectorId = connector.Id, TechnicalConnectionId = connector.TechnicalConnectionId,
                ExternalAccountId = "1", ExternalAccountIdType = definition.ExternalAccountIdType,
                ExternalScope = definition.ExternalAccountScope,
                ResolutionStatus = AccountTechnicalConnectionResolutionStatuses.Verified };
            setup.Add(identity);
            await setup.SaveChangesAsync();
            var recipient = new ApplicationConnectorAccountRecipient { PersonId = seed.Person,
                AccountTechnicalConnectionId = identity.Id,
                BusinessApplicationConnectorId = (await setup.BusinessApplicationConnectors.SingleAsync()).Id,
                Status = "Active" };
            var permission = await setup.TechnicalPermissions.SingleAsync();
            var operation = new TechnicalPermissionOperation { TechnicalPermissionId = permission.Id,
                OperationType = TechnicalPermissionOperationTypes.Revoke,
                ExecutionMode = TechnicalPermissionExecutionModes.InheritConnector, Status = "Active" };
            setup.AddRange(recipient, operation);
            await setup.SaveChangesAsync();
            var command = AccessImpactService.BuildRuntimeCommand(permission, [operation],
                TechnicalPermissionOperationTypes.Revoke, connector, []);
            Assert.NotNull(command);
            Assert.Equal(TechnicalPermissionExecutionModes.Automatic, command.ExecutionMode);
            var snapshot = AccessImpactService.BuildEffectiveOperationSnapshot(command, TechnicalPermissionOperationTypes.Revoke);
            approvedHash = snapshot.Hash;
            var approver = await setup.SysUsers.SingleAsync();
            var role = new SysRole { Code = SysRoleCodes.IamAdministrator, Name = "Administrador IAM de prueba", IsActive = true };
            var policy = new AccessGovernancePolicy { Code = "MAINTENANCE", Name = "Aprobar después del mantenimiento",
                Status = "Active", TechnicalPermissionId = permission.Id, RequiredApprovalCount = 1,
                ApprovalLevels = [new() { UserId = approver.PublicId }] };
            setup.AddRange(role, policy); await setup.SaveChangesAsync();
            setup.Add(new SysUserRole { SysUserId = approver.Id, SysRoleId = role.Id }); await setup.SaveChangesAsync();
            var task = new AccessRemediationTask { TaskNumber = "MANTENIMIENTO-APROBADO",
                RemediationType = "RevokeTechnicalPermission", RecommendedAction = "Revoke",
                PersonId = seed.Person, AccountId = account.Id, BusinessApplicationId = seed.Application,
                TechnicalPlatformId = account.TechnicalPlatformId, ConnectorId = connector.Id,
                AccountTechnicalConnectionId = identity.Id, ApplicationConnectorAccountRecipientId = recipient.Id,
                TechnicalPermissionId = permission.Id, Status = AccessRemediationStatuses.PendingExecution,
                RequiredApprovalCount = 1, ApprovalCount = 1, RequiresJustification = true, IsDryRunOnly = false,
                Justification = "Revocación de acceso aprobada antes del mantenimiento de prueba.",
                GovernancePolicyIds = policy.PublicId.ToString(),
                EffectiveOperationHash = approvedHash, EffectiveOperationSnapshotJson = snapshot.Json };
            setup.Add(task);
            await setup.SaveChangesAsync();
            taskId = task.Id;
            setup.AddRange(new ApprovalWorkflow
            {
                SourceType = "Access", SourceId = task.PublicId, OperationType = TechnicalPermissionOperationTypes.Revoke,
                ResourceType = nameof(AccessRemediationTask), ResourceInternalId = task.Id, ResourceId = task.PublicId,
                Status = "Approved", Levels = [new() { UserId = approver.PublicId }]
            }, new AccessRemediationApproval { AccessRemediationTaskId = task.Id, ApproverSysUserId = approver.Id,
                Comment = "Aprobación ficticia anterior al mantenimiento" });
            await setup.SaveChangesAsync();
        }

        await using (var edit = fixture.CreateContext())
        {
            var connection = await edit.TechnicalConnections.SingleAsync();
            await ApplyGovernedSqlDestinationAsync(edit, connection.PublicId, "tcp:127.0.0.1,1", "DestinoFicticio");
        }
        await using (var execution = fixture.CreateContext())
        {
            var executor = new AccessImpactService(execution, PartialUpdateSqlFixture.Audit(execution),
                new EffectiveAccessCalculationService(execution), new TestProtector());
            var result = await executor.ExecuteAccessRemediationTaskByInternalIdAsync(taskId,
                new AutomatedRemediationRequest(IsDryRun: false, Operation: TechnicalPermissionOperationTypes.Revoke));
            Assert.NotNull(result);
            Assert.NotEqual(AccessRemediationStatuses.PendingApproval, result.Status);
        }

        await using var verify = fixture.CreateContext();
        var saved = await verify.AccessRemediationTasks.SingleAsync(x => x.Id == taskId);
        Assert.NotEqual(AccessRemediationStatuses.PendingApproval, saved.Status);
        Assert.Equal(1, saved.ApprovalCount);
        Assert.NotEqual(approvedHash, saved.EffectiveOperationHash);
        Assert.Equal("{}", saved.WorkerDispatchMetadataJson);
        var approval = await verify.AccessRemediationApprovals.IgnoreQueryFilters().SingleAsync();
        Assert.False(approval.IsDeleted);
        Assert.Null(approval.DeletedAt);
        Assert.Single(await verify.AuditLogs.Where(x => x.Action == "RemediationTechnicalConfigurationRefreshed").ToArrayAsync());
        Assert.All(await verify.Set<PlatformAccessChangeEvidence>().ToArrayAsync(), evidence => Assert.NotEqual("Verified", evidence.Status));
        Assert.Equal(2, await verify.Database.SqlQueryRaw<int>("SELECT COUNT(*) AS Value FROM dbo.DiscoveryAccess").SingleAsync());
        var run = await verify.AutomatedRemediationRuns.SingleAsync();
        Assert.Equal(saved.Status, run.Status);
        using var outcome = JsonDocument.Parse(run.ResultJson);
        Assert.False(outcome.RootElement.GetProperty("externalMutationStarted").GetBoolean());
    }
}
