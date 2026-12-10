using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed partial class TestDataScenarioIntegrationTests
{
    [LiveSqlServerFact]
    [Trait("Category", "LiveConnector")]
    public Task ReusedRemediationsKeepFrozenGovernanceAndNewRequestsUseCurrentPolicySql()
        => WithAccessImpactSqlFixtureAsync(async fixture =>
        {
            await fixture.TestData.LoadAsync("Políticas congeladas en remediación");
            var db = fixture.Db;
            var secondApprover = new SysUser
            {
                Username = "frozen-remediation-second", DisplayName = "Segundo aprobador de remediación", IsActive = true
            };
            db.Add(secondApprover);
            await db.SaveChangesAsync();
            var approverRoleId = await db.SysRoles.Where(x => x.Code == SysRoleCodes.SuperAdministrator)
                .Select(x => x.Id).SingleAsync();
            db.Add(new SysUserRole { SysUserId = secondApprover.Id, SysRoleId = approverRoleId });
            await db.SaveChangesAsync();
            foreach (var seededPolicy in await db.AccessGovernancePolicies.ToArrayAsync())
                seededPolicy.Status = "Inactive";
            var policy = new AccessGovernancePolicy
            {
                Code = "FROZEN-PHYSICAL", Name = "Política original", Status = "Active", RequiredApprovalCount = 2,
                ApprovalLevels = await ScenarioGroupLevelsAsync(db, 2),
                AppliesToGrant = true, AppliesToRevoke = true
            };
            var selfApproval = Parameter(GovernanceParameterKeys.AllowRequesterSelfApproval, "true");
            db.AddRange(policy, selfApproval, Parameter(WorkerDispatchParameterKeys.TechnicalAccessChange, WorkerDispatchModes.Manual));
            await db.SaveChangesAsync();
            var permission = await db.TechnicalPermissions.AsNoTracking().FirstAsync(x => !x.IsDeleted && x.Status == "Active");
            var definition = await db.BusinessApplicationConnectors.AsNoTracking()
                .Where(x => x.BusinessApplicationId == permission.BusinessApplicationId && x.ConnectorId == permission.ConnectorId)
                .Select(x => new { x.Id, x.ConnectorId, x.Connector.TechnicalConnectionId, x.Connector.TechnicalConnection.TechnicalPlatformId }).SingleAsync();
            var resource = new TechnicalAccessResource
            {
                Code = "FROZEN-ROLE", TechnicalConnectionId = definition.TechnicalConnectionId,
                BusinessApplicationId = permission.BusinessApplicationId, ResourceType = TechnicalAccessResourceTypes.PlatformRole,
                ExternalReference = "FROZEN-ROLE"
            };
            db.TechnicalAccessResources.Add(resource);
            await db.SaveChangesAsync();
            var role = new TechnicalRole
            {
                Code = "FROZEN-ROLE", Name = "Rol físico aislado", BusinessApplicationId = permission.BusinessApplicationId,
                ConnectorId = permission.ConnectorId, TechnicalAccessResourceId = resource.Id, Status = "Active",
                MaterializationMode = TechnicalRoleMaterializationModes.PlatformEntitlement,
                DefaultTargetScope = TechnicalRoleOperationTargetScopes.RoleOnly
            };
            db.TechnicalRoles.Add(role);
            await db.SaveChangesAsync();
            foreach (var operation in new[] { "Query", "Grant", "Revoke", "Verify" })
                db.TechnicalRoleOperations.Add(new TechnicalRoleOperation
                {
                    TechnicalRoleId = role.Id, OperationType = operation,
                    ConfigurationSource = TechnicalRoleOperationConfigurationSources.Override,
                    ExecutionMode = TechnicalPermissionExecutionModes.Automatic
                });
            await db.SaveChangesAsync();
            var admin = await db.SysUsers.AsNoTracking().SingleAsync(x => x.Username == "admin");
            var calculation = new EffectiveAccessCalculationService(db);
            var recipients = new ApplicationConnectorAccountRecipientAccessService(db, calculation,
                new AccessGovernancePolicyService(db), new NullAuditWriter(), new ExecutionQueueService(db));
            async Task<(long PersonId, long AccountId)> PrepareRemediationsAsync(string suffix)
            {
                var person = new Person { EmployeeNumber = "FROZEN-" + suffix, FirstName = "Persona", LastName = suffix };
                db.Persons.Add(person);
                await db.SaveChangesAsync();
                var account = new Account { PersonId = person.Id, TechnicalPlatformId = definition.TechnicalPlatformId, Username = "FROZEN-" + suffix };
                db.Accounts.Add(account);
                await db.SaveChangesAsync();
                var connection = new AccountTechnicalConnection
                { ConnectorId = definition.ConnectorId,
                    AccountId = account.Id, TechnicalConnectionId = definition.TechnicalConnectionId,
                    ExternalAccountId = account.Username, ExternalAccountIdType = "Username"
                };
                db.AccountTechnicalConnections.Add(connection);
                await db.SaveChangesAsync();
                var recipient = new ApplicationConnectorAccountRecipient
                {
                    PersonId = person.Id, AccountTechnicalConnectionId = connection.Id, BusinessApplicationConnectorId = definition.Id, Status = "Active"
                };
                var deviations = new[]
                {
                    new AccessDeviation { DeviationNumber = "FROZEN-P-" + suffix, PersonId = person.Id, AccountId = account.Id, TechnicalPermissionId = permission.Id },
                    new AccessDeviation { DeviationNumber = "FROZEN-R-" + suffix, PersonId = person.Id, AccountId = account.Id, TechnicalRoleId = role.Id }
                };
                db.Add(recipient);
                db.AddRange(deviations);
                await db.SaveChangesAsync();
                var exceptions = deviations.Select(x => new AccessPolicyException
                {
                    AccessDeviationId = x.Id, ApprovedBySysUserId = admin.Id, ExpiresAt = DateTimeOffset.UtcNow.AddDays(1),
                    Status = "Active", Justification = "Origen temporal del escenario aislado"
                }).ToArray();
                db.AddRange(exceptions);
                await db.SaveChangesAsync();
                var state = new TechnicalAccessAssignmentStateService(db);
                await state.RecordVerifiedPermissionStateAsync(account.Id, recipient.Id, permission.Id, true, [], "Precondición simulada en SQL temporal");
                await state.RecordVerifiedRoleStateAsync(account.Id, recipient.Id, role.Id, true, [], "Precondición simulada en SQL temporal");
                await db.SaveChangesAsync();
                await recipients.ReconcilePolicyAccountsByInternalIdAsync(person.Id, "Registrar fuentes del caso SQL");
                foreach (var exception in exceptions)
                    exception.Status = "Revoked";
                await db.SaveChangesAsync();
                await recipients.ReconcilePolicyAccountsByInternalIdAsync(person.Id, "Reevaluar fuentes retiradas del caso SQL");
                return (person.Id, account.Id);
            }
            var original = await PrepareRemediationsAsync("ORIGINAL");
            var oldTasks = await db.AccessRemediationTasks.Where(x => x.AccountId == original.AccountId
                && (x.TechnicalPermissionId != null || x.TechnicalRoleId != null)).ToArrayAsync();
            Assert.Equal(2, oldTasks.Length);
            var decisions = new AccessRemediationTaskService(db, new NullAuditWriter(), new RejectingAccessImpactService(),
                new TestCurrentSysUserService { SysUserPublicId = admin.PublicId, SysUserId = admin.Id });
            foreach (var task in oldTasks)
            {
                Assert.Equal(2, task.RequiredApprovalCount);
                Assert.True(task.AllowRequesterSelfApproval);
                await decisions.ApproveByInternalIdAsync(task.Id, "Primera aprobación del caso");
            }
            policy.RequiredApprovalCount = 1;
            policy.ApprovalLevels = await ScenarioGroupLevelsAsync(db, 1);
            policy.RequiresEvidence = true;
            policy.Name = "Política posterior";
            selfApproval.Value = "false";
            await Assert.ThrowsAsync<GovernancePolicyChangeBlockedException>(() => db.SaveChangesAsync());
            db.ChangeTracker.Clear();
            policy = await db.AccessGovernancePolicies.SingleAsync(x => x.Code == "FROZEN-PHYSICAL");
            selfApproval = await db.SystemParameters.SingleAsync(x => x.Key == GovernanceParameterKeys.AllowRequesterSelfApproval);
            Assert.Equal(2, policy.RequiredApprovalCount);
            Assert.Equal("Política original", policy.Name);
            Assert.False(policy.RequiresEvidence);
            Assert.Equal("true", selfApproval.Value);
            var finalDecisions = new AccessRemediationTaskService(db, new NullAuditWriter(), new RejectingAccessImpactService(),
                new TestCurrentSysUserService { SysUserPublicId = secondApprover.PublicId, SysUserId = secondApprover.Id });
            foreach (var task in oldTasks)
                await finalDecisions.ApproveByInternalIdAsync(task.Id, "Segunda aprobación independiente del caso");
            policy = await db.AccessGovernancePolicies.SingleAsync(x => x.Code == "FROZEN-PHYSICAL");
            selfApproval = await db.SystemParameters.SingleAsync(x => x.Key == GovernanceParameterKeys.AllowRequesterSelfApproval);
            policy.RequiredApprovalCount = 1;
            policy.ApprovalLevels = await ScenarioGroupLevelsAsync(db, 1);
            policy.RequiresEvidence = true;
            policy.Name = "Política posterior";
            selfApproval.Value = "false";
            await db.SaveChangesAsync();
            await recipients.ReconcilePolicyAccountsByInternalIdAsync(original.PersonId, "Reutilizar solicitudes después de editar la política");
            db.ChangeTracker.Clear();
            foreach (var old in oldTasks)
            {
                var saved = await db.AccessRemediationTasks.AsNoTracking().SingleAsync(x => x.Id == old.Id);
                Assert.Equal(2, saved.RequiredApprovalCount);
                Assert.Equal(2, saved.ApprovalCount);
                Assert.True(saved.RequiresJustification);
                Assert.False(saved.RequiresEvidence);
                Assert.True(saved.AllowRequesterSelfApproval);
                Assert.Equal("Política original", saved.EffectiveGovernancePolicyName);
                Assert.Equal(AccessRemediationStatuses.Approved, saved.Status);
                Assert.Equal(2, await db.AccessRemediationApprovals.CountAsync(x => x.AccessRemediationTaskId == saved.Id));
            }
            var newer = await PrepareRemediationsAsync("NUEVA");
            db.ChangeTracker.Clear();
            var newTasks = await db.AccessRemediationTasks.AsNoTracking().Where(x => x.AccountId == newer.AccountId
                && (x.TechnicalPermissionId != null || x.TechnicalRoleId != null)).ToArrayAsync();
            Assert.Equal(2, newTasks.Length);
            Assert.All(newTasks, task =>
            {
                Assert.Equal(1, task.RequiredApprovalCount);
                Assert.False(task.AllowRequesterSelfApproval);
                Assert.True(task.RequiresJustification);
                Assert.True(task.RequiresEvidence);
                Assert.Equal("Política posterior", task.EffectiveGovernancePolicyName);
            });
        });

    [LiveSqlServerFact]
    [Trait("Category", "LiveConnector")]
    public Task ModelRequestsKeepApprovalRulesAcrossPolicyChangesSql()
        => WithAccessImpactSqlFixtureAsync(async fixture =>
        {
            await fixture.TestData.LoadAsync("Políticas congeladas en solicitudes de modelo");
            var db = fixture.Db;
            foreach (var seededPolicy in await db.ActionGovernancePolicies.ToArrayAsync())
                seededPolicy.Status = "Inactive";
            var policy = new ActionGovernancePolicy
            {
                Code = "FROZEN-MODEL", Name = "Política de solicitud",
                OperationReasonMode = "Optional",
                EntityType = ModelActionExecutionPolicies.TechnicalRoleEntityType,
                OperationType = ExecutionOperationTypes.UpdateAttributes,
                ExecutionMode = ActionExecutionModes.Governed,
                Status = GovernancePolicyStatuses.Active,
                RequiredApprovalCount = 2,
                ApprovalLevels = await ScenarioGroupLevelsAsync(db, 2)
            };
            var selfApproval = Parameter(GovernanceParameterKeys.AllowRequesterSelfApproval, "true");
            db.AddRange(policy, selfApproval, Parameter(WorkerDispatchParameterKeys.AccessModelChange,
                WorkerDispatchModes.AutomaticAfterApproval));
            var admin = await db.SysUsers.SingleAsync(x => x.Username == "admin");
            var second = new SysUser { Username = "frozen-second", DisplayName = "Segundo aprobador", IsActive = true };
            db.SysUsers.Add(second);
            await db.SaveChangesAsync();
            var adminRoleId = await db.SysRoles.Where(x => x.Code == SysRoleCodes.SuperAdministrator).Select(x => x.Id).SingleAsync();
            db.SysUserRoles.Add(new SysUserRole { SysUserId = second.Id, SysRoleId = adminRoleId });
            await db.SaveChangesAsync();
            policy.ApprovalLevels = await ScenarioGroupLevelsAsync(db, 2); await db.SaveChangesAsync();
            var roles = await db.TechnicalRoles.AsNoTracking().Where(x => !x.IsDeleted && x.Status == "Active")
                .OrderBy(x => x.Id).Take(4).ToArrayAsync();
            Assert.Equal(4, roles.Length);
            AccessChangeTaskApplicationService Service(SysUser actor) => new(db,
                new TestCurrentSysUserService { SysUserPublicId = actor.PublicId, SysUserId = actor.Id },
                governancePolicies: new AccessGovernancePolicyService(db), executionQueue: new ExecutionQueueService(db));
            var requester = Service(admin);
            var modelService = new TechnicalAccessModelService(db, new TechnicalAccessCatalogService(db),
                new NullAuditWriter(), requester, new SATAxis.Infrastructure.Batch.AccessImpactPopulationQuery(db));
            async Task<ExecutionQueueItem> PrepareAsync(TechnicalRole role)
            {
                var current = (await modelService.GetTechnicalRoleAsync(role.PublicId))!;
                var response = await modelService.SaveTechnicalRoleAsync(role.PublicId,
                    RoleDefinition(current) with { Name = current.Name + " · propuesta de gobierno congelado" });
                Assert.NotNull(response.ModelChangeTaskId);
                var task = await db.ExecutionQueueItems.SingleAsync(x => x.PublicId == response.ModelChangeTaskId);
                // El fixture usa un contexto sin sesión HTTP; se fija el solicitante del caso.
                task.CreatedBySysUserId = admin.Id;
                await db.SaveChangesAsync();
                return task;
            }
            var old = await PrepareAsync(roles[0]);
            var oldPayload = old.PayloadJson;
            using (var frozen = JsonDocument.Parse(oldPayload))
            {
                Assert.Equal(2, frozen.RootElement.GetProperty("requiredApprovalCount").GetInt32());
                Assert.True(frozen.RootElement.GetProperty("allowRequesterSelfApproval").GetBoolean());
                Assert.False(frozen.RootElement.GetProperty("requiresJustification").GetBoolean());
            }
            await Service(second).ApproveAsync(old.PublicId, new AccessChangeApprovalDecisionRequest("Primera decisión"));
            Assert.Equal(ExecutionQueueStatuses.Paused, await db.ExecutionQueueItems.Where(x => x.Id == old.Id).Select(x => x.Status).SingleAsync());
            policy.RequiredApprovalCount = 1;
            policy.ApprovalLevels = await ScenarioGroupLevelsAsync(db, 1);
            selfApproval.Value = "false";
            await Assert.ThrowsAsync<GovernancePolicyChangeBlockedException>(() => db.SaveChangesAsync());
            db.ChangeTracker.Clear();
            policy = await db.ActionGovernancePolicies.SingleAsync(x => x.Code == "FROZEN-MODEL");
            selfApproval = await db.SystemParameters.SingleAsync(x => x.Key == GovernanceParameterKeys.AllowRequesterSelfApproval);
            Assert.Equal(2, policy.RequiredApprovalCount);
            Assert.Equal("true", selfApproval.Value);
            // Cambiar sólo el valor general no reemplaza la autorización ya capturada.
            selfApproval.Value = "false";
            await db.SaveChangesAsync();
            // La solicitud anterior todavía admite autoaprobación porque congeló esa política.
            await requester.ApproveAsync(old.PublicId, new AccessChangeApprovalDecisionRequest("Segunda decisión"));
            db.ChangeTracker.Clear();
            var oldSaved = await db.ExecutionQueueItems.AsNoTracking().SingleAsync(x => x.Id == old.Id);
            Assert.Equal(oldPayload, oldSaved.PayloadJson);
            Assert.Equal(ExecutionQueueStatuses.Queued, oldSaved.Status);
            policy = await db.ActionGovernancePolicies.SingleAsync(x => x.Code == "FROZEN-MODEL");
            policy.RequiredApprovalCount = 1;
            policy.ApprovalLevels = await ScenarioGroupLevelsAsync(db, 1);
            await db.SaveChangesAsync();
            var newer = await PrepareAsync(roles[1]);
            using (var frozen = JsonDocument.Parse(newer.PayloadJson))
            {
                Assert.Equal(1, frozen.RootElement.GetProperty("requiredApprovalCount").GetInt32());
                Assert.False(frozen.RootElement.GetProperty("allowRequesterSelfApproval").GetBoolean());
                Assert.False(frozen.RootElement.GetProperty("requiresJustification").GetBoolean());
            }
            var ownDecision = await requester.ApproveAsync(newer.PublicId, new AccessChangeApprovalDecisionRequest("No permitida"));
            Assert.Equal(UseCaseHttpStatus.Forbidden, ownDecision.Status);
            await Service(second).ApproveAsync(newer.PublicId, new AccessChangeApprovalDecisionRequest("Aprobación independiente"));
            Assert.Equal(ExecutionQueueStatuses.Queued, await db.ExecutionQueueItems.Where(x => x.Id == newer.Id).Select(x => x.Status).SingleAsync());
            policy = await db.ActionGovernancePolicies.SingleAsync(x => x.Id == policy.Id);
            policy.RequiredApprovalCount = 0;
            policy.ApprovalLevels = [];
            await db.SaveChangesAsync();
            db.ChangeTracker.Clear();
            Assert.Equal(ExecutionQueueStatuses.Queued, await db.ExecutionQueueItems.Where(x => x.Id == newer.Id).Select(x => x.Status).SingleAsync());
            var newest = await PrepareAsync(roles[2]);
            // La nueva solicitud conserva la política vigente al momento de registrarse.
            using var latestPayload = JsonDocument.Parse(newest.PayloadJson);
            Assert.False(latestPayload.RootElement.GetProperty("requiresJustification").GetBoolean());
            policy = await db.ActionGovernancePolicies.SingleAsync(x => x.Id == policy.Id);
            policy.RequiredApprovalCount = 3;
            policy.ApprovalLevels = await ScenarioGroupLevelsAsync(db, 3);
            await db.SaveChangesAsync();
            await Assert.ThrowsAsync<InvalidOperationException>(() => PrepareAsync(roles[3]));
            db.ChangeTracker.Clear();
            Assert.False(await db.ExecutionQueueItems.AnyAsync(x => x.EntityType == nameof(TechnicalRole) && x.EntityId == roles[3].Id));
            Assert.Equal(oldPayload, await db.ExecutionQueueItems.Where(x => x.Id == old.Id).Select(x => x.PayloadJson).SingleAsync());
        });
}
