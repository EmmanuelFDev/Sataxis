using Microsoft.EntityFrameworkCore;
using System.Text.Json;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Application.TechnicalAccess;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Batch;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;
using SATAxis.Infrastructure.Persistence;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed partial class TestDataScenarioIntegrationTests
{
    [LiveSqlServerFact]
    [Trait("Category", "LiveConnector")]
    public Task TechnicalActivationAndDeactivationFreezeOnlyTheirPhysicalTargetsSql()
        => WithAccessImpactSqlFixtureAsync(async fixture =>
        {
            await fixture.TestData.LoadAsync("Activación técnica acotada en SQL aislado");
            var db = fixture.Db;
            var actor = new TestCurrentSysUserService
            { SysUserPublicId = await db.SysUsers.Where(x => x.Username == "admin").Select(x => x.PublicId).SingleAsync() };
            var tasks = new AccessChangeTaskApplicationService(db, actor);
            var service = new TechnicalAccessModelService(db, new TechnicalAccessCatalogService(db),
                new NullAuditWriter(), tasks, new AccessImpactPopulationQuery(db));
            var person = new Person { EmployeeNumber = "PRUEBA-ESTADO-TECNICO", FirstName = "Persona", LastName = "Estado técnico" };
            var laborRole = new LaborRole { Code = "PRUEBA-ESTADO-TECNICO", Name = "Estado técnico acotado" };
            db.AddRange(person, laborRole);
            await db.SaveChangesAsync();
            db.Add(new PersonAdditionalLaborRoleAssignment { PersonId = person.Id, LaborRoleId = laborRole.Id });
            await db.SaveChangesAsync();
            var sqlPermission = await db.TechnicalPermissions.AsNoTracking().FirstAsync(x => !x.IsDeleted && x.Status == "Active");
            var sampleResource = await db.TechnicalAccessResources.AsNoTracking().SingleAsync(x => x.Id == sqlPermission.TechnicalAccessResourceId);
            var resource = new TechnicalAccessResource
            {
                Code = "PRUEBA_ESTADO_FISICO",
                TechnicalConnectionId = sampleResource.TechnicalConnectionId, BusinessApplicationId = sqlPermission.BusinessApplicationId,
                ResourceType = sampleResource.ResourceType,
                ExternalReference = "PRUEBA_ESTADO_FISICO",
                ExternalReferenceType = "SamAccountName", ExternalScope = sampleResource.ExternalScope
            };
            db.Add(resource);
            await db.SaveChangesAsync();
            db.Add(new TechnicalRole
            {
                Code = "PRUEBA_ESTADO_FISICO", Name = "Rol físico de estado", Status = "Active",
                ConnectorId = sqlPermission.ConnectorId, BusinessApplicationId = sqlPermission.BusinessApplicationId,
                Action = sqlPermission.Action, AccessRight = sqlPermission.AccessRight,
                AccessMechanismId = sqlPermission.AccessMechanismId,
                TechnicalAccessResourceId = resource.Id, MaterializationMode = TechnicalRoleMaterializationModes.PlatformEntitlement,
                DefaultTargetScope = TechnicalRoleOperationTargetScopes.RoleOnly
            });
            await db.SaveChangesAsync();
            foreach (var mode in new[] { TechnicalRoleMaterializationModes.LogicalContainer, TechnicalRoleMaterializationModes.PlatformEntitlement })
            {
                var root = await db.TechnicalRoles.AsNoTracking().FirstAsync(x => !x.IsDeleted && x.Status == "Active"
                    && x.MaterializationMode == mode);
                db.Add(new LaborRoleTechnicalRoleRequirement { LaborRoleId = laborRole.Id, TechnicalRoleId = root.Id });
                await db.SaveChangesAsync();
                var physical = await new PolicyAccessReconciliationScopeMaterializer(db).MaterializeAsync(new([root.Id], [], []), default);
                Assert.NotEmpty(physical.TechnicalRoleIds.Concat(physical.TechnicalPermissionIds));
                foreach (var status in new[] { "Inactive", "Active" })
                {
                    var saved = await service.SaveTechnicalRoleAsync(root.PublicId,
                        RoleDefinition((await service.GetTechnicalRoleAsync(root.PublicId))!) with { Status = status });
                    var queue = await db.ExecutionQueueItems.SingleAsync(x => x.PublicId == saved.ModelChangeTaskId);
                    Assert.Equal(status == "Active"
                        ? ExecutionOperationTypes.Activate
                        : ExecutionOperationTypes.Deactivate, queue.OperationType);
                    queue.Status = ExecutionQueueStatuses.Running;
                    await db.SaveChangesAsync();
                    if (queue.OperationType == ExecutionOperationTypes.Activate)
                        await service.PrepareActivationPopulationCheckpointByInternalTaskIdAsync(queue.Id);
                    await service.ApplyProposedModelByInternalTaskIdAsync(queue.Id);
                    db.ChangeTracker.Clear();
                    queue = await db.ExecutionQueueItems.SingleAsync(x => x.Id == queue.Id);
                    var scope = (await ModelReconciliationCheckpointReader.ReadAsync(db, queue, default))!.PersonScopes[person.Id];
                    Assert.Equal(physical.TechnicalRoleIds.Order(), scope.TechnicalRoleIds.Order());
                    Assert.Equal(physical.TechnicalPermissionIds.Order(), scope.TechnicalPermissionIds.Order());
                    Assert.Equal((status == "Active" ? physical.TechnicalRoleIds : []).Order(), scope.GrantTechnicalRoleIds!.Order());
                    Assert.Equal((status == "Active" ? physical.TechnicalPermissionIds : []).Order(), scope.GrantTechnicalPermissionIds!.Order());
                    Assert.Equal((status == "Inactive" ? physical.TechnicalRoleIds : []).Order(), scope.RemovedTechnicalRoleIds!.Order());
                    Assert.Equal((status == "Inactive" ? physical.TechnicalPermissionIds : []).Order(), scope.RemovedTechnicalPermissionIds!.Order());
                    queue.Status = ExecutionQueueStatuses.Completed;
                    await db.SaveChangesAsync();
                }
            }
            var permission = await db.TechnicalPermissions.AsNoTracking().FirstAsync(x => !x.IsDeleted && x.Status == "Active");
            db.Add(new LaborRoleTechnicalPermissionRequirement { LaborRoleId = laborRole.Id, TechnicalPermissionId = permission.Id });
            await db.SaveChangesAsync();
            foreach (var status in new[] { "Inactive", "Active" })
            {
                var saved = await service.SaveTechnicalPermissionAsync(permission.PublicId,
                    PermissionDefinition((await service.GetTechnicalPermissionAsync(permission.PublicId))!) with { Status = status });
                var queue = await db.ExecutionQueueItems.SingleAsync(x => x.PublicId == saved.ModelChangeTaskId);
                Assert.Equal(status == "Active"
                    ? ExecutionOperationTypes.Activate
                    : ExecutionOperationTypes.Deactivate, queue.OperationType);
                queue.Status = ExecutionQueueStatuses.Running;
                await db.SaveChangesAsync();
                if (queue.OperationType == ExecutionOperationTypes.Activate)
                    await service.PrepareActivationPopulationCheckpointByInternalTaskIdAsync(queue.Id);
                await service.ApplyProposedModelByInternalTaskIdAsync(queue.Id);
                db.ChangeTracker.Clear();
                queue = await db.ExecutionQueueItems.SingleAsync(x => x.Id == queue.Id);
                var scope = (await ModelReconciliationCheckpointReader.ReadAsync(db, queue, default))!.PersonScopes[person.Id];
                Assert.Empty(scope.TechnicalRoleIds);
                Assert.Equal(new[] { permission.Id }, scope.TechnicalPermissionIds);
                Assert.Equal(status == "Active" ? new[] { permission.Id } : [], scope.GrantTechnicalPermissionIds!);
                Assert.Equal(status == "Inactive" ? new[] { permission.Id } : [], scope.RemovedTechnicalPermissionIds!);
                queue.Status = ExecutionQueueStatuses.Completed;
                await db.SaveChangesAsync();
            }
        });

    [LiveSqlServerFact]
    [Trait("Category", "LiveConnector")]
    public Task TechnicalRoleCompositionFreezesOnlyAddedTargetsAndItsPopulationOnRetry()
        => WithAccessImpactSqlFixtureAsync(async fixture =>
        {
            await fixture.TestData.LoadAsync("Alcance físico de composición técnica sin acceso externo");
            var db = fixture.Db;
            var actor = new TestCurrentSysUserService
            {
                SysUserPublicId = await db.SysUsers.Where(x => x.Username == "admin").Select(x => x.PublicId).SingleAsync()
            };
            var tasks = new AccessChangeTaskApplicationService(db, actor);
            var service = new TechnicalAccessModelService(db, new TechnicalAccessCatalogService(db),
                new NullAuditWriter(), tasks, new AccessImpactPopulationQuery(db));
            var personId = await db.PersonOrganizationalAssignments.Select(x => x.PersonId).FirstAsync();
            var expected = (await new EffectiveAccessCalculationService(db).CalculateAsync(personId, DateTimeOffset.UtcNow))!
                .Permissions.Select(x => x.AccessId).ToArray();
            var added = await db.TechnicalPermissions.AsNoTracking().FirstAsync(p => !p.IsDeleted && p.Status == "Active"
                && !expected.Contains(p.Id)
                && db.TechnicalPermissions.Any(other => !other.IsDeleted && other.Status == "Active" && other.Id != p.Id
                    && other.BusinessApplicationId == p.BusinessApplicationId && other.ConnectorId == p.ConnectorId));
            var unchanged = await db.TechnicalPermissions.AsNoTracking().FirstAsync(p => !p.IsDeleted && p.Status == "Active"
                && p.Id != added.Id && p.BusinessApplicationId == added.BusinessApplicationId && p.ConnectorId == added.ConnectorId);
            var root = new TechnicalRole { Code = "PRUEBA-COMPOSICION-ROOT", Name = "Contenedor de composición acotada",
                MaterializationMode = TechnicalRoleMaterializationModes.LogicalContainer, Status = "Active" };
            db.Add(root);
            await db.SaveChangesAsync();
            db.Add(new TechnicalRolePermission { TechnicalRoleId = root.Id, TechnicalPermissionId = unchanged.Id });
            var laborRole = new LaborRole { Code = "PRUEBA-COMPOSICION-FISICA", Name = "Composición técnica acotada" };
            db.Add(laborRole);
            await db.SaveChangesAsync();
            db.AddRange(new LaborRoleTechnicalRoleRequirement { LaborRoleId = laborRole.Id, TechnicalRoleId = root.Id },
                new PersonAdditionalLaborRoleAssignment { LaborRoleId = laborRole.Id, PersonId = personId });
            await db.SaveChangesAsync();
            var current = (await service.GetTechnicalRoleAsync(root.PublicId))!;
            var definition = RoleDefinition(current);
            var saved = await service.SaveTechnicalRoleAsync(root.PublicId, definition with
                { TechnicalPermissionIds = (definition.TechnicalPermissionIds ?? []).Append(added.PublicId).ToArray() });
            var queue = await db.ExecutionQueueItems.SingleAsync(x => x.PublicId == saved.ModelChangeTaskId);
            queue.Status = ExecutionQueueStatuses.Running;
            await db.SaveChangesAsync();
            var appliedPeople = await service.ApplyProposedModelByInternalTaskIdAsync(queue.Id);
            db.ChangeTracker.Clear();
            var frozenJson = (await new ExecutionQueueService(db).GetByInternalIdAsync(queue.Id))!.ResultJson;
            var checkpoint = PolicyAccessReconciliationCheckpoint.Read(frozenJson)!;
            Assert.Contains(personId, checkpoint.PersonScopes.Keys);
            Assert.Equal(appliedPeople.Order(), checkpoint.PersonScopes.Keys.Order());
            Assert.All(checkpoint.PersonScopes.Values, scope =>
            {
                Assert.Empty(scope.RequestedTechnicalRoleIds);
                Assert.Equal(new[] { added.Id }, scope.GrantTechnicalPermissionIds);
                Assert.Empty(scope.RemovedTechnicalPermissionIds!);
                Assert.Empty(scope.GrantTechnicalRoleIds!);
            });
            var laterPerson = new Person { EmployeeNumber = "PRUEBA-PERSONA-POSTERIOR",
                FirstName = "Persona", LastName = "Posterior", EmploymentStatus = "Active" };
            db.Add(laterPerson);
            await db.SaveChangesAsync();
            db.Add(new PersonAdditionalLaborRoleAssignment { PersonId = laterPerson.Id, LaborRoleId = laborRole.Id });
            await db.SaveChangesAsync();
            var retryPeople = await service.ApplyProposedModelByInternalTaskIdAsync(queue.Id);
            db.ChangeTracker.Clear();
            Assert.Equal(appliedPeople.Order(), retryPeople.Order());
            Assert.DoesNotContain(laterPerson.Id, retryPeople);
            Assert.Equal(frozenJson, (await new ExecutionQueueService(db).GetByInternalIdAsync(queue.Id))!.ResultJson);
            queue = await db.ExecutionQueueItems.SingleAsync(x => x.Id == queue.Id);
            queue.Status = ExecutionQueueStatuses.Completed;
            await db.SaveChangesAsync();
            var forRename = (await service.GetTechnicalRoleAsync(root.PublicId))!;
            var renamed = await service.SaveTechnicalRoleAsync(root.PublicId,
                RoleDefinition(forRename) with { Name = forRename.Name + " renombrado" });
            var renameQueue = await db.ExecutionQueueItems.SingleAsync(x => x.PublicId == renamed.ModelChangeTaskId);
            renameQueue.Status = ExecutionQueueStatuses.Running;
            await db.SaveChangesAsync();
            var renamedPeople = await service.ApplyProposedModelByInternalTaskIdAsync(renameQueue.Id);
            db.ChangeTracker.Clear();
            var frozenRenameJson = (await new ExecutionQueueService(db).GetByInternalIdAsync(renameQueue.Id))!.ResultJson;
            var renameCheckpoint = PolicyAccessReconciliationCheckpoint.Read(frozenRenameJson)!;
            Assert.Empty(renamedPeople);
            Assert.Empty(renameCheckpoint.PersonScopes);
            Assert.Empty(await service.ApplyProposedModelByInternalTaskIdAsync(renameQueue.Id));
            Assert.Equal(frozenRenameJson, (await new ExecutionQueueService(db).GetByInternalIdAsync(renameQueue.Id))!.ResultJson);

            renameQueue = await db.ExecutionQueueItems.SingleAsync(x => x.Id == renameQueue.Id);
            renameQueue.Status = ExecutionQueueStatuses.Completed;
            await db.SaveChangesAsync();
            var permission = (await service.GetTechnicalPermissionAsync(added.PublicId))!;
            var renamedPermission = await service.SaveTechnicalPermissionAsync(added.PublicId,
                PermissionDefinition(permission) with { Description = permission.Description + " renombrado" });
            var permissionRenameQueue = await db.ExecutionQueueItems.SingleAsync(x => x.PublicId == renamedPermission.ModelChangeTaskId);
            permissionRenameQueue.Status = ExecutionQueueStatuses.Running;
            await db.SaveChangesAsync();
            var renamedPermissionPeople = await service.ApplyProposedModelByInternalTaskIdAsync(permissionRenameQueue.Id);
            db.ChangeTracker.Clear();
            var frozenPermissionRenameJson = (await new ExecutionQueueService(db).GetByInternalIdAsync(permissionRenameQueue.Id))!.ResultJson;
            Assert.Empty(renamedPermissionPeople);
            Assert.Empty(PolicyAccessReconciliationCheckpoint.Read(frozenPermissionRenameJson)!.PersonScopes);
            Assert.Empty(await service.ApplyProposedModelByInternalTaskIdAsync(permissionRenameQueue.Id));
            Assert.Equal(frozenPermissionRenameJson,
                (await new ExecutionQueueService(db).GetByInternalIdAsync(permissionRenameQueue.Id))!.ResultJson);
        });

    [LiveSqlServerFact]
    [Trait("Category", "LiveConnector")]
    public Task TechnicalModelsStayProposedUntilAppliedAndRetryDoesNotReapply()
        => WithAccessImpactSqlFixtureAsync(async fixture =>
        {
            await fixture.TestData.LoadAsync("Propuestas técnicas sin acceso externo");
            var db = fixture.Db;
            var admin = await db.SysUsers.AsNoTracking().FirstAsync(x => x.Username == "admin");
            var tasks = new AccessChangeTaskApplicationService(db, new TestCurrentSysUserService { SysUserPublicId = admin.PublicId });
            var service = new TechnicalAccessModelService(db, new TechnicalAccessCatalogService(db), new NullAuditWriter(), tasks, new AccessImpactPopulationQuery(db));
            var roleId = await db.TechnicalRoles.Where(x => !x.IsDeleted && x.MaterializationMode == TechnicalRoleMaterializationModes.LogicalContainer)
                .OrderBy(x => x.Id).Select(x => x.PublicId).FirstAsync();
            var role = (await service.GetTechnicalRoleAsync(roleId))!;
            var proposal = RoleDefinition(role) with { Name = role.Name + " aprobado", Status = "Inactive", TechnicalPermissionIds = [], RoleRelations = [] };
            var saved = await service.SaveTechnicalRoleAsync(role.Id, proposal);
            Assert.NotNull(saved.ModelChangeTaskId);
            Assert.Equal(AccessChangeSnapshotJson.Serialize(role), AccessChangeSnapshotJson.Serialize(saved));
            db.ChangeTracker.Clear();
            var queue = await db.ExecutionQueueItems.SingleAsync(x => x.PublicId == saved.ModelChangeTaskId);
            await Assert.ThrowsAsync<InvalidOperationException>(() => service.ApplyProposedModelByInternalTaskIdAsync(queue.Id));
            await Assert.ThrowsAsync<InvalidOperationException>(() => service.SaveTechnicalRoleAsync(role.Id, proposal));
            queue = await db.ExecutionQueueItems.SingleAsync(x => x.PublicId == saved.ModelChangeTaskId);
            queue.Status = ExecutionQueueStatuses.Running;
            await db.SaveChangesAsync();
            var executionQueue = new ExecutionQueueService(db);
            var staleWorkerItem = (await executionQueue.GetByInternalIdAsync(queue.Id))!;
            await service.ApplyProposedModelByInternalTaskIdAsync(queue.Id);
            db.ChangeTracker.Clear();
            var applied = (await service.GetTechnicalRoleAsync(roleId))!;
            Assert.Equal(proposal.Name, applied.Name);
            Assert.Equal("Inactive", applied.Status);
            Assert.Empty(applied.TechnicalPermissions);
            Assert.Empty(applied.IncludedRoles);
            var appliedAt = await db.AccessChangeEntitySnapshots.Where(x => x.ExecutionQueueItemId == queue.Id).Select(x => x.AppliedAt).SingleAsync();
            Assert.NotNull(appliedAt);
            Assert.Null(PolicyAccessReconciliationCheckpoint.Read(staleWorkerItem.ResultJson));
            var frozenRoleResult = (await executionQueue.GetByInternalIdAsync(queue.Id))!.ResultJson;
            var roleCheckpoint = PolicyAccessReconciliationCheckpoint.Read(frozenRoleResult)!;
            Assert.NotNull(roleCheckpoint);
            Assert.All(roleCheckpoint.PersonScopes.Values, scope =>
            {
                Assert.Empty(scope.RequestedTechnicalRoleIds);
                Assert.Empty(scope.GrantTechnicalRoleIds!);
                Assert.Empty(scope.GrantTechnicalPermissionIds!);
            });
            await service.ApplyProposedModelByInternalTaskIdAsync(queue.Id);
            db.ChangeTracker.Clear();
            Assert.Equal(applied.RowVersion, (await service.GetTechnicalRoleAsync(roleId))!.RowVersion);
            Assert.Equal(appliedAt, await db.AccessChangeEntitySnapshots.Where(x => x.ExecutionQueueItemId == queue.Id).Select(x => x.AppliedAt).SingleAsync());
            Assert.Equal(frozenRoleResult, (await executionQueue.GetByInternalIdAsync(queue.Id))!.ResultJson);

            var permissionId = await db.TechnicalPermissions.Where(x => !x.IsDeleted).OrderBy(x => x.Id).Select(x => x.PublicId).FirstAsync();
            var permission = (await service.GetTechnicalPermissionAsync(permissionId))!;
            var permissionProposal = PermissionDefinition(permission) with { Name = permission.Name + " aprobado", Status = "Inactive" };
            var savedPermission = await service.SaveTechnicalPermissionAsync(permission.Id, permissionProposal);
            Assert.NotNull(savedPermission.ModelChangeTaskId);
            Assert.Equal(AccessChangeSnapshotJson.Serialize(permission), AccessChangeSnapshotJson.Serialize(savedPermission));
            db.ChangeTracker.Clear();
            var permissionQueue = await db.ExecutionQueueItems.SingleAsync(x => x.PublicId == savedPermission.ModelChangeTaskId);
            permissionQueue.Status = ExecutionQueueStatuses.Running;
            await db.SaveChangesAsync();
            await service.ApplyProposedModelByInternalTaskIdAsync(permissionQueue.Id);
            db.ChangeTracker.Clear();
            var appliedPermission = (await service.GetTechnicalPermissionAsync(permissionId))!;
            Assert.Equal("Inactive", appliedPermission.Status);
            Assert.Equal(permissionProposal.Name, appliedPermission.Name);
            Assert.Equal(permission.TechnicalRoleIds.Order(), appliedPermission.TechnicalRoleIds.Order());
            var frozenPermissionResult = (await executionQueue.GetByInternalIdAsync(permissionQueue.Id))!.ResultJson;
            var permissionCheckpoint = PolicyAccessReconciliationCheckpoint.Read(frozenPermissionResult)!;
            Assert.NotNull(permissionCheckpoint);
            Assert.All(permissionCheckpoint.PersonScopes.Values, scope =>
            {
                Assert.Equal(new[] { permissionCheckpoint.EntityId }, scope.TechnicalPermissionIds);
                Assert.Empty(scope.GrantTechnicalPermissionIds!);
                Assert.Equal(new[] { permissionCheckpoint.EntityId }, scope.RemovedTechnicalPermissionIds);
            });
            await service.ApplyProposedModelByInternalTaskIdAsync(permissionQueue.Id);
            Assert.Equal(appliedPermission.RowVersion, (await service.GetTechnicalPermissionAsync(permissionId))!.RowVersion);
            Assert.Equal(frozenPermissionResult, (await executionQueue.GetByInternalIdAsync(permissionQueue.Id))!.ResultJson);
        });

    [LiveSqlServerFact]
    [Trait("Category", "LiveConnector")]
    public Task TechnicalModelCreationIsInertAndQueueFailureRollsBackTheDraft()
        => WithAccessImpactSqlFixtureAsync(async fixture =>
        {
            await fixture.TestData.LoadAsync("Altas técnicas propuestas");
            var db = fixture.Db;
            var admin = await db.SysUsers.AsNoTracking().FirstAsync(x => x.Username == "admin");
            var actor = new TestCurrentSysUserService { SysUserPublicId = admin.PublicId };
            var tasks = new AccessChangeTaskApplicationService(db, actor);
            var service = new TechnicalAccessModelService(db, new TechnicalAccessCatalogService(db), new NullAuditWriter(), tasks, new AccessImpactPopulationQuery(db));
            var roleId = await db.TechnicalRoles.Where(x => !x.IsDeleted && x.MaterializationMode == TechnicalRoleMaterializationModes.LogicalContainer)
                .OrderBy(x => x.Id).Select(x => x.PublicId).FirstAsync();
            var role = (await service.GetTechnicalRoleAsync(roleId))!;
            var request = RoleDefinition(role) with { Code = "PROP-NEW-ROLE", Name = "Rol aún no aplicado", Status = "Active", RowVersion = null };
            await using (var failingDb = CreateTriggerFailureDatabase(db))
            {
                var failing = new TechnicalAccessModelService(failingDb, new TechnicalAccessCatalogService(failingDb), new NullAuditWriter(),
                    new AccessChangeTaskApplicationService(failingDb, actor), new AccessImpactPopulationQuery(failingDb));
                await Assert.ThrowsAsync<InvalidOperationException>(() => failing.SaveTechnicalRoleAsync(null, request));
            }
            db.ChangeTracker.Clear();
            Assert.False(await db.TechnicalRoles.AnyAsync(x => x.Code == request.Code));
            var created = await service.SaveTechnicalRoleAsync(null, request);
            Assert.Equal("Pending", created.Status);
            Assert.Empty(created.TechnicalPermissions);
            Assert.Empty(created.IncludedRoles);
            Assert.NotNull(created.ModelChangeTaskId);
            db.ChangeTracker.Clear();
            var queue = await db.ExecutionQueueItems.SingleAsync(x => x.PublicId == created.ModelChangeTaskId);
            queue.Status = ExecutionQueueStatuses.Running;
            await db.SaveChangesAsync();
            await service.ApplyProposedModelByInternalTaskIdAsync(queue.Id);
            db.ChangeTracker.Clear();
            var effective = (await service.GetTechnicalRoleAsync(created.Id))!;
            Assert.Equal("Active", effective.Status);
            Assert.Equal(role.TechnicalPermissions.Select(x => x.Id).Order(), effective.TechnicalPermissions.Select(x => x.Id).Order());

            var permissionId = await db.TechnicalPermissions.Where(x => !x.IsDeleted).OrderBy(x => x.Id).Select(x => x.PublicId).FirstAsync();
            var permission = (await service.GetTechnicalPermissionAsync(permissionId))!;
            var permissionRequest = PermissionDefinition(permission) with { Code = "PROP-NEW-PERM", Name = "Permiso aún no aplicado", RowVersion = null };
            var createdPermission = await service.SaveTechnicalPermissionAsync(null, permissionRequest);
            Assert.Equal("Pending", createdPermission.Status);
            Assert.Empty(createdPermission.TechnicalRoleIds);
            db.ChangeTracker.Clear();
            var permissionQueue = await db.ExecutionQueueItems.SingleAsync(x => x.PublicId == createdPermission.ModelChangeTaskId);
            permissionQueue.Status = ExecutionQueueStatuses.Running;
            await db.SaveChangesAsync();
            await service.ApplyProposedModelByInternalTaskIdAsync(permissionQueue.Id);
            db.ChangeTracker.Clear();
            var effectivePermission = (await service.GetTechnicalPermissionAsync(createdPermission.Id))!;
            Assert.Equal(permission.Status, effectivePermission.Status);
            Assert.Empty(effectivePermission.TechnicalRoleIds);
            var snapshot = await db.AccessChangeEntitySnapshots.SingleAsync(x => x.ExecutionQueueItemId == permissionQueue.Id);
            Assert.Equal(ExecutionQueueModelRegistration.ComputeCanonicalJsonHash(AccessChangeSnapshotJson.Serialize(effectivePermission)), snapshot.EffectiveSnapshotHash);
        });

    [LiveSqlServerFact]
    [Trait("Category", "LiveConnector")]
    public Task TechnicalProposalRejectsAChangedRelationAndInvalidatesTheRoleRowVersion()
        => WithAccessImpactSqlFixtureAsync(async fixture =>
        {
            await fixture.TestData.LoadAsync("Conflicto de composición con propuesta aprobable");
            var db = fixture.Db;
            var admin = await db.SysUsers.AsNoTracking().FirstAsync(x => x.Username == "admin");
            var tasks = new AccessChangeTaskApplicationService(db, new TestCurrentSysUserService { SysUserPublicId = admin.PublicId });
            var service = new TechnicalAccessModelService(db, new TechnicalAccessCatalogService(db), new NullAuditWriter(), tasks, new AccessImpactPopulationQuery(db));
            var roleId = await (from role in db.TechnicalRoles
                join link in db.TechnicalRolePermissions on role.Id equals link.TechnicalRoleId
                where !role.IsDeleted && role.MaterializationMode == TechnicalRoleMaterializationModes.LogicalContainer
                orderby role.Id select role.PublicId).FirstAsync();
            var before = (await service.GetTechnicalRoleAsync(roleId))!;
            var saved = await service.SaveTechnicalRoleAsync(roleId, RoleDefinition(before) with { Status = "Inactive" });
            db.ChangeTracker.Clear();
            var changedLink = await db.TechnicalRolePermissions.FirstAsync(x => x.TechnicalRoleId == before.InternalId);
            db.TechnicalRolePermissions.Remove(changedLink);
            var task = await db.ExecutionQueueItems.SingleAsync(x => x.PublicId == saved.ModelChangeTaskId);
            task.Status = ExecutionQueueStatuses.Running;
            await db.SaveChangesAsync();
            db.ChangeTracker.Clear();
            Assert.NotEqual(before.RowVersion, (await service.GetTechnicalRoleAsync(roleId))!.RowVersion);
            await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => service.ApplyProposedModelByInternalTaskIdAsync(task.Id));
            db.ChangeTracker.Clear();
            Assert.Equal(before.Status, (await service.GetTechnicalRoleAsync(roleId))!.Status);
            Assert.False(await db.TechnicalRolePermissions.AnyAsync(x => x.Id == changedLink.Id));
            Assert.Null(await db.AccessChangeEntitySnapshots.Where(x => x.ExecutionQueueItemId == task.Id).Select(x => x.AppliedAt).SingleAsync());
        });

    [LiveSqlServerFact]
    [Trait("Category", "LiveConnector")]
    public Task CreatedTechnicalModelsCanBeDeletedWithTheirCompleteSnapshotAndPublicPayload()
        => WithAccessImpactSqlFixtureAsync(async fixture =>
        {
            await fixture.TestData.LoadAsync("Alta y baja técnica con fotografía única");
            var db = fixture.Db;
            var admin = await db.SysUsers.AsNoTracking().FirstAsync(x => x.Username == "admin");
            var tasks = new AccessChangeTaskApplicationService(db, new TestCurrentSysUserService { SysUserPublicId = admin.PublicId });
            var population = new AccessImpactPopulationQuery(db);
            var service = new TechnicalAccessModelService(db, new TechnicalAccessCatalogService(db), new NullAuditWriter(), tasks, population);
            var lifecycle = new TechnicalCatalogLifecycleService(db, new NullAuditWriter(), tasks, population, technicalModels: service);
            var roleId = await db.TechnicalRoles.Where(x => !x.IsDeleted && x.MaterializationMode == TechnicalRoleMaterializationModes.LogicalContainer)
                .OrderBy(x => x.Id).Select(x => x.PublicId).FirstAsync();
            var templateRole = (await service.GetTechnicalRoleAsync(roleId))!;
            var createdRole = await service.SaveTechnicalRoleAsync(null, RoleDefinition(templateRole) with
            {
                Code = "P102-DELETE-ROLE", Name = "Rol temporal para baja", RowVersion = null
            });
            Assert.NotEmpty(templateRole.TechnicalPermissions);
            var templatePermission = (await service.GetTechnicalPermissionAsync(templateRole.TechnicalPermissions[0].Id))!;
            var createdPermission = await service.SaveTechnicalPermissionAsync(null, PermissionDefinition(templatePermission) with
            {
                Code = "P102-DELETE-PERM", Name = "Permiso temporal para baja", RowVersion = null
            });

            foreach (var publicTaskId in new[] { createdRole.ModelChangeTaskId, createdPermission.ModelChangeTaskId })
            {
                var publicTask = (await tasks.ListAsync(1, 200, publicTaskId!.Value.ToString(), null)).Items.Single();
                using var publicPayload = JsonDocument.Parse(publicTask.PayloadJson);
                AssertNoNumericIdsInEmbeddedModelJson(publicPayload.RootElement);
                using var publicAfter = JsonDocument.Parse(publicPayload.RootElement.GetProperty("afterJson").GetString()!);
                Assert.True(publicAfter.RootElement.TryGetProperty("Name", out _));
                Assert.False(publicAfter.RootElement.TryGetProperty("Id", out _));
                db.ChangeTracker.Clear();
                var createQueue = await db.ExecutionQueueItems.SingleAsync(x => x.PublicId == publicTaskId);
                createQueue.Status = ExecutionQueueStatuses.Running;
                await db.SaveChangesAsync();
                await service.ApplyProposedModelByInternalTaskIdAsync(createQueue.Id);
                db.ChangeTracker.Clear();
                createQueue = await db.ExecutionQueueItems.SingleAsync(x => x.PublicId == publicTaskId);
                createQueue.Status = ExecutionQueueStatuses.Completed;
                await db.SaveChangesAsync();
            }

            var effectiveRole = (await service.GetTechnicalRoleAsync(createdRole.Id))!;
            var effectivePermission = (await service.GetTechnicalPermissionAsync(createdPermission.Id))!;
            Assert.Null(effectiveRole.BusinessApplicationId);
            Assert.Null(effectiveRole.ConnectorId);
            var application = await db.BusinessApplications.SingleAsync(x => x.PublicId == effectivePermission.BusinessApplicationId);
            application.Status = "Inactive";
            await db.SaveChangesAsync();
            db.ChangeTracker.Clear();
            Assert.Equal(effectiveRole.TechnicalPermissions.Select(x => x.Id),
                (await service.GetTechnicalRoleAsync(createdRole.Id))!.TechnicalPermissions.Select(x => x.Id));
            Assert.Equal(UseCaseHttpStatus.Created, (await lifecycle.DeleteTechnicalRoleAsync(createdRole.Id,
                operationReason: "Retirar el Rol Técnico temporal de la prueba")).Status);
            Assert.Equal(UseCaseHttpStatus.Created, (await lifecycle.DeleteTechnicalPermissionAsync(createdPermission.Id,
                operationReason: "Retirar el Permiso Técnico temporal de la prueba")).Status);
            db.ChangeTracker.Clear();
            Assert.False((await db.TechnicalRoles.SingleAsync(x => x.PublicId == createdRole.Id)).IsDeleted);
            Assert.False((await db.TechnicalPermissions.SingleAsync(x => x.PublicId == createdPermission.Id)).IsDeleted);

            var roleDelete = await db.ExecutionQueueItems.SingleAsync(x => x.EntityType == "TechnicalRole"
                && x.EntityId == effectiveRole.InternalId && x.OperationType == ExecutionOperationTypes.Delete);
            var permissionDelete = await db.ExecutionQueueItems.SingleAsync(x => x.EntityType == "TechnicalPermission"
                && x.EntityId == effectivePermission.InternalId && x.OperationType == ExecutionOperationTypes.Delete);
            var roleSnapshot = await db.AccessChangeEntitySnapshots.SingleAsync(x => x.ExecutionQueueItemId == roleDelete.Id);
            var permissionSnapshot = await db.AccessChangeEntitySnapshots.SingleAsync(x => x.ExecutionQueueItemId == permissionDelete.Id);
            Assert.Equal(AccessChangeSnapshotJson.Serialize(effectiveRole), roleSnapshot.BeforeJson);
            Assert.Equal(AccessChangeSnapshotJson.Serialize(effectiveRole, true), roleSnapshot.AfterJson);
            Assert.Equal(AccessChangeSnapshotJson.Serialize(effectivePermission), permissionSnapshot.BeforeJson);
            Assert.Equal(AccessChangeSnapshotJson.Serialize(effectivePermission, true), permissionSnapshot.AfterJson);
            roleDelete.Status = ExecutionQueueStatuses.Running;
            permissionDelete.Status = ExecutionQueueStatuses.Running;
            await db.SaveChangesAsync();
            Assert.Equal(UseCaseHttpStatus.Ok,
                (await lifecycle.ApplyDeleteTechnicalRoleByInternalIdAsync(effectiveRole.InternalId, roleDelete.Id)).Status);
            Assert.Equal(UseCaseHttpStatus.Ok,
                (await lifecycle.ApplyDeleteTechnicalPermissionByInternalIdAsync(effectivePermission.InternalId, permissionDelete.Id)).Status);
            db.ChangeTracker.Clear();
            Assert.True((await db.TechnicalRoles.IgnoreQueryFilters().SingleAsync(x => x.PublicId == createdRole.Id)).IsDeleted);
            Assert.True((await db.TechnicalPermissions.IgnoreQueryFilters().SingleAsync(x => x.PublicId == createdPermission.Id)).IsDeleted);
            Assert.Equal(effectiveRole.TechnicalPermissions.Count, await db.TechnicalRolePermissions.IgnoreQueryFilters()
                .CountAsync(x => x.TechnicalRoleId == effectiveRole.InternalId));
            Assert.False((await db.TechnicalAccessResources.IgnoreQueryFilters()
                .SingleAsync(x => x.Id == effectivePermission.InternalTechnicalAccessResourceId)).IsDeleted);
        });

    private static void AssertNoNumericIdsInEmbeddedModelJson(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            foreach (var property in element.EnumerateObject())
            {
                if (property.Name.Equals("Id", StringComparison.OrdinalIgnoreCase)
                    || property.Name.EndsWith("Id", StringComparison.OrdinalIgnoreCase)
                    || property.Name.EndsWith("Ids", StringComparison.OrdinalIgnoreCase))
                {
                    Assert.NotEqual(JsonValueKind.Number, property.Value.ValueKind);
                    if (property.Value.ValueKind == JsonValueKind.Array)
                        Assert.DoesNotContain(property.Value.EnumerateArray(), item => item.ValueKind == JsonValueKind.Number);
                }
                AssertNoNumericIdsInEmbeddedModelJson(property.Value);
            }
        }
        else if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in element.EnumerateArray()) AssertNoNumericIdsInEmbeddedModelJson(item);
        }
        else if (element.ValueKind == JsonValueKind.String)
        {
            var text = element.GetString()!.TrimStart();
            if (text.StartsWith('{') || text.StartsWith('['))
            {
                using var embedded = JsonDocument.Parse(text);
                AssertNoNumericIdsInEmbeddedModelJson(embedded.RootElement);
            }
        }
    }

    private static SaveTechnicalRoleModelRequest RoleDefinition(TechnicalRoleModelReadModel model)
        => PutTechnicalRoleRequest.From(model).ToSaveRequest() with { Reason = "Prueba aislada de propuesta" };

    private static SaveTechnicalPermissionModelRequest PermissionDefinition(TechnicalPermissionModelReadModel model)
        => PutTechnicalPermissionRequest.From(model).ToSaveRequest() with { Reason = "Prueba aislada de propuesta" };
}
