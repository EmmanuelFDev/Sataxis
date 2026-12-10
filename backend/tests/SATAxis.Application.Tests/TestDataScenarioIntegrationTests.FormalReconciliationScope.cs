using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Access;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Batch;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class TestDataScenarioIntegrationTests
{
    [LiveSqlServerFact]
    [Trait("Category", "LiveConnector")]
    public Task CompletedPlatformSynchronizationDoesNotRevokeConfirmedAbsentTargetsSql()
        => WithAccessImpactSqlFixtureAsync(async fixture =>
        {
            await fixture.TestData.LoadAsync("Sincronización SQL con destinos presentes y ausentes");
            var db = fixture.Db;
            var template = await db.ApplicationConnectorAccountRecipients.AsNoTracking()
                .Include(x => x.AccountTechnicalConnection).Include(x => x.BusinessApplicationConnector)
                .FirstAsync(r => db.TechnicalPermissions.Count(p => !p.IsDeleted && p.Status == "Active"
                    && p.BusinessApplicationId == r.BusinessApplicationConnector.BusinessApplicationId
                    && p.ConnectorId == r.BusinessApplicationConnector.ConnectorId) >= 4);
            var permissions = await db.TechnicalPermissions.AsNoTracking().Where(p => !p.IsDeleted && p.Status == "Active"
                && p.BusinessApplicationId == template.BusinessApplicationConnector.BusinessApplicationId
                && p.ConnectorId == template.BusinessApplicationConnector.ConnectorId)
                .OrderBy(x => x.Id).Take(4).ToArrayAsync();
            var person = new Person { EmployeeNumber = "PRUEBA-SYNC-OBSERVADA", FirstName = "Persona",
                LastName = "Sincronización observada", EmploymentStatus = "Active" };
            var laborRole = new LaborRole { Code = "PRUEBA-SYNC-ESPERADO", Name = "Accesos esperados de sincronización" };
            db.AddRange(person, laborRole);
            await db.SaveChangesAsync();
            var account = new Account { PersonId = person.Id, Username = "PRUEBA-SYNC-CUENTA", Status = "Active",
                TechnicalPlatformId = await db.Accounts.Where(x => x.Id == template.AccountTechnicalConnection.AccountId)
                    .Select(x => x.TechnicalPlatformId).SingleAsync() };
            db.Add(account);
            await db.SaveChangesAsync();
            var connection = new AccountTechnicalConnection { ConnectorId = template.AccountTechnicalConnection.ConnectorId, AccountId = account.Id,
                TechnicalConnectionId = template.AccountTechnicalConnection.TechnicalConnectionId };
            db.Add(connection);
            await db.SaveChangesAsync();
            var recipient = new ApplicationConnectorAccountRecipient { PersonId = person.Id,
                BusinessApplicationConnectorId = template.BusinessApplicationConnectorId, AccountTechnicalConnectionId = connection.Id };
            var roles = new[] { "PRESENTE", "AUSENTE" }.Select(code => new TechnicalRole
            {
                Code = "PRUEBA-SYNC-ROL-" + code, Name = "Rol observado " + code,
                ConnectorId = template.BusinessApplicationConnector.ConnectorId,
                BusinessApplicationId = template.BusinessApplicationConnector.BusinessApplicationId,
                MaterializationMode = TechnicalRoleMaterializationModes.PlatformEntitlement,
                DefaultTargetScope = TechnicalRoleOperationTargetScopes.RoleOnly
            }).ToArray();
            db.AddRange(roles);
            db.AddRange(recipient, new PersonAdditionalLaborRoleAssignment { PersonId = person.Id, LaborRoleId = laborRole.Id });
            db.AddRange(permissions.Take(2).Select(p => new LaborRoleTechnicalPermissionRequirement
                { LaborRoleId = laborRole.Id, TechnicalPermissionId = p.Id }));
            await db.SaveChangesAsync();
            foreach (var role in roles)
                foreach (var operation in new[] { "Query", "Grant", "Revoke", "Verify" })
                    db.Add(new TechnicalRoleOperation { TechnicalRoleId = role.Id, OperationType = operation,
                        ConfigurationSource = TechnicalRoleOperationConfigurationSources.Override,
                        ExecutionMode = TechnicalPermissionExecutionModes.Automatic });
            await db.SaveChangesAsync();
            var observation = TechnicalAccessAssignmentSourceContext.Observation(TechnicalAccessAssignmentSourceTypes.Connector,
                template.BusinessApplicationConnector.ConnectorId.ToString(), "Conector de prueba SQL",
                "Consulta verificada de los cuatro permisos y ambos roles.");
            var states = new TechnicalAccessAssignmentStateService(db);
            for (var index = 0; index < permissions.Length; index++)
                await states.RecordObservedPermissionStateAsync(account.Id, permissions[index].Id, index is 0 or 2,
                    observation);
            for (var index = 0; index < roles.Length; index++)
                await states.RecordObservedRoleStateAsync(account.Id, roles[index].Id, index == 0, observation);
            await db.SaveChangesAsync();
            var scope = new PolicyAccessReconciliationScope([], roles.Select(x => x.Id).ToArray(),
                permissions.Select(x => x.Id).ToArray(), ReconcileRemovedTargets: true, AccountIds: [account.Id],
                GrantTechnicalRoleIds: roles.Select(x => x.Id).ToArray(),
                GrantTechnicalPermissionIds: permissions.Select(x => x.Id).ToArray());
            var queue = new ExecutionQueueItem { QueueName = "iam-access", JobType = ExecutionQueueTypes.AccessRemediationExecution,
                EntityType = nameof(Account), EntityId = account.Id, Status = ExecutionQueueStatuses.Running };
            db.Add(queue);
            await db.SaveChangesAsync();
            queue.ResultJson = new PolicyAccessReconciliationCheckpoint(queue.EntityType, account.Id,
                new Dictionary<long, PolicyAccessReconciliationScope> { [person.Id] = scope }).Write(queue.ResultJson);
            await db.SaveChangesAsync();
            var checkpointJson = queue.ResultJson;
            var existingIds = await db.AccessRemediationTasks.Select(x => x.Id).ToArrayAsync();
            var recipients = new ApplicationConnectorAccountRecipientAccessService(db, new EffectiveAccessCalculationService(db),
                new AccessGovernancePolicyService(db), new NullAuditWriter(), new ExecutionQueueService(db));
            var completed = await recipients.CompletePlatformSynchronizationByInternalIdsAsync(person.Id,
                recipient.Id, "Sincronización explícita verificada", 2, 1, 1, 4, 2, 2,
                reconciliationScope: scope, internalOriginExecutionQueueItemId: queue.Id);
            Assert.NotNull(completed);
            db.ChangeTracker.Clear();
            var generated = await db.AccessRemediationTasks.Where(x => !existingIds.Contains(x.Id)
                && (x.TechnicalPermissionId.HasValue || x.TechnicalRoleId.HasValue)).ToArrayAsync();
            Assert.Equal(3, generated.Length);
            Assert.Contains(generated, x => x.TechnicalPermissionId == permissions[1].Id && x.RemediationType == "GovernedPermissionGrant");
            Assert.Contains(generated, x => x.TechnicalPermissionId == permissions[2].Id && x.RemediationType == "GovernedPermissionRevoke");
            Assert.Contains(generated, x => x.TechnicalRoleId == roles[0].Id && x.RemediationType == "GovernedRoleRevoke");
            Assert.DoesNotContain(generated, x => x.TechnicalPermissionId == permissions[0].Id
                || x.TechnicalPermissionId == permissions[3].Id || x.TechnicalRoleId == roles[1].Id);
            Assert.Equal(checkpointJson, (await db.ExecutionQueueItems.SingleAsync(x => x.Id == queue.Id)).ResultJson);
            Assert.False(await db.Set<AccessRemediationTaskOrigin>().AnyAsync(x => existingIds.Contains(x.AccessRemediationTaskId)
                && x.ExecutionQueueItemId == queue.Id));
            var repeated = await recipients.CompletePlatformSynchronizationByInternalIdsAsync(person.Id,
                recipient.Id, "Repetición de la misma sincronización", 2, 1, 1, 4, 2, 2,
                reconciliationScope: scope, internalOriginExecutionQueueItemId: queue.Id);
            Assert.Equal(0, repeated!.GeneratedTaskCount);
            db.ChangeTracker.Clear();
            Assert.Equal(generated.Length, await db.AccessRemediationTasks.CountAsync(x => !existingIds.Contains(x.Id)
                && (x.TechnicalPermissionId.HasValue || x.TechnicalRoleId.HasValue)));
        });

    [LiveSqlServerFact]
    [Trait("Category", "LiveConnector")]
    public Task FormalAssignmentChangesKeepDirectionAndSharedAccessAcrossEntryPaths()
        => WithAccessImpactSqlFixtureAsync(async fixture =>
        {
            await fixture.TestData.LoadAsync("Cambios formales acotados sin acceso externo");
            var db = fixture.Db;
            var template = await db.ApplicationConnectorAccountRecipients.AsNoTracking()
                .Include(x => x.AccountTechnicalConnection).Include(x => x.BusinessApplicationConnector)
                .FirstAsync(r => db.TechnicalPermissions.Count(p => !p.IsDeleted && p.Status == "Active"
                    && p.BusinessApplicationId == r.BusinessApplicationConnector.BusinessApplicationId
                    && p.ConnectorId == r.BusinessApplicationConnector.ConnectorId) >= 3);
            var permissions = await db.TechnicalPermissions.AsNoTracking().Where(p => !p.IsDeleted && p.Status == "Active"
                && p.BusinessApplicationId == template.BusinessApplicationConnector.BusinessApplicationId
                && p.ConnectorId == template.BusinessApplicationConnector.ConnectorId).OrderBy(x => x.Id).Take(3).ToArrayAsync();
            var person = new Person { EmployeeNumber = "PRUEBA-FORMAL-ACOTADA", FirstName = "Persona",
                LastName = "Alcance formal", EmploymentStatus = "Active" };
            var position = new Position { Code = "PRUEBA-POSICION-ACOTADA", Name = "Posición de alcance SQL" };
            var unchanged = new LaborRole { Code = "PRUEBA-FORMAL-SIN-CAMBIOS", Name = "Rol sin cambios" };
            var removed = new LaborRole { Code = "PRUEBA-FORMAL-RETIRADO", Name = "Rol retirado" };
            var added = new LaborRole { Code = "PRUEBA-FORMAL-AGREGADO", Name = "Rol agregado" };
            var shared = new LaborRole { Code = "PRUEBA-FORMAL-OTRO-ORIGEN", Name = "Otro origen vigente" };
            db.AddRange(person, position, unchanged, removed, added, shared);
            await db.SaveChangesAsync();
            var pair = new OrganizationUnitPosition { PositionId = position.Id,
                OrganizationUnitId = await db.OrganizationUnitPositions.Select(x => x.OrganizationUnitId).FirstAsync() };
            var account = new Account { PersonId = person.Id, Username = "PRUEBA-FORMAL-CUENTA", Status = "Active",
                TechnicalPlatformId = await db.Accounts.Where(x => x.Id == template.AccountTechnicalConnection.AccountId)
                    .Select(x => x.TechnicalPlatformId).SingleAsync() };
            db.AddRange(pair, account);
            await db.SaveChangesAsync();
            var connection = new AccountTechnicalConnection { ConnectorId = template.AccountTechnicalConnection.ConnectorId, AccountId = account.Id,
                TechnicalConnectionId = template.AccountTechnicalConnection.TechnicalConnectionId };
            db.Add(connection);
            await db.SaveChangesAsync();
            var recipient = new ApplicationConnectorAccountRecipient { PersonId = person.Id,
                BusinessApplicationConnectorId = template.BusinessApplicationConnectorId, AccountTechnicalConnectionId = connection.Id };
            db.AddRange(recipient,
                new PersonOrganizationalAssignment { PersonId = person.Id, OrganizationUnitPositionId = pair.Id },
                new PersonAdditionalLaborRoleAssignment { PersonId = person.Id, LaborRoleId = shared.Id },
                new OrganizationUnitPositionLaborRole { OrganizationUnitPositionId = pair.Id, LaborRoleId = unchanged.Id },
                new OrganizationUnitPositionLaborRole { OrganizationUnitPositionId = pair.Id, LaborRoleId = added.Id },
                new LaborRoleTechnicalPermissionRequirement { LaborRoleId = unchanged.Id, TechnicalPermissionId = permissions[0].Id },
                new LaborRoleTechnicalPermissionRequirement { LaborRoleId = removed.Id, TechnicalPermissionId = permissions[1].Id },
                new LaborRoleTechnicalPermissionRequirement { LaborRoleId = added.Id, TechnicalPermissionId = permissions[2].Id },
                new LaborRoleTechnicalPermissionRequirement { LaborRoleId = shared.Id, TechnicalPermissionId = permissions[1].Id });
            await db.SaveChangesAsync();
            var queueService = new ExecutionQueueService(db);
            var actor = new TestCurrentSysUserService
            { SysUserPublicId = await db.SysUsers.Where(x => x.Username == "admin").Select(x => x.PublicId).SingleAsync() };
            var tasks = new AccessChangeTaskApplicationService(db, actor, executionQueue: queueService);
            var recipients = new ApplicationConnectorAccountRecipientAccessService(db, new EffectiveAccessCalculationService(db),
                new AccessGovernancePolicyService(db), new NullAuditWriter(), queueService, modelTasks: tasks);
            var impact = new AccessImpactService(db, new NullAuditWriter(), new EffectiveAccessCalculationService(db),
                new PassThroughSecretProtector(), recipients, modelTasks: tasks);
            await ExplicitGovernanceTestPolicies.ImmediateAsync(db, nameof(PersonAdditionalLaborRoleAssignment));
            var repeatedAssignmentTaskCount = await db.AccessRemediationTasks.CountAsync();
            var repeatedAssignmentRecipientCount = await db.ApplicationConnectorAccountRecipients.CountAsync();
            var repeatedAssignment = await impact.AssignLaborRoleByInternalIdAsync(person.Id, shared.Id,
                new(Execute: true, DryRun: false, Reason: "Repetición sin cambio de acceso"));
            Assert.Contains("ya está asignado", repeatedAssignment!.Message);
            db.ChangeTracker.Clear();
            Assert.Equal(repeatedAssignmentTaskCount, await db.AccessRemediationTasks.CountAsync());
            Assert.Equal(repeatedAssignmentRecipientCount, await db.ApplicationConnectorAccountRecipients.CountAsync());
            Assert.Equal(1, await db.PersonAdditionalLaborRoleAssignments.CountAsync(x => x.PersonId == person.Id && x.LaborRoleId == shared.Id));
            var assigned = await impact.AssignLaborRoleByInternalIdAsync(person.Id, removed.Id,
                new(Execute: true, DryRun: false, Reason: "Alta adicional directa con causa persistida"));
            Assert.NotNull(assigned);
            Assert.True(assigned.Success, assigned.Message);
            db.ChangeTracker.Clear();
            var additionalAssignment = await db.PersonAdditionalLaborRoleAssignments.SingleAsync(x =>
                x.PersonId == person.Id && x.LaborRoleId == removed.Id && !x.IsDeleted);
            var directOrigin = await db.ExecutionQueueItems.SingleAsync(x =>
                x.EntityType == nameof(PersonAdditionalLaborRoleAssignment) && x.EntityId == additionalAssignment.Id
                && x.JobType == ExecutionQueueTypes.AccessModelReconciliation);
            Assert.Equal(PersonDefinitionContinuation.Source, directOrigin.RequestSource);
            Assert.Equal(ExecutionQueueStatuses.Queued, directOrigin.Status);
            var directScope = (await ModelReconciliationCheckpointReader.ReadAsync(db, directOrigin, default))!.PersonScopes[person.Id];
            Assert.Equal(new[] { permissions[1].Id }, directScope.GrantTechnicalPermissionIds);
            Assert.Empty(directScope.RemovedTechnicalPermissionIds!);
            directOrigin.Status = ExecutionQueueStatuses.Running;
            directOrigin.Attempts = 1;
            directOrigin.LockedByWorkerName = "PruebaFormal";
            directOrigin.LockedUntil = DateTimeOffset.UtcNow.AddMinutes(10);
            await db.SaveChangesAsync();
            var reconciled = await impact.ReconcilePersonAccessByInternalIdAsync(person.Id,
                new(Execute: true, DryRun: false, Reason: "Alta adicional directa con causa persistida",
                    InternalOriginExecutionQueueItemId: directOrigin.Id));
            Assert.NotNull(reconciled);
            Assert.True(reconciled.Success, reconciled.Message);
            db.ChangeTracker.Clear();
            directOrigin = await db.ExecutionQueueItems.SingleAsync(x => x.Id == directOrigin.Id);
            directOrigin.Status = ExecutionQueueStatuses.Completed;
            directOrigin.FinishedAt = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync();
            var directTaskIds = await db.Set<AccessRemediationTaskOrigin>().Where(x => x.ExecutionQueueItemId == directOrigin.Id)
                .Select(x => x.AccessRemediationTaskId).ToArrayAsync();
            var directTasks = await db.AccessRemediationTasks.Where(x => directTaskIds.Contains(x.Id) && x.TechnicalPermissionId.HasValue).ToArrayAsync();
            Assert.NotEmpty(directTasks);
            Assert.All(directTasks, x => Assert.Equal(permissions[1].Id, x.TechnicalPermissionId));
            var changedRequirement = await db.LaborRoleTechnicalPermissionRequirements.SingleAsync(x => x.LaborRoleId == removed.Id);
            changedRequirement.TechnicalPermissionId = permissions[0].Id;
            await db.SaveChangesAsync();
            await impact.ReconcilePersonAccessByInternalIdAsync(person.Id,
                new(Execute: true, DryRun: false, InternalOriginExecutionQueueItemId: directOrigin.Id));
            db.ChangeTracker.Clear();
            Assert.False(await db.AccessRemediationTasks.AnyAsync(x => x.AccountId == account.Id && x.TechnicalPermissionId == permissions[0].Id));
            changedRequirement = await db.LaborRoleTechnicalPermissionRequirements.SingleAsync(x => x.LaborRoleId == removed.Id);
            changedRequirement.TechnicalPermissionId = permissions[1].Id;
            await db.SaveChangesAsync();
            var before = System.Text.Json.JsonSerializer.Serialize(new { Status = "Active", LaborRoleIds = new[] { unchanged.PublicId, removed.PublicId } });
            var after = System.Text.Json.JsonSerializer.Serialize(new { Status = "Active", LaborRoleIds = new[] { unchanged.PublicId, added.PublicId } });
            async Task<PolicyAccessReconciliationScope> Register(string entityType, long entityId, string job,
                string operation, string oldJson, string newJson)
            {
                using var oldDefinition = System.Text.Json.JsonDocument.Parse(oldJson);
                using var newDefinition = System.Text.Json.JsonDocument.Parse(newJson);
                var audit = new NullAuditWriter();
                var contextualModels = new OrganizationUnitPositionLifecycleService(db, audit, tasks, null!);
                var positionModels = new PositionLaborRoleModelService(db, audit, tasks, new AccessImpactPopulationQuery(db), null!);
                var relationshipModels = new FormalOrganizationRelationshipLifecycleService(db, audit, tasks, new AccessImpactPopulationQuery(db), impact);
                if (entityType is nameof(Position) or nameof(OrganizationUnitPosition))
                {
                    var previous = oldDefinition.RootElement.GetProperty("LaborRoleIds").EnumerateArray().Select(x => x.GetGuid()).ToArray();
                    var desired = newDefinition.RootElement.GetProperty("LaborRoleIds").EnumerateArray().Select(x => x.GetGuid()).ToArray();
                    var roleIds = await db.LaborRoles.Where(x => previous.Contains(x.PublicId)).Select(x => x.Id).ToArrayAsync();
                    if (entityType == nameof(Position))
                    {
                        var links = await db.PositionLaborRoles.Where(x => x.PositionId == entityId).ToArrayAsync();
                        db.PositionLaborRoles.RemoveRange(links.Where(x => !roleIds.Contains(x.LaborRoleId)));
                        foreach (var roleId in roleIds.Except(links.Select(x => x.LaborRoleId))) db.Add(new PositionLaborRole { PositionId = entityId, LaborRoleId = roleId });
                    }
                    else
                    {
                        var links = await db.OrganizationUnitPositionLaborRoles.Where(x => x.OrganizationUnitPositionId == entityId).ToArrayAsync();
                        db.OrganizationUnitPositionLaborRoles.RemoveRange(links.Where(x => !roleIds.Contains(x.LaborRoleId)));
                        foreach (var roleId in roleIds.Except(links.Select(x => x.LaborRoleId))) db.Add(new OrganizationUnitPositionLaborRole { OrganizationUnitPositionId = entityId, LaborRoleId = roleId });
                    }
                    await db.SaveChangesAsync(); db.ChangeTracker.Clear();
                    if (entityType == nameof(Position))
                    {
                        var current = (await positionModels.GetAsync(position.PublicId))!;
                        await positionModels.SaveAsync(current.Id, new(current.Code, current.Name, current.Description, current.Criticality,
                            current.Status, desired, current.RowVersion, "Prueba formal de alcance"));
                    }
                    else
                    {
                        var current = await db.OrganizationUnitPositions.SingleAsync(x => x.Id == entityId);
                        await contextualModels.SyncLaborRolesAsync(current.PublicId, new(desired)
                            { RowVersion = current.RowVersion, OperationReason = "Prueba formal de alcance" });
                    }
                }
                else
                {
                    var current = await db.PositionLaborRoles.SingleAsync(x => x.Id == entityId);
                    var proposedRole = newDefinition.RootElement.GetProperty("LaborRoleId").GetInt64();
                    var proposedPosition = newDefinition.RootElement.GetProperty("PositionId").GetInt64();
                    if (operation == ExecutionOperationTypes.Create) db.PositionLaborRoles.Remove(current);
                    else current.Status = oldDefinition.RootElement.GetProperty("Status").GetString()!;
                    await db.SaveChangesAsync();
                    var saved = await relationshipModels.SavePositionLaborRoleAsync(operation == ExecutionOperationTypes.Create ? null : current.PublicId,
                        new(await db.Positions.Where(x => x.Id == proposedPosition).Select(x => x.PublicId).SingleAsync(),
                            await db.LaborRoles.Where(x => x.Id == proposedRole).Select(x => x.PublicId).SingleAsync(),
                            newDefinition.RootElement.GetProperty("Status").GetString()!)
                            { RowVersion = current.RowVersion, OperationReason = "Prueba formal de alcance" });
                    Assert.Equal(operation == ExecutionOperationTypes.Create ? UseCaseHttpStatus.Created : UseCaseHttpStatus.Ok, saved.Status);
                }
                var queue = await db.ExecutionQueueItems.Where(x => x.EntityType == entityType).OrderByDescending(x => x.Id).FirstAsync();
                Assert.Equal(job, queue.JobType); queue.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
                var snapshot = await db.AccessChangeEntitySnapshots.SingleAsync(x => x.ExecutionQueueItemId == queue.Id);
                if (entityType == nameof(Position)) await positionModels.ApplyProposedModelByInternalTaskIdAsync(queue.Id);
                else if (entityType == nameof(OrganizationUnitPosition)) await contextualModels.ApplyLaborRoleChangeByInternalIdAsync(queue.EntityId!.Value, snapshot.AfterJson, queue.Id);
                else await relationshipModels.ApplyPositionLaborRoleChangeByInternalIdAsync(queue.EntityId!.Value, snapshot.AfterJson, queue.Id);
                var scope = (await ModelReconciliationCheckpointReader.ReadAsync(db, queue, default))!.PersonScopes[person.Id];
                var oldTaskIds = await db.AccessRemediationTasks.Select(x => x.Id).ToArrayAsync();
                await impact.ReconcilePersonAccessByInternalIdAsync(person.Id,
                    new(Execute: true, DryRun: false, InternalOriginExecutionQueueItemId: queue.Id));
                db.ChangeTracker.Clear();
                var newTasks = await db.AccessRemediationTasks.Where(x => !oldTaskIds.Contains(x.Id)
                    && (x.TechnicalPermissionId.HasValue || x.TechnicalRoleId.HasValue)).ToArrayAsync();
                Assert.All(newTasks, x => Assert.Contains(x.TechnicalPermissionId!.Value, scope.GrantTechnicalPermissionIds!));
                Assert.DoesNotContain(newTasks, x => x.RemediationType.EndsWith("Revoke", StringComparison.Ordinal));
                Assert.DoesNotContain(newTasks, x => x.TechnicalPermissionId == permissions[0].Id);
                queue = await db.ExecutionQueueItems.SingleAsync(x => x.Id == queue.Id); queue.Status = ExecutionQueueStatuses.Completed;
                queue.FinishedAt = DateTimeOffset.UtcNow; await db.SaveChangesAsync();
                return scope;
            }
            var contextual = await Register(nameof(OrganizationUnitPosition), pair.Id, ExecutionQueueTypes.AccessModelReconciliation,
                ExecutionOperationTypes.UpdateAttributes, before, after);
            Assert.Equal(new[] { permissions[2].Id }, contextual.GrantTechnicalPermissionIds);
            Assert.Equal(new[] { permissions[1].Id }, contextual.RemovedTechnicalPermissionIds);
            db.AddRange(new PositionLaborRole { PositionId = position.Id, LaborRoleId = unchanged.Id },
                new PositionLaborRole { PositionId = position.Id, LaborRoleId = added.Id });
            await db.SaveChangesAsync();
            var general = await Register(nameof(Position), position.Id, ExecutionQueueTypes.PositionModelApplication,
                ExecutionOperationTypes.UpdateAttributes, before, after);
            Assert.Equal(contextual.GrantTechnicalPermissionIds, general.GrantTechnicalPermissionIds);
            Assert.Equal(contextual.RemovedTechnicalPermissionIds, general.RemovedTechnicalPermissionIds);
            var link = new PositionLaborRole { PositionId = position.Id, LaborRoleId = removed.Id };
            db.Add(link);
            await db.SaveChangesAsync();
            var linkBefore = System.Text.Json.JsonSerializer.Serialize(new { PositionId = position.Id, LaborRoleId = removed.Id, Status = "Inactive" });
            var linkAfter = System.Text.Json.JsonSerializer.Serialize(new { PositionId = position.Id, LaborRoleId = removed.Id, Status = "Active" });
            var activated = await Register(nameof(PositionLaborRole), link.Id, ExecutionQueueTypes.AccessModelReconciliation,
                ExecutionOperationTypes.UpdateAttributes, linkBefore, linkAfter);
            Assert.Equal(new[] { permissions[1].Id }, activated.GrantTechnicalPermissionIds);
            Assert.Empty(activated.RemovedTechnicalPermissionIds!);
            var createdRole = new LaborRole { Code = "PRUEBA-FORMAL-VINCULO-NUEVO", Name = "Rol del vínculo nuevo" };
            db.Add(createdRole);
            await db.SaveChangesAsync();
            var createdLink = new PositionLaborRole { PositionId = position.Id, LaborRoleId = createdRole.Id };
            db.AddRange(createdLink, new LaborRoleTechnicalPermissionRequirement
                { LaborRoleId = createdRole.Id, TechnicalPermissionId = permissions[2].Id });
            await db.SaveChangesAsync();
            var createAfter = System.Text.Json.JsonSerializer.Serialize(new { PositionId = position.Id, LaborRoleId = createdRole.Id, Status = "Active" });
            var created = await Register(nameof(PositionLaborRole), createdLink.Id, ExecutionQueueTypes.AccessModelReconciliation,
                ExecutionOperationTypes.Create, "{}", createAfter);
            Assert.Equal(new[] { permissions[2].Id }, created.GrantTechnicalPermissionIds);
            Assert.Empty(created.RemovedTechnicalPermissionIds!);
        });

    private static async Task AssertContextualRoleAdditionScopeAsync(SataxisDbContext db)
    {
        var assignment = await db.PersonOrganizationalAssignments.AsNoTracking()
            .OperationallyEffectiveAt(db, DateTimeOffset.UtcNow)
            .Where(x => db.ApplicationConnectorAccountRecipients.Any(r => !r.IsDeleted
                && r.AccountTechnicalConnection.Account!.PersonId == x.PersonId
                && db.TechnicalPermissions.Count(p => !p.IsDeleted && p.Status == "Active"
                    && p.BusinessApplicationId == r.BusinessApplicationConnector.BusinessApplicationId
                    && p.ConnectorId == r.BusinessApplicationConnector.ConnectorId) >= 3)).FirstAsync();
        var pair = await db.OrganizationUnitPositions.AsNoTracking().SingleAsync(x => x.Id == assignment.OrganizationUnitPositionId);
        var recipient = await db.ApplicationConnectorAccountRecipients
            .Include(x => x.BusinessApplicationConnector).Include(x => x.AccountTechnicalConnection)
            .FirstAsync(r => !r.IsDeleted && r.AccountTechnicalConnection.Account!.PersonId == assignment.PersonId
                && db.TechnicalPermissions.Count(p => !p.IsDeleted && p.Status == "Active"
                    && p.BusinessApplicationId == r.BusinessApplicationConnector.BusinessApplicationId
                    && p.ConnectorId == r.BusinessApplicationConnector.ConnectorId) >= 3);
        var permissions = await db.TechnicalPermissions.AsNoTracking().Where(x => x.Status == "Active"
            && x.BusinessApplicationId == recipient.BusinessApplicationConnector.BusinessApplicationId
            && x.ConnectorId == recipient.BusinessApplicationConnector.ConnectorId).Take(3).ToArrayAsync();
        Assert.Equal(3, permissions.Length);
        var unchanged = new LaborRole { Code = "PRUEBA-ALCANCE-ANTERIOR", Name = "Rol sin cambios" };
        var added = new LaborRole { Code = "PRUEBA-ALCANCE-AGREGADO", Name = "Rol agregado" };
        db.AddRange(unchanged, added);
        await db.SaveChangesAsync();
        db.AddRange(new LaborRoleTechnicalPermissionRequirement { LaborRoleId = unchanged.Id, TechnicalPermissionId = permissions[0].Id },
            new LaborRoleTechnicalPermissionRequirement { LaborRoleId = added.Id, TechnicalPermissionId = permissions[1].Id });
        db.OrganizationUnitPositionLaborRoles.RemoveRange(await db.OrganizationUnitPositionLaborRoles
            .Where(x => x.OrganizationUnitPositionId == pair.Id).ToArrayAsync());
        db.Add(new OrganizationUnitPositionLaborRole { OrganizationUnitPositionId = pair.Id, LaborRoleId = unchanged.Id });
        await db.SaveChangesAsync();
        var tasks = new AccessChangeTaskApplicationService(db, new TestCurrentSysUserService(), executionQueue: new ExecutionQueueService(db));
        var lifecycle = new OrganizationUnitPositionLifecycleService(db, new NullAuditWriter(), tasks, null!);
        var freshPair = await db.OrganizationUnitPositions.SingleAsync(x => x.Id == pair.Id);
        var requested = await lifecycle.SyncLaborRolesAsync(pair.PublicId,
            new([unchanged.PublicId, added.PublicId]) { RowVersion = freshPair.RowVersion, OperationReason = "Prueba SQL de alcance" });
        Assert.Equal(UseCaseHttpStatus.Ok, requested.Status);
        db.ChangeTracker.Clear();
        var queue = await db.ExecutionQueueItems.SingleAsync(x => x.EntityType == nameof(OrganizationUnitPosition)
            && x.EntityId == pair.Id && x.JobType == ExecutionQueueTypes.AccessModelReconciliation);
        queue.Status = ExecutionQueueStatuses.Running;
        await db.SaveChangesAsync();
        var proposal = await db.AccessChangeEntitySnapshots.SingleAsync(x => x.ExecutionQueueItemId == queue.Id);
        Assert.Equal(UseCaseHttpStatus.Ok,
            (await lifecycle.ApplyLaborRoleChangeByInternalIdAsync(pair.Id, proposal.AfterJson, queue.Id)).Status);
        db.ChangeTracker.Clear();
        queue = await db.ExecutionQueueItems.SingleAsync(x => x.Id == queue.Id);
        var checkpointJson = queue.ResultJson;
        var scope = (await ModelReconciliationCheckpointReader.ReadAsync(db, queue, default))!.PersonScopes[assignment.PersonId];
        var frozenScopeJson = System.Text.Json.JsonSerializer.Serialize(scope);
        Assert.Empty(scope.RequestedTechnicalRoleIds);
        Assert.Empty(scope.TechnicalRoleIds);
        Assert.Equal(new[] { permissions[1].Id }, scope.TechnicalPermissionIds);
        Assert.Equal(new[] { permissions[1].Id }, scope.GrantTechnicalPermissionIds);
        Assert.Empty(scope.RemovedTechnicalPermissionIds!);
        var recipients = new ApplicationConnectorAccountRecipientAccessService(db, new EffectiveAccessCalculationService(db),
            new AccessGovernancePolicyService(db), new NullAuditWriter(), new ExecutionQueueService(db), modelTasks: tasks);
        var preserved = await recipients.MaterializePolicyReconciliationScopeAsync(scope with
            { AccountIds = [recipient.AccountTechnicalConnection.AccountId], ReconcileAccountSelection = true });
        Assert.True(preserved.ReconcileAccountSelection);
        Assert.Equal(new[] { recipient.AccountTechnicalConnection.AccountId }, preserved.AccountIds);
        Assert.Equal(scope.GrantTechnicalPermissionIds, preserved.GrantTechnicalPermissionIds);
        var existingIds = await db.AccessRemediationTasks.Select(x => x.Id).ToArrayAsync();
        var unrelated = new AccessRemediationTask { TaskNumber = "PRUEBA-AJENA-" + Guid.NewGuid().ToString("N"),
            AccountId = recipient.AccountTechnicalConnection.AccountId, ApplicationConnectorAccountRecipientId = recipient.Id,
            TechnicalPermissionId = permissions[0].Id, RemediationType = "Grant", Status = "Created" };
        db.Add(unrelated);
        // La revocación del mismo destino ahora exigido quedó obsoleta; Cancel no autoriza ejecutarla.
        var obsoleteDirection = new AccessRemediationTask { TaskNumber = "PRUEBA-DIRECCION-OBSOLETA-" + Guid.NewGuid().ToString("N"),
            AccountId = recipient.AccountTechnicalConnection.AccountId, ApplicationConnectorAccountRecipientId = recipient.Id,
            TechnicalPermissionId = permissions[1].Id, RemediationType = "GovernedPermissionRevoke",
            Status = AccessRemediationStatuses.PendingExecution };
        db.Add(obsoleteDirection);
        await db.SaveChangesAsync();
        existingIds = existingIds.Append(unrelated.Id).Append(obsoleteDirection.Id).ToArray();
        var evidenceBeforePlanning = await db.Set<PlatformAccessChangeEvidence>().CountAsync();
        var impact = new AccessImpactService(db, new NullAuditWriter(), new EffectiveAccessCalculationService(db),
            new PassThroughSecretProtector(), recipients);
        await impact.ReconcilePersonAccessByInternalIdAsync(assignment.PersonId,
            new(Execute: true, DryRun: false, Reason: "Prueba contextual", InternalOriginExecutionQueueItemId: queue.Id));
        db.ChangeTracker.Clear();
        var generated = await db.AccessRemediationTasks.Where(x => !existingIds.Contains(x.Id)
                && (x.TechnicalPermissionId.HasValue || x.TechnicalRoleId.HasValue)).ToArrayAsync();
        Assert.NotEmpty(generated);
        Assert.All(generated,
            task => { Assert.Equal(permissions[1].Id, task.TechnicalPermissionId); Assert.Null(task.TechnicalRoleId); });
        Assert.Equal("Created", (await db.AccessRemediationTasks.SingleAsync(x => x.Id == unrelated.Id)).Status);
        Assert.False(await db.Set<AccessRemediationTaskOrigin>().AnyAsync(x => x.AccessRemediationTaskId == unrelated.Id));
        var cancelledDirection = await db.AccessRemediationTasks.SingleAsync(x => x.Id == obsoleteDirection.Id);
        Assert.Equal(AccessRemediationStatuses.Cancelled, cancelledDirection.Status);
        Assert.Contains("cambió el acceso esperado", cancelledDirection.Comment, StringComparison.Ordinal);
        Assert.Null(cancelledDirection.ExecutedAt);
        Assert.Null(cancelledDirection.VerifiedAt);
        var cancellationOrigin = Assert.Single(await db.Set<AccessRemediationTaskOrigin>()
            .Where(x => x.AccessRemediationTaskId == obsoleteDirection.Id).ToArrayAsync());
        Assert.Equal(queue.Id, cancellationOrigin.ExecutionQueueItemId);
        Assert.Equal(evidenceBeforePlanning, await db.Set<PlatformAccessChangeEvidence>().CountAsync());
        Assert.False(await db.ExecutionQueueItems.AnyAsync(x => x.EntityType == nameof(AccessRemediationTask)
            && x.EntityId == obsoleteDirection.Id && x.JobType == ExecutionQueueTypes.AccessRemediationExecution));
        var beforeScopedSynchronization = await db.AccessRemediationTasks.Select(x => x.Id).ToArrayAsync();
        var completed = await recipients.CompletePlatformSynchronizationByInternalIdsAsync(assignment.PersonId,
            recipient.Id, "Continuar el mismo cambio contextual", 0, 0, 0, 0, 0, 0,
            reconciliationScope: scope, internalOriginExecutionQueueItemId: queue.Id);
        Assert.NotNull(completed);
        db.ChangeTracker.Clear();
        Assert.DoesNotContain(await db.AccessRemediationTasks.Where(x => !beforeScopedSynchronization.Contains(x.Id)).ToArrayAsync(),
            task => task.TechnicalPermissionId != permissions[1].Id);
        Assert.Equal("Created", (await db.AccessRemediationTasks.SingleAsync(x => x.Id == unrelated.Id)).Status);
        Assert.False(await db.Set<AccessRemediationTaskOrigin>().AnyAsync(x => x.AccessRemediationTaskId == unrelated.Id));
        // Una tarea alterada después de generarse tampoco puede ejecutar un destino ajeno.
        var alteredTask = await db.AccessRemediationTasks.SingleAsync(x => x.Id == generated[0].Id);
        var originalPermissionId = alteredTask.TechnicalPermissionId;
        alteredTask.TechnicalPermissionId = permissions[0].Id;
        alteredTask.Status = AccessRemediationStatuses.PendingExecution;
        alteredTask.ApprovalCount = alteredTask.RequiredApprovalCount;
        alteredTask.Justification = "Prueba SQL del bloqueo previo a la plataforma";
        await db.SaveChangesAsync();
        var evidenceCount = await db.Set<PlatformAccessChangeEvidence>().CountAsync();
        var denied = await impact.ExecuteAccessRemediationTaskByInternalIdAsync(alteredTask.Id,
            new(IsDryRun: false, Operation: "Grant"));
        Assert.NotNull(denied);
        Assert.Equal(AccessRemediationStatuses.Failed, denied.Status);
        Assert.Contains("fuera", denied.ErrorMessage, StringComparison.OrdinalIgnoreCase);
        db.ChangeTracker.Clear();
        Assert.Equal(evidenceCount, await db.Set<PlatformAccessChangeEvidence>().CountAsync());
        alteredTask = await db.AccessRemediationTasks.SingleAsync(x => x.Id == generated[0].Id);
        alteredTask.TechnicalPermissionId = originalPermissionId;
        alteredTask.Status = AccessRemediationStatuses.PendingExecution;
        await db.SaveChangesAsync();
        // El modelo vigente cambia después de la solicitud: el reintento conserva el permiso original.
        var requirement = await db.LaborRoleTechnicalPermissionRequirements.SingleAsync(x => x.LaborRoleId == added.Id);
        requirement.TechnicalPermissionId = permissions[2].Id;
        await db.SaveChangesAsync();
        var retryIds = await db.AccessRemediationTasks.Select(x => x.Id).ToArrayAsync();
        await impact.ReconcilePersonAccessByInternalIdAsync(assignment.PersonId,
            new(Execute: true, DryRun: false, Reason: "Reintento contextual", InternalOriginExecutionQueueItemId: queue.Id));
        db.ChangeTracker.Clear();
        Assert.Equal(checkpointJson, (await db.ExecutionQueueItems.SingleAsync(x => x.Id == queue.Id)).ResultJson);
        Assert.Equal(frozenScopeJson, System.Text.Json.JsonSerializer.Serialize(
            (await ModelReconciliationCheckpointReader.ReadAsync(db, await db.ExecutionQueueItems.SingleAsync(x => x.Id == queue.Id), default))!
                .PersonScopes[assignment.PersonId]));
        Assert.DoesNotContain(await db.AccessRemediationTasks.Where(x => !retryIds.Contains(x.Id)).ToArrayAsync(),
            task => task.TechnicalPermissionId == permissions[2].Id);
    }

    private static async Task AssertFormalRelationshipScopeSurvivesDeletionAsync(SataxisDbContext db,
        IApplicationConnectorAccountRecipientAccessService recipients, long personId, long assignmentId,
        long laborRoleId, long permissionId)
    {
        var unitPosition = await (
            from assignment in db.PersonOrganizationalAssignments
            join position in db.OrganizationUnitPositions on assignment.OrganizationUnitPositionId equals position.Id
            where assignment.Id == assignmentId
            select new { position.Id, position.PositionId }).SingleAsync();
        var actor = new TestCurrentSysUserService
        { SysUserPublicId = await db.SysUsers.Where(x => x.Username == "admin").Select(x => x.PublicId).SingleAsync() };
        var tasks = new AccessChangeTaskApplicationService(db, actor);
        var impact = new AccessImpactService(db, new NullAuditWriter(), new EffectiveAccessCalculationService(db),
            new PassThroughSecretProtector(), recipients, modelTasks: tasks);
        var lifecycle = new FormalOrganizationRelationshipLifecycleService(db, new NullAuditWriter(), tasks,
            new AccessImpactPopulationQuery(db), impact, recipients);
        foreach (var contextual in new[] { false, true })
        {
            var general = new PositionLaborRole { PositionId = unitPosition.PositionId, LaborRoleId = laborRoleId };
            var context = new OrganizationUnitPositionLaborRole { OrganizationUnitPositionId = unitPosition.Id, LaborRoleId = laborRoleId };
            if (contextual) db.Add(context); else db.Add(general);
            await db.SaveChangesAsync();
            var entityId = contextual ? context.Id : general.Id;
            var entityType = contextual ? nameof(OrganizationUnitPositionLaborRole) : nameof(PositionLaborRole);
            const string reason = "Baja formal con alcance y progreso conservados";
            var requested = contextual
                ? await lifecycle.DeleteOrganizationUnitPositionLaborRoleByInternalIdAsync(entityId, operationReason: reason)
                : await lifecycle.DeletePositionLaborRoleByInternalIdAsync(entityId, operationReason: reason);
            Assert.Equal(UseCaseHttpStatus.Created, requested.Status);
            var queue = await db.ExecutionQueueItems.SingleAsync(x => x.EntityType == entityType && x.EntityId == entityId
                && x.JobType == ExecutionQueueTypes.FormalOrganizationLifecycle && x.OperationType == ExecutionOperationTypes.Delete);
            queue.Status = ExecutionQueueStatuses.Running;
            queue.Attempts = 1;
            queue.LockedByWorkerName = "PruebaFormal";
            queue.LockedUntil = DateTimeOffset.UtcNow.AddMinutes(10);
            await db.SaveChangesAsync();
            // Progreso real en otro contexto: el checkpoint no debe usar la RowVersion vieja.
            var progressOptions = new DbContextOptionsBuilder<SataxisDbContext>()
                .UseSqlServer(db.Database.GetConnectionString()).Options;
            await using (var progressDb = new SataxisDbContext(progressOptions))
                await new ExecutionQueueService(progressDb).UpdateOwnedProgressByInternalIdAsync(queue.Id,
                    queue.LockedByWorkerName, TimeSpan.FromMinutes(10),
                    new SATAxis.Application.Abstractions.UpdateExecutionQueueProgressRequest(10, 0, 0,
                        "Preparando baja formal", "prueba-formal-v1"));
            var deleted = contextual
                ? await lifecycle.ApplyDeleteOrganizationUnitPositionLaborRoleByInternalIdAsync(entityId, queue.Id)
                : await lifecycle.ApplyDeletePositionLaborRoleByInternalIdAsync(entityId, queue.Id);
            Assert.Contains(personId, deleted.ReconciliationPersonIds);
            db.ChangeTracker.Clear();
            queue = await db.ExecutionQueueItems.SingleAsync(x => x.Id == queue.Id);
            var checkpointJson = queue.ResultJson;
            Assert.Contains("prueba-formal-v1", checkpointJson, StringComparison.Ordinal);
            var checkpoint = (await ModelReconciliationCheckpointReader.ReadAsync(db, queue, default))!;
            var confirmedCheckpointJson = System.Text.Json.JsonSerializer.Serialize(checkpoint);
            Assert.Equal(entityType, checkpoint.EntityType);
            Assert.Equal(deleted.ReconciliationPersonIds.Order(), checkpoint.PersonScopes.Keys.Order());
            Assert.All(checkpoint.PersonScopes.Values, scope =>
            {
                Assert.Empty(scope.RequestedTechnicalRoleIds);
                Assert.Empty(scope.TechnicalRoleIds);
                Assert.Equal(new[] { permissionId }, scope.TechnicalPermissionIds);
                Assert.True(scope.ReconcileRemovedTargets);
            });
            var retry = contextual
                ? await lifecycle.ApplyDeleteOrganizationUnitPositionLaborRoleByInternalIdAsync(entityId, queue.Id)
                : await lifecycle.ApplyDeletePositionLaborRoleByInternalIdAsync(entityId, queue.Id);
            Assert.Equal(deleted.ReconciliationPersonIds, retry.ReconciliationPersonIds);
            var existingIds = await db.AccessRemediationTasks.Select(x => x.Id).ToArrayAsync();
            var result = await impact.ReconcilePersonAccessByInternalIdAsync(personId,
                new AccessImpactRequest(Execute: true, DryRun: false, Reason: reason,
                    InternalOriginExecutionQueueItemId: queue.Id));
            Assert.NotNull(result);
            db.ChangeTracker.Clear();
            queue = await db.ExecutionQueueItems.SingleAsync(x => x.Id == queue.Id);
            Assert.Equal(checkpointJson, queue.ResultJson);
            Assert.Equal(confirmedCheckpointJson, System.Text.Json.JsonSerializer.Serialize(
                await ModelReconciliationCheckpointReader.ReadAsync(db, queue, default)));
            Assert.All(await db.AccessRemediationTasks.Where(x => !existingIds.Contains(x.Id)
                    && (x.TechnicalPermissionId.HasValue || x.TechnicalRoleId.HasValue)).ToArrayAsync(),
                x => { Assert.Equal(permissionId, x.TechnicalPermissionId); Assert.Null(x.TechnicalRoleId); });
            queue.Status = ExecutionQueueStatuses.Completed;
            queue.FinishedAt = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync();
        }
    }
}
