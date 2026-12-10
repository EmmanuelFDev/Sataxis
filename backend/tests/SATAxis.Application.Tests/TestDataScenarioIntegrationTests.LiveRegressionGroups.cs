using System.Data.Common;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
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
    public Task PersonStateChangesFreezeExpectedTargetsAndPreserveScopeOnReactivationSql()
        => WithAccessImpactSqlFixtureAsync(async fixture =>
        {
            await fixture.TestData.LoadAsync("Regresión de alcance de Persona");
            var db = fixture.Db;
            var account = await db.Accounts.AsNoTracking().FirstAsync(x => x.Username == "lsuarez_pr1");
            var person = await db.Persons.AsNoTracking().SingleAsync(x => x.Id == account.PersonId);
            var calculator = new EffectiveAccessCalculationService(db);
            var before = (await calculator.CalculateAsync(person.Id, DateTimeOffset.UtcNow))!;
            Assert.True(before.ExpectedCount > 0);
            var tasks = new AccessChangeTaskApplicationService(db, new TestCurrentSysUserService(),
                executionQueue: new ExecutionQueueService(db));
            var inactive = JsonSerializer.Deserialize<Person>(JsonSerializer.Serialize(person))!;
            inactive.EmploymentStatus = "Inactive";
            Assert.Equal(202, (int)(await tasks.UpdatePersonByInternalIdAsync(person.Id, inactive)).Status);
            db.ChangeTracker.Clear();
            Assert.Equal("Active", await db.Persons.Where(x => x.Id == person.Id).Select(x => x.EmploymentStatus).SingleAsync());
            var removal = await db.ExecutionQueueItems.SingleAsync(x => x.EntityType == nameof(Person)
                && x.EntityId == person.Id && x.OperationType == ExecutionOperationTypes.Deactivate);
            Assert.Equal(ExecutionQueueTypes.AgilePersonLifecycle, removal.JobType);
            var checkpoint = PolicyAccessReconciliationCheckpoint.Read(removal.ResultJson)!;
            var scope = checkpoint.PersonScopes[person.Id];
            Assert.NotEmpty(scope.TechnicalPermissionIds);
            Assert.Empty(scope.GrantTechnicalPermissionIds!);
            Assert.True(scope.ReconcileRemovedTargets);
            Assert.All(scope.TechnicalPermissionIds, id => Assert.Contains(before.Permissions, x => x.AccessId == id && x.Expected));
            var frozen = removal.ResultJson;
            var impact = new AccessImpactService(db, new NullAuditWriter(), calculator,
                new PassThroughSecretProtector());
            removal.Status = ExecutionQueueStatuses.Running;
            await db.SaveChangesAsync();
            await impact.ApplyPersonAgileLifecycleByInternalIdAsync(person.Id, "Deactivate", removal.Id);
            db.ChangeTracker.Clear();
            Assert.Equal("Inactive", await db.Persons.Where(x => x.Id == person.Id).Select(x => x.EmploymentStatus).SingleAsync());
            Assert.Equal(frozen, (await db.ExecutionQueueItems.SingleAsync(x => x.Id == removal.Id)).ResultJson);
            removal = await db.ExecutionQueueItems.SingleAsync(x => x.Id == removal.Id);
            removal.Status = ExecutionQueueStatuses.Completed;
            removal.FinishedAt = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync();
            person = await db.Persons.AsNoTracking().SingleAsync(x => x.Id == person.Id);
            person.EmploymentStatus = "Active";
            Assert.Equal(202, (int)(await tasks.UpdatePersonByInternalIdAsync(person.Id, person)).Status);
            db.ChangeTracker.Clear();
            Assert.Equal("Inactive", await db.Persons.Where(x => x.Id == person.Id).Select(x => x.EmploymentStatus).SingleAsync());
            var activation = await db.ExecutionQueueItems.SingleAsync(x => x.EntityType == nameof(Person)
                && x.EntityId == person.Id && x.OperationType == ExecutionOperationTypes.Activate);
            var activeScope = PolicyAccessReconciliationCheckpoint.Read(activation.ResultJson)!.PersonScopes[person.Id];
            Assert.NotEmpty(activeScope.TechnicalPermissionIds);
            Assert.Empty(activeScope.RemovedTechnicalPermissionIds!);
            Assert.Equal(activeScope.TechnicalPermissionIds.Order(), activeScope.GrantTechnicalPermissionIds!.Order());
            Assert.Equal(frozen, (await db.ExecutionQueueItems.SingleAsync(x => x.Id == removal.Id)).ResultJson);
        });

    [Fact]
    public void ObsoleteProposalCancellationUsesAffectedTargetsWithoutAuthorizingOppositeEffects()
    {
        var revokeOnly = new PolicyAccessReconciliationScope([], [], [31],
            RemovedTechnicalPermissionIds: [31], GrantTechnicalPermissionIds: [], AccountIds: [7]);
        Assert.False(revokeOnly.AllowsPhysicalOperation(7, null, 31, "Grant"));
        Assert.True(revokeOnly.AllowsPhysicalOperation(7, null, 31, "Cancel"));
        Assert.False(revokeOnly.AllowsPhysicalOperation(7, null, 32, "Cancel"));
        Assert.False(revokeOnly.AllowsPhysicalOperation(8, null, 31, "Cancel"));
        var grantOnly = revokeOnly with { GrantTechnicalPermissionIds = [31], RemovedTechnicalPermissionIds = [] };
        Assert.False(grantOnly.AllowsPhysicalOperation(7, null, 31, "Revoke"));
        Assert.True(grantOnly.AllowsPhysicalOperation(7, null, 31, "Cancel"));
    }

    [LiveSqlServerFact]
    [Trait("Category", "LiveConnector")]
    public Task WorkbenchDeviationProjectionOrdersEntitiesBeforeSqlProjectionSql()
        => WithAccessImpactSqlFixtureAsync(async fixture =>
        {
            var db = fixture.Db;
            var campaign = new CertificationCampaign { Code = "REG-SQL-DETAIL", Name = "Detalle SQL de regresión", Status = "Draft" };
            db.CertificationCampaigns.Add(campaign);
            await db.SaveChangesAsync();
            var session = new SATAxis.Infrastructure.Persistence.EfApplicationDataSession(db);
            var assembly = typeof(AccessChangeTaskApplicationService).Assembly;
            object Construct(string name, params object[] args) => Activator.CreateInstance(
                assembly.GetType("SATAxis.Infrastructure.Operations." + name, true)!,
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic,
                null, args, null)!;
            var projection = Construct("CertificationWorkbenchPublicProjectionService", session);
            var actor = Construct("CertificationWorkbenchCurrentActorResolver", session, new TestCurrentSysUserService());
            var query = Construct("CertificationWorkbenchCampaignQueryService", session, actor, projection);
            async Task<JsonElement> Detail()
            {
                var task = (Task<object>)query.GetType().GetMethod("GetCampaignDetailAsync",
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
                    .Invoke(query, [campaign, true, CancellationToken.None])!;
                return JsonSerializer.SerializeToElement(await task, new JsonSerializerOptions(JsonSerializerDefaults.Web));
            }
            Assert.Empty((await Detail()).GetProperty("accessDeviations").EnumerateArray());
            var older = new AccessDeviation { DeviationNumber = "REG-SQL-OLD", CertificationCampaignId = campaign.Id,
                CreatedAt = DateTimeOffset.UtcNow.AddHours(-2) };
            var newer = new AccessDeviation { DeviationNumber = "REG-SQL-NEW", CertificationCampaignId = campaign.Id,
                CreatedAt = DateTimeOffset.UtcNow.AddHours(-1) };
            db.AccessDeviations.AddRange(older, newer);
            await db.SaveChangesAsync();
            older.CreatedAt = DateTimeOffset.UtcNow.AddHours(-2);
            newer.CreatedAt = DateTimeOffset.UtcNow.AddHours(-1);
            await db.SaveChangesAsync();
            db.ChangeTracker.Clear();
            var results = (await Detail()).GetProperty("accessDeviations").EnumerateArray().ToArray();
            Assert.Equal(2, results.Length);
            Assert.Equal(newer.PublicId, results[0].GetProperty("id").GetGuid());
            Assert.Equal(older.PublicId, results[1].GetProperty("id").GetGuid());
        });

    [LiveSqlServerFact]
    [Trait("Category", "LiveConnector")]
    public Task RecipientRetirementUnknownIdentityDoesNotChangeRecipientOrCreateTasksSql()
        => WithAccessImpactSqlFixtureAsync(async fixture =>
        {
            await fixture.TestData.LoadAsync("Bloqueo de retiro sin identidad; base SQL temporal");
            var db = fixture.Db;
            await SimulateDistinctDirectoryResourceIdentitiesAsync(db);
            var account = await db.Accounts.SingleAsync(x => x.Username == "talvarez_pr1" && x.Source == "Active Directory");
            await ConfigureImmediateAccountRecipientsAsync(db, account.Id);
            // La matriz inicial también incluye receptores sin accesos administrados.
            // Preparar un destino explícito: esta evidencia sólo pertenece al fixture SQL.
            var permission = await db.TechnicalPermissions.SingleAsync(x => x.Code == "AD - GrupoGenerico1");
            var link = await db.ApplicationConnectorAccountRecipients.Include(x => x.AccountTechnicalConnection)
                .SingleAsync(x => x.AccountTechnicalConnection.AccountId == account.Id && x.Status == "Active"
                    && x.BusinessApplicationConnector.BusinessApplicationId == permission.BusinessApplicationId
                    && x.BusinessApplicationConnector.ConnectorId == permission.ConnectorId);
            await new TechnicalAccessAssignmentStateService(db).RecordVerifiedPermissionStateAsync(
                account.Id, link.Id, permission.Id, true, [], "Destino simulado para probar el bloqueo por identidad desconocida");
            await db.SaveChangesAsync();
            db.ChangeTracker.Clear();
            Assert.True(await db.AccountTechnicalPermissionAssignments.AnyAsync(x => x.AccountId == account.Id
                && x.ApplicationConnectorAccountRecipientId == link.Id && x.TechnicalPermissionId == permission.Id));
            link = await db.ApplicationConnectorAccountRecipients.Include(x => x.AccountTechnicalConnection)
                .SingleAsync(x => x.Id == link.Id);
            link.AccountTechnicalConnection.ResolutionStatus = AccountTechnicalConnectionResolutionStatuses.PendingResolution;
            link.AccountTechnicalConnection.ExternalAccountId = null;
            link.AccountTechnicalConnection.ExternalAccountIdType = null;
            link.AccountTechnicalConnection.ObservedAccountName = null;
            await db.SaveChangesAsync();
            var count = await db.AccessRemediationTasks.CountAsync();
            var recipients = new ApplicationConnectorAccountRecipientAccessService(db, new EffectiveAccessCalculationService(db),
                new AccessGovernancePolicyService(db), new NullAuditWriter());
            var response = await recipients.UnlinkByInternalIdsAsync(account.PersonId!.Value, link.Id,
                new SynchronizeApplicationConnectorAccountRecipientAccessRequest("No operar con identidad desconocida"));
            Assert.Equal(UseCaseHttpStatus.Conflict, response.Status);
            Assert.Contains("identidad externa", JsonSerializer.Serialize(response.Value));
            db.ChangeTracker.Clear();
            var persisted = await db.ApplicationConnectorAccountRecipients.SingleAsync(x => x.Id == link.Id);
            Assert.Equal("Active", persisted.Status);
            Assert.Equal("{}", persisted.RetirementSnapshotJson);
            Assert.Equal(count, await db.AccessRemediationTasks.CountAsync());

            var incomplete = await db.AccountTechnicalConnections.SingleAsync(x => x.Id == persisted.AccountTechnicalConnectionId);
            incomplete.ResolutionStatus = AccountTechnicalConnectionResolutionStatuses.NaturalKeyVerified;
            incomplete.ExternalAccountId = "identificador-ficticio-incompleto";
            incomplete.ExternalAccountIdType = null;
            incomplete.ObservedAccountName = account.Username;
            await db.SaveChangesAsync();
            var partialIdentity = await recipients.UnlinkByInternalIdsAsync(account.PersonId.Value, persisted.Id,
                new SynchronizeApplicationConnectorAccountRecipientAccessRequest("Bloquear identificador sin tipo"));
            Assert.Equal(UseCaseHttpStatus.Conflict, partialIdentity.Status);
            Assert.Contains("identidad externa", JsonSerializer.Serialize(partialIdentity.Value));
            db.ChangeTracker.Clear();
            var unchanged = await db.ApplicationConnectorAccountRecipients.SingleAsync(x => x.Id == persisted.Id);
            Assert.Equal("Active", unchanged.Status);
            Assert.Equal("{}", unchanged.RetirementSnapshotJson);
            Assert.Equal(count, await db.AccessRemediationTasks.CountAsync());
        });

    [LiveSqlServerFact]
    [Trait("Category", "LiveConnector")]
    public Task PublicPermissionCreatePreservesAllFiveOperationsSql()
        => WithAccessImpactSqlFixtureAsync(async fixture =>
        {
            await fixture.TestData.LoadAsync("Alta pública de permiso con operaciones; SQL temporal");
            var db = fixture.Db;
            var actor = new TestCurrentSysUserService { SysUserPublicId = await db.SysUsers.Where(x => x.Username == "admin")
                .Select(x => x.PublicId).SingleAsync() };
            var tasks = new AccessChangeTaskApplicationService(db, actor);
            var population = new AccessImpactPopulationQuery(db);
            var catalog = new TechnicalAccessCatalogService(db);
            var service = new TechnicalAccessModelService(db, catalog, new NullAuditWriter(), tasks, population);
            var templateId = await db.TechnicalPermissions.Where(x => !x.IsDeleted).OrderBy(x => x.Id).Select(x => x.PublicId).FirstAsync();
            var template = (await service.GetTechnicalPermissionAsync(templateId))!;
            var model = PermissionDefinition(template);
            Assert.Equal(5, model.Operations!.Count);
            var request = new SaveTechnicalPermissionRequest("REG-PUBLIC-PERM", "Permiso público de regresión",
                model.BusinessApplicationId, model.ConnectorId, model.TechnicalAccessResourceId!.Value, model.Action,
                model.Description ?? "", model.Criticality ?? "Medium", model.Status ?? "Active", model.Operations,
                Reason: "Alta con contrato operativo completo");
            var decoded = JsonSerializer.Deserialize<SaveTechnicalPermissionRequest>(JsonSerializer.Serialize(request),
                new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
            var controller = new SATAxis.Api.Controllers.TechnicalPermissionsController(
                new CrudService<TechnicalPermission>(db, new NullAuditWriter()), null!, tasks, population, catalog,
                service, null!, new AccessCatalogPublicBoundaryService(db));
            var result = await controller.Create(decoded, CancellationToken.None);
            var created = Assert.IsType<Microsoft.AspNetCore.Mvc.CreatedAtActionResult>(result.Result);
            Assert.Equal(201, created.StatusCode);
            var value = Assert.IsType<TechnicalPermissionResponse>(created.Value);
            var permission = await db.TechnicalPermissions.SingleAsync(x => x.PublicId == value.Id);
            var queue = await db.ExecutionQueueItems.SingleAsync(x => x.EntityType == nameof(TechnicalPermission)
                && x.EntityId == permission.Id && x.JobType == ExecutionQueueTypes.PermissionModelApplication);
            queue.Status = ExecutionQueueStatuses.Running;
            await db.SaveChangesAsync();
            await service.ApplyProposedModelByInternalTaskIdAsync(queue.Id);
            db.ChangeTracker.Clear();
            var persisted = (await service.GetTechnicalPermissionAsync(value.Id))!;
            Assert.Equal(model.Operations.Select(x => x.OperationType).Order(),
                persisted.Operations.Select(x => x.OperationType).Order());
        });

    [LiveSqlServerFact]
    [Trait("Category", "LiveConnector")]
    public Task ScopedRemovalAndReadditionCancelOnlyObsoleteProposalsSql()
        => WithAccessImpactSqlFixtureAsync(async fixture =>
        {
            await fixture.TestData.LoadAsync("Cancelaciones acotadas de propuestas; sin modificar AD");
            var db = fixture.Db;
            var account = await db.Accounts.SingleAsync(x => x.Username == "lsuarez_pr1" && x.Source == "Active Directory");
            var person = await db.Persons.SingleAsync(x => x.Id == account.PersonId);
            var calculator = new EffectiveAccessCalculationService(db);
            var before = (await calculator.CalculateAsync(person.Id, DateTimeOffset.UtcNow))!;
            var link = await db.ApplicationConnectorAccountRecipients.Include(x => x.BusinessApplicationConnector)
                .Include(x => x.AccountTechnicalConnection)
                .FirstAsync(x => x.AccountTechnicalConnection.AccountId == account.Id && x.Status == "Active");
            var connector = link.BusinessApplicationConnector.ConnectorId;
            var permissionIds = before.Permissions.Where(x => x.Expected).Select(x => x.AccessId).ToArray();
            permissionIds = await db.TechnicalPermissions.Where(x => permissionIds.Contains(x.Id)
                && x.ConnectorId == connector).OrderBy(x => x.Id).Take(2).Select(x => x.Id).ToArrayAsync();
            Assert.Equal(2, permissionIds.Length);
            var recipients = new ApplicationConnectorAccountRecipientAccessService(db, calculator,
                new AccessGovernancePolicyService(db), new NullAuditWriter());
            var grants = new PolicyAccessReconciliationScope([], [], permissionIds,
                GrantTechnicalPermissionIds: permissionIds, RemovedTechnicalPermissionIds: [], AccountIds: [account.Id]);
            await recipients.ReconcilePolicyAccountsByInternalIdAsync(person.Id, "Proponer dos permisos de la Cuenta", reconciliationScope: grants);
            db.ChangeTracker.Clear();
            var original = await db.AccessRemediationTasks.Where(x => x.AccountId == account.Id
                && x.TechnicalPermissionId.HasValue && permissionIds.Contains(x.TechnicalPermissionId.Value)
                && x.RemediationType == "GovernedPermissionGrant").ToArrayAsync();
            Assert.Equal(2, original.Length);
            var changed = original.Single(x => x.TechnicalPermissionId == permissionIds[0]);
            var unrelated = original.Single(x => x.TechnicalPermissionId == permissionIds[1]);
            var failedGrant = await db.AccessRemediationTasks.SingleAsync(x => x.Id == changed.Id);
            failedGrant.Status = AccessRemediationStatuses.Failed;
            failedGrant.ResultSummary = "{\"externalMutationStarted\":false}";
            failedGrant.ErrorMessage = "Error anterior a plataforma conservado.";
            var failedExecution = new ExecutionQueueItem { EntityType = nameof(AccessRemediationTask), EntityId = failedGrant.Id,
                JobType = ExecutionQueueTypes.AccessRemediationExecution, Status = ExecutionQueueStatuses.Failed, Attempts = 1,
                ResultJson = "{\"externalMutationStarted\":false}", ErrorMessage = "Error anterior a plataforma conservado." };
            db.Add(failedExecution);
            await db.SaveChangesAsync();
            person = await db.Persons.SingleAsync(x => x.Id == person.Id);
            person.EmploymentStatus = "Inactive";
            await db.SaveChangesAsync();
            var removal = grants with { TechnicalPermissionIds = [permissionIds[0]], GrantTechnicalPermissionIds = [],
                RemovedTechnicalPermissionIds = [permissionIds[0]], ReconcileRemovedTargets = true };
            await recipients.ReconcilePolicyAccountsByInternalIdAsync(person.Id, "Retirar sólo el primer destino", reconciliationScope: removal);
            db.ChangeTracker.Clear();
            Assert.Equal(AccessRemediationStatuses.Cancelled,
                (await db.AccessRemediationTasks.SingleAsync(x => x.Id == changed.Id)).Status);
            Assert.Equal(unrelated.Status, (await db.AccessRemediationTasks.SingleAsync(x => x.Id == unrelated.Id)).Status);
            Assert.Equal(ExecutionQueueStatuses.Cancelled, (await db.ExecutionQueueItems.SingleAsync(x => x.Id == failedExecution.Id)).Status);
            Assert.Equal("Error anterior a plataforma conservado.", (await db.ExecutionQueueItems.SingleAsync(x => x.Id == failedExecution.Id)).ErrorMessage);
            Assert.Equal("Error anterior a plataforma conservado.", (await db.AccessRemediationTasks.SingleAsync(x => x.Id == changed.Id)).ErrorMessage);
            Assert.True(await db.ExecutionQueueItemLogs.AnyAsync(x => x.ExecutionQueueItemId == failedExecution.Id && x.Level == "Warning"));
            var revoke = await db.AccessRemediationTasks.SingleAsync(x => x.AccountId == account.Id
                && x.TechnicalPermissionId == permissionIds[0] && x.RemediationType == "GovernedPermissionRevoke");
            person = await db.Persons.SingleAsync(x => x.Id == person.Id);
            person.EmploymentStatus = "Active";
            await db.SaveChangesAsync();
            var readdition = grants with { TechnicalPermissionIds = [permissionIds[0]], GrantTechnicalPermissionIds = [permissionIds[0]] };
            await recipients.ReconcilePolicyAccountsByInternalIdAsync(person.Id, "Agregar de nuevo sólo el primer destino", reconciliationScope: readdition);
            db.ChangeTracker.Clear();
            Assert.Equal(AccessRemediationStatuses.Cancelled, (await db.AccessRemediationTasks.SingleAsync(x => x.Id == revoke.Id)).Status);
            Assert.Equal(1, await db.AccessRemediationTasks.CountAsync(x => x.AccountId == account.Id
                && x.TechnicalPermissionId == permissionIds[1]));
            Assert.Equal(unrelated.Status, (await db.AccessRemediationTasks.SingleAsync(x => x.Id == unrelated.Id)).Status);
        });

    [LiveSqlServerFact]
    [Trait("Category", "LiveConnector")]
    public Task PositionNoopDoesNotRegisterChangesAndMetadataUsesGovernanceSql()
        => WithAccessImpactSqlFixtureAsync(async fixture =>
        {
            await fixture.TestData.LoadAsync("Metadatos de Posición; SQL temporal");
            var db = fixture.Db;
            var position = await db.Positions.AsNoTracking().FirstAsync(x => x.Code == "POS_CAJERO");
            var tasks = new AccessChangeTaskApplicationService(db, new TestCurrentSysUserService());
            var population = new AccessImpactPopulationQuery(db);
            var model = new PositionLaborRoleModelService(db, new NullAuditWriter(), tasks, population, null!);
            var controller = new SATAxis.Api.Controllers.PositionsController(
                new CrudService<Position>(db, new NullAuditWriter()), null!, null!, model,
                null!, new RelationshipPublicBoundaryService(db));
            var count = await db.ExecutionQueueItems.CountAsync();
            var unchangedResult = Assert.IsType<Microsoft.AspNetCore.Mvc.OkObjectResult>(
                (await controller.Replace(position.PublicId, SATAxis.Application.Positions.PutPositionRequest.From((await model.GetAsync(position.PublicId))!), CancellationToken.None)).Result);
            var unchanged = Assert.IsType<PositionResponse>(unchangedResult.Value);
            Assert.Equal(count, await db.ExecutionQueueItems.CountAsync());
            position.RowVersion = unchanged.RowVersion;
            position.Description += " Texto actualizado.";
            Assert.IsType<Microsoft.AspNetCore.Mvc.OkObjectResult>((await controller.Replace(position.PublicId,
                new SATAxis.Application.Positions.PutPositionRequest
                {
                    Code = position.Code, Name = position.Name, Description = position.Description,
                    Criticality = position.Criticality, Status = position.Status, RowVersion = position.RowVersion
                }, CancellationToken.None)).Result);
            db.ChangeTracker.Clear();
            Assert.Equal(count + 1, await db.ExecutionQueueItems.CountAsync());
            Assert.NotEqual(position.Description, (await db.Positions.SingleAsync(x => x.Id == position.Id)).Description);
            var task = await db.ExecutionQueueItems.OrderByDescending(x => x.Id).FirstAsync();
            Assert.Equal(ExecutionOperationTypes.UpdateAttributes, task.OperationType);
            Assert.Empty(PolicyAccessReconciliationCheckpoint.Read(task.ResultJson)!.PersonScopes);
            task.Status = ExecutionQueueStatuses.Running;
            await db.SaveChangesAsync();
            await model.ApplyProposedModelByInternalTaskIdAsync(task.Id);
            db.ChangeTracker.Clear();
            Assert.Equal(position.Description, (await db.Positions.SingleAsync(x => x.Id == position.Id)).Description);
        });

    [LiveSqlServerFact]
    [Trait("Category", "LiveConnector")]
    public Task AgileTemporalTasksUseHumanConfigurationNamesAndLocalizedReasonsSql()
        => WithAccessImpactSqlFixtureAsync(async fixture =>
        {
            var db = fixture.Db;
            var now = DateTimeOffset.UtcNow;
            var person = new Person { EmployeeNumber = "LABEL-REG", FirstName = "Ana", LastName = "Vigencia", EmploymentStatus = "Active" };
            var discoveryAt = now.AddMinutes(1);
            var tribe = new AgileTribe { Code = "LABEL-REG", Name = "Equipo de validación", Status = "Activo" };
            var role = new AgileRole { Code = "LABEL-REG", Name = "Analista de validación", Status = "Activo" };
            db.AddRange(person, tribe, role);
            await db.SaveChangesAsync();
            Assert.All(new[] { person.Id, tribe.Id, role.Id }, id => Assert.True(id > 0));
            var configuration = new AgileStructureRoleConfiguration
            {
                StructureType = "Tribe", TribeId = tribe.Id, AgileRoleId = role.Id,
                Status = "Activo", ValidFrom = discoveryAt.UtcDateTime, ValidTo = discoveryAt.UtcDateTime.AddDays(2)
            };
            var assignment = new PersonAgileRoleAssignment
            {
                PersonId = person.Id, StructureType = "Tribe", TribeId = tribe.Id, AgileRoleId = role.Id,
                AssignmentMode = "Temporal", Status = "Activo", PersonDisplayName = person.FullName,
                EmployeeNumber = person.EmployeeNumber, TribeName = tribe.Name, AgileRoleName = role.Name
            };
            db.AddRange(configuration, assignment);
            await db.SaveChangesAsync();
            var service = new AgileExpirationService(db);
            Assert.Equal(2, await service.DiscoverDueAsync(discoveryAt));
            db.ChangeTracker.Clear();
            var tasks = await db.ExecutionQueueItems.AsNoTracking().OrderBy(x => x.Id).ToListAsync();
            Assert.Equal(2, tasks.Count);
            foreach (var task in tasks)
            {
                Assert.Equal(configuration.Id, task.EntityId);
                using var payload = JsonDocument.Parse(task.PayloadJson);
                Assert.Equal("AgileStructureRoleConfiguration", payload.RootElement.GetProperty("sourceType").GetString());
                Assert.Equal("Analista de validación en Tribe Equipo de validación", payload.RootElement.GetProperty("sourceName").GetString());
                Assert.Equal(person.Id, Assert.Single(payload.RootElement.GetProperty("personIds").EnumerateArray()).GetInt64());
                var reason = payload.RootElement.GetProperty("reason").GetString()!;
                Assert.Contains("configuración de Rol Agile", reason, StringComparison.Ordinal);
                Assert.DoesNotContain("#", reason, StringComparison.Ordinal);
                Assert.DoesNotContain("AgileStructureRoleConfiguration", reason, StringComparison.Ordinal);
            }
            Assert.Contains(tasks, x => x.OperationType == ExecutionOperationTypes.Activate && x.Status == ExecutionQueueStatuses.Queued);
            Assert.Contains(tasks, x => x.OperationType == ExecutionOperationTypes.Expire && x.Status == ExecutionQueueStatuses.Scheduled);
            Assert.Equal(0, await service.DiscoverDueAsync(discoveryAt));
            db.ChangeTracker.Clear();
            var repeated = await db.ExecutionQueueItems.AsNoTracking().OrderBy(x => x.Id).ToListAsync();
            Assert.Equal(tasks.Select(x => x.PublicId), repeated.Select(x => x.PublicId));
            Assert.Equal(tasks.Select(x => x.PayloadJson), repeated.Select(x => x.PayloadJson));
            Assert.Equal(tasks.Select(x => x.ResultJson), repeated.Select(x => x.ResultJson));
        });

    [LiveSqlServerFact]
    [Trait("Category", "LiveConnector")]
    public Task AgileDiscoveryUsesBoundedSqlQueriesForStructureRoleNamesSql()
        => WithAccessImpactSqlFixtureAsync(async fixture =>
        {
            var now = DateTimeOffset.UtcNow;
            var db = fixture.Db;
            var tribe = new AgileTribe { Code = "DISC-TRIBE", Name = "Tribu de descubrimiento", Status = "Activo" };
            var firstRole = new AgileRole { Code = "DISC-ROLE-0", Name = "Rol inicial", Status = "Activo" };
            db.AddRange(tribe, firstRole);
            await db.SaveChangesAsync();
            db.Add(new AgileStructureRoleConfiguration
            {
                StructureType = "Tribe", TribeId = tribe.Id, AgileRoleId = firstRole.Id, Status = "Activo",
                ValidTo = now.UtcDateTime.Date.AddDays(30)
            });
            await db.SaveChangesAsync();

            var counter = new AgileDiscoveryCommandCounter();
            var options = new DbContextOptionsBuilder<SataxisDbContext>()
                .UseSqlServer(db.Database.GetConnectionString()!, sql => sql.CommandTimeout(120)
                    .MigrationsHistoryTable("__EFMigrationsHistory", SataxisDbContext.DefaultSchema))
                .AddInterceptors(counter)
                .Options;
            await using (var measured = new SataxisDbContext(options))
            {
                Assert.Equal(0, await new AgileExpirationService(measured).DiscoverDueAsync(now));
            }
            var oneConfigurationCommands = counter.Count;
            Assert.True(oneConfigurationCommands > 0);

            var roles = Enumerable.Range(1, 20).Select(index => new AgileRole
            {
                Code = $"DISC-ROLE-{index}", Name = $"Rol {index}", Status = "Activo"
            }).ToArray();
            db.AddRange(roles);
            await db.SaveChangesAsync();
            db.AddRange(roles.Select(role => new AgileStructureRoleConfiguration
            {
                StructureType = "Tribe", TribeId = tribe.Id, AgileRoleId = role.Id, Status = "Activo",
                ValidTo = now.UtcDateTime.Date.AddDays(30)
            }));
            await db.SaveChangesAsync();

            counter.Reset();
            await using (var measured = new SataxisDbContext(options))
            {
                Assert.Equal(0, await new AgileExpirationService(measured).DiscoverDueAsync(now));
            }
            Assert.Equal(oneConfigurationCommands, counter.Count);
            Assert.Empty(await db.ExecutionQueueItems.AsNoTracking().ToListAsync());
        });

    [LiveSqlServerFact]
    [Trait("Category", "LiveConnector")]
    public Task AgileDiscoveryScopesAssignmentSqlToDatedSourcesWithLargePermanentPopulationSql()
        => WithAccessImpactSqlFixtureAsync(async fixture =>
        {
            var now = DateTimeOffset.UtcNow;
            var db = fixture.Db;
            var people = Enumerable.Range(0, 1002).Select(index => new Person
            {
                EmployeeNumber = $"DISC-LARGE-{index:D4}", FirstName = "Persona", LastName = index.ToString(),
                EmploymentStatus = "Active"
            }).ToArray();
            var tribe = new AgileTribe { Code = "DISC-LARGE-TRIBE", Name = "Tribu permanente", Status = "Activo" };
            var configuredTribe = new AgileTribe { Code = "DISC-LARGE-CONFIG", Name = "Tribu configurada", Status = "Activo" };
            var permanentRole = new AgileRole { Code = "DISC-LARGE-PERM", Name = "Rol permanente", Status = "Activo" };
            var datedRole = new AgileRole { Code = "DISC-LARGE-DATED", Name = "Rol con vigencia", Status = "Activo",
                ValidTo = now.UtcDateTime.Date.AddDays(2) };
            db.AddRange(people);
            db.AddRange(tribe, configuredTribe, permanentRole, datedRole);
            await db.SaveChangesAsync();
            db.Add(new AgileStructureRoleConfiguration
            {
                StructureType = "Tribe", TribeId = configuredTribe.Id, AgileRoleId = permanentRole.Id,
                Status = "Activo", ValidTo = now.UtcDateTime.Date.AddDays(2)
            });
            db.Add(new AgileStructureRoleConfiguration
            {
                StructureType = "Tribe", TribeId = tribe.Id, AgileRoleId = datedRole.Id, Status = "Activo"
            });
            db.AddRange(people.Select((person, index) => new PersonAgileRoleAssignment
            {
                PersonId = person.Id, StructureType = "Tribe", TribeId = index == 1 ? configuredTribe.Id : tribe.Id,
                AgileRoleId = index == 0 ? datedRole.Id : permanentRole.Id,
                AssignmentMode = "Temporal", Status = "Activo"
            }));
            await db.SaveChangesAsync();

            var counter = new AgileDiscoveryCommandCounter();
            var options = new DbContextOptionsBuilder<SataxisDbContext>()
                .UseSqlServer(db.Database.GetConnectionString()!, sql => sql.CommandTimeout(120)
                    .MigrationsHistoryTable("__EFMigrationsHistory", SataxisDbContext.DefaultSchema))
                .AddInterceptors(counter)
                .Options;
            await using (var measured = new SataxisDbContext(options))
            {
                Assert.Equal(2, await new AgileExpirationService(measured).DiscoverDueAsync(now));
            }
            var query = Assert.IsType<string>(counter.AssignmentQuery);
            var where = query[query.IndexOf("WHERE", StringComparison.OrdinalIgnoreCase)..];
            Assert.Contains("StartDate", where);
            Assert.Contains("EndDate", where);
            Assert.Contains("IS NOT NULL", where);
            var assignmentQueries = counter.AssignmentQueries;
            Assert.All(assignmentQueries, sql => Assert.Contains("WHERE", sql, StringComparison.OrdinalIgnoreCase));
            var predicates = string.Join(Environment.NewLine, assignmentQueries.Select(sql =>
                sql[sql.IndexOf("WHERE", StringComparison.OrdinalIgnoreCase)..]));
            Assert.Contains("TribeId", predicates);
            Assert.Contains("SquadId", predicates);
            Assert.Contains("AgileRoleId", predicates);
            Assert.Contains("EXISTS", predicates);

            db.ChangeTracker.Clear();
            var tasks = await db.ExecutionQueueItems.AsNoTracking().ToListAsync();
            Assert.Equal(2, tasks.Count);
            foreach (var (sourceType, personId) in new[]
            {
                ("AgileRole", people[0].Id),
                ("AgileStructureRoleConfiguration", people[1].Id)
            })
            {
                using var payload = JsonDocument.Parse(tasks.Single(x => x.EntityType.StartsWith($"AgileExpiration:{sourceType}:")).PayloadJson);
                Assert.Equal(new[] { personId }, payload.RootElement.GetProperty("personIds")
                    .EnumerateArray().Select(value => value.GetInt64()).ToArray());
            }

            await using (var restarted = new SataxisDbContext(options))
            {
                Assert.Equal(0, await new AgileExpirationService(restarted).DiscoverDueAsync(now));
                Assert.Equal(tasks.Select(x => x.PublicId).Order(),
                    (await restarted.ExecutionQueueItems.AsNoTracking().Select(x => x.PublicId).ToListAsync()).Order());
            }
        });

    private sealed class AgileDiscoveryCommandCounter : DbCommandInterceptor
    {
        private int _count;
        private string? _assignmentQuery;
        private readonly System.Collections.Concurrent.ConcurrentQueue<string> _assignmentQueries = new();

        public int Count => Volatile.Read(ref _count);
        public string? AssignmentQuery => Volatile.Read(ref _assignmentQuery);
        public IReadOnlyList<string> AssignmentQueries => _assignmentQueries.ToArray();

        public void Reset()
        {
            Interlocked.Exchange(ref _count, 0);
            Interlocked.Exchange(ref _assignmentQuery, null);
            _assignmentQueries.Clear();
        }

        public override ValueTask<DbDataReader> ReaderExecutedAsync(
            DbCommand command, CommandExecutedEventData eventData, DbDataReader result,
            CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref _count);
            if (command.CommandText.Contains("PersonAgileRoleAssignment", StringComparison.OrdinalIgnoreCase)
                && command.CommandText.Contains("SELECT", StringComparison.OrdinalIgnoreCase))
            {
                Interlocked.CompareExchange(ref _assignmentQuery, command.CommandText, null);
                _assignmentQueries.Enqueue(command.CommandText);
            }
            return base.ReaderExecutedAsync(command, eventData, result, cancellationToken);
        }
    }

    [LiveSqlServerFact]
    [Trait("Category", "LiveConnector")]
    public Task AgileTemporalTasksKeepNamesForAllStructureTypesSql()
        => WithAccessImpactSqlFixtureAsync(async fixture =>
        {
            var now = DateTimeOffset.UtcNow;
            var db = fixture.Db;
            var people = Enumerable.Range(0, 6).Select(index => new Person
            {
                EmployeeNumber = $"DISC-NAMES-{index}", FirstName = "Persona", LastName = index.ToString(),
                EmploymentStatus = "Active"
            }).ToArray();
            db.AddRange(people);
            await db.SaveChangesAsync();
            var tribe = new AgileTribe { Code = "DISC-TRIBE", Name = "Tribu Azul", Status = "Activo", TribeOwnerPersonId = people[0].Id };
            var chapter = new AgileChapter { Code = "DISC-CHAPTER", Name = "Capítulo Azul", Status = "Activo", ChapterLeadPersonId = people[4].Id };
            var guild = new AgileGuild { Code = "DISC-GUILD", Name = "Comunidad Azul", Status = "Activo", CommunityLeadPersonId = people[5].Id };
            var role = new AgileRole { Code = "DISC-ROLE", Name = "Rol Azul", Status = "Activo" };
            db.AddRange(tribe, chapter, guild, role);
            await db.SaveChangesAsync();
            var squad = new AgileSquad { Code = "DISC-SQUAD", Name = "Squad Azul", Status = "Activo", TribeId = tribe.Id,
                ProductOwnerPersonId = people[1].Id, TechnicalLeadPersonId = people[2].Id, FunctionalOwnerPersonId = people[3].Id };
            db.Add(squad);
            await db.SaveChangesAsync();
            var configurations = new[]
            {
                new AgileStructureRoleConfiguration { StructureType = "Tribe", TribeId = tribe.Id, AgileRoleId = role.Id, Status = "Activo" },
                new AgileStructureRoleConfiguration { StructureType = "Squad", SquadId = squad.Id, AgileRoleId = role.Id, Status = "Activo" },
                new AgileStructureRoleConfiguration { StructureType = "Chapter", ChapterId = chapter.Id, AgileRoleId = role.Id, Status = "Activo" },
                new AgileStructureRoleConfiguration { StructureType = "Guild", GuildId = guild.Id, AgileRoleId = role.Id, Status = "Activo" }
            };
            foreach (var configuration in configurations)
            {
                configuration.ValidFrom = now.UtcDateTime.Date;
                configuration.ValidTo = now.UtcDateTime.Date.AddDays(2);
            }
            db.AddRange(configurations);
            await db.SaveChangesAsync();

            var service = new AgileExpirationService(db);
            Assert.Equal(8, await service.DiscoverDueAsync(now));
            db.ChangeTracker.Clear();
            var tasks = await db.ExecutionQueueItems.AsNoTracking().ToListAsync();
            Assert.Equal(8, tasks.Count);
            foreach (var (configuration, expected) in configurations.Zip(new[]
            {
                "Rol Azul en Tribe Tribu Azul", "Rol Azul en Squad Squad Azul",
                "Rol Azul en Chapter Capítulo Azul", "Rol Azul en Guild Comunidad Azul"
            }))
            {
                var matching = tasks.Where(x => x.EntityId == configuration.Id).ToArray();
                Assert.Equal(2, matching.Length);
                Assert.All(matching, task =>
                {
                    using var payload = JsonDocument.Parse(task.PayloadJson);
                    Assert.Equal(expected, payload.RootElement.GetProperty("sourceName").GetString());
                });
            }
            Assert.Equal(0, await service.DiscoverDueAsync(now));
        });

    [LiveSqlServerFact]
    [Trait("Category", "LiveConnector")]
    public Task AgileDiscoveryKeepsDirectAndInheritedPersonScopesSql()
        => WithAccessImpactSqlFixtureAsync(async fixture =>
        {
            var now = DateTimeOffset.UtcNow;
            var db = fixture.Db;
            var people = Enumerable.Range(1, 7).Select(index => new Person
            {
                EmployeeNumber = $"DISC-SCOPE-{index}", FirstName = "Persona", LastName = index.ToString(),
                EmploymentStatus = "Active"
            }).ToArray();
            db.AddRange(people);
            await db.SaveChangesAsync();

            var tribe = new AgileTribe { Code = "DISC-SCOPE-T1", Name = "Tribu uno", Status = "Activo",
                EndDate = now.UtcDateTime.Date.AddDays(2) };
            var otherTribe = new AgileTribe { Code = "DISC-SCOPE-T2", Name = "Tribu dos", Status = "Activo" };
            var role = new AgileRole { Code = "DISC-SCOPE-R1", Name = "Rol uno", Status = "Activo",
                ValidTo = now.UtcDateTime.Date.AddDays(2) };
            var otherRole = new AgileRole { Code = "DISC-SCOPE-R2", Name = "Rol dos", Status = "Activo" };
            db.AddRange(tribe, otherTribe, role, otherRole);
            await db.SaveChangesAsync();

            var squad = new AgileSquad { Code = "DISC-SCOPE-S1", Name = "Squad uno", Status = "Activo",
                TribeId = tribe.Id, ProductOwnerPersonId = people[4].Id,
                TechnicalLeadPersonId = people[5].Id, FunctionalOwnerPersonId = people[6].Id,
                EndDate = now.UtcDateTime.Date.AddDays(2) };
            db.Add(squad);
            await db.SaveChangesAsync();
            var configuration = new AgileStructureRoleConfiguration
            {
                StructureType = "Tribe", TribeId = tribe.Id, AgileRoleId = role.Id,
                Status = "Activo", ValidTo = now.UtcDateTime.Date.AddDays(2)
            };
            db.Add(configuration);
            db.AddRange(
                new AgileStructureRoleConfiguration
                {
                    StructureType = "Squad", SquadId = squad.Id, AgileRoleId = role.Id, Status = "Activo"
                },
                new AgileStructureRoleConfiguration
                {
                    StructureType = "Tribe", TribeId = otherTribe.Id, AgileRoleId = role.Id, Status = "Activo"
                },
                new AgileStructureRoleConfiguration
                {
                    StructureType = "Tribe", TribeId = tribe.Id, AgileRoleId = otherRole.Id, Status = "Activo"
                });
            db.AddRange(
                new PersonAgileRoleAssignment { PersonId = people[0].Id, StructureType = "Tribe",
                    TribeId = tribe.Id, AgileRoleId = role.Id, AssignmentMode = "Temporal", Status = "Activo" },
                new PersonAgileRoleAssignment { PersonId = people[1].Id, StructureType = "Squad",
                    SquadId = squad.Id, AgileRoleId = role.Id, AssignmentMode = "Temporal", Status = "Activo" },
                new PersonAgileRoleAssignment { PersonId = people[2].Id, StructureType = "Tribe",
                    TribeId = otherTribe.Id, AgileRoleId = role.Id, AssignmentMode = "Temporal", Status = "Activo" },
                new PersonAgileRoleAssignment { PersonId = people[3].Id, StructureType = "Tribe",
                    TribeId = tribe.Id, AgileRoleId = otherRole.Id, AssignmentMode = "Temporal", Status = "Activo" });
            await db.SaveChangesAsync();

            Assert.Equal(4, await new AgileExpirationService(db).DiscoverDueAsync(now));
            db.ChangeTracker.Clear();
            var tasks = await db.ExecutionQueueItems.AsNoTracking().ToListAsync();
            Assert.Equal(4, tasks.Count);

            static long[] AffectedPeople(ExecutionQueueItem task)
            {
                using var payload = JsonDocument.Parse(task.PayloadJson);
                return payload.RootElement.GetProperty("personIds").EnumerateArray()
                    .Select(personId => personId.GetInt64()).ToArray();
            }
            Assert.Equal(new[] { people[0].Id, people[1].Id, people[3].Id }.Order(),
                AffectedPeople(tasks.Single(x => x.EntityType.StartsWith("AgileExpiration:AgileTribe:"))));
            Assert.Equal(new[] { people[1].Id },
                AffectedPeople(tasks.Single(x => x.EntityType.StartsWith("AgileExpiration:AgileSquad:"))));
            Assert.Equal(new[] { people[0].Id, people[1].Id, people[2].Id }.Order(),
                AffectedPeople(tasks.Single(x => x.EntityType.StartsWith("AgileExpiration:AgileRole:"))));
            Assert.Equal(new[] { people[0].Id },
                AffectedPeople(tasks.Single(x => x.EntityType.StartsWith("AgileExpiration:AgileStructureRoleConfiguration:"))));
        });

    [LiveSqlServerFact]
    [Trait("Category", "LiveConnector")]
    public Task AgileTemporalMaintenanceCancelsChangedDatesAndRemovedSourcesOnlySql()
        => WithAccessImpactSqlFixtureAsync(async fixture =>
        {
            var db = fixture.Db;
            var now = DateTimeOffset.UtcNow;
            var person = new Person { EmployeeNumber = "EXP-REG", FirstName = "Persona", LastName = "Vencimiento", EmploymentStatus = "Active" };
            var tribe = new AgileTribe { Code = "EXP-REG", Name = "Tribu de regresión", Status = "Activo" };
            var role = new AgileRole { Code = "EXP-REG", Name = "Rol de regresión", Status = "Activo" };
            db.AddRange(person, tribe, role);
            await db.SaveChangesAsync();
            var assignment = new PersonAgileRoleAssignment { PersonId = person.Id, StructureType = "Tribe",
                TribeId = tribe.Id, AgileRoleId = role.Id, AssignmentMode = "Temporal", Status = "Activo",
                EndDate = now.UtcDateTime.Date.AddDays(3) };
            db.Add(assignment);
            await db.SaveChangesAsync();
            var service = new AgileExpirationService(db);
            await service.DiscoverDueAsync(now);
            db.ChangeTracker.Clear();
            var old = await db.ExecutionQueueItems.AsNoTracking().SingleAsync(x => x.EntityId == assignment.Id
                && x.EntityType.StartsWith("AgileExpiration:PersonAgileRoleAssignment:"));
            var unrelated = new ExecutionQueueItem { EntityType = "AgileExpiration:PersonAgileRoleAssignment:unrelated",
                EntityId = assignment.Id, RequestSource = "Otra fuente", Status = ExecutionQueueStatuses.Scheduled };
            db.Add(unrelated);
            assignment = await db.PersonAgileRoleAssignments.SingleAsync(x => x.Id == assignment.Id);
            assignment.EndDate = now.UtcDateTime.Date.AddDays(2);
            await db.SaveChangesAsync();
            await service.DiscoverDueAsync(now);
            db.ChangeTracker.Clear();
            Assert.Equal(ExecutionQueueStatuses.Cancelled, (await db.ExecutionQueueItems.SingleAsync(x => x.Id == old.Id)).Status);
            var current = await db.ExecutionQueueItems.SingleAsync(x => x.EntityId == assignment.Id
                && x.EntityType.StartsWith("AgileExpiration:PersonAgileRoleAssignment:") && x.RequestSource == "SATAxis.AgileExpiration"
                && x.Status == ExecutionQueueStatuses.Scheduled);
            var frozen = current.ResultJson;
            assignment = await db.PersonAgileRoleAssignments.SingleAsync(x => x.Id == assignment.Id);
            assignment.IsDeleted = true;
            await db.SaveChangesAsync();
            await service.DiscoverDueAsync(now);
            db.ChangeTracker.Clear();
            current = await db.ExecutionQueueItems.SingleAsync(x => x.Id == current.Id);
            Assert.Equal(ExecutionQueueStatuses.Cancelled, current.Status);
            Assert.Equal(frozen, current.ResultJson);
            Assert.Equal(ExecutionQueueStatuses.Scheduled, (await db.ExecutionQueueItems.SingleAsync(x => x.Id == unrelated.Id)).Status);
            Assert.Equal(0, await service.DiscoverDueAsync(now));
        });

    [LiveSqlServerFact]
    [Trait("Category", "LiveConnector")]
    public Task ExceptionDateChangesCancelOnlyTheirObsoleteExpirationsSql()
        => WithAccessImpactSqlFixtureAsync(async fixture =>
        {
            await fixture.TestData.LoadAsync("Vencimiento de excepción; base SQL temporal");
            var db = fixture.Db;
            var account = await db.Accounts.FirstAsync(x => x.Username == "lsuarez_pr1" && x.Source == "Active Directory");
            var template = await db.TechnicalPermissions.AsNoTracking().FirstAsync(x => !x.IsDeleted);
            var permission = new TechnicalPermission { Code = "REG-EXCEPTION-EXP", Name = "Destino de excepción",
                BusinessApplicationId = template.BusinessApplicationId, ConnectorId = template.ConnectorId,
                TechnicalAccessResourceId = template.TechnicalAccessResourceId, Status = "Active" };
            db.Add(permission);
            await db.SaveChangesAsync();
            var deviation = new AccessDeviation { DeviationNumber = "REG-EXCEPTION-EXP", PersonId = account.PersonId,
                AccountId = account.Id, TechnicalPermissionId = permission.Id };
            db.Add(deviation);
            await db.SaveChangesAsync();
            var exception = new AccessPolicyException { AccessDeviationId = deviation.Id, Status = "Active",
                ApprovedBySysUserId = await db.SysUsers.Where(x => x.Username == "admin").Select(x => x.Id).SingleAsync(),
                ExpiresAt = DateTimeOffset.UtcNow.AddDays(2), Justification = "Excepción acotada de regresión" };
            db.Add(exception);
            await db.SaveChangesAsync();
            var type = typeof(AccessChangeTaskApplicationService).Assembly.GetType(
                "SATAxis.Infrastructure.Operations.AccessPolicyExceptionImpactService", true)!;
            var service = Activator.CreateInstance(type, System.Reflection.BindingFlags.Instance
                | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic, null, [db], null)!;
            async Task Register(AccessPolicyException? before) => await (Task<Guid?>)type.GetMethod("RegisterAsync")!
                .Invoke(service, [before, exception, CancellationToken.None, null])!;
            await Register(null);
            db.ChangeTracker.Clear();
            var old = await db.ExecutionQueueItems.AsNoTracking().SingleAsync(x => x.EntityId == exception.Id
                && x.EntityType.StartsWith("AccessPolicyExceptionExpiration:"));
            exception = await db.AccessPolicyExceptions.SingleAsync(x => x.Id == exception.Id);
            var before = JsonSerializer.Deserialize<AccessPolicyException>(JsonSerializer.Serialize(exception))!;
            exception.ExpiresAt = exception.ExpiresAt.AddDays(1);
            await db.SaveChangesAsync();
            await Register(before);
            db.ChangeTracker.Clear();
            Assert.Equal(ExecutionQueueStatuses.Cancelled, (await db.ExecutionQueueItems.SingleAsync(x => x.Id == old.Id)).Status);
            var current = await db.ExecutionQueueItems.SingleAsync(x => x.EntityId == exception.Id
                && x.EntityType.StartsWith("AccessPolicyExceptionExpiration:") && x.Status == ExecutionQueueStatuses.Scheduled);
            exception = await db.AccessPolicyExceptions.SingleAsync(x => x.Id == exception.Id);
            before = JsonSerializer.Deserialize<AccessPolicyException>(JsonSerializer.Serialize(exception))!;
            exception.Status = "Inactive";
            await db.SaveChangesAsync();
            await Register(before);
            db.ChangeTracker.Clear();
            Assert.Equal(ExecutionQueueStatuses.Cancelled, (await db.ExecutionQueueItems.SingleAsync(x => x.Id == current.Id)).Status);
            Assert.False(await db.ExecutionQueueItems.AnyAsync(x => x.EntityId == exception.Id
                && x.EntityType.StartsWith("AccessPolicyExceptionExpiration:") && x.Status == ExecutionQueueStatuses.Scheduled));
        });
}
