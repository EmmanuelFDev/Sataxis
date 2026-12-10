using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SATAxis.Api.Controllers;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Agile;
using SATAxis.Application.Common;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class AgilePartialUpdateSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task StructureRoleConfigurationTableAndCommandExposeTheSameBatchedGovernedOperation()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seeds = await SeedAsync(fixture);
        var structure = seeds.Single(seed => seed.Kind == "Chapter");
        var role = seeds.Single(seed => seed.Kind == "Role");
        await using var db = fixture.CreateContext();
        var service = Service(db);

        var saved = await service.AddStructureRoleConfigurationAsync(
            new SaveAgileStructureRoleConfigurationRequest(
                structure.Kind,
                structure.PublicId,
                role.PublicId,
                null,
                null,
                [],
                [],
                "Prueba del resumen transversal"));

        var commandOperation = Assert.Single(saved.GovernedOperations);
        Assert.True(commandOperation.IsPending);
        Assert.Equal(commandOperation.TaskId, saved.ExecutionQueueItemId);
        Assert.Equal(commandOperation.Status, saved.ExecutionQueueItemStatus);
        Assert.Equal("Activo", saved.Status);
        db.ChangeTracker.Clear();
        Assert.Equal("Pendiente", (await db.AgileStructureRoleConfigurations.IgnoreQueryFilters()
            .SingleAsync(item => item.Id == saved.InternalId)).Status);

        var table = await service.SearchStructureRoleConfigurationsAsync(
            structure.Kind,
            structure.PublicId,
            null,
            null,
            1,
            30);
        var tableRow = Assert.Single(table.Items, item => item.Id == saved.Id);
        Assert.Equal(commandOperation.TaskId, Assert.Single(tableRow.GovernedOperations).TaskId);
        Assert.Equal("Activo", tableRow.Status);

        var additionalRoles = Enumerable.Range(1, 120).Select(index => new AgileRole
        {
            Code = $"CONFIG-ROLE-{index:D3}",
            Name = $"Rol de configuración {index:D3}",
            Status = "Activo"
        }).ToArray();
        db.AgileRoles.AddRange(additionalRoles);
        await db.SaveChangesAsync();
        var additionalConfigurations = additionalRoles.Select(additionalRole => new AgileStructureRoleConfiguration
        {
            AgileRoleId = additionalRole.Id,
            StructureType = structure.Kind,
            ChapterId = structure.Id,
            Status = "Activo"
        }).ToArray();
        db.AgileStructureRoleConfigurations.AddRange(additionalConfigurations);
        await db.SaveChangesAsync();
        db.ExecutionQueueItems.AddRange(additionalConfigurations.Select(configuration => new ExecutionQueueItem
        {
            EntityType = nameof(AgileStructureRoleConfiguration),
            EntityId = configuration.Id,
            JobType = ExecutionQueueTypes.AgileStructureModelApplication,
            OperationType = ExecutionOperationTypes.ChangeTechnicalComposition,
            QueueName = ExecutionQueueNames.IamAccess,
            Status = ExecutionQueueStatuses.Paused,
            PayloadJson = "{}",
            ResultJson = "{}",
            CorrelationId = Guid.NewGuid().ToString("N")
        }));
        await db.SaveChangesAsync();

        var counter = new ExecutionQueueCommandCounter();
        var measuredOptions = new DbContextOptionsBuilder<SataxisDbContext>(fixture.Options)
            .AddInterceptors(counter)
            .Options;
        await using var measuredDb = new SataxisDbContext(measuredOptions);
        var measuredPage = await Service(measuredDb).SearchStructureRoleConfigurationsAsync(
            structure.Kind,
            structure.PublicId,
            null,
            null,
            1,
            100);

        Assert.Equal(121, measuredPage.Total);
        Assert.Equal(100, measuredPage.Items.Count);
        // Una lectura adicional selecciona IDs ordenados antes de hidratar el payload.
        // El límite sigue siendo fijo para las cien entidades, sin consulta por fila.
        Assert.InRange(counter.ExecutionQueueReads, 1, 5);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task PendingDeactivationShowsConfiguredStatusWithoutChangingEffectiveRowBeforeWorker()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seeds = await SeedAsync(fixture);
        var structure = seeds.Single(seed => seed.Kind == "Chapter");
        var role = seeds.Single(seed => seed.Kind == "Role");
        await using var db = fixture.CreateContext();
        var configuration = new AgileStructureRoleConfiguration
        {
            AgileRoleId = role.Id,
            StructureType = structure.Kind,
            ChapterId = structure.Id,
            Status = "Activo"
        };
        db.AgileStructureRoleConfigurations.Add(configuration);
        await db.SaveChangesAsync();

        var saved = await Service(db).UpdateStructureRoleConfigurationAsync(
            configuration.PublicId,
            new SaveAgileStructureRoleConfigurationRequest(
                structure.Kind,
                structure.PublicId,
                role.PublicId,
                null,
                null,
                [],
                [],
                "Desactivación gobernada de prueba")
            {
                Status = "Inactivo",
                RowVersion = Convert.ToBase64String(configuration.RowVersion)
            });

        Assert.Equal("Inactivo", saved.Status);
        Assert.True(Assert.Single(saved.GovernedOperations).IsPending);
        db.ChangeTracker.Clear();
        Assert.Equal("Activo", (await db.AgileStructureRoleConfigurations.IgnoreQueryFilters()
            .SingleAsync(item => item.Id == configuration.Id)).Status);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task PersonAgileRoleAssignmentSurfacesExposeTheSameBatchedGovernedOperation()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seeds = await SeedAsync(fixture);
        var structure = seeds.Single(seed => seed.Kind == "Chapter");
        var role = seeds.Single(seed => seed.Kind == "Role");
        await using var db = fixture.CreateContext();
        var person = await db.Persons.OrderBy(value => value.Id).FirstAsync();
        var roleEntity = await db.AgileRoles.SingleAsync(value => value.Id == role.Id);
        roleEntity.Status = "Activo";
        roleEntity.ValidFrom = null;
        roleEntity.ValidTo = null;
        db.AgileStructureRoleConfigurations.Add(new AgileStructureRoleConfiguration
        {
            AgileRoleId = role.Id,
            StructureType = structure.Kind,
            ChapterId = structure.Id,
            Status = "Activo"
        });
        await db.SaveChangesAsync();
        var service = Service(db);

        var saved = await service.CreatePersonAgileRoleAssignmentAsync(
            new SavePersonAgileRoleAssignmentRequest(
                person.PublicId,
                structure.Kind,
                structure.PublicId,
                role.PublicId,
                "Permanente",
                null,
                null,
                "Prueba del resumen transversal"));

        var commandOperation = Assert.Single(saved.GovernedOperations);
        Assert.True(commandOperation.IsPending);
        Assert.Equal(commandOperation.TaskId, saved.ExecutionQueueItemId);
        Assert.Equal(commandOperation.Status, saved.ExecutionQueueItemStatus);

        var personSurface = await service.SearchPersonAgileRoleAssignmentsAsync(
            person.PublicId,
            null,
            null,
            null,
            1,
            30);
        var personRow = Assert.Single(personSurface.Items, item => item.Id == saved.Id);
        Assert.Equal(commandOperation.TaskId, Assert.Single(personRow.GovernedOperations).TaskId);

        var additionalPeople = Enumerable.Range(1, 120).Select(index => new Person
        {
            EmployeeNumber = $"CONFIG-PERSON-{index:D3}",
            FirstName = "Persona",
            LastName = $"Asignada {index:D3}"
        }).ToArray();
        db.Persons.AddRange(additionalPeople);
        await db.SaveChangesAsync();
        var additionalAssignments = additionalPeople.Select(additionalPerson => new PersonAgileRoleAssignment
        {
            PersonId = additionalPerson.Id,
            EmployeeNumber = additionalPerson.EmployeeNumber,
            PersonDisplayName = $"{additionalPerson.FirstName} {additionalPerson.LastName}",
            AgileRoleId = role.Id,
            AgileRoleCode = "ROLE",
            AgileRoleName = "Role",
            StructureType = structure.Kind,
            ChapterId = structure.Id,
            ChapterCode = "CHAPTER",
            ChapterName = "Chapter",
            AssignmentMode = "Permanente",
            Status = "Activo"
        }).ToArray();
        db.PersonAgileRoleAssignments.AddRange(additionalAssignments);
        await db.SaveChangesAsync();
        db.ExecutionQueueItems.AddRange(additionalAssignments.Select(assignment => new ExecutionQueueItem
        {
            EntityType = nameof(PersonAgileRoleAssignment),
            EntityId = assignment.Id,
            JobType = ExecutionQueueTypes.PersonAgileRoleAssignmentApplication,
            OperationType = ExecutionOperationTypes.AssignRelation,
            QueueName = ExecutionQueueNames.IamAccess,
            Status = ExecutionQueueStatuses.Paused,
            PayloadJson = "{}",
            ResultJson = "{}",
            CorrelationId = Guid.NewGuid().ToString("N")
        }));
        await db.SaveChangesAsync();

        var counter = new ExecutionQueueCommandCounter();
        var measuredOptions = new DbContextOptionsBuilder<SataxisDbContext>(fixture.Options)
            .AddInterceptors(counter)
            .Options;
        await using var measuredDb = new SataxisDbContext(measuredOptions);
        var measuredPage = await Service(measuredDb).SearchPersonAgileRoleAssignmentsAsync(
            null,
            null,
            null,
            null,
            1,
            100);

        Assert.Equal(121, measuredPage.Total);
        Assert.Equal(100, measuredPage.Items.Count);
        Assert.InRange(counter.ExecutionQueueReads, 1, 4);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task AssignmentRemovalRequiresTheVersionReadAndPreservesTheGovernedOrigin()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seeds = await SeedAsync(fixture);
        await fixture.StartAsync(provider => new AgileEnterpriseController(Service(provider.GetRequiredService<SATAxis.Infrastructure.Data.SataxisDbContext>())));
        fixture.SetRole(SysRoleCodes.SuperAdministrator);
        Guid id; string version; long internalId;
        await using (var db = fixture.CreateContext())
        {
            var person = await db.Persons.FirstAsync();
            var assignment = new PersonAgileRoleAssignment { PersonId = person.Id,
                AgileRoleId = seeds.Single(x => x.Kind == "Role").Id,
                ChapterId = seeds.Single(x => x.Kind == "Chapter").Id,
                StructureType = "Chapter", Status = "Activo", AssignmentMode = "Permanente", StartDate = new DateTime(2020, 1, 1) };
            db.Add(assignment); await db.SaveChangesAsync();
            id = assignment.PublicId; internalId = assignment.Id; version = Convert.ToBase64String(assignment.RowVersion);
            assignment.RemovalReason = "Cambio concurrente";
            await db.SaveChangesAsync();
        }
        var route = $"/api/agile/personroleassignments/{id}";
        Assert.Equal(HttpStatusCode.BadRequest, await fixture.SendAsync(HttpMethod.Delete, route, "{}"));
        Assert.Equal(HttpStatusCode.Conflict, await fixture.SendAsync(HttpMethod.Delete, $"{route}?rowVersion={Uri.EscapeDataString(version)}", "{}"));
        await using (var db = fixture.CreateContext())
        {
            Assert.Empty(await db.ExecutionQueueItems.ToArrayAsync());
            version = Convert.ToBase64String((await db.PersonAgileRoleAssignments.SingleAsync(x => x.Id == internalId)).RowVersion);
        }
        Assert.Equal(HttpStatusCode.OK, await fixture.SendAsync(HttpMethod.Delete, $"{route}?rowVersion={Uri.EscapeDataString(version)}&reason=Retiro", "{}"));
        await using (var db = fixture.CreateContext())
        {
            var assignment = await db.PersonAgileRoleAssignments.SingleAsync(x => x.Id == internalId);
            Assert.Equal("Pendiente de baja", assignment.Status);
            Assert.False(assignment.IsDeleted);
            var task = await db.ExecutionQueueItems.SingleAsync(x => x.Id == assignment.ExecutionQueueItemId);
            Assert.Equal(nameof(PersonAgileRoleAssignment), task.EntityType);
            Assert.Equal(internalId, task.EntityId);
            Assert.Equal(version, JsonNode.Parse(task.PayloadJson)!["baseRowVersion"]!.GetValue<string>());
            Assert.NotNull(SATAxis.Application.Operations.PolicyAccessReconciliationCheckpoint.Read(task.ResultJson));
        }
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ConfigurationCommandsPreserveClientVersionApprovalAndRetryWithoutReapplying()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seeds = await SeedAsync(fixture);
        await fixture.StartAsync(provider => new AgileEnterpriseController(Service(provider.GetRequiredService<SATAxis.Infrastructure.Data.SataxisDbContext>())));
        fixture.SetRole(SysRoleCodes.SuperAdministrator);
        foreach (var structure in seeds.Where(seed => seed.Kind != "Role"))
        {
            var body = new JsonObject { ["structureType"] = structure.Kind, ["structureId"] = structure.PublicId,
                ["agileRoleId"] = seeds.Single(seed => seed.Kind == "Role").PublicId,
                ["validFrom"] = null, ["validTo"] = null, ["technicalRoleIds"] = new JsonArray(),
                ["technicalPermissionIds"] = new JsonArray(), ["status"] = "Activo",
                ["reason"] = "Prueba de comando propio" };
            const string route = "/api/agile/structureroleconfigurations";
            Assert.Equal(HttpStatusCode.OK, await fixture.SendAsync(HttpMethod.Post, route, body.ToJsonString()));
            long taskId; long configurationId; Guid publicId; string after; string version;
            await using (var db = fixture.CreateContext())
            {
                var configuration = await db.AgileStructureRoleConfigurations.SingleAsync(x => x.StructureType == structure.Kind);
                configurationId = configuration.Id; publicId = configuration.PublicId;
                version = Convert.ToBase64String(configuration.RowVersion);
                taskId = configuration.ExecutionQueueItemId!.Value;
                var task = await db.ExecutionQueueItems.SingleAsync(x => x.Id == taskId);
                task.Status = ExecutionQueueStatuses.Running;
                after = JsonNode.Parse(task.PayloadJson)!["afterJson"]!.GetValue<string>();
                await db.SaveChangesAsync();
                var service = new AccessImpactService(db, PartialUpdateSqlFixture.Audit(db), null!, null!);
                await Assert.ThrowsAsync<InvalidOperationException>(() => service.ApplyAgileStructureRoleConfigurationChangeByInternalIdAsync(configurationId, "{}", taskId));
                await Assert.ThrowsAsync<InvalidOperationException>(() => new AccessImpactService(db, new FailingAudit(), null!, null!)
                    .ApplyAgileStructureRoleConfigurationChangeByInternalIdAsync(configurationId, after, taskId));
            }
            await using (var db = fixture.CreateContext())
            {
                Assert.Equal(version, Convert.ToBase64String((await db.AgileStructureRoleConfigurations.SingleAsync(x => x.Id == configurationId)).RowVersion));
                Assert.Null((await db.AccessChangeEntitySnapshots.SingleAsync(x => x.ExecutionQueueItemId == taskId)).AppliedAt);
                await new AccessImpactService(db, PartialUpdateSqlFixture.Audit(db), null!, null!)
                    .ApplyAgileStructureRoleConfigurationChangeByInternalIdAsync(configurationId, after, taskId);
            }
            await using (var db = fixture.CreateContext())
            {
                var appliedVersion = (await db.AgileStructureRoleConfigurations.SingleAsync(x => x.Id == configurationId)).RowVersion;
                var audits = await db.AuditLogs.CountAsync();
                await new AccessImpactService(db, PartialUpdateSqlFixture.Audit(db), null!, null!)
                    .ApplyAgileStructureRoleConfigurationChangeByInternalIdAsync(configurationId, after, taskId);
                Assert.Equal(appliedVersion, (await db.AgileStructureRoleConfigurations.AsNoTracking().SingleAsync(x => x.Id == configurationId)).RowVersion);
                Assert.Equal(audits, await db.AuditLogs.CountAsync());
                (await db.ExecutionQueueItems.SingleAsync(x => x.Id == taskId)).Status = ExecutionQueueStatuses.Completed;
                await db.SaveChangesAsync();
            }
            Assert.Equal(HttpStatusCode.Conflict, await fixture.SendAsync(HttpMethod.Post, route, body.ToJsonString()));
            body.Remove("reason");
            body["operationReason"] = "Prueba de comando propio";
            body["rowVersion"] = version;
            body["validTo"] = "2030-12-31T00:00:00Z";
            Assert.Equal(HttpStatusCode.Conflict, await fixture.SendAsync(HttpMethod.Put, $"{route}/{publicId}", body.ToJsonString()));
            Assert.Equal(HttpStatusCode.Conflict, await fixture.SendAsync(HttpMethod.Delete, $"{route}/{publicId}?rowVersion={Uri.EscapeDataString(version)}", "{\"operationReason\":\"Prueba de comando propio\"}"));
            await using (var db = fixture.CreateContext())
                version = Convert.ToBase64String((await db.AgileStructureRoleConfigurations.SingleAsync(x => x.Id == configurationId)).RowVersion);
            body["rowVersion"] = version;
            var unchanged = body.DeepClone().AsObject(); unchanged["validTo"] = null;
            Assert.Equal(HttpStatusCode.OK, await fixture.SendAsync(HttpMethod.Put, $"{route}/{publicId}", unchanged.ToJsonString()));
            await using (var db = fixture.CreateContext())
                Assert.Equal(version, Convert.ToBase64String((await db.AgileStructureRoleConfigurations.SingleAsync(x => x.Id == configurationId)).RowVersion));
            var invalid = body.DeepClone().AsObject(); invalid["isDeleted"] = false;
            Assert.Equal(HttpStatusCode.BadRequest, await fixture.SendAsync(HttpMethod.Put, $"{route}/{publicId}", invalid.ToJsonString()));
            Assert.Equal(HttpStatusCode.OK, await fixture.SendAsync(HttpMethod.Put, $"{route}/{publicId}", body.ToJsonString()));
            await using (var db = fixture.CreateContext())
            {
                var configuration = await db.AgileStructureRoleConfigurations.SingleAsync(x => x.Id == configurationId);
                taskId = configuration.ExecutionQueueItemId!.Value;
                var task = await db.ExecutionQueueItems.SingleAsync(x => x.Id == taskId);
                task.Status = ExecutionQueueStatuses.Running;
                after = JsonNode.Parse(task.PayloadJson)!["afterJson"]!.GetValue<string>();
                configuration.ValidTo = new DateTime(2029, 12, 31);
                await db.SaveChangesAsync();
                await Assert.ThrowsAsync<ResourceVersionConflictException>(() => new AccessImpactService(db, PartialUpdateSqlFixture.Audit(db), null!, null!)
                    .ApplyAgileStructureRoleConfigurationChangeByInternalIdAsync(configurationId, after, taskId));
            }
            await using (var db = fixture.CreateContext())
            {
                (await db.ExecutionQueueItems.SingleAsync(x => x.Id == taskId)).Status = ExecutionQueueStatuses.Cancelled;
                await db.SaveChangesAsync();
                version = Convert.ToBase64String((await db.AgileStructureRoleConfigurations.SingleAsync(x => x.Id == configurationId)).RowVersion);
            }
            Assert.Equal(HttpStatusCode.OK, await fixture.SendAsync(HttpMethod.Delete, $"{route}/{publicId}?rowVersion={Uri.EscapeDataString(version)}&reason=Retiro", "{}"));
            await using (var db = fixture.CreateContext())
            {
                var configuration = await db.AgileStructureRoleConfigurations.SingleAsync(x => x.Id == configurationId);
                taskId = configuration.ExecutionQueueItemId!.Value;
                var task = await db.ExecutionQueueItems.SingleAsync(x => x.Id == taskId);
                task.Status = ExecutionQueueStatuses.Running;
                after = JsonNode.Parse(task.PayloadJson)!["afterJson"]!.GetValue<string>();
                await db.SaveChangesAsync();
                var service = new AccessImpactService(db, PartialUpdateSqlFixture.Audit(db), null!, null!);
                await service.ApplyAgileStructureRoleConfigurationChangeByInternalIdAsync(configurationId, after, taskId);
                var appliedVersion = configuration.RowVersion.ToArray();
                await service.ApplyAgileStructureRoleConfigurationChangeByInternalIdAsync(configurationId, after, taskId);
                db.ChangeTracker.Clear();
                configuration = await db.AgileStructureRoleConfigurations.IgnoreQueryFilters().SingleAsync(x => x.Id == configurationId);
                Assert.True(configuration.IsDeleted);
                Assert.Equal(appliedVersion, configuration.RowVersion);
                Assert.NotNull((await db.AccessChangeEntitySnapshots.SingleAsync(x => x.ExecutionQueueItemId == taskId)).AppliedAt);
            }
        }
    }
}
