using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Application.TestData.Sets.Default;
using SATAxis.Infrastructure.Batch;
using SATAxis.Infrastructure.Operations;
using SATAxis.Worker.QueueProcessing;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Services;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed partial class TestDataScenarioIntegrationTests
{
    [LiveSqlServerFact]
    [Trait("Category", "LiveConnector")]
    public Task FormalExpirationScansPastCoveredBatchesAndDistinguishesCreationAndVigency()
    {
        return WithAccessImpactSqlFixtureAsync(async fixture =>
        {
            var db = fixture.Db;
            var now = DateTimeOffset.UtcNow;
            var unitType = new OrganizationUnitType { Code = "EXP-UNIT-TYPE", Name = "Tipo de unidad para vencimientos" };
            db.OrganizationUnitTypes.Add(unitType);
            await db.SaveChangesAsync();

            var unit = new OrganizationUnit
            {
                Code = "EXP-UNIT", Name = "Unidad para vencimientos", OrganizationUnitTypeId = unitType.Id
            };
            var position = new Position { Code = "EXP-POSITION", Name = "Posición para vencimientos" };
            var persons = Enumerable.Range(0, 105).Select(index => new Person
            {
                EmployeeNumber = $"EXP-{index:D3}", FirstName = "Persona", LastName = $"Vencimiento {index:D3}"
            }).ToArray();
            db.AddRange(unit, position);
            db.Persons.AddRange(persons);
            await db.SaveChangesAsync();

            var pair = new OrganizationUnitPosition { OrganizationUnitId = unit.Id, PositionId = position.Id };
            db.OrganizationUnitPositions.Add(pair);
            await db.SaveChangesAsync();
            var assignments = persons.Select((person, index) => new PersonOrganizationalAssignment
            {
                PersonId = person.Id,
                OrganizationUnitPositionId = pair.Id,
                IsPrimary = true,
                ValidFrom = now.AddDays(-10),
                ValidTo = index == 104 ? now.AddDays(1) : now.AddMinutes(-150 + index)
            }).ToArray();
            db.PersonOrganizationalAssignments.AddRange(assignments);
            await db.SaveChangesAsync();

            for (var index = 0; index < 104; index++)
            {
                var assignment = assignments[index];
                var registeredExpiration = index == 101
                    ? assignment.ValidTo!.Value.AddMinutes(-30)
                    : assignment.ValidTo!.Value;
                db.ExecutionQueueItems.Add(new ExecutionQueueItem
                {
                    QueueName = ExecutionQueueNames.IamAccess,
                    JobType = ExecutionQueueTypes.AccessModelReconciliation,
                    OperationType = index == 100 ? ExecutionOperationTypes.AssignRelation : ExecutionOperationTypes.RemoveRelation,
                    Status = index == 102 ? ExecutionQueueStatuses.Queued
                        : index == 103 ? ExecutionQueueStatuses.Failed : ExecutionQueueStatuses.Completed,
                    RequestSource = index == 100
                        ? "SATAxis.FormalOrganizationLifecycle" : "SATAxis.FormalOrganizationExpiration",
                    EntityType = nameof(PersonOrganizationalAssignment),
                    EntityId = assignment.Id,
                    CorrelationId = Guid.NewGuid().ToString("N"),
                    AvailableAt = index == 100 ? assignment.ValidFrom : registeredExpiration,
                    FinishedAt = index < 102 ? now.AddSeconds(-1) : null,
                    PayloadJson = JsonSerializer.Serialize(new
                    {
                        personIds = new[] { assignment.PersonId },
                        expirationAt = registeredExpiration
                    })
                });
            }
            await db.SaveChangesAsync();
            db.ChangeTracker.Clear();
            var originalIds = await db.ExecutionQueueItems.Select(x => x.Id).ToArrayAsync();

            var service = new PersonOrganizationalAssignmentExpirationService(db);
            Assert.Equal(2, await service.DiscoverDueAsync(now));
            db.ChangeTracker.Clear();
            var added = await db.ExecutionQueueItems.Where(x => !originalIds.Contains(x.Id)).ToArrayAsync();
            Assert.Equal(
                new[] { assignments[100].Id, assignments[101].Id }.Order(),
                added.Select(x => x.EntityId!.Value).Order());
            Assert.All(added, item =>
            {
                Assert.Equal(ExecutionQueueStatuses.Queued, item.Status);
                Assert.Equal(ExecutionOperationTypes.RemoveRelation, item.OperationType);
                Assert.DoesNotContain("asignación organizativa #", item.PayloadJson, StringComparison.Ordinal);
                using var payload = JsonDocument.Parse(item.PayloadJson);
                var assignment = assignments.Single(x => x.Id == item.EntityId);
                Assert.Equal(assignment.ValidTo, payload.RootElement.GetProperty("expirationAt").GetDateTimeOffset());
            });
            Assert.Equal(0, await service.DiscoverDueAsync(now));

            // El despacho/reintento puede mover AvailableAt; la causa temporal permanece en el payload.
            foreach (var item in added)
            {
                item.AvailableAt = now.AddHours(2);
                item.Status = ExecutionQueueStatuses.Retry;
            }
            await db.SaveChangesAsync();
            db.ChangeTracker.Clear();
            Assert.Equal(0, await service.DiscoverDueAsync(now.AddMinutes(1)));
            Assert.False(await db.ExecutionQueueItems.AnyAsync(x => x.EntityId == assignments[104].Id
                && x.EntityType == nameof(PersonOrganizationalAssignment)));
            Assert.Equal(1, await db.ExecutionQueueItems.CountAsync(x => x.EntityId == assignments[103].Id
                && x.EntityType == nameof(PersonOrganizationalAssignment)));
        });
    }

    [LiveSqlServerFact]
    [Trait("Category", "LiveConnector")]
    public Task PositionReconciliationScopeIncludesEveryContextWithoutIncludingOtherPositions()
    {
        return WithAccessImpactSqlFixtureAsync(async fixture =>
        {
            await fixture.TestData.LoadAsync("Validar alcance de una Posición en varias Unidades");
            var db = fixture.Db;
            var permissionIds = await db.TechnicalPermissions.OrderBy(x => x.Id).Select(x => x.Id).Take(3).ToArrayAsync();
            Assert.Equal(3, permissionIds.Length);
            var typeId = await db.OrganizationUnitTypes.Select(x => x.Id).FirstAsync();
            var person = new Person { EmployeeNumber = "TRIGGER-SCOPE", FirstName = "Persona", LastName = "Varios contextos" };
            var position = new Position { Code = "TRIGGER-SCOPE", Name = "Posición compartida" };
            var otherPosition = new Position { Code = "TRIGGER-OTHER", Name = "Posición fuera del alcance" };
            var units = Enumerable.Range(0, 3).Select(index => new OrganizationUnit
            {
                Code = $"TRIGGER-UNIT-{index}", Name = $"Unidad de alcance {index}", OrganizationUnitTypeId = typeId
            }).ToArray();
            var roles = Enumerable.Range(0, 3).Select(index => new LaborRole
            {
                Code = $"TRIGGER-ROLE-{index}", Name = $"Rol contextual {index}", Status = "Active"
            }).ToArray();
            db.AddRange(person, position, otherPosition);
            db.OrganizationUnits.AddRange(units);
            db.LaborRoles.AddRange(roles);
            await db.SaveChangesAsync();
            var pairs = units.Select((unit, index) => new OrganizationUnitPosition
            {
                OrganizationUnitId = unit.Id, PositionId = index < 2 ? position.Id : otherPosition.Id
            }).ToArray();
            db.OrganizationUnitPositions.AddRange(pairs);
            await db.SaveChangesAsync();
            var assignments = pairs.Select((pair, index) => new PersonOrganizationalAssignment
            {
                PersonId = person.Id, OrganizationUnitPositionId = pair.Id, IsPrimary = index == 0,
                ValidFrom = DateTimeOffset.UtcNow.AddDays(-1)
            }).ToArray();
            db.PersonOrganizationalAssignments.AddRange(assignments);
            db.OrganizationUnitPositionLaborRoles.AddRange(pairs.Select((pair, index) => new OrganizationUnitPositionLaborRole
            {
                OrganizationUnitPositionId = pair.Id, LaborRoleId = roles[index].Id, Status = "Active"
            }));
            db.LaborRoleTechnicalPermissionRequirements.AddRange(roles.Select((role, index) => new LaborRoleTechnicalPermissionRequirement
            {
                LaborRoleId = role.Id, TechnicalPermissionId = permissionIds[index]
            }));
            db.LaborRoleTechnicalPermissionRequirements.Add(new LaborRoleTechnicalPermissionRequirement
            {
                LaborRoleId = roles[1].Id, TechnicalPermissionId = permissionIds[0]
            });
            await db.SaveChangesAsync();
            db.ChangeTracker.Clear();

            var scopes = new PolicyAccessReconciliationScopeService(db);
            var first = await scopes.ForOrganizationalAssignmentAsync(person.Id, assignments[0].Id, default);
            Assert.Equal(new[] { permissionIds[0] }, first.TechnicalPermissionIds);
            var combined = await scopes.ForPositionAsync(person.Id, position.Id, default);
            Assert.Equal(permissionIds.Take(2).Order(), combined.TechnicalPermissionIds.Order());
            Assert.DoesNotContain(permissionIds[2], combined.TechnicalPermissionIds);
            Assert.Equal(2, combined.TechnicalPermissionIds.Count);
            var contextual = await scopes.ForOrganizationUnitPositionAsync(person.Id, pairs[0].Id, default);
            Assert.Equal(new[] { permissionIds[0] }, contextual.TechnicalPermissionIds);

            var closingIds = assignments.Take(2).Select(x => x.Id).ToArray();
            foreach (var closing in await db.PersonOrganizationalAssignments.Where(x => closingIds.Contains(x.Id)).ToArrayAsync())
                closing.ValidTo = DateTimeOffset.UtcNow.AddHours(-1);
            await db.SaveChangesAsync();
            db.ChangeTracker.Clear();
            var population = new AccessImpactPopulationQuery(db);
            Assert.Empty((await population.GetForPositionByInternalIdAsync(position.Id))!.PersonIds);
            Assert.Contains(person.Id, (await population.GetForPositionChangeByInternalIdAsync(position.Id))!.PersonIds);
            var recipients = new ApplicationConnectorAccountRecipientAccessService(db,
                new EffectiveAccessCalculationService(db), new AccessGovernancePolicyService(db),
                new NullAuditWriter(), new ExecutionQueueService(db));
            var impact = new AccessImpactService(db, new NullAuditWriter(), new EffectiveAccessCalculationService(db),
                new PassThroughSecretProtector(), recipients);
            var result = await impact.ApplyPositionModelByInternalIdAsync(person.Id, position.Id,
                new AccessImpactRequest(true, false, "Reevaluar los destinos de asignaciones ya cerradas", false));
            Assert.NotNull(result);
            Assert.True(result.Success, result.Message);
            Assert.DoesNotContain("no tiene una asignación", result.Message, StringComparison.OrdinalIgnoreCase);

            var taskCount = await db.AccessRemediationTasks.CountAsync();
            var withoutRecipientAuthority = new AccessImpactService(db, new NullAuditWriter(),
                new EffectiveAccessCalculationService(db), new PassThroughSecretProtector());
            var positionFailure = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                withoutRecipientAuthority.ApplyPositionModelByInternalIdAsync(person.Id, position.Id,
                    new AccessImpactRequest(true, false, "Servicio de receptores no disponible", false)));
            var personFailure = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                withoutRecipientAuthority.ReconcilePersonAccessByInternalIdAsync(person.Id,
                    new AccessImpactRequest(true, false, "Servicio de receptores no disponible", false)));
            Assert.Contains("autoridad y alcance completos", positionFailure.Message);
            Assert.Contains("autoridad y alcance completos", personFailure.Message);
            Assert.Equal(taskCount, await db.AccessRemediationTasks.CountAsync());
        });
    }

    [LiveSqlServerFact]
    [Trait("Category", "LiveConnector")]
    public Task LaborRoleModelRejectsValuesBeyondSqlLimitsWithoutMutatingStateSql()
        => WithAccessImpactSqlFixtureAsync(async fixture =>
        {
            var db = fixture.Db;
            var service = new LaborRoleModelService(db, new TechnicalAccessCatalogService(db),
                new NullAuditWriter(), new AccessChangeTaskApplicationService(db, new TestCurrentSysUserService()),
                new AccessImpactPopulationQuery(db), null!);
            var request = new SATAxis.Application.LaborRoles.SaveLaborRoleModelRequest(
                new string('C', 450), new string('N', 450), "Límite real del esquema SQL", "Low", "Active",
                Array.Empty<Guid>(), Array.Empty<Guid>());
            var initialRoles = await db.LaborRoles.IgnoreQueryFilters().CountAsync();
            var initialTasks = await db.ExecutionQueueItems.IgnoreQueryFilters().CountAsync();
            var invalidCode = request with { Code = new string('C', 451) };
            var invalidName = request with { Name = new string('N', 451) };
            foreach (var invalid in new[] { invalidCode, invalidName })
            {
                var error = await Assert.ThrowsAsync<InvalidOperationException>(() => service.SaveAsync(null, invalid));
                Assert.Contains("450 caracteres", error.Message, StringComparison.Ordinal);
                db.ChangeTracker.Clear();
                Assert.Equal(initialRoles, await db.LaborRoles.IgnoreQueryFilters().CountAsync());
                Assert.Equal(initialTasks, await db.ExecutionQueueItems.IgnoreQueryFilters().CountAsync());
            }
            var saved = await service.SaveAsync(null,
                request with { Code = "  " + request.Code + "  ", Name = "  " + request.Name + "  " });
            db.ChangeTracker.Clear();
            var persisted = await db.LaborRoles.AsNoTracking().SingleAsync(x => x.PublicId == saved.Id);
            Assert.Equal(request.Code, persisted.Code);
            Assert.Equal(request.Name, persisted.Name);
            var creationTask = await db.ExecutionQueueItems.AsNoTracking().SingleAsync();
            Assert.Equal(initialTasks + 1, await db.ExecutionQueueItems.IgnoreQueryFilters().CountAsync());
            var creationPayload = creationTask.PayloadJson;
            foreach (var invalid in new[] { invalidCode, invalidName })
            {
                var error = await Assert.ThrowsAsync<InvalidOperationException>(() => service.SaveAsync(saved.Id, invalid));
                Assert.Contains("450 caracteres", error.Message, StringComparison.Ordinal);
                db.ChangeTracker.Clear();
                persisted = await db.LaborRoles.AsNoTracking().SingleAsync(x => x.PublicId == saved.Id);
                Assert.Equal(request.Code, persisted.Code);
                Assert.Equal(request.Name, persisted.Name);
                Assert.Equal(initialRoles + 1, await db.LaborRoles.IgnoreQueryFilters().CountAsync());
                Assert.Equal(initialTasks + 1, await db.ExecutionQueueItems.IgnoreQueryFilters().CountAsync());
                Assert.Equal(creationPayload, (await db.ExecutionQueueItems.AsNoTracking()
                    .SingleAsync(x => x.Id == creationTask.Id)).PayloadJson);
            }
        });

    [LiveSqlServerFact]
    [Trait("Category", "LiveConnector")]
    public Task LaborRoleCreationWithTechnicalCompositionUsesCreateAndRetainsAtomicity()
    {
        return WithAccessImpactSqlFixtureAsync(async fixture =>
        {
            await fixture.TestData.LoadAsync("Validar alta gobernada con composición técnica");
            var db = fixture.Db;
            var admin = await db.SysUsers.SingleAsync(x => x.Username == "admin");
            var audit = new NullAuditWriter();
            var tasks = new AccessChangeTaskApplicationService(
                db, new TestCurrentSysUserService { SysUserPublicId = admin.PublicId });
            var population = new AccessImpactPopulationQuery(db);
            var service = new LaborRoleModelService(db, new TechnicalAccessCatalogService(db),
                audit, tasks, population, null!);
            var technicalRole = await db.TechnicalRoles.SingleAsync(x => x.Code == "SATAXIS-TEST-CORE-ROLE-VIEWER");
            var permission = await db.TechnicalPermissions.SingleAsync(x =>
                x.Code == TestDataScenarioPolicy.ActiveDirectoryPermissionPrefix + "629_TarjetasWeb");
            var request = new SATAxis.Application.LaborRoles.SaveLaborRoleModelRequest(
                "CREATE-COMPOSITION", "Alta con composición", "Prueba SQL aislada", "Low", "Active",
                new[] { technicalRole.PublicId }, new[] { permission.PublicId },
                Reason: "Validar la fotografía de una entidad nueva");
            var requested = await service.SaveAsync(null, request);
            db.ChangeTracker.Clear();
            var saved = await db.LaborRoles.SingleAsync(x => x.PublicId == requested.Id);
            Assert.True(saved.Id > 0);
            Assert.Equal("Pending", saved.Status);
            Assert.True(requested.ModelChangePending);
            var task = await db.ExecutionQueueItems.SingleAsync(x => x.PublicId == requested.ModelChangeTaskId);
            Assert.Equal(ExecutionOperationTypes.Create, task.OperationType);
            var snapshot = await db.AccessChangeEntitySnapshots.SingleAsync(x => x.ExecutionQueueItemId == task.Id);
            Assert.Equal("{}", snapshot.BeforeJson);
            using var after = JsonDocument.Parse(snapshot.AfterJson);
            Assert.Equal(requested.Id, after.RootElement.GetProperty("Id").GetGuid());
            Assert.Equal("Active", after.RootElement.GetProperty("Status").GetString());
            Assert.Equal(technicalRole.PublicId, after.RootElement.GetProperty("TechnicalRoleIds")[0].GetGuid());
            Assert.Equal(permission.PublicId, after.RootElement.GetProperty("TechnicalPermissionIds")[0].GetGuid());
            Assert.Empty((await population.GetForLaborRoleByInternalIdAsync(saved.Id))!.PersonIds);
            Assert.False(await db.LaborRoleTechnicalRoleRequirements.AnyAsync(x => x.LaborRoleId == saved.Id));
            Assert.False(await db.LaborRoleTechnicalPermissionRequirements.AnyAsync(x => x.LaborRoleId == saved.Id));
            var reopened = (await service.GetAsync(requested.Id))!;
            Assert.True(reopened.ModelChangePending);
            Assert.Equal(requested.ModelChangeTaskId, reopened.ModelChangeTaskId);
            Assert.Equal(new[] { technicalRole.PublicId }, reopened.TechnicalRoles.Select(x => x.Id));
            Assert.Equal(new[] { permission.PublicId }, reopened.TechnicalPermissions.Select(x => x.Id));
            Assert.Empty(reopened.TechnicalRoleRemovalPendingIds);
            Assert.Empty(reopened.TechnicalPermissionRemovalPendingIds);
            var impact = new AccessImpactService(db, audit, new EffectiveAccessCalculationService(db),
                new PassThroughSecretProtector());
            task.Status = ExecutionQueueStatuses.Running;
            await db.SaveChangesAsync();
            await impact.ApplyLaborRoleModelChangeByInternalIdAsync(saved.Id, snapshot.AfterJson, task.Id);
            db.ChangeTracker.Clear();
            Assert.Equal("Active", await db.LaborRoles.Where(x => x.Id == saved.Id).Select(x => x.Status).SingleAsync());
            Assert.Equal(technicalRole.Id, await db.LaborRoleTechnicalRoleRequirements
                .Where(x => x.LaborRoleId == saved.Id).Select(x => x.TechnicalRoleId).SingleAsync());
            Assert.Equal(permission.Id, await db.LaborRoleTechnicalPermissionRequirements
                .Where(x => x.LaborRoleId == saved.Id).Select(x => x.TechnicalPermissionId).SingleAsync());
            Assert.False(await db.ExecutionQueueItems.AnyAsync(x => x.ParentExecutionQueueItemId == task.Id));
            Assert.NotNull(await db.AccessChangeEntitySnapshots.Where(x => x.ExecutionQueueItemId == task.Id)
                .Select(x => x.AppliedAt).SingleAsync());
            var appliedVersion = await db.LaborRoles.Where(x => x.Id == saved.Id).Select(x => x.RowVersion).SingleAsync();
            await impact.ApplyLaborRoleModelChangeByInternalIdAsync(saved.Id, snapshot.AfterJson, task.Id);
            db.ChangeTracker.Clear();
            Assert.Equal(appliedVersion, await db.LaborRoles.Where(x => x.Id == saved.Id).Select(x => x.RowVersion).SingleAsync());

            var queueCount = await db.ExecutionQueueItems.CountAsync();
            var failureService = new LaborRoleModelService(db, new TechnicalAccessCatalogService(db),
                new TriggerFailureAuditWriter(), tasks, population, null!);
            await Assert.ThrowsAsync<InvalidOperationException>(() => failureService.SaveAsync(null,
                request with { Code = "CREATE-COMPOSITION-ROLLBACK", Name = "Alta que debe revertirse" }));
            db.ChangeTracker.Clear();
            Assert.False(await db.LaborRoles.IgnoreQueryFilters().AnyAsync(x => x.Code == "CREATE-COMPOSITION-ROLLBACK"));
            Assert.Equal(queueCount, await db.ExecutionQueueItems.CountAsync());
            Assert.Equal("Active", await db.LaborRoles.Where(x => x.Id == saved.Id).Select(x => x.Status).SingleAsync());
        });
    }

    [LiveSqlServerFact]
    [Trait("Category", "LiveConnector")]
    public Task LaborRoleStatusChangesStayProposedAndCanApplyInBothDirections()
    {
        return WithAccessImpactSqlFixtureAsync(async fixture =>
        {
            await fixture.TestData.LoadAsync("Validar cambios de estado gobernados del Rol Laboral");
            var db = fixture.Db;
            var audit = new NullAuditWriter();
            var admin = await db.SysUsers.SingleAsync(x => x.Username == "admin");
            var tasks = new SATAxis.Infrastructure.Operations.AccessChangeTaskApplicationService(
                db, new TestCurrentSysUserService { SysUserPublicId = admin.PublicId });
            var population = new SATAxis.Infrastructure.Batch.AccessImpactPopulationQuery(db);
            var service = new LaborRoleModelService(db, new TechnicalAccessCatalogService(db),
                audit, tasks, population, null!);
            var role = await db.LaborRoles.SingleAsync(x => x.Code == "RLAB_CAJERO");
            var roleId = role.Id;
            var rolePublicId = role.PublicId;
            var impact = new AccessImpactService(db, audit, new EffectiveAccessCalculationService(db),
                new PassThroughSecretProtector());

            foreach (var desiredStatus in new[] { "Inactive", "Active" })
            {
                var initial = (await service.GetAsync(rolePublicId))!;
                var members = (await population.GetForLaborRoleByInternalIdAsync(roleId))!.PersonIds.ToArray();
                Assert.NotEmpty(members);
                var requested = await service.SaveAsync(rolePublicId,
                    new SATAxis.Application.LaborRoles.SaveLaborRoleModelRequest(
                        initial.Code, initial.Name, initial.Description, initial.Criticality, desiredStatus,
                        initial.TechnicalRoles.Select(x => x.Id).ToArray(),
                        initial.TechnicalPermissions.Select(x => x.Id).ToArray(),
                        initial.RowVersion, "Cambiar exclusivamente el estado"));
                Assert.True(requested.ModelChangePending);
                Assert.Equal(initial.Status, requested.Status);
                db.ChangeTracker.Clear();
                var task = await db.ExecutionQueueItems.SingleAsync(x => x.PublicId == requested.ModelChangeTaskId);
                Assert.Equal(
                    desiredStatus == "Active" ? ExecutionOperationTypes.Activate : ExecutionOperationTypes.Deactivate,
                    task.OperationType);
                var snapshot = await db.AccessChangeEntitySnapshots.SingleAsync(x => x.ExecutionQueueItemId == task.Id);
                using var after = JsonDocument.Parse(snapshot.AfterJson);
                Assert.Equal(desiredStatus, after.RootElement.GetProperty("Status").GetString());

                var reopened = (await service.GetAsync(rolePublicId))!;
                Assert.True(reopened.ModelChangePending);
                Assert.Equal(requested.ModelChangeTaskId, reopened.ModelChangeTaskId);
                Assert.Equal(initial.TechnicalRoles.Select(x => x.Id).Order(), reopened.TechnicalRoles.Select(x => x.Id).Order());
                Assert.Equal(initial.TechnicalPermissions.Select(x => x.Id).Order(), reopened.TechnicalPermissions.Select(x => x.Id).Order());
                Assert.Empty(reopened.TechnicalRoleRemovalPendingIds);
                Assert.Empty(reopened.TechnicalPermissionRemovalPendingIds);

                // Se comprueba el aplicador interno; la aprobación/despacho integral tiene su escenario propio.
                task.Status = ExecutionQueueStatuses.Running;
                await db.SaveChangesAsync();
                await impact.ApplyLaborRoleModelChangeByInternalIdAsync(roleId, snapshot.AfterJson, task.Id);
                db.ChangeTracker.Clear();
                Assert.Equal(desiredStatus, await db.LaborRoles.Where(x => x.Id == roleId).Select(x => x.Status).SingleAsync());
                Assert.Equal(members, (await population.GetForLaborRoleByInternalIdAsync(roleId))!.PersonIds);
                var applied = (await service.GetAsync(rolePublicId))!;
                Assert.Equal(initial.TechnicalRoles.Select(x => x.Id).Order(), applied.TechnicalRoles.Select(x => x.Id).Order());
                Assert.Equal(initial.TechnicalPermissions.Select(x => x.Id).Order(), applied.TechnicalPermissions.Select(x => x.Id).Order());

                var completed = await db.ExecutionQueueItems.SingleAsync(x => x.Id == task.Id);
                completed.Status = ExecutionQueueStatuses.Completed;
                completed.FinishedAt = DateTimeOffset.UtcNow;
                await db.SaveChangesAsync();
            }

            var removed = await db.LaborRoles.SingleAsync(x => x.Id == roleId);
            removed.IsDeleted = true;
            await db.SaveChangesAsync();
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                impact.ApplyLaborRoleModelChangeByInternalIdAsync(roleId, "{\"Status\":\"Active\"}", null));
            db.ChangeTracker.Clear();
            Assert.True(await db.LaborRoles.IgnoreQueryFilters().Where(x => x.Id == roleId).Select(x => x.IsDeleted).SingleAsync());
        });
    }

    [LiveSqlServerFact]
    [Trait("Category", "LiveConnector")]
    public Task ContextualRoleChangeIsAtomicAndWorkerResolvesOnlyItsCurrentAndHistoricalPersons()
    {
        return WithAccessImpactSqlFixtureAsync(async fixture =>
        {
            await fixture.TestData.LoadAsync("Alcance contextual SQL aislado y destinos técnicos fijados");
            var db = fixture.Db;
            var permissions = await db.TechnicalPermissions.AsNoTracking().Where(x => !x.IsDeleted && x.Status == "Active")
                .OrderBy(x => x.Id).Take(3).ToArrayAsync();
            var type = new OrganizationUnitType { Code = "CTX-TYPE", Name = "Unidad contextual" };
            db.OrganizationUnitTypes.Add(type);
            await db.SaveChangesAsync();
            var units = Enumerable.Range(0, 2).Select(index => new OrganizationUnit
            {
                Code = $"CTX-{index}", Name = $"Unidad contextual {index}", OrganizationUnitTypeId = type.Id
            }).ToArray();
            var position = new Position { Code = "CTX-POS", Name = "Posición compartida" };
            var roles = Enumerable.Range(0, 2).Select(index => new LaborRole
            {
                Code = $"CTX-ROLE-{index}", Name = $"Rol contextual {index}", Status = "Active"
            }).ToArray();
            var persons = Enumerable.Range(0, 3).Select(index => new Person
            {
                EmployeeNumber = $"CTX-PERSON-{index}", FirstName = "Persona", LastName = $"Contextual {index}"
            }).ToArray();
            db.OrganizationUnits.AddRange(units);
            db.Positions.Add(position);
            db.LaborRoles.AddRange(roles);
            db.Persons.AddRange(persons);
            await db.SaveChangesAsync();
            var pairs = units.Select(unit => new OrganizationUnitPosition
            {
                OrganizationUnitId = unit.Id, PositionId = position.Id
            }).ToArray();
            db.OrganizationUnitPositions.AddRange(pairs);
            await db.SaveChangesAsync();
            db.LaborRoleTechnicalPermissionRequirements.AddRange(
                new LaborRoleTechnicalPermissionRequirement { LaborRoleId = roles[0].Id, TechnicalPermissionId = permissions[0].Id },
                new LaborRoleTechnicalPermissionRequirement { LaborRoleId = roles[1].Id, TechnicalPermissionId = permissions[1].Id });
            await db.SaveChangesAsync();
            db.PersonOrganizationalAssignments.AddRange(
                new PersonOrganizationalAssignment
                {
                    PersonId = persons[0].Id, OrganizationUnitPositionId = pairs[0].Id,
                    ValidFrom = DateTimeOffset.UtcNow.AddDays(-2), ValidTo = DateTimeOffset.UtcNow.AddDays(-1)
                },
                new PersonOrganizationalAssignment
                {
                    PersonId = persons[1].Id, OrganizationUnitPositionId = pairs[1].Id,
                    ValidFrom = DateTimeOffset.UtcNow.AddDays(-1)
                });
            await db.SaveChangesAsync();
            var admin = await db.SysUsers.SingleAsync(x => x.Username == "admin");
            var tasks = new AccessChangeTaskApplicationService(db,
                new TestCurrentSysUserService { SysUserPublicId = admin.PublicId });
            var failing = new OrganizationUnitPositionLifecycleService(db, new TriggerFailureAuditWriter(), tasks, null!);
            await Assert.ThrowsAsync<InvalidOperationException>(() => failing.SyncLaborRolesAsync(
                pairs[0].PublicId, new SyncOrganizationUnitPositionLaborRolesRequest([roles[0].PublicId]) { RowVersion = pairs[0].RowVersion }));
            db.ChangeTracker.Clear();
            Assert.False(await db.OrganizationUnitPositionLaborRoles.AnyAsync(x => x.OrganizationUnitPositionId == pairs[0].Id));
            Assert.False(await db.ExecutionQueueItems.AnyAsync(x => x.EntityType == nameof(OrganizationUnitPosition)
                && x.EntityId == pairs[0].Id));
            Assert.False(await db.AccessChangeEntitySnapshots.AnyAsync(x => x.EntityType == nameof(OrganizationUnitPosition)
                && x.EntityId == pairs[0].Id));

            var lifecycle = new OrganizationUnitPositionLifecycleService(db, new NullAuditWriter(), tasks, null!);
            var response = await lifecycle.SyncLaborRolesAsync(
                pairs[0].PublicId, new SyncOrganizationUnitPositionLaborRolesRequest([roles[0].PublicId]) { RowVersion = pairs[0].RowVersion });
            var model = Assert.IsType<OrganizationUnitPositionLaborRoleModel>(response.Value);
            Assert.NotNull(model.ReconciliationTaskId);
            db.ChangeTracker.Clear();
            var parent = await db.ExecutionQueueItems.SingleAsync(x => x.PublicId == model.ReconciliationTaskId);
            Assert.Equal(ExecutionQueueTypes.AccessModelReconciliation, parent.JobType);
            Assert.Equal(ExecutionOperationTypes.UpdateAttributes, parent.OperationType);
            using (var payload = JsonDocument.Parse(parent.PayloadJson))
            {
                Assert.Equal(new[] { persons[0].Id },
                    payload.RootElement.GetProperty("personIds").EnumerateArray().Select(x => x.GetInt64()));
            }
            var repeated = Assert.IsType<OrganizationUnitPositionLaborRoleModel>(
                (await lifecycle.SyncLaborRolesAsync(pairs[0].PublicId,
                    new SyncOrganizationUnitPositionLaborRolesRequest([roles[0].PublicId]) { RowVersion = pairs[0].RowVersion })).Value);
            Assert.Equal(model.ReconciliationTaskId, repeated.ReconciliationTaskId);
            Assert.Equal(1, await db.ExecutionQueueItems.CountAsync(x => x.EntityType == nameof(OrganizationUnitPosition)
                && x.EntityId == pairs[0].Id));
            Assert.Equal(model.ReconciliationTaskId, Assert.IsType<OrganizationUnitPositionLaborRoleModel>(
                (await lifecycle.GetLaborRolesAsync(pairs[0].PublicId)).Value).ReconciliationTaskId);

            // La Persona incorporada después de registrar la causa entra al alcance del Worker.
            // Un cambio posterior a la aplicación no amplía los destinos conservados para sus hijos.
            db.PersonOrganizationalAssignments.Add(new PersonOrganizationalAssignment
            {
                PersonId = persons[2].Id, OrganizationUnitPositionId = pairs[0].Id,
                ValidFrom = DateTimeOffset.UtcNow.AddMinutes(-1)
            });
            parent.Status = ExecutionQueueStatuses.Running;
            parent.LockedByWorkerName = "contextual-sql-worker";
            parent.LockedUntil = DateTimeOffset.UtcNow.AddMinutes(10);
            await db.SaveChangesAsync();
            db.ChangeTracker.Clear();
            var queue = new ExecutionQueueService(db);
            await Assert.ThrowsAsync<InvalidOperationException>(() => queue.ConfirmContextualModelPopulationByInternalIdAsync(parent.Id, "otro-worker"));
            db.ChangeTracker.Clear();
            Assert.False((await ModelReconciliationCheckpointReader.ReadAsync(db,
                await db.ExecutionQueueItems.SingleAsync(x => x.Id == parent.Id), default))!.PopulationResolved);
            var registeredSnapshot = await db.AccessChangeEntitySnapshots.SingleAsync(x => x.ExecutionQueueItemId == parent.Id);
            Assert.True((int)(await lifecycle.ApplyLaborRoleChangeByInternalIdAsync(pairs[0].Id, registeredSnapshot.AfterJson, parent.Id)).Status < 400);
            db.LaborRoleTechnicalPermissionRequirements.Add(new LaborRoleTechnicalPermissionRequirement
                { LaborRoleId = roles[0].Id, TechnicalPermissionId = permissions[2].Id });
            await db.SaveChangesAsync(); db.ChangeTracker.Clear();
            var options = new DbContextOptionsBuilder<SataxisDbContext>()
                .UseSqlServer(db.Database.GetConnectionString(), sql => sql.CommandTimeout(120)
                    .MigrationsHistoryTable("__EFMigrationsHistory", SataxisDbContext.DefaultSchema)).Options;
            await using var runtimeServices = CreateReconciliationRuntimeServices(options);
            await using var runtime = CreateReconciliationRuntime(runtimeServices, parent.Id, parent.LockedByWorkerName);
            var handler = new AccessImpactQueueJobHandler(null!, new AccessImpactPopulationQuery(db),
                lifecycle, null!, null!, null!, null!, executionQueue: queue);
            var context = new ExecutionQueueJobContext((await queue.GetByInternalIdAsync(parent.Id))!,
                QueuePayload.Parse(parent.PayloadJson), runtime);
            var result = JsonSerializer.SerializeToElement(await handler.HandleAsync(context, default));
            Assert.Equal(1, result.GetProperty("affectedPersons").GetInt32());
            Assert.Equal(2, result.GetProperty("reconciledPersons").GetInt32());
            Assert.Equal(2, result.GetProperty("queued").GetInt32());
            db.ChangeTracker.Clear();
            parent = await db.ExecutionQueueItems.SingleAsync(x => x.Id == parent.Id);
            var confirmedScope = (await ModelReconciliationCheckpointReader.ReadAsync(db, parent, default))!;
            Assert.True(confirmedScope.PopulationResolved);
            Assert.Equal(new[] { persons[0].Id, persons[2].Id }.Order(), confirmedScope.PersonScopes.Keys.Order());
            db.PersonOrganizationalAssignments.Add(new PersonOrganizationalAssignment
            {
                PersonId = persons[1].Id, OrganizationUnitPositionId = pairs[0].Id,
                ValidFrom = DateTimeOffset.UtcNow.AddMinutes(-1)
            });
            await db.SaveChangesAsync();
            await handler.HandleAsync(context, default);
            db.ChangeTracker.Clear();
            var children = await db.ExecutionQueueItems.Where(x => x.ParentExecutionQueueItemId == parent.Id).ToArrayAsync();
            Assert.Equal(new[] { persons[0].Id, persons[2].Id }.Order(), children.Select(x => x.EntityId!.Value).Order());
            Assert.All(children, child => Assert.Equal(ExecutionQueueTypes.AccessModelPersonReconciliation, child.JobType));
            Assert.All(children, child => Assert.Equal(new[] { permissions[0].Id },
                JsonSerializer.Deserialize<AccessModelPersonReconciliationRequest>(child.PayloadJson)!.ReconciliationScope!.TechnicalPermissionIds));
            Assert.DoesNotContain(children, child => child.EntityId == persons[1].Id);
        });
    }

    [LiveSqlServerFact]
    [Trait("Category", "LiveConnector")]
    public Task PersonReactivationRegistersOnceAndPreservesAgileAssignments()
    {
        return WithAccessImpactSqlFixtureAsync(async fixture =>
        {
            await fixture.TestData.LoadAsync("Validar activación de Persona con asignaciones Agile conservadas");
            var db = fixture.Db;
            var personId = await db.PersonAgileRoleAssignments
                .Where(x => !x.IsDeleted && db.PersonOrganizationalAssignments.Any(a => a.PersonId == x.PersonId && !a.IsDeleted))
                .Select(x => x.PersonId).FirstAsync();
            var person = await db.Persons.AsNoTracking().SingleAsync(x => x.Id == personId);
            var agileAssignmentIds = await db.PersonAgileRoleAssignments.IgnoreQueryFilters()
                .Where(x => x.PersonId == personId && !x.IsDeleted).Select(x => x.Id).ToArrayAsync();
            Assert.NotEmpty(agileAssignmentIds);
            var admin = await db.SysUsers.SingleAsync(x => x.Username == "admin");
            var executionQueue = new ExecutionQueueService(db);
            var tasks = new AccessChangeTaskApplicationService(db,
                new TestCurrentSysUserService { SysUserPublicId = admin.PublicId },
                executionQueue: executionQueue);
            var calculator = new EffectiveAccessCalculationService(db);
            var recipients = new ApplicationConnectorAccountRecipientAccessService(
                db,
                calculator,
                new AccessGovernancePolicyService(db),
                new NullAuditWriter(),
                executionQueue);
            var impact = new AccessImpactService(
                db,
                new NullAuditWriter(),
                calculator,
                new PassThroughSecretProtector(),
                recipients);
            var formal = new FormalOrganizationLifecycleService(
                db,
                new NullAuditWriter(),
                new RelationshipPublicBoundaryService(db),
                tasks);
            var options = new DbContextOptionsBuilder<SataxisDbContext>()
                .UseSqlServer(db.Database.GetConnectionString(), sql => sql.CommandTimeout(120)
                    .MigrationsHistoryTable("__EFMigrationsHistory", SataxisDbContext.DefaultSchema)).Options;
            await using var runtimeServices = CreateReconciliationRuntimeServices(options);
            var handler = new AccessImpactQueueJobHandler(
                impact,
                new AccessImpactPopulationQuery(db),
                null!,
                formal,
                null!,
                null!,
                null!,
                executionQueue: executionQueue,
                sodActivationGuard: new SoDActivationGuard(db));

            var deactivation = JsonSerializer.Deserialize<Person>(JsonSerializer.Serialize(person))!;
            deactivation.EmploymentStatus = "Inactive";
            Assert.Equal(UseCaseHttpStatus.Accepted, (await tasks.UpdatePersonByInternalIdAsync(personId, deactivation)).Status);
            db.ChangeTracker.Clear();
            Assert.Equal("Active", await db.Persons.Where(x => x.Id == personId).Select(x => x.EmploymentStatus).SingleAsync());
            var removal = await db.ExecutionQueueItems.SingleAsync(x => x.EntityType == nameof(Person)
                && x.EntityId == personId && x.JobType == ExecutionQueueTypes.AgilePersonLifecycle);
            Assert.Equal(ExecutionOperationTypes.Deactivate, removal.OperationType);
            removal.Status = ExecutionQueueStatuses.Running;
            removal.LockedByWorkerName = "person-deactivation-worker";
            removal.LockedUntil = DateTimeOffset.UtcNow.AddMinutes(10);
            await db.SaveChangesAsync();
            db.ChangeTracker.Clear();
            await using (var runtime = CreateReconciliationRuntime(runtimeServices, removal.Id, removal.LockedByWorkerName))
            {
                var context = new ExecutionQueueJobContext(
                    (await executionQueue.GetByInternalIdAsync(removal.Id))!,
                    QueuePayload.Parse(removal.PayloadJson),
                    runtime);
                await handler.HandleAsync(context, default);
            }
            db.ChangeTracker.Clear();
            removal = await db.ExecutionQueueItems.SingleAsync(x => x.Id == removal.Id);
            removal.Status = ExecutionQueueStatuses.Completed;
            removal.FinishedAt = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync();
            db.ChangeTracker.Clear();
            Assert.Equal("Inactive", await db.Persons.Where(x => x.Id == personId).Select(x => x.EmploymentStatus).SingleAsync());
            Assert.Equal(agileAssignmentIds.Length, await db.PersonAgileRoleAssignments.IgnoreQueryFilters()
                .CountAsync(x => agileAssignmentIds.Contains(x.Id) && !x.IsDeleted));
            await using (var failingDb = CreateTriggerFailureDatabase(db))
            {
                var activation = await db.Persons.AsNoTracking().SingleAsync(x => x.Id == personId);
                activation.EmploymentStatus = "Active";
                var failingTasks = new AccessChangeTaskApplicationService(failingDb,
                    new TestCurrentSysUserService { SysUserPublicId = admin.PublicId });
                await Assert.ThrowsAsync<InvalidOperationException>(() => failingTasks.UpdatePersonByInternalIdAsync(personId, activation));
            }
            db.ChangeTracker.Clear();
            Assert.Equal("Inactive", await db.Persons.Where(x => x.Id == personId).Select(x => x.EmploymentStatus).SingleAsync());
            person = await db.Persons.AsNoTracking().SingleAsync(x => x.Id == personId);
            person.EmploymentStatus = "Active";
            var response = await tasks.UpdatePersonByInternalIdAsync(personId, person);
            Assert.Equal(UseCaseHttpStatus.Accepted, response.Status);
            db.ChangeTracker.Clear();
            Assert.Equal("Inactive", await db.Persons.Where(x => x.Id == personId).Select(x => x.EmploymentStatus).SingleAsync());
            var registration = await db.ExecutionQueueItems.SingleAsync(x => x.EntityType == nameof(Person)
                && x.EntityId == personId && x.JobType == ExecutionQueueTypes.AccessModelReconciliation);
            Assert.Equal(ExecutionOperationTypes.Activate, registration.OperationType);
            registration.Status = ExecutionQueueStatuses.Running;
            registration.LockedByWorkerName = "person-activation-worker";
            registration.LockedUntil = DateTimeOffset.UtcNow.AddMinutes(10);
            await db.SaveChangesAsync();
            db.ChangeTracker.Clear();
            await using (var runtime = CreateReconciliationRuntime(runtimeServices, registration.Id, registration.LockedByWorkerName))
            {
                var context = new ExecutionQueueJobContext(
                    (await executionQueue.GetByInternalIdAsync(registration.Id))!,
                    QueuePayload.Parse(registration.PayloadJson),
                    runtime);
                await handler.HandleAsync(context, default);
            }
            db.ChangeTracker.Clear();
            registration = await db.ExecutionQueueItems.SingleAsync(x => x.Id == registration.Id);
            registration.Status = ExecutionQueueStatuses.Completed;
            registration.FinishedAt = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync();
            db.ChangeTracker.Clear();
            Assert.Equal("Active", await db.Persons.Where(x => x.Id == personId).Select(x => x.EmploymentStatus).SingleAsync());
            Assert.Equal(agileAssignmentIds.Length, await db.PersonAgileRoleAssignments.IgnoreQueryFilters()
                .CountAsync(x => agileAssignmentIds.Contains(x.Id) && !x.IsDeleted));
            var calculation = (await new EffectiveAccessCalculationService(db).CalculateAsync(personId, DateTimeOffset.UtcNow))!;
            Assert.True(calculation.Roles.Any(x => x.Expected) || calculation.Permissions.Any(x => x.Expected));
            person = await db.Persons.AsNoTracking().SingleAsync(x => x.Id == personId);
            await tasks.UpdatePersonByInternalIdAsync(personId, person);
            db.ChangeTracker.Clear();
            Assert.Equal(1, await db.ExecutionQueueItems.CountAsync(x => x.EntityType == nameof(Person)
                && x.EntityId == personId && x.JobType == ExecutionQueueTypes.AccessModelReconciliation));
        });
    }

    [LiveSqlServerFact]
    [Trait("Category", "LiveConnector")]
    public Task MovingPositionLaborRoleRegistersBothPopulationsAndRollsBackWithItsCause()
    {
        return WithAccessImpactSqlFixtureAsync(async fixture =>
        {
            await fixture.TestData.LoadAsync("Validar cambio de Posición y Rol Laboral de un vínculo");
            var db = fixture.Db;
            var link = await db.PositionLaborRoles.FirstAsync(x => db.OrganizationUnitPositions.Any(pair =>
                pair.PositionId == x.PositionId && db.PersonOrganizationalAssignments.Any(a => a.OrganizationUnitPositionId == pair.Id)));
            var oldPositionId = link.PositionId;
            var oldLaborRoleId = link.LaborRoleId;
            var oldStatus = link.Status;
            var newPosition = await db.Positions.FirstAsync(x => x.Id != oldPositionId && db.OrganizationUnitPositions.Any(pair =>
                pair.PositionId == x.Id && db.PersonOrganizationalAssignments.Any(a => a.OrganizationUnitPositionId == pair.Id)));
            var newRole = await db.LaborRoles.FirstAsync(x => x.Id != oldLaborRoleId && x.Status == "Active"
                && !db.PositionLaborRoles.Any(other => other.PositionId == newPosition.Id && other.LaborRoleId == x.Id));
            var request = new SavePositionLaborRoleRequest(newPosition.PublicId, newRole.PublicId, "Inactive") { RowVersion = link.RowVersion };
            var admin = await db.SysUsers.SingleAsync(x => x.Username == "admin");
            var tasks = new AccessChangeTaskApplicationService(db,
                new TestCurrentSysUserService { SysUserPublicId = admin.PublicId });
            var population = new AccessImpactPopulationQuery(db);
            var oldPopulation = (await population.GetForPositionChangeByInternalIdAsync(oldPositionId))!.PersonIds;
            var newPopulation = (await population.GetForPositionChangeByInternalIdAsync(newPosition.Id))!.PersonIds;
            var effectiveOldPopulation = (await population.GetForPositionByInternalIdAsync(oldPositionId))!.PersonIds;
            Assert.NotEmpty(oldPopulation);
            Assert.NotEmpty(newPopulation);
            Assert.NotEmpty(effectiveOldPopulation);
            var expectedPeople = oldPopulation.Union(newPopulation).Order().ToArray();
            var failing = new FormalOrganizationRelationshipLifecycleService(db,
                new TriggerFailureAuditWriter(), tasks, population, null!);
            await Assert.ThrowsAsync<InvalidOperationException>(() => failing.SavePositionLaborRoleAsync(link.PublicId, request));
            db.ChangeTracker.Clear();
            var unchanged = await db.PositionLaborRoles.SingleAsync(x => x.Id == link.Id);
            Assert.Equal(oldPositionId, unchanged.PositionId);
            Assert.Equal(oldLaborRoleId, unchanged.LaborRoleId);
            Assert.Equal(oldStatus, unchanged.Status);
            Assert.False(await db.ExecutionQueueItems.AnyAsync(x => x.EntityType == nameof(PositionLaborRole) && x.EntityId == link.Id));

            var lifecycle = new FormalOrganizationRelationshipLifecycleService(db,
                new NullAuditWriter(), tasks, population, null!);
            Assert.Equal(UseCaseHttpStatus.Ok, (await lifecycle.SavePositionLaborRoleAsync(link.PublicId, request)).Status);
            db.ChangeTracker.Clear();
            var changed = await db.PositionLaborRoles.SingleAsync(x => x.Id == link.Id);
            Assert.Equal(oldPositionId, changed.PositionId);
            Assert.Equal(oldLaborRoleId, changed.LaborRoleId);
            Assert.Equal(oldStatus, changed.Status);
            var parent = await db.ExecutionQueueItems.SingleAsync(x => x.EntityType == nameof(PositionLaborRole) && x.EntityId == link.Id);
            using var payload = JsonDocument.Parse(parent.PayloadJson);
            Assert.Equal(expectedPeople, payload.RootElement.GetProperty("personIds").EnumerateArray().Select(x => x.GetInt64()));
            Assert.Equal(new[] { oldPositionId, newPosition.Id }.Order(),
                FormalRoleLinkChangeScope.ReadPositionIds(payload.RootElement.GetProperty("beforeJson").GetString()!,
                    payload.RootElement.GetProperty("afterJson").GetString()!));
            Assert.Equal(UseCaseHttpStatus.Conflict, (await lifecycle.SavePositionLaborRoleAsync(link.PublicId, request)).Status);
            db.ChangeTracker.Clear();
            Assert.Equal(1, await db.ExecutionQueueItems.CountAsync(x => x.EntityType == nameof(PositionLaborRole) && x.EntityId == link.Id));

            parent = await db.ExecutionQueueItems.SingleAsync(x => x.Id == parent.Id);
            parent.Status = ExecutionQueueStatuses.Running;
            parent.LockedByWorkerName = "formal-link-sql-worker";
            parent.LockedUntil = DateTimeOffset.UtcNow.AddMinutes(10);
            await db.SaveChangesAsync();
            db.ChangeTracker.Clear();
            var queue = new ExecutionQueueService(db);
            var options = new DbContextOptionsBuilder<SataxisDbContext>()
                .UseSqlServer(db.Database.GetConnectionString(), sql => sql.CommandTimeout(120)
                    .MigrationsHistoryTable("__EFMigrationsHistory", SataxisDbContext.DefaultSchema)).Options;
            await using var services = CreateReconciliationRuntimeServices(options);
            await using var runtime = CreateReconciliationRuntime(services, parent.Id, parent.LockedByWorkerName);
            var handler = new AccessImpactQueueJobHandler(null!, population, null!, null!, lifecycle, null!, null!, executionQueue: queue);
            var context = new ExecutionQueueJobContext((await queue.GetByInternalIdAsync(parent.Id))!,
                QueuePayload.Parse(parent.PayloadJson), runtime);
            var result = JsonSerializer.SerializeToElement(await handler.HandleAsync(context, default));
            // El registro contempla ambas Posiciones. Al quedar inactivo el vínculo,
            // sólo la población anterior pierde una causa de acceso.
            Assert.Equal(effectiveOldPopulation.Count, result.GetProperty("queued").GetInt32());
            db.ChangeTracker.Clear();
            changed = await db.PositionLaborRoles.SingleAsync(x => x.Id == link.Id);
            Assert.Equal(newPosition.Id, changed.PositionId);
            Assert.Equal(newRole.Id, changed.LaborRoleId);
            Assert.Equal("Inactive", changed.Status);
            Assert.Equal(effectiveOldPopulation.Order(), await db.ExecutionQueueItems.Where(x => x.ParentExecutionQueueItemId == parent.Id)
                .OrderBy(x => x.EntityId).Select(x => x.EntityId!.Value).ToArrayAsync());
        });
    }

    [LiveSqlServerFact]
    [Trait("Category", "LiveConnector")]
    public Task CreatingPositionLaborRoleUsesInertDraftAndAppliesOnlyInWorkerSql()
    {
        return WithAccessImpactSqlFixtureAsync(async fixture =>
        {
            await fixture.TestData.LoadAsync("Validar alta gobernada de vínculo Posición–Rol Laboral");
            var db = fixture.Db;
            var position = await db.Positions.FirstAsync(x => x.Status == "Active"
                && db.OrganizationUnitPositions.Any(pair => pair.PositionId == x.Id
                    && db.PersonOrganizationalAssignments.Any(a => a.OrganizationUnitPositionId == pair.Id)));
            var role = await db.LaborRoles.FirstAsync(x => x.Status == "Active"
                && !db.PositionLaborRoles.Any(link => !link.IsDeleted
                    && link.PositionId == position.Id && link.LaborRoleId == x.Id));
            var admin = await db.SysUsers.SingleAsync(x => x.Username == "admin");
            var tasks = new AccessChangeTaskApplicationService(db,
                new TestCurrentSysUserService { SysUserPublicId = admin.PublicId });
            var population = new AccessImpactPopulationQuery(db);
            var lifecycle = new FormalOrganizationRelationshipLifecycleService(
                db, new NullAuditWriter(), tasks, population, null!);
            var request = new SavePositionLaborRoleRequest(position.PublicId, role.PublicId, "Active");

            var first = await lifecycle.SavePositionLaborRoleAsync(null, request);
            Assert.Equal(UseCaseHttpStatus.Created, first.Status);
            var firstId = Assert.IsType<PositionLaborRoleResponse>(first.Value).Id;
            var firstDraft = await db.PositionLaborRoles.SingleAsync(x => x.PublicId == firstId);
            Assert.Equal("Pending", firstDraft.Status);
            Assert.False(await db.PositionLaborRoles.AnyAsync(x => x.Id == firstDraft.Id
                && (x.Status == "Active" || x.Status == "Activo" || x.Status == "")));
            var firstTask = await db.ExecutionQueueItems.SingleAsync(x => x.EntityType == nameof(PositionLaborRole)
                && x.EntityId == firstDraft.Id);
            Assert.Equal(UseCaseHttpStatus.Ok, (await tasks.RevertAsync(firstTask.PublicId)).Status);
            db.ChangeTracker.Clear();
            Assert.False(await db.PositionLaborRoles.IgnoreQueryFilters().AnyAsync(x => x.Id == firstDraft.Id));

            var second = await lifecycle.SavePositionLaborRoleAsync(null, request);
            Assert.Equal(UseCaseHttpStatus.Created, second.Status);
            var secondId = Assert.IsType<PositionLaborRoleResponse>(second.Value).Id;
            var draft = await db.PositionLaborRoles.SingleAsync(x => x.PublicId == secondId);
            Assert.Equal("Pending", draft.Status);
            var parent = await db.ExecutionQueueItems.SingleAsync(x => x.EntityType == nameof(PositionLaborRole)
                && x.EntityId == draft.Id && x.Status != ExecutionQueueStatuses.Cancelled);
            var expectedPeople = (await population.GetForPositionChangeByInternalIdAsync(position.Id))!.PersonIds;
            Assert.NotEmpty(expectedPeople);
            parent.Status = ExecutionQueueStatuses.Running;
            parent.LockedByWorkerName = "formal-link-create-sql-worker";
            parent.LockedUntil = DateTimeOffset.UtcNow.AddMinutes(10);
            await db.SaveChangesAsync();
            db.ChangeTracker.Clear();

            var queue = new ExecutionQueueService(db);
            var options = new DbContextOptionsBuilder<SataxisDbContext>()
                .UseSqlServer(db.Database.GetConnectionString(), sql => sql.CommandTimeout(120)
                    .MigrationsHistoryTable("__EFMigrationsHistory", SataxisDbContext.DefaultSchema)).Options;
            await using var services = CreateReconciliationRuntimeServices(options);
            await using var runtime = CreateReconciliationRuntime(services, parent.Id, parent.LockedByWorkerName);
            var handler = new AccessImpactQueueJobHandler(
                null!, population, null!, null!, lifecycle, null!, null!, executionQueue: queue);
            var context = new ExecutionQueueJobContext(
                (await queue.GetByInternalIdAsync(parent.Id))!,
                QueuePayload.Parse(parent.PayloadJson),
                runtime);
            var result = JsonSerializer.SerializeToElement(await handler.HandleAsync(context, default));
            Assert.Equal(expectedPeople.Count, result.GetProperty("queued").GetInt32());
            db.ChangeTracker.Clear();
            var applied = await db.PositionLaborRoles.SingleAsync(x => x.Id == draft.Id);
            Assert.Equal("Active", applied.Status);
            Assert.Equal(position.Id, applied.PositionId);
            Assert.Equal(role.Id, applied.LaborRoleId);
        });
    }


    [LiveSqlServerFact]
    [Trait("Category", "LiveConnector")]
    public Task OrganizationUnitStatusRegistersScopedReconciliationAndKeepsMetadataChangesWithoutImpact()
    {
        return WithAccessImpactSqlFixtureAsync(async fixture =>
        {
            await fixture.TestData.LoadAsync("Validar estado de Unidad Organizativa y alcance de acceso");
            var db = fixture.Db;
            await ExplicitGovernanceTestPolicies.ImmediateAsync(db, nameof(OrganizationUnit));
            var unit = await db.OrganizationUnits.FirstAsync(unit => db.OrganizationUnitPositions.Any(pair =>
                pair.OrganizationUnitId == unit.Id && db.PositionLaborRoles.Any(role => role.PositionId == pair.PositionId)
                && db.PersonOrganizationalAssignments.Any(assignment => assignment.OrganizationUnitPositionId == pair.Id)));
            var unitTypeId = await db.OrganizationUnitTypes.Where(x => x.Id == unit.OrganizationUnitTypeId).Select(x => x.PublicId).SingleAsync();
            var parentId = await db.OrganizationUnits.Where(x => x.Id == unit.ParentOrganizationUnitId).Select(x => (Guid?)x.PublicId).SingleOrDefaultAsync();
            var companyId = await db.Companies.Where(x => x.Id == unit.CompanyId).Select(x => (Guid?)x.PublicId).SingleOrDefaultAsync();
            var responsibleId = await db.Persons.Where(x => x.Id == unit.ResponsiblePersonId).Select(x => (Guid?)x.PublicId).SingleOrDefaultAsync();
            var admin = await db.SysUsers.SingleAsync(x => x.Username == "admin");
            var actor = new TestCurrentSysUserService { SysUserPublicId = admin.PublicId };
            var command = new OrganizationTreeNodeCommand(unit.Code, unit.Name, unit.Description, "Inactive",
                unitTypeId, parentId, companyId, responsibleId, unit.RowVersion);
            await using (var failingDb = CreateTriggerFailureDatabase(db))
            {
                var failing = new OrganizationTreeAdministrationService(failingDb, null!,
                    new AccessChangeTaskApplicationService(failingDb, actor));
                await Assert.ThrowsAsync<InvalidOperationException>(() => failing.UpdateAsync("unit", unit.PublicId, command));
            }
            db.ChangeTracker.Clear();
            Assert.Equal("Active", await db.OrganizationUnits.Where(x => x.Id == unit.Id).Select(x => x.Status).SingleAsync());
            Assert.False(await db.ExecutionQueueItems.AnyAsync(x => x.EntityType == nameof(OrganizationUnit) && x.EntityId == unit.Id));

            var tasks = new AccessChangeTaskApplicationService(db, actor);
            var service = new OrganizationTreeAdministrationService(db, null!, tasks);
            var formal = new FormalOrganizationLifecycleService(
                db,
                new NullAuditWriter(),
                new RelationshipPublicBoundaryService(db),
                tasks);
            var executionQueue = new ExecutionQueueService(db);
            var options = new DbContextOptionsBuilder<SataxisDbContext>()
                .UseSqlServer(db.Database.GetConnectionString(), sql => sql.CommandTimeout(120)
                    .MigrationsHistoryTable("__EFMigrationsHistory", SataxisDbContext.DefaultSchema)).Options;
            await using var runtimeServices = CreateReconciliationRuntimeServices(options);
            var handler = new AccessImpactQueueJobHandler(
                null!,
                new AccessImpactPopulationQuery(db),
                null!,
                formal,
                null!,
                null!,
                null!,
                executionQueue: executionQueue,
                sodActivationGuard: new SoDActivationGuard(db),
                organizationUnits: service);
            var population = (await new AccessImpactPopulationQuery(db).GetForOrganizationUnitByInternalIdAsync(unit.Id))!;
            Assert.NotEmpty(population.PersonIds);
            var personId = population.PersonIds[0];
            var before = (await new EffectiveAccessCalculationService(db).CalculateAsync(personId, DateTimeOffset.UtcNow))!;
            Assert.Contains(before.Roles.SelectMany(x => x.ExpectedOrigins).Concat(before.Permissions.SelectMany(x => x.ExpectedOrigins)),
                origin => origin.OrganizationUnitId == unit.Id);

            foreach (var status in new[] { "Inactive", "Active" })
            {
                var previousStatus = await db.OrganizationUnits.Where(x => x.Id == unit.Id)
                    .Select(x => x.Status).SingleAsync();
                var version = await db.OrganizationUnits.AsNoTracking().Where(x => x.Id == unit.Id).Select(x => x.RowVersion).SingleAsync();
                var result = await service.UpdateAsync("unit", unit.PublicId, command with { Status = status, RowVersion = version });
                Assert.Equal(UseCaseHttpStatus.Accepted, result.Status);
                var receipt = Assert.IsType<OrganizationUnitSaveResponse>(result.Value);
                Assert.False(receipt.Saved);
                var taskPublicId = Assert.IsType<Guid>(receipt.ReconciliationTaskId);
                db.ChangeTracker.Clear();
                var queue = await db.ExecutionQueueItems.SingleAsync(x => x.PublicId == taskPublicId);
                Assert.Equal(ExecutionQueueTypes.AccessModelReconciliation, queue.JobType);
                Assert.Equal(previousStatus, await db.OrganizationUnits.Where(x => x.Id == unit.Id)
                    .Select(x => x.Status).SingleAsync());
                var checkpoint = PolicyAccessReconciliationCheckpoint.Read(queue.ResultJson)!;
                Assert.Equal(population.PersonIds.Order(), checkpoint.PersonScopes.Keys.Order());
                Assert.All(checkpoint.PersonScopes.Values, scope =>
                {
                    if (status == "Inactive")
                    { Assert.Empty(scope.GrantTechnicalRoleIds!); Assert.Empty(scope.GrantTechnicalPermissionIds!); }
                    else
                    { Assert.Empty(scope.RemovedTechnicalRoleIds!); Assert.Empty(scope.RemovedTechnicalPermissionIds!); }
                });
                using var payload = JsonDocument.Parse(queue.PayloadJson);
                Assert.Equal(population.PersonIds, payload.RootElement.GetProperty("personIds").EnumerateArray().Select(x => x.GetInt64()));
                queue.Status = ExecutionQueueStatuses.Running;
                queue.LockedByWorkerName = "organization-unit-state-worker";
                queue.LockedUntil = DateTimeOffset.UtcNow.AddMinutes(10);
                await db.SaveChangesAsync();
                db.ChangeTracker.Clear();
                await using (var runtime = CreateReconciliationRuntime(runtimeServices, queue.Id, queue.LockedByWorkerName))
                {
                    var context = new ExecutionQueueJobContext(
                        (await executionQueue.GetByInternalIdAsync(queue.Id))!,
                        QueuePayload.Parse(queue.PayloadJson),
                        runtime);
                    await handler.HandleAsync(context, default);
                }
                db.ChangeTracker.Clear();
                queue = await db.ExecutionQueueItems.SingleAsync(x => x.Id == queue.Id);
                queue.Status = ExecutionQueueStatuses.Completed;
                queue.FinishedAt = DateTimeOffset.UtcNow;
                await db.SaveChangesAsync();
                db.ChangeTracker.Clear();
                Assert.Equal(status, await db.OrganizationUnits.Where(x => x.Id == unit.Id)
                    .Select(x => x.Status).SingleAsync());
                var current = (await new EffectiveAccessCalculationService(db).CalculateAsync(personId, DateTimeOffset.UtcNow))!;
                var unitOrigins = current.Roles.SelectMany(x => x.ExpectedOrigins)
                    .Concat(current.Permissions.SelectMany(x => x.ExpectedOrigins)).Where(x => x.OrganizationUnitId == unit.Id);
                if (status == "Inactive") Assert.Empty(unitOrigins);
                else Assert.NotEmpty(unitOrigins);
                var item = await service.GetItemAsync(unit.PublicId);
                Assert.Equal(taskPublicId,item!.ReconciliationTaskId);
            }
            var count = await db.ExecutionQueueItems.CountAsync(x => x.EntityType == nameof(OrganizationUnit) && x.EntityId == unit.Id);
            Assert.Equal(2, count);
            var metadata = await service.UpdateAsync("unit", unit.PublicId,
                command with { Status = "Active", Description = "Descripción de prueba sin efecto sobre accesos",
                    RowVersion = await db.OrganizationUnits.AsNoTracking().Where(x => x.Id == unit.Id).Select(x => x.RowVersion).SingleAsync() });
            Assert.Equal(UseCaseHttpStatus.Ok, metadata.Status);
            db.ChangeTracker.Clear();
            Assert.Equal(count, await db.ExecutionQueueItems.CountAsync(x => x.EntityType == nameof(OrganizationUnit) && x.EntityId == unit.Id));
        });
    }

    private static SataxisDbContext CreateTriggerFailureDatabase(SataxisDbContext source)
        => new(new DbContextOptionsBuilder<SataxisDbContext>()
            .UseSqlServer(source.Database.GetConnectionString())
            .AddInterceptors(new TriggerQueueFailureInterceptor()).Options);

    private sealed class TriggerQueueFailureInterceptor : SaveChangesInterceptor
    {
        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (eventData.Context?.ChangeTracker.Entries<ExecutionQueueItem>()
                .Any(entry => entry.State == EntityState.Added) == true)
                throw new InvalidOperationException("Fallo simulado al guardar la causa de reconciliación.");
            return base.SavingChangesAsync(eventData, result, cancellationToken);
        }
    }


    private sealed class TriggerFailureAuditWriter : IAuditWriter
    {
        public Task WriteAsync(string action, string targetEntityType, Guid? targetEntityPublicId,
            object? oldValues = null, object? newValues = null, string result = "Success", string justification = "",
            CancellationToken cancellationToken = default, string? module = null, string? category = null,
            string? severity = null, string? eventType = null, string? message = null, string? errorCode = null,
            string? source = null, Guid? sysUserPublicIdOverride = null, string? usernameOverride = null)
            => throw new InvalidOperationException("Fallo de auditoría simulado después de registrar la causa.");
    }


    private static async Task WithAccessImpactSqlFixtureAsync(Func<TestFixture, Task> verify)
    {
        const string prefix = "SATAxisDemoOriginTest_";
        var databaseName = prefix + Guid.NewGuid().ToString("N");
        var connectionString = new Microsoft.Data.SqlClient.SqlConnectionStringBuilder
        {
            DataSource = "localhost",
            InitialCatalog = databaseName,
            IntegratedSecurity = true,
            Encrypt = false,
            ConnectTimeout = 10
        }.ConnectionString;
        var options = new DbContextOptionsBuilder<SataxisDbContext>()
            .UseSqlServer(connectionString, sql => sql.CommandTimeout(120)
                .MigrationsHistoryTable("__EFMigrationsHistory", SataxisDbContext.DefaultSchema))
            .Options;
        try
        {
            await using var fixture = await TestFixture.CreateAsync(databaseOptions: options);
            if (!await fixture.Db.SystemParameters.AnyAsync(x => x.Key == SATAxis.Application.Configuration.SystemTimeZoneParameter.Key && !x.IsDeleted))
            {
                fixture.Db.SystemParameters.Add(new SystemParameter
                {
                    Key = SATAxis.Application.Configuration.SystemTimeZoneParameter.Key,
                    Value = "UTC", ValueType = "String", Group = "General"
                });
                await fixture.Db.SaveChangesAsync();
            }
            await verify(fixture);
        }
        finally
        {
            if (!databaseName.StartsWith(prefix, StringComparison.Ordinal)
                || !Guid.TryParseExact(databaseName[prefix.Length..], "N", out _))
            {
                throw new InvalidOperationException("La limpieza sólo admite la base SQL temporal de esta prueba.");
            }
            await using var cleanup = new SataxisDbContext(options);
            await cleanup.Database.EnsureDeletedAsync();
        }
    }
}
