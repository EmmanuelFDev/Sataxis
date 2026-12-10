using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Application.Access;
using SATAxis.Application.TechnicalAccess;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class TestDataScenarioIntegrationTests
{
    [LiveSqlServerFact]
    [Trait("Category", "LiveConnector")]
    public async Task ScopedAgileReconciliationPreservesUnrelatedAccessAndHandlesEmptyScopeSql()
    {
        const string prefix = "SATAxisDemoOriginTest_";
        var databaseName = prefix + Guid.NewGuid().ToString("N");
        var connection = new SqlConnectionStringBuilder
        {
            DataSource = "localhost", InitialCatalog = databaseName, IntegratedSecurity = true,
            Encrypt = false, ConnectTimeout = 10
        }.ConnectionString;
        var options = new DbContextOptionsBuilder<SataxisDbContext>()
            .UseSqlServer(connection, sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", SataxisDbContext.DefaultSchema))
            .Options;
        try
        {
            await using var fixture = await TestFixture.CreateAsync(databaseOptions: options);
            await fixture.TestData.LoadAsync("Prueba SQL del alcance de reconciliación Agile");
            var db = fixture.Db;
            var account = await db.Accounts.SingleAsync(x => x.Username == "macosta_pr1" && x.Source == "Active Directory");
            var personId = account.PersonId!.Value;
            var chapter = new AgileChapter { Code = "SCOPE-CH", Name = "Chapter del alcance", Status = "Activo" };
            var role = new AgileRole { Code = "SCOPE-ROLE", Name = "Rol del alcance", Status = "Activo" };
            db.AddRange(chapter, role);
            await db.SaveChangesAsync();
            var configuration = new AgileStructureRoleConfiguration
            {
                ChapterId = chapter.Id, StructureType = "Chapter", AgileRoleId = role.Id, Status = "Activo"
            };
            var assignment = new PersonAgileRoleAssignment
            {
                PersonId = personId, ChapterId = chapter.Id, StructureType = "Chapter",
                AgileRoleId = role.Id, Status = "Activo", AssignmentMode = "Permanente"
            };
            db.AddRange(configuration, assignment);
            await db.SaveChangesAsync();
            db.SystemParameters.Add(Parameter(WorkerDispatchParameterKeys.TechnicalAccessChange, WorkerDispatchModes.Manual));
            await db.SaveChangesAsync();
            var service = new ApplicationConnectorAccountRecipientAccessService(db, new EffectiveAccessCalculationService(db),
                new AccessGovernancePolicyService(db), new NullAuditWriter(), new ExecutionQueueService(db));
            var scopeService = new PolicyAccessReconciliationScopeService(db);
            var baselineTasks = await db.AccessRemediationTasks.CountAsync();
            var baselineRecipients = await db.ApplicationConnectorAccountRecipients.CountAsync();
            var emptyScope = await scopeService.ForAgileAssignmentsAsync(personId, [assignment.Id], default);
            Assert.Empty(emptyScope.RequestedTechnicalRoleIds);
            Assert.Empty(emptyScope.TechnicalPermissionIds);
            Assert.Equal(0, await service.SynchronizePolicyAccountsByInternalIdAsync(personId, "Alta Agile sin accesos",
                reconciliationScope: emptyScope));
            Assert.Equal(0, await service.SynchronizePolicyAccountsByInternalIdAsync(personId, "Delta vacío",
                affectedTechnicalPermissionIds: []));
            db.ChangeTracker.Clear();
            Assert.Equal(baselineTasks, await db.AccessRemediationTasks.CountAsync());
            Assert.Equal(baselineRecipients, await db.ApplicationConnectorAccountRecipients.CountAsync());

            var permission = await db.TechnicalPermissions.SingleAsync(x => x.Code == "AD - TRNN_PTCAJE");
            await EnsureScenarioRecipientAsync(db, account.Id, permission.Id);
            var connector = await db.Connectors.SingleAsync(x => x.Id == permission.ConnectorId);
            var technicalConnection = await db.TechnicalConnections.SingleAsync(x => x.Id == connector.TechnicalConnectionId);
            technicalConnection.Type = TechnicalConnectionTypes.ActiveDirectoryLdap;
            connector.SupportsRemediation = true;
            connector.ReadOnlyMode = false;
            db.AgileStructureRoleTechnicalPermissions.Add(new AgileStructureRoleTechnicalPermission
            {
                AgileStructureRoleConfigurationId = configuration.Id, TechnicalPermissionId = permission.Id
            });
            await db.SaveChangesAsync();
            var scope = await scopeService.ForAgileAssignmentsAsync(personId, [assignment.Id], default);
            Assert.Contains(permission.Id, scope.TechnicalPermissionIds);
            var excludedPermission = await db.TechnicalPermissions.SingleAsync(x => x.Code == "AD - 452_Intranet");
            var removedChapter = new AgileChapter { Code = "SCOPE-REMOVED", Name = "Chapter eliminado", Status = "Activo" };
            db.Add(removedChapter);
            await db.SaveChangesAsync();
            var removedConfiguration = new AgileStructureRoleConfiguration
            {
                ChapterId = removedChapter.Id, StructureType = "Chapter", AgileRoleId = role.Id, Status = "Activo"
            };
            var removedAssignment = new PersonAgileRoleAssignment
            {
                PersonId = personId, ChapterId = removedChapter.Id, StructureType = "Chapter",
                AgileRoleId = role.Id, Status = "Removido", AssignmentMode = "Permanente",
                IsDeleted = true, DeletedAt = DateTimeOffset.UtcNow
            };
            db.AddRange(removedConfiguration, removedAssignment);
            await db.SaveChangesAsync();
            db.AgileStructureRoleTechnicalPermissions.Add(new AgileStructureRoleTechnicalPermission
            {
                AgileStructureRoleConfigurationId = removedConfiguration.Id,
                TechnicalPermissionId = excludedPermission.Id
            });
            await db.SaveChangesAsync();
            foreach (var source in new[]
                     {
                         (Type: "PersonAgileRoleAssignment", Id: assignment.Id),
                         (Type: "AgileStructureRoleConfiguration", Id: configuration.Id),
                         (Type: "AgileRole", Id: role.Id)
                     })
            {
                var activationScope = await scopeService.ForAgileActivationAsync(personId, source.Type, source.Id, default);
                Assert.Equal(scope.RequestedTechnicalRoleIds.Order(), activationScope.RequestedTechnicalRoleIds.Order());
                Assert.Equal(scope.TechnicalPermissionIds.Order(), activationScope.TechnicalPermissionIds.Order());
                Assert.DoesNotContain(excludedPermission.Id, activationScope.TechnicalPermissionIds);
            }
            var missingActivationScope = await scopeService.ForAgileActivationAsync(
                personId, "PersonAgileRoleAssignment", long.MaxValue, default);
            Assert.Empty(missingActivationScope.RequestedTechnicalRoleIds);
            Assert.Empty(missingActivationScope.TechnicalRoleIds);
            Assert.Empty(missingActivationScope.TechnicalPermissionIds);
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                scopeService.ForAgileActivationAsync(personId, "FuenteAgileDesconocida", assignment.Id, default));
            var existingIds = await db.AccessRemediationTasks.Select(x => x.Id).ToArrayAsync();
            var activationQueue = new ExecutionQueueItem
            {
                QueueName = "iam-access", JobType = ExecutionQueueTypes.AccessModelReconciliation,
                EntityType = $"AgileActivation:PersonAgileRoleAssignment:{DateTime.UtcNow.Ticks}",
                EntityId = assignment.Id, Status = "Running", PayloadJson = "{}"
            };
            db.Add(activationQueue);
            await db.SaveChangesAsync();
            var activationImpact = new AccessImpactService(db, new NullAuditWriter(),
                new EffectiveAccessCalculationService(db), new PassThroughSecretProtector(), service);
            var missingScope = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                activationImpact.ReconcilePersonAccessByInternalIdAsync(personId,
                    new AccessImpactRequest(true, false, "No debe reconstruir un alcance ausente",
                        InternalOriginExecutionQueueItemId: activationQueue.Id)));
            Assert.Contains("no conserva su alcance", missingScope.Message, StringComparison.Ordinal);
            Assert.Equal(existingIds.Length, await db.AccessRemediationTasks.CountAsync());
            activationQueue.Status = ExecutionQueueStatuses.Queued;
            await db.SaveChangesAsync();
            var frozenActivationScope = await new PolicyAccessReconciliationScopeMaterializer(db).MaterializeAsync(
                await scopeService.ForAgileActivationAsync(personId, nameof(PersonAgileRoleAssignment), assignment.Id, default), default);
            frozenActivationScope = frozenActivationScope with
            {
                ReconcileRemovedTargets = false,
                RemovedRequestedTechnicalRoleIds = [], RemovedTechnicalRoleIds = [], RemovedTechnicalPermissionIds = [],
                GrantTechnicalRoleIds = frozenActivationScope.TechnicalRoleIds,
                GrantTechnicalPermissionIds = frozenActivationScope.TechnicalPermissionIds
            };
            activationQueue.ResultJson = new PolicyAccessReconciliationCheckpoint(activationQueue.EntityType, assignment.Id,
                new Dictionary<long, PolicyAccessReconciliationScope> { [personId] = frozenActivationScope }).Write(activationQueue.ResultJson);
            await db.SaveChangesAsync();
            activationQueue.Status = ExecutionQueueStatuses.Running;
            await db.SaveChangesAsync();
            await activationImpact.ReconcilePersonAccessByInternalIdAsync(personId,
                new AccessImpactRequest(true, false, "Inicio de vigencia Agile acotado",
                    InternalOriginExecutionQueueItemId: activationQueue.Id));
            db.ChangeTracker.Clear();
            var newTasks = await db.AccessRemediationTasks.Where(x => !existingIds.Contains(x.Id)).ToListAsync();
            Assert.NotEmpty(newTasks);
            Assert.All(newTasks.Where(x => x.TechnicalPermissionId.HasValue || x.TechnicalRoleId.HasValue),
                x => { Assert.Equal(permission.Id, x.TechnicalPermissionId); Assert.Null(x.TechnicalRoleId); });
            var taskCount = await db.AccessRemediationTasks.CountAsync();
            await service.SynchronizePolicyAccountsByInternalIdAsync(personId, "Reintento del alta Agile", reconciliationScope: scope);
            Assert.Equal(taskCount, await db.AccessRemediationTasks.CountAsync());

            var storedAssignment = await db.PersonAgileRoleAssignments.SingleAsync(x => x.Id == assignment.Id);
            storedAssignment.Status = "Removido";
            storedAssignment.RemovalRequestedAt = DateTimeOffset.UtcNow;
            storedAssignment.RemovalCompletedAt = DateTimeOffset.UtcNow;
            storedAssignment.IsDeleted = true;
            storedAssignment.DeletedAt = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync();
            existingIds = await db.AccessRemediationTasks.Select(x => x.Id).ToArrayAsync();
            scope = await scopeService.ForAgileAssignmentsAsync(personId, [assignment.Id], default);
            await service.SynchronizePolicyAccountsByInternalIdAsync(personId, "Baja Agile acotada", reconciliationScope: scope);
            db.ChangeTracker.Clear();
            newTasks = await db.AccessRemediationTasks.Where(x => !existingIds.Contains(x.Id)).ToListAsync();
            Assert.Contains(newTasks, x => x.TechnicalPermissionId == permission.Id && x.RemediationType == "GovernedPermissionRevoke");
            Assert.All(newTasks.Where(x => x.TechnicalPermissionId.HasValue || x.TechnicalRoleId.HasValue),
                x => Assert.Equal(permission.Id, x.TechnicalPermissionId));
            Assert.False(await db.AccountTechnicalPermissionAssignments.AnyAsync(x =>
                x.AccountId == account.Id && x.TechnicalPermissionId == permission.Id
                && x.ObservedState == TechnicalAccessAssignmentStates.Present));

            // Un contenedor lógico puede producir tanto un Rol ejecutable como un permiso.
            var permissionResource = await db.TechnicalAccessResources.SingleAsync(x => x.Id == permission.TechnicalAccessResourceId);
            var roleResource = new TechnicalAccessResource
            {
                Code = "SCOPE-ROLE-RESOURCE", TechnicalConnectionId = connector.TechnicalConnectionId,
                ResourceType = permissionResource.ResourceType, ExternalReference = "QA_SCOPE_ROLE",
                ExternalReferenceType = permissionResource.ExternalReferenceType,
                ExternalScope = permissionResource.ExternalScope
            };
            db.Add(roleResource);
            await db.SaveChangesAsync();
            var physicalRole = new TechnicalRole
            {
                Code = "SCOPE-PHYSICAL", Name = "Rol físico del alcance", ConnectorId = connector.Id,
                BusinessApplicationId = permission.BusinessApplicationId,
                TechnicalAccessResourceId = roleResource.Id, Action = permission.Action,
                AccessMechanismId = permission.AccessMechanismId,
                MaterializationMode = TechnicalRoleMaterializationModes.PlatformEntitlement,
                DefaultTargetScope = TechnicalRoleOperationTargetScopes.RoleOnly
            };
            var container = new TechnicalRole
            {
                Code = "SCOPE-CONTAINER", Name = "Contenedor del alcance"
            };
            var otherChapter = new AgileChapter { Code = "SCOPE-OTHER", Name = "Otra justificación", Status = "Activo" };
            db.AddRange(physicalRole, container, otherChapter);
            await db.SaveChangesAsync();
            db.TechnicalRoleCompositions.Add(new TechnicalRoleComposition
            {
                ReceivingTechnicalRoleId = container.Id, ContributingTechnicalRoleId = physicalRole.Id
            });
            db.TechnicalRolePermissions.Add(new TechnicalRolePermission
            {
                TechnicalRoleId = container.Id, TechnicalPermissionId = permission.Id
            });
            foreach (var operation in new[] { "Query", "Grant", "Revoke", "Verify" })
                db.Add(new TechnicalRoleOperation
                {
                    TechnicalRoleId = physicalRole.Id, OperationType = operation,
                    ConfigurationSource = TechnicalRoleOperationConfigurationSources.Override,
                    ExecutionMode = TechnicalPermissionExecutionModes.Automatic
                });
            var otherConfiguration = new AgileStructureRoleConfiguration
            {
                ChapterId = otherChapter.Id, StructureType = "Chapter", AgileRoleId = role.Id, Status = "Activo"
            };
            var firstAssignment = new PersonAgileRoleAssignment
            {
                PersonId = personId, ChapterId = chapter.Id, StructureType = "Chapter",
                AgileRoleId = role.Id, Status = "Activo", AssignmentMode = "Permanente"
            };
            var otherAssignment = new PersonAgileRoleAssignment
            {
                PersonId = personId, ChapterId = otherChapter.Id, StructureType = "Chapter",
                AgileRoleId = role.Id, Status = "Activo", AssignmentMode = "Permanente"
            };
            db.AddRange(otherConfiguration, firstAssignment, otherAssignment);
            await db.SaveChangesAsync();
            db.AgileStructureRoleTechnicalRoles.AddRange(
                new AgileStructureRoleTechnicalRole { AgileStructureRoleConfigurationId = configuration.Id, TechnicalRoleId = container.Id },
                new AgileStructureRoleTechnicalRole { AgileStructureRoleConfigurationId = otherConfiguration.Id, TechnicalRoleId = container.Id });
            await db.SaveChangesAsync();
            existingIds = await db.AccessRemediationTasks.Select(x => x.Id).ToArrayAsync();
            scope = await scopeService.ForAgileAssignmentsAsync(personId, [firstAssignment.Id], default);
            await service.SynchronizePolicyAccountsByInternalIdAsync(personId, "Alta de contenedor Agile", reconciliationScope: scope);
            db.ChangeTracker.Clear();
            newTasks = await db.AccessRemediationTasks.Where(x => !existingIds.Contains(x.Id)).ToListAsync();
            Assert.Contains(newTasks, x => x.TechnicalRoleId == physicalRole.Id && x.RemediationType == "GovernedRoleGrant");
            Assert.All(newTasks.Where(x => x.TechnicalPermissionId.HasValue || x.TechnicalRoleId.HasValue),
                x => Assert.True(x.TechnicalRoleId == physicalRole.Id || x.TechnicalPermissionId == permission.Id));
            var technicalAssignment = await db.AccountTechnicalRoleAssignments.SingleAsync(x =>
                x.AccountId == account.Id && x.TechnicalRoleId == physicalRole.Id);
            Assert.Equal(2, await db.AccountTechnicalRoleAssignmentSources.CountAsync(x =>
                x.AccountTechnicalRoleAssignmentId == technicalAssignment.Id && x.ClosedAt == null));
            var roleHistoryScope = await scopeService.ForTechnicalRoleAsync(personId, physicalRole.Id, default);
            Assert.Contains(physicalRole.Id, roleHistoryScope.TechnicalRoleIds);
            Assert.DoesNotContain(permission.Id, roleHistoryScope.TechnicalPermissionIds);
            db.TechnicalRolePermissions.RemoveRange(await db.TechnicalRolePermissions
                .Where(x => x.TechnicalRoleId == container.Id && x.TechnicalPermissionId == permission.Id).ToArrayAsync());
            db.AgileStructureRoleTechnicalPermissions.RemoveRange(await db.AgileStructureRoleTechnicalPermissions
                .Where(x => x.AgileStructureRoleConfigurationId == configuration.Id && x.TechnicalPermissionId == permission.Id).ToArrayAsync());
            var roleQueue = new ExecutionQueueItem
            {
                QueueName = "iam-access", JobType = ExecutionQueueTypes.RoleModelApplication,
                EntityType = "TechnicalRole", EntityId = container.Id, Status = ExecutionQueueStatuses.Queued
            };
            db.Add(roleQueue);
            await db.SaveChangesAsync();
            var frozenRoleScope = await new PolicyAccessReconciliationScopeMaterializer(db).MaterializeAsync(
                await scopeService.ForTechnicalRoleAsync(personId, container.Id, default), default);
            roleQueue.ResultJson = new PolicyAccessReconciliationCheckpoint(roleQueue.EntityType, container.Id,
                new Dictionary<long, PolicyAccessReconciliationScope> { [personId] = frozenRoleScope }).Write(roleQueue.ResultJson);
            await db.SaveChangesAsync();
            roleQueue.Status = ExecutionQueueStatuses.Running;
            await db.SaveChangesAsync();
            var roleImpact = new AccessImpactService(db, new NullAuditWriter(), new EffectiveAccessCalculationService(db),
                new PassThroughSecretProtector(), service);
            existingIds = await db.AccessRemediationTasks.Select(x => x.Id).ToArrayAsync();
            await roleImpact.ReconcilePersonAccessByInternalIdAsync(personId,
                new AccessImpactRequest(true, false, "Reaplicación de composición técnica",
                    InternalOriginExecutionQueueItemId: roleQueue.Id,
                    ReconciliationScope: new([container.Id], [], [])));
            db.ChangeTracker.Clear();
            var roleModelCausedTaskIds = db.Set<AccessRemediationTaskOrigin>()
                .Where(x => !x.IsDeleted && x.ExecutionQueueItemId == roleQueue.Id).Select(x => x.AccessRemediationTaskId);
            Assert.True(await db.AccessRemediationTasks.AnyAsync(x => roleModelCausedTaskIds.Contains(x.Id)
                && x.TechnicalPermissionId == permission.Id && x.RemediationType == "GovernedPermissionRevoke"));
            storedAssignment = await db.PersonAgileRoleAssignments.SingleAsync(x => x.Id == firstAssignment.Id);
            storedAssignment.Status = "Removido";
            storedAssignment.RemovalRequestedAt = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync();
            scope = await scopeService.ForAgileAssignmentsAsync(personId, [firstAssignment.Id], default);
            await service.SynchronizePolicyAccountsByInternalIdAsync(personId, "Conservar otra justificación Agile", reconciliationScope: scope);
            db.ChangeTracker.Clear();
            Assert.False(await db.AccessRemediationTasks.AnyAsync(x => x.TechnicalRoleId == physicalRole.Id
                && x.RemediationType == "GovernedRoleRevoke"));
            Assert.Equal(TechnicalAccessAssignmentStates.Present,
                (await db.AccountTechnicalRoleAssignments.SingleAsync(x => x.Id == technicalAssignment.Id)).DesiredState);
            storedAssignment = await db.PersonAgileRoleAssignments.SingleAsync(x => x.Id == otherAssignment.Id);
            storedAssignment.Status = "Removido";
            storedAssignment.RemovalRequestedAt = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync();
            scope = await scopeService.ForAgileAssignmentsAsync(personId, [otherAssignment.Id], default);
            await service.SynchronizePolicyAccountsByInternalIdAsync(personId, "Retirar última justificación Agile", reconciliationScope: scope);
            db.ChangeTracker.Clear();
            Assert.True(await db.AccessRemediationTasks.AnyAsync(x => x.TechnicalRoleId == physicalRole.Id
                && x.RemediationType == "GovernedRoleRevoke"));

            var formalAssignmentId = await db.PersonOrganizationalAssignments
                .Where(x => x.PersonId == personId && !x.IsDeleted).Select(x => x.Id).FirstAsync();
            var formalScope = await scopeService.ForOrganizationalAssignmentAsync(personId, formalAssignmentId, default);
            Assert.NotEmpty(formalScope.TechnicalPermissionIds);
            Assert.DoesNotContain(container.Id, formalScope.RequestedTechnicalRoleIds);
            Assert.DoesNotContain(physicalRole.Id, formalScope.TechnicalRoleIds);

            var laborRole = new LaborRole { Code = "SCOPE-LABOR", Name = "Rol Laboral del alcance" };
            db.Add(laborRole);
            await db.SaveChangesAsync();
            var additional = new PersonAdditionalLaborRoleAssignment { PersonId = personId, LaborRoleId = laborRole.Id };
            db.AddRange(additional, new LaborRoleTechnicalPermissionRequirement { LaborRoleId = laborRole.Id, TechnicalPermissionId = permission.Id });
            await db.SaveChangesAsync();
            scope = await scopeService.ForAdditionalLaborRoleAsync(personId, additional.Id, laborRole.Id, default);
            Assert.Equal(new[] { permission.Id }, scope.TechnicalPermissionIds);
            Assert.DoesNotContain(permission.Id,
                (await scopeService.ForOrganizationalAssignmentAsync(personId, formalAssignmentId, default)).TechnicalPermissionIds);
            additional.PersonOrganizationalAssignmentId = formalAssignmentId;
            await db.SaveChangesAsync();
            Assert.Contains(permission.Id,
                (await scopeService.ForOrganizationalAssignmentAsync(personId, formalAssignmentId, default)).TechnicalPermissionIds);
            existingIds = await db.AccessRemediationTasks.Select(x => x.Id).ToArrayAsync();
            await service.SynchronizePolicyAccountsByInternalIdAsync(personId, "Alta adicional acotada", reconciliationScope: scope);
            db.ChangeTracker.Clear();
            newTasks = await db.AccessRemediationTasks.Where(x => !existingIds.Contains(x.Id)).ToListAsync();
            Assert.Contains(newTasks, x => x.TechnicalPermissionId == permission.Id && x.RemediationType == "GovernedPermissionGrant");
            Assert.All(newTasks.Where(x => x.TechnicalPermissionId.HasValue || x.TechnicalRoleId.HasValue),
                x => Assert.Equal(permission.Id, x.TechnicalPermissionId));
            var storedAdditional = await db.PersonAdditionalLaborRoleAssignments.SingleAsync(x => x.Id == additional.Id);
            storedAdditional.IsDeleted = true;
            await db.SaveChangesAsync();
            await service.SynchronizePolicyAccountsByInternalIdAsync(personId, "Baja adicional acotada",
                reconciliationScope: scope with { ReconcileRemovedTargets = true });
            await AssertFormalRelationshipScopeSurvivesDeletionAsync(db, service, personId, formalAssignmentId, laborRole.Id, permission.Id);

            // El vencimiento debe poder reintentarse si falla la generación de trabajo.
            db.ChangeTracker.Clear();
            var recipientId = await db.AccountTechnicalRoleAssignments.Where(x => x.Id == technicalAssignment.Id)
                .Select(x => x.ApplicationConnectorAccountRecipientId).SingleAsync();
            var stateService = new TechnicalAccessAssignmentStateService(db);
            await stateService.SynchronizeRoleJustificationsAsync(account.Id, recipientId, physicalRole.Id,
                [TechnicalAccessAssignmentSourceContext.Justification(TechnicalAccessAssignmentSourceTypes.Certification,
                    "scope-sql-expiration", "Fuente temporal de prueba", validUntil: DateTimeOffset.UtcNow.AddDays(1))],
                "Prueba de vencimiento");
            await db.SaveChangesAsync();
            var expiringSource = await db.AccountTechnicalRoleAssignmentSources.SingleAsync(x => x.SourceReference == "scope-sql-expiration");
            expiringSource.ValidUntil = DateTimeOffset.UtcNow.AddMinutes(-1);
            await db.SaveChangesAsync();
            var failingService = new ApplicationConnectorAccountRecipientAccessService(db, new FailingScopeCalculation(),
                new AccessGovernancePolicyService(db), new NullAuditWriter());
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                new AccountTechnicalPermissionAssignmentExpirationService(db, failingService).DiscoverDueAsync(DateTimeOffset.UtcNow));
            db.ChangeTracker.Clear();
            Assert.Null((await db.AccountTechnicalRoleAssignmentSources.SingleAsync(x => x.Id == expiringSource.Id)).ClosedAt);
            Assert.Equal(TechnicalAccessAssignmentSourceStatuses.Active,
                (await db.AccountTechnicalRoleAssignmentSources.SingleAsync(x => x.Id == expiringSource.Id)).Status);
            existingIds = await db.AccessRemediationTasks.Select(x => x.Id).ToArrayAsync();
            await new AccountTechnicalPermissionAssignmentExpirationService(db, service).DiscoverDueAsync(DateTimeOffset.UtcNow);
            db.ChangeTracker.Clear();
            Assert.NotNull((await db.AccountTechnicalRoleAssignmentSources.SingleAsync(x => x.Id == expiringSource.Id)).ClosedAt);
            newTasks = await db.AccessRemediationTasks.Where(x => !existingIds.Contains(x.Id)).ToListAsync();
            Assert.All(newTasks.Where(x => x.TechnicalPermissionId.HasValue || x.TechnicalRoleId.HasValue),
                x => { Assert.Equal(physicalRole.Id, x.TechnicalRoleId); Assert.Null(x.TechnicalPermissionId); });

            await AssertLaborRoleDeltaIncludesPhysicalRolesAsync(db, service, personId, physicalRole.Id, physicalRole.PublicId);
            db.SystemParameters.Add(Parameter("AccessModelChange.ReconcileAllAccessForAffectedPersons", "true"));
            await db.SaveChangesAsync();
            existingIds = await db.AccessRemediationTasks.Select(x => x.Id).ToArrayAsync();
            await service.SynchronizePolicyAccountsByInternalIdAsync(personId, "Un parámetro anterior no amplía el alcance vacío", reconciliationScope: emptyScope);
            db.ChangeTracker.Clear();
            Assert.False(await db.AccessRemediationTasks.AnyAsync(x => !existingIds.Contains(x.Id)));
            await service.SynchronizePolicyAccountsByInternalIdAsync(personId, "Sincronización completa explícita");
            db.ChangeTracker.Clear();
            Assert.True(await db.AccessRemediationTasks.AnyAsync(x => !existingIds.Contains(x.Id)
                && x.TechnicalPermissionId.HasValue && x.TechnicalPermissionId != permission.Id));
        }
        finally
        {
            if (!databaseName.StartsWith(prefix, StringComparison.Ordinal)
                || !Guid.TryParseExact(databaseName[prefix.Length..], "N", out _))
                throw new InvalidOperationException("El nombre de la base temporal de prueba no es seguro.");
            await using var cleanup = new SataxisDbContext(options);
            await cleanup.Database.EnsureDeletedAsync();
        }
    }

    private sealed class FailingScopeCalculation : IEffectiveAccessCalculationService
    {
        public Task<EffectiveAccessCalculation?> CalculateAsync(long personId, DateTimeOffset effectiveAt,
            CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("Fallo controlado de reconciliación para comprobar rollback SQL.");
    }
}
