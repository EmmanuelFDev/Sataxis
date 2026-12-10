using System.Data.Common;
using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.AspNetCore.Mvc;
using SATAxis.Api.Controllers;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Agile;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Common;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class AgilePartialUpdateSqlTests
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task AgileStructuresRegisterAttributesAndStateTogether()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seeds = await SeedAsync(fixture);
        await fixture.StartAsync(provider => new AgileEnterpriseController(Service(provider.GetRequiredService<SataxisDbContext>())));
        fixture.SetRole(SysRoleCodes.SuperAdministrator);
        // El Squad se edita mientras su Tribe todavía está activa.
        foreach (var seed in seeds.Where(seed => seed.Kind != "Role").OrderBy(seed => seed.Kind == "Tribe"))
        {
            await using var db = fixture.CreateContext();
            var version = await VersionAsync(db, seed);
            var response = await fixture.SendAsync(HttpMethod.Patch, Route(seed), Patch(version,
                new JsonObject { ["name"] = "Nombre conjunto", ["status"] = "Inactivo" }, "Cambio completo"));
            Assert.True(response == HttpStatusCode.OK, seed.Kind + ": " + fixture.LastResponseBody);
            db.ChangeTracker.Clear();
            Assert.Equal(version, await VersionAsync(db, seed));
            var task = await db.ExecutionQueueItems.SingleAsync(x => x.EntityType == "Agile" + seed.Kind && x.EntityId == seed.Id);
            Assert.Equal(new[] { "Deactivate", "UpdateAttributes" },
                ModelChangeApprovalRequirements.Read(task.PayloadJson).Select(x => x.OperationType).Order());
            task.Status = ExecutionQueueStatuses.Running;
            await db.SaveChangesAsync();
            var after = (await db.AccessChangeEntitySnapshots.SingleAsync(x => x.ExecutionQueueItemId == task.Id)).AfterJson;
            await Assert.ThrowsAsync<InvalidOperationException>(() => ApplyAsync(db, seed, after, task.Id, new FailingAudit()));
            db.ChangeTracker.Clear();
            Assert.Equal(version, await VersionAsync(db, seed));
            await ApplyAsync(db, seed, after, task.Id);
            db.ChangeTracker.Clear();
            var actual = JsonNode.Parse(await fixture.Client.GetStringAsync(Route(seed)))!;
            Assert.Equal("Nombre conjunto", actual["name"]!.GetValue<string>());
            Assert.Equal("Inactivo", actual["status"]!.GetValue<string>());
            var appliedVersion = await VersionAsync(db, seed);
            await ApplyAsync(db, seed, after, task.Id);
            Assert.Equal(appliedVersion, await VersionAsync(db, seed));
        }
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task AdministrationListsKeepInactiveAgileStructuresRolesAndConfigurationsVisible()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seeds = await SeedAsync(fixture);
        await using var db = fixture.CreateContext();
        (await db.AgileTribes.SingleAsync()).Status = "Inactivo";
        (await db.AgileSquads.SingleAsync()).Status = "Inactivo";
        (await db.AgileChapters.SingleAsync()).Status = "Inactivo";
        (await db.AgileGuilds.SingleAsync()).Status = "Inactivo";
        var role = await db.AgileRoles.SingleAsync();
        role.Status = "Inactivo";
        var chapter = seeds.Single(seed => seed.Kind == "Chapter");
        db.AgileStructureRoleConfigurations.Add(new AgileStructureRoleConfiguration
        {
            AgileRoleId = role.Id,
            StructureType = "Chapter",
            ChapterId = chapter.Id,
            Status = "Inactivo"
        });
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var service = Service(db);
        foreach (var seed in seeds.Where(seed => seed.Kind != "Role"))
        {
            var item = Assert.Single((await service.SearchStructuresAsync(seed.Kind, null, 1, 30)).Items);
            Assert.Equal(seed.PublicId, item.Id);
            Assert.Equal("Inactivo", item.Status);
            Assert.Single((await service.SearchStructuresAsync(
                seed.Kind,
                null,
                1,
                30,
                status: "Inactivo")).Items);
            Assert.Empty((await service.SearchStructuresAsync(
                seed.Kind,
                null,
                1,
                30,
                status: "Activo")).Items);
        }
        var tribe = seeds.Single(seed => seed.Kind == "Tribe");
        var squadsInTribe = await service.SearchStructuresAsync("Squad", null, 1, 30, tribeId: tribe.PublicId);
        Assert.Single(squadsInTribe.Items);
        Assert.Single((await service.SearchStructuresAsync("Squad", null, 1, 30,
            tribeId: tribe.PublicId, validityBucket: "history")).Items);
        Assert.Empty((await service.SearchStructuresAsync("Squad", null, 1, 30,
            tribeId: tribe.PublicId, validityBucket: "current")).Items);
        Assert.Single((await service.SearchStructuresAsync("Tribe", null, 1, 30,
            validityBucket: "history")).Items);
        Assert.Empty((await service.SearchStructuresAsync("Squad", null, 1, 30, tribeId: Guid.NewGuid())).Items);
        Assert.Equal("Inactivo", Assert.Single((await service.SearchRolesAsync(null, 1, 30)).Items).Status);
        Assert.Single((await service.SearchRolesAsync(null, 1, 30, status: "Inactivo")).Items);
        Assert.Empty((await service.SearchRolesAsync(null, 1, 30, status: "Activo")).Items);
        Assert.Equal("Inactivo", Assert.Single((await service.SearchStructureRoleConfigurationsAsync(
            "Chapter", chapter.PublicId, null, null, 1, 30)).Items).Status);
        Assert.Single((await service.SearchStructureRoleConfigurationsAsync(
            "Chapter", chapter.PublicId, null, null, 1, 30, status: "Inactivo")).Items);
        Assert.Empty((await service.SearchStructureRoleConfigurationsAsync(
            "Chapter", chapter.PublicId, null, null, 1, 30, status: "Activo")).Items);
        var byStructureName = await service.SearchStructureRoleConfigurationsAsync(
            null, null, null, "hapter", 2, 1, status: "Inactivo");
        Assert.Equal(1, byStructureName.Total);
        Assert.Equal(1, byStructureName.Page);
        Assert.Equal(chapter.PublicId, Assert.Single(byStructureName.Items).StructureId);
        Assert.Empty((await service.SearchStructureRoleConfigurationsAsync(
            "Chapter", chapter.PublicId, null, "hapter", 1, 30, status: "Inactivo")).Items);
        Assert.Single((await service.SearchStructureRoleConfigurationsAsync(
            "Chapter", chapter.PublicId, null, role.Name, 1, 30, status: "Inactivo")).Items);
        Assert.Equal(4, (await service.GetOverviewAsync(null)).Nodes.Count);
        Assert.Equal(4, (await service.GetOverviewAsync(null, status: "Inactivo")).Nodes.Count);
        Assert.Empty((await service.GetOverviewAsync(null, status: "Activo")).Nodes);

        var firstOverviewPage = await service.GetOverviewAsync(null, page: 1, pageSize: 2);
        var secondOverviewPage = await service.GetOverviewAsync(null, page: 2, pageSize: 2);
        static int RootCount(AgileTransverseOverview overview) => overview.Nodes.Count(node =>
            string.IsNullOrWhiteSpace(node.ParentKey)
            || overview.Nodes.All(parent => parent.Key != node.ParentKey));
        Assert.Equal(1, firstOverviewPage.Page);
        Assert.Equal(2, firstOverviewPage.PageSize);
        Assert.Equal(firstOverviewPage.Total, RootCount(firstOverviewPage) + RootCount(secondOverviewPage));
        Assert.Empty(firstOverviewPage.Nodes.Select(node => node.Key)
            .Intersect(secondOverviewPage.Nodes.Select(node => node.Key)));
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task StructureTableDetailAndOverviewExposeTheSameGovernedOperation()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = (await SeedAsync(fixture)).Single(value => value.Kind == "Tribe");
        await using var db = fixture.CreateContext();
        var service = Service(db);
        var current = await service.GetStructureAsync(seed.Kind, seed.PublicId)
            ?? throw new InvalidOperationException("No se encontró la estructura de prueba.");

        var saved = await service.SaveStructureAsync(
            seed.Kind,
            seed.PublicId,
            AgileStructureUpdateContract.FromModel(current) with
            {
                Name = "Tribe con cambio gobernado",
                Reason = "Prueba del resumen transversal"
            });

        var detailOperation = Assert.Single(saved.GovernedOperations);
        Assert.True(detailOperation.IsPending);
        Assert.Equal(1, saved.PendingChangeCount);

        var table = await service.SearchStructuresAsync(seed.Kind, null, 1, 30);
        var tableRow = Assert.Single(table.Items, item => item.Id == seed.PublicId);
        var tableOperation = Assert.Single(tableRow.GovernedOperations);
        Assert.Equal(detailOperation.TaskId, tableOperation.TaskId);
        Assert.Equal(1, tableRow.PendingChangeCount);

        var overview = await service.GetOverviewAsync(null);
        var node = Assert.Single(overview.Nodes, item => item.Id == seed.PublicId);
        var overviewOperation = Assert.Single(node.GovernedOperations);
        Assert.Equal(detailOperation.TaskId, overviewOperation.TaskId);
        Assert.Equal(1, node.PendingChanges);

        var ownerId = await db.Persons.Select(person => person.Id).FirstAsync();
        var additional = Enumerable.Range(1, 120).Select(index => new AgileTribe
        {
            Code = $"TR-BATCH-{index:D3}",
            Name = $"Tribe batched {index:D3}",
            TribeOwnerPersonId = ownerId,
            Status = "Activo"
        }).ToArray();
        db.AgileTribes.AddRange(additional);
        await db.SaveChangesAsync();
        db.ExecutionQueueItems.AddRange(additional.Select(tribe => new ExecutionQueueItem
        {
            EntityType = nameof(AgileTribe),
            EntityId = tribe.Id,
            JobType = ExecutionQueueTypes.AgileStructureModelApplication,
            OperationType = ExecutionOperationTypes.UpdateAttributes,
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
        var measuredPage = await Service(measuredDb).SearchStructuresAsync("Tribe", null, 1, 100);

        Assert.Equal(121, measuredPage.Total);
        Assert.Equal(100, measuredPage.Items.Count);
        foreach (var command in counter.ExecutionQueueCommands)
            _registrationOutput.WriteLine("Consulta del listado de Estructuras con referencia a Cola:\n" + command);
        // Además de la historia por ventanas, este catálogo consulta los pendientes
        // relacionados de la estructura. El límite cuenta comandos, no lecturas físicas.
        Assert.InRange(counter.ExecutionQueueReads, 1, 6);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task AgileRoleTableAndDetailExposeTheSameGovernedOperationWithoutPerRowQueueQueries()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = (await SeedAsync(fixture)).Single(value => value.Kind == "Role");
        await using var db = fixture.CreateContext();
        var service = Service(db);
        var entity = await db.AgileRoles.SingleAsync(role => role.Id == seed.Id);

        var saved = await service.SaveRoleModelAsync(seed.PublicId, new SaveAgileRoleModelRequest(
            entity.Code,
            "Rol Agile con cambio gobernado",
            entity.Description,
            entity.Status,
            entity.ValidFrom,
            entity.ValidTo,
            "Prueba del resumen transversal")
        {
            RowVersion = Convert.ToBase64String(entity.RowVersion)
        });

        var savedOperation = Assert.Single(saved.GovernedOperations);
        Assert.True(savedOperation.IsPending);

        var table = await service.SearchRolesAsync(null, 1, 30);
        var tableRow = Assert.Single(table.Items, item => item.Id == seed.PublicId);
        Assert.Equal(savedOperation.TaskId, Assert.Single(tableRow.GovernedOperations).TaskId);
        Assert.Equal(1, tableRow.PendingChangeCount);

        var controller = new AgileGovernanceController(
            new AgileGovernanceStore(db),
            service,
            null!,
            new TechnicalAccessCatalogService(db),
            null!);
        var detailResult = await controller.RoleModel(seed.PublicId, CancellationToken.None);
        var detail = Assert.IsType<AgileRoleModelReadModel>(Assert.IsType<OkObjectResult>(detailResult.Result).Value);
        Assert.Equal(savedOperation.TaskId, Assert.Single(detail.GovernedOperations).TaskId);

        var additional = Enumerable.Range(1, 120).Select(index => new AgileRole
        {
            Code = $"ROLE-BATCH-{index:D3}",
            Name = $"Rol Agile batched {index:D3}",
            Status = "Activo"
        }).ToArray();
        db.AgileRoles.AddRange(additional);
        await db.SaveChangesAsync();
        db.ExecutionQueueItems.AddRange(additional.Select(role => new ExecutionQueueItem
        {
            EntityType = nameof(AgileRole),
            EntityId = role.Id,
            JobType = ExecutionQueueTypes.AgileRoleModelApplication,
            OperationType = ExecutionOperationTypes.UpdateAttributes,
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
        var measuredPage = await Service(measuredDb).SearchRolesAsync(null, 1, 100);

        Assert.Equal(121, measuredPage.Total);
        Assert.Equal(100, measuredPage.Items.Count);
        // La ventana de historia selecciona IDs antes de leer columnas anchas.
        Assert.InRange(counter.ExecutionQueueReads, 1, 5);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task FourStructuresHaveStrictIndependentContractsAndAtomicGovernedUpdates()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seeds = await SeedAsync(fixture);
        await fixture.StartAsync(provider => new AgileEnterpriseController(Service(provider.GetRequiredService<SataxisDbContext>())));
        foreach (var seed in seeds.Where(value => value.Kind != "Role"))
        {
            var route = Route(seed);
            fixture.SetRole(SysRoleCodes.SuperAdministrator);
            var model = JsonSerializer.Deserialize<AgileStructureModel>(await fixture.Client.GetStringAsync(route), Json)!;
            var put = Put(model);
            await AssertHttpContractAsync(fixture, route, put, seed.Kind);
            var changes = new JsonObject { ["name"] = "Editado " + seed.Kind };
            if (seed.Kind == "Tribe") { changes["description"] = ""; changes["businessProcessIds"] = new JsonArray(); changes["validTo"] = null; }
            if (seed.Kind == "Squad") { changes["objective"] = ""; changes["functionalOwnerPersonId"] = null; changes["validFrom"] = null; }
            if (seed.Kind == "Chapter") changes["description"] = "";
            if (seed.Kind == "Guild") changes["status"] = "Inactivo";
            var body = Patch(model.RowVersion, changes, "Prueba de edición");
            long auditBefore;
            await using (var db = fixture.CreateContext())
            {
                auditBefore = await db.AuditLogs.CountAsync();
                var request = AgileStructureUpdateContract.FromModel(model) with { Name = "Falla de auditoría" };
                await Assert.ThrowsAsync<InvalidOperationException>(() => Service(db, new FailingAudit()).SaveStructureAsync(seed.Kind, seed.PublicId, request));
            }
            await using (var db = fixture.CreateContext())
            {
                Assert.False(await db.ExecutionQueueItems.AnyAsync(task => task.EntityType == "Agile" + seed.Kind && task.EntityId == seed.Id));
                Assert.Equal(auditBefore, await db.AuditLogs.CountAsync());
                Assert.Equal(model.RowVersion, await VersionAsync(db, seed));
            }
            Assert.Equal(HttpStatusCode.OK, await fixture.SendAsync(HttpMethod.Patch, route, body));
            await AssertApplicationAsync(fixture, seed, model.RowVersion, changes);
            // La estructura siguiente puede necesitar la anterior como referencia.
            await using (var worker = fixture.CreateContext())
            {
                var job = await worker.ExecutionQueueItems.SingleAsync(x => x.EntityType == "Agile" + seed.Kind
                    && x.EntityId == seed.Id && x.Status == ExecutionQueueStatuses.Running);
                await new ExecutionQueueService(worker).CompleteByInternalIdAsync(job.Id, new(true));
            }
            Assert.Equal(HttpStatusCode.Conflict, await fixture.SendAsync(HttpMethod.Patch, route, body));
            Assert.Equal(HttpStatusCode.Conflict, await fixture.SendAsync(HttpMethod.Put, route, put.ToJsonString()));
            var applied = JsonNode.Parse(await fixture.Client.GetStringAsync(route))!;
            foreach (var change in changes) Assert.True(JsonNode.DeepEquals(change.Value, applied[change.Key]), change.Key);
        }
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task AgileRoleProtectsCodeAndUsesTheSameVersionedGovernedProtocol()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = (await SeedAsync(fixture)).Single(value => value.Kind == "Role");
        await fixture.StartAsync(provider =>
        {
            var db = provider.GetRequiredService<SataxisDbContext>();
            return new AgileGovernanceController(new AgileGovernanceStore(db), Service(db), null!, new TechnicalAccessCatalogService(db), null!);
        });
        fixture.SetRole(SysRoleCodes.SuperAdministrator);
        var model = JsonSerializer.Deserialize<AgileRoleModelReadModel>(await fixture.Client.GetStringAsync(Route(seed)), Json)!;
        var put = JsonSerializer.SerializeToNode(PutAgileRoleRequest.From(model), Json)!.AsObject();
        await AssertHttpContractAsync(fixture, Route(seed), put, "Role");
        var changes = new JsonObject { ["name"] = "Editado Role", ["description"] = "", ["validTo"] = null,
            ["status"] = "Inactivo" };
        // PUT reemplaza el contrato completo; PATCH usa exactamente los mismos campos.
        foreach (var change in changes) put[change.Key] = change.Value?.DeepClone();
        put["operationReason"] = "Edición de Rol";
        Assert.Equal(HttpStatusCode.OK, await fixture.SendAsync(HttpMethod.Put, Route(seed), put.ToJsonString()));
        await using (var db = fixture.CreateContext())
            Assert.Equal(new[] { "Deactivate", "UpdateAttributes" }, ModelChangeApprovalRequirements
                .Read((await db.ExecutionQueueItems.SingleAsync()).PayloadJson).Select(x => x.OperationType).Order());
        await AssertApplicationAsync(fixture, seed, model.RowVersion, changes, requestedIsPut: true);
        var applied = JsonNode.Parse(await fixture.Client.GetStringAsync(Route(seed)))!;
        Assert.Equal(model.Code, applied["code"]!.GetValue<string>());
        Assert.Equal("", applied["description"]!.GetValue<string>());
        Assert.Null(applied["validTo"]);
        Assert.Equal("Inactivo", applied["status"]!.GetValue<string>());
        Assert.Equal(HttpStatusCode.Conflict, await fixture.SendAsync(HttpMethod.Put, Route(seed), put.ToJsonString()));
        await using (var db = fixture.CreateContext())
        {
            (await db.ExecutionQueueItems.SingleAsync()).Status = ExecutionQueueStatuses.Completed;
            await db.SaveChangesAsync();
        }
        var nextVersion = applied["rowVersion"]!.GetValue<string>();
        var nextChanges = new JsonObject { ["name"] = "Segunda edición Role" };
        Assert.Equal(HttpStatusCode.OK, await fixture.SendAsync(HttpMethod.Patch, Route(seed), Patch(nextVersion, nextChanges, "PATCH del Rol")));
        await AssertApplicationAsync(fixture, seed, nextVersion, nextChanges);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task EveryAgileProposalRejectsConcurrentChangesIncludingStaleTrackedEntities()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        foreach (var seed in await SeedAsync(fixture))
        {
            string version;
            long taskId;
            string after;
            await using (var db = fixture.CreateContext())
            {
                version = await VersionAsync(db, seed);
                if (seed.Kind == "Role") await Service(db).SaveRoleModelAsync(seed.PublicId,
                    new("ROLE", "Nueva propuesta", "Descripción", "Activo", null, null, "Prueba") { RowVersion = version });
                else
                {
                    var model = await Service(db).GetStructureAsync(seed.Kind, seed.PublicId);
                    await Service(db).SaveStructureAsync(seed.Kind, seed.PublicId, AgileStructureUpdateContract.FromModel(model!) with { Name = "Nueva propuesta" });
                }
                var task = await db.ExecutionQueueItems.SingleAsync(value => value.EntityType == "Agile" + seed.Kind && value.EntityId == seed.Id);
                task.Status = ExecutionQueueStatuses.Running; taskId = task.Id;
                await db.SaveChangesAsync();
                after = (await db.AccessChangeEntitySnapshots.SingleAsync(value => value.ExecutionQueueItemId == taskId)).AfterJson;
                var originalPayload = task.PayloadJson;
                var invalidPayload = JsonNode.Parse(originalPayload)!.AsObject(); invalidPayload.Remove("baseRowVersion");
                task.PayloadJson = invalidPayload.ToJsonString();
                await db.SaveChangesAsync();
                await Assert.ThrowsAsync<InvalidOperationException>(() => ApplyAsync(db, seed, after, taskId));
                (await db.ExecutionQueueItems.SingleAsync(value => value.Id == taskId)).PayloadJson = originalPayload;
                await db.SaveChangesAsync();
            }
            await using var stale = fixture.CreateContext();
            await EntityAsync(stale, seed);
            await using (var db = fixture.CreateContext())
            {
                (await EntityAsync(db, seed)).UpdatedAt = DateTimeOffset.UtcNow;
                await db.SaveChangesAsync();
            }
            await Assert.ThrowsAsync<ResourceVersionConflictException>(() => ApplyAsync(stale, seed, after, taskId));
            await using (var db = fixture.CreateContext())
            {
                Assert.NotEqual(version, await VersionAsync(db, seed));
                Assert.Null((await db.AccessChangeEntitySnapshots.SingleAsync(value => value.ExecutionQueueItemId == taskId)).AppliedAt);
            }
        }
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task TribeCollectionVersionsIncludeTrackedAndPhysicalLinkChanges()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = (await SeedAsync(fixture)).Single(value => value.Kind == "Tribe");
        await using var db = fixture.CreateContext();
        var before = await VersionAsync(db, seed);
        var model = (await Service(db).GetStructureAsync(seed.Kind, seed.PublicId))!;
        await Service(db).SaveStructureAsync(seed.Kind, seed.PublicId, AgileStructureUpdateContract.FromModel(model) with { Name = "Propuesta anterior al vínculo" });
        var task = await db.ExecutionQueueItems.SingleAsync(); task.Status = ExecutionQueueStatuses.Running;
        await db.SaveChangesAsync();
        var after = (await db.AccessChangeEntitySnapshots.SingleAsync()).AfterJson;
        var link = await db.AgileTribeBusinessProcesses.SingleAsync();
        link.UpdatedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var tracked = await VersionAsync(db, seed);
        Assert.NotEqual(before, tracked);
        await Assert.ThrowsAsync<ResourceVersionConflictException>(() => ApplyAsync(db, seed, after, task.Id));
        await Assert.ThrowsAsync<ResourceVersionConflictException>(() => Service(db).SaveStructureAsync(seed.Kind, seed.PublicId,
            AgileStructureUpdateContract.FromModel(model) with { Name = "Editor anterior al vínculo" }));
        await db.HardDeleteAsync<AgileTribeBusinessProcess>([link.Id]);
        db.ChangeTracker.Clear();
        Assert.NotEqual(tracked, await VersionAsync(db, seed));
        Assert.Empty(await db.AgileTribeBusinessProcesses.IgnoreQueryFilters().ToArrayAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task MetadataUpdatesSkipIdentityWorkAndPreserveTheirCheckpointsOnRetry()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seeds = await SeedAsync(fixture);
        var role = seeds.Single(value => value.Kind == "Role");
        await using (var db = fixture.CreateContext())
        {
            foreach (var seed in seeds.Where(value => value.Kind != "Role"))
            {
                var person = new Person { EmployeeNumber = "M" + seed.Kind, FirstName = "Integrante", LastName = seed.Kind };
                db.Add(person); await db.SaveChangesAsync();
                db.Add(new AgileStructureRoleConfiguration { AgileRoleId = role.Id, StructureType = seed.Kind,
                    TribeId = seed.Kind == "Tribe" ? seed.Id : null, SquadId = seed.Kind == "Squad" ? seed.Id : null,
                    ChapterId = seed.Kind == "Chapter" ? seed.Id : null, GuildId = seed.Kind == "Guild" ? seed.Id : null });
                db.Add(new PersonAgileRoleAssignment { PersonId = person.Id, AgileRoleId = role.Id, StructureType = seed.Kind,
                    TribeId = seed.Kind == "Tribe" ? seed.Id : null, SquadId = seed.Kind == "Squad" ? seed.Id : null,
                    ChapterId = seed.Kind == "Chapter" ? seed.Id : null, GuildId = seed.Kind == "Guild" ? seed.Id : null });
                await db.SaveChangesAsync();
            }
        }
        foreach (var seed in seeds)
        {
            long taskId;
            string after;
            await using (var db = fixture.CreateContext())
            {
                if (seed.Kind == "Role")
                {
                    var current = await db.AgileRoles.SingleAsync(value => value.Id == seed.Id);
                    await Service(db).SaveRoleModelAsync(seed.PublicId, new(current.Code, "Metadato Role", current.Description, current.Status,
                        current.ValidFrom, current.ValidTo)
                        { RowVersion = Convert.ToBase64String(current.RowVersion) });
                }
                else
                {
                    var current = await Service(db).GetStructureAsync(seed.Kind, seed.PublicId);
                    await Service(db).SaveStructureAsync(seed.Kind, seed.PublicId,
                        AgileStructureUpdateContract.FromModel(current!) with { Name = "Metadato " + seed.Kind });
                }
                var task = await db.ExecutionQueueItems.SingleAsync(value => value.EntityType == "Agile" + seed.Kind && value.EntityId == seed.Id);
                task.Status = ExecutionQueueStatuses.Running; taskId = task.Id; await db.SaveChangesAsync();
                after = (await db.AccessChangeEntitySnapshots.SingleAsync(value => value.ExecutionQueueItemId == taskId)).AfterJson;
            }
            await using (var db = fixture.CreateContext())
            {
                var queue = new ExecutionQueueService(db);
                var calculation = new EffectiveAccessCalculationService(db);
                var recipients = new ApplicationConnectorAccountRecipientAccessService(db, calculation, new AccessGovernancePolicyService(db), PartialUpdateSqlFixture.Audit(db), queue);
                var impact = new AccessImpactService(db, PartialUpdateSqlFixture.Audit(db), calculation, null!, recipients);
                Task Apply() => seed.Kind == "Role" ? impact.ApplyAgileRoleChangeByInternalIdAsync(seed.Id, after, taskId)
                    : impact.ApplyAgileStructureChangeByInternalIdAsync(seed.Kind, seed.Id, after, taskId);
                await Apply(); db.ChangeTracker.Clear();
                var result = (await db.ExecutionQueueItems.SingleAsync(value => value.Id == taskId)).ResultJson;
                var checkpoint = PolicyAccessReconciliationCheckpoint.Read(result)!;
                Assert.Equal("Agile" + seed.Kind, checkpoint.EntityType);
                Assert.Equal(seed.Id, checkpoint.EntityId);
                Assert.Empty(checkpoint.PersonScopes);
                Assert.Equal("Metadato " + seed.Kind, seed.Kind == "Role" ? (await db.AgileRoles.SingleAsync(x => x.Id == seed.Id)).Name
                    : (await Service(db).GetStructureAsync(seed.Kind, seed.PublicId))!.Name);
                var laterName = "Edición posterior " + seed.Kind;
                switch (await EntityAsync(db, seed))
                {
                    case AgileTribe tribe: tribe.Name = laterName; break;
                    case AgileSquad squad: squad.Name = laterName; break;
                    case AgileChapter chapter: chapter.Name = laterName; break;
                    case AgileGuild guild: guild.Name = laterName; break;
                    case AgileRole agileRole: agileRole.Name = laterName; break;
                }
                await db.SaveChangesAsync();
                db.ChangeTracker.Clear();
                var version = await VersionAsync(db, seed);
                var auditCount = await db.AuditLogs.CountAsync();
                await Apply(); db.ChangeTracker.Clear();
                Assert.Equal(result, (await db.ExecutionQueueItems.SingleAsync(value => value.Id == taskId)).ResultJson);
                Assert.Equal(version, await VersionAsync(db, seed));
                Assert.Equal(auditCount, await db.AuditLogs.CountAsync());
                Assert.Equal(laterName, seed.Kind == "Role" ? (await db.AgileRoles.SingleAsync(x => x.Id == seed.Id)).Name
                    : (await Service(db).GetStructureAsync(seed.Kind, seed.PublicId))!.Name);
                Assert.Equal(4, await db.PersonAgileRoleAssignments.CountAsync());
                Assert.Empty(await db.AccessRemediationTasks.ToArrayAsync());
            }
        }
    }

    private static async Task AssertHttpContractAsync(PartialUpdateSqlFixture fixture, string route, JsonObject put, string kind)
    {
        var version = put["rowVersion"]!.GetValue<string>();
        var noop = Patch(version, new JsonObject { ["name"] = " " + put["name"]!.GetValue<string>() + " " }, "Sin cambio efectivo");
        fixture.SetRole(null);
        Assert.Equal(HttpStatusCode.Unauthorized, await fixture.SendAsync(HttpMethod.Patch, route, noop));
        fixture.SetRole("Lectura");
        Assert.Equal(HttpStatusCode.Forbidden, await fixture.SendAsync(HttpMethod.Put, route, put.ToJsonString()));
        fixture.SetRole(SysRoleCodes.SuperAdministrator);
        var forbidden = kind == "Role" ? "code" : kind is "Chapter" or "Guild" ? "validFrom" : kind == "Squad" ? "businessProcessIds" : "tribeId";
        foreach (var badChanges in new[]
        {
            new JsonObject(), new JsonObject { ["id"] = Guid.NewGuid() }, new JsonObject { ["isDeleted"] = false },
            new JsonObject { [forbidden] = null }, new JsonObject { ["name"] = null }, new JsonObject { ["name"] = "" },
            new JsonObject { ["status"] = "Inventado" }, new JsonObject { ["description"] = null }
        }) Assert.Equal(HttpStatusCode.BadRequest, await fixture.SendAsync(HttpMethod.Patch, route, Patch(version, badChanges)));
        Assert.Equal(HttpStatusCode.BadRequest, await fixture.SendAsync(HttpMethod.Patch, route, "{\"changes\":{\"name\":\"X\"}}"));
        Assert.Equal(HttpStatusCode.BadRequest, await fixture.SendAsync(HttpMethod.Patch, route,
            $"{{\"rowVersion\":\"{version}\",\"changes\":{{\"name\":\"X\",\"NAME\":\"Y\"}}}}"));
        var invalidPut = put.DeepClone().AsObject(); invalidPut.Remove("name");
        Assert.Equal(HttpStatusCode.BadRequest, await fixture.SendAsync(HttpMethod.Put, route, invalidPut.ToJsonString()));
        invalidPut = put.DeepClone().AsObject(); invalidPut[forbidden] = null;
        Assert.Equal(HttpStatusCode.BadRequest, await fixture.SendAsync(HttpMethod.Put, route, invalidPut.ToJsonString()));
        Assert.Equal(HttpStatusCode.NotFound, await fixture.SendAsync(HttpMethod.Patch, route.Replace(route.Split('/')[4], Guid.NewGuid().ToString()), noop));
        Assert.Equal(HttpStatusCode.OK, await fixture.SendAsync(HttpMethod.Put, route, put.ToJsonString()));
        Assert.Equal(HttpStatusCode.OK, await fixture.SendAsync(HttpMethod.Patch, route, noop));
    }

    private static async Task AssertApplicationAsync(PartialUpdateSqlFixture fixture, Seed seed, string version, JsonObject changes, bool requestedIsPut = false)
    {
        long taskId;
        string after;
        await using (var db = fixture.CreateContext())
        {
            Assert.Equal(version, await VersionAsync(db, seed));
            var task = await db.ExecutionQueueItems.SingleAsync(value => value.EntityType == "Agile" + seed.Kind && value.EntityId == seed.Id && value.Status != ExecutionQueueStatuses.Completed);
            taskId = task.Id;
            using var payload = JsonDocument.Parse(task.PayloadJson);
            Assert.Equal(version, payload.RootElement.GetProperty("baseRowVersion").GetString());
            var intent = payload.RootElement.GetProperty("updateIntent");
            var requested = intent.GetProperty("RequestedProperties").EnumerateArray().Select(value => value.GetString()).ToArray();
            Assert.DoesNotContain("reason", requested);
            if (!requestedIsPut) Assert.Equal(changes.Select(value => value.Key).Order(), requested.Order());
            Assert.Equal(changes.Select(value => value.Key).Order(),
                intent.GetProperty("ChangedProperties").EnumerateArray().Select(value => value.GetString()).Order());
            after = (await db.AccessChangeEntitySnapshots.SingleAsync(value => value.ExecutionQueueItemId == taskId)).AfterJson;
            await Assert.ThrowsAsync<InvalidOperationException>(() => ApplyAsync(db, seed, after, taskId));
        }
        await using (var db = fixture.CreateContext())
        {
            (await db.ExecutionQueueItems.SingleAsync(value => value.Id == taskId)).Status = ExecutionQueueStatuses.Running;
            await db.SaveChangesAsync();
            await Assert.ThrowsAsync<InvalidOperationException>(() => ApplyAsync(db, seed, "{}", taskId));
            await Assert.ThrowsAsync<InvalidOperationException>(() => ApplyAsync(db, seed, after, taskId, new FailingAudit()));
        }
        await AssertAlteredIntentAsync(fixture, seed, taskId);
        await GovernedModelIntentSqlAssertions.RejectAlteredTaskAsync(fixture, taskId,
            (db, proposed) => ApplyAsync(db, seed, proposed, taskId),
            async db => (await EntityAsync(db, seed)).RowVersion);
        await using (var db = fixture.CreateContext())
        {
            Assert.Equal(version, await VersionAsync(db, seed));
            Assert.Null((await db.AccessChangeEntitySnapshots.SingleAsync(value => value.ExecutionQueueItemId == taskId)).AppliedAt);
            await ApplyAsync(db, seed, after, taskId);
        }
        await using (var db = fixture.CreateContext())
        {
            var appliedVersion = await VersionAsync(db, seed);
            Assert.NotEqual(version, appliedVersion);
            Assert.NotNull((await db.AccessChangeEntitySnapshots.SingleAsync(value => value.ExecutionQueueItemId == taskId)).AppliedAt);
            var auditCount = await db.AuditLogs.CountAsync();
            var appliedAudit = await db.AuditLogs.OrderByDescending(value => value.Id).FirstAsync();
            var values = JsonNode.Parse(appliedAudit.NewValuesJson)!;
            var snapshot = await db.AccessChangeEntitySnapshots.SingleAsync(value => value.ExecutionQueueItemId == taskId);
            var payload = JsonNode.Parse((await db.ExecutionQueueItems.SingleAsync(value => value.Id == taskId)).PayloadJson)!;
            Assert.True(JsonNode.DeepEquals(payload["updateIntent"], values["Intent"]));
            Assert.True(JsonNode.DeepEquals(JsonNode.Parse(after), values["Profile"]));
            Assert.True(JsonNode.DeepEquals(JsonNode.Parse(snapshot.BeforeJson), JsonNode.Parse(appliedAudit.OldValuesJson)));
            Assert.Equal(version, values["BaseRowVersion"]!.GetValue<string>());
            await ApplyAsync(db, seed, after, taskId);
            db.ChangeTracker.Clear();
            Assert.Equal(appliedVersion, await VersionAsync(db, seed));
            Assert.Equal(auditCount, await db.AuditLogs.CountAsync());
        }
        await AssertAlteredIntentAsync(fixture, seed, taskId, alreadyApplied: true);
        await GovernedModelIntentSqlAssertions.RejectAlteredTaskAsync(fixture, taskId,
            (db, proposed) => ApplyAsync(db, seed, proposed, taskId),
            async db => (await EntityAsync(db, seed)).RowVersion, alreadyApplied: true);
    }

    private static JsonObject Put(AgileStructureModel model) => model.Kind switch
    {
        "Tribe" => JsonSerializer.SerializeToNode(PutAgileTribeRequest.From(model), Json)!.AsObject(),
        "Squad" => JsonSerializer.SerializeToNode(PutAgileSquadRequest.From(model), Json)!.AsObject(),
        "Chapter" => JsonSerializer.SerializeToNode(PutAgileChapterRequest.From(model), Json)!.AsObject(),
        _ => JsonSerializer.SerializeToNode(PutAgileGuildRequest.From(model), Json)!.AsObject()
    };
    private static string Patch(string version, JsonObject changes, string? operationReason = null)
    {
        var body = new JsonObject { ["rowVersion"] = version, ["changes"] = changes.DeepClone() };
        if (operationReason is not null) body["operationReason"] = operationReason;
        return body.ToJsonString();
    }
    private static string Route(Seed seed) => $"/api/agile/{seed.Kind.ToLowerInvariant()}s/{seed.PublicId}" + (seed.Kind == "Role" ? "/model" : "");
    private static AgileEnterpriseService Service(SataxisDbContext db, IAuditWriter? audit = null) =>
        new(db, new AccessChangeTaskApplicationService(db, PartialUpdateSqlFixture.CurrentUser(), audit: audit ?? PartialUpdateSqlFixture.Audit(db)));
    private static Task ApplyAsync(SataxisDbContext db, Seed seed, string after, long taskId, IAuditWriter? audit = null)
    {
        var service = new AccessImpactService(db, audit ?? PartialUpdateSqlFixture.Audit(db), null!, null!);
        return seed.Kind == "Role" ? service.ApplyAgileRoleChangeByInternalIdAsync(seed.Id, after, taskId)
            : service.ApplyAgileStructureChangeByInternalIdAsync(seed.Kind, seed.Id, after, taskId);
    }
    private static async Task<string> VersionAsync(SataxisDbContext db, Seed seed) => Convert.ToBase64String((await EntityAsync(db, seed)).RowVersion);
    private static async Task<PublicEntity> EntityAsync(SataxisDbContext db, Seed seed) => seed.Kind switch
    {
        "Tribe" => await db.AgileTribes.SingleAsync(value => value.Id == seed.Id),
        "Squad" => await db.AgileSquads.SingleAsync(value => value.Id == seed.Id),
        "Chapter" => await db.AgileChapters.SingleAsync(value => value.Id == seed.Id),
        "Guild" => await db.AgileGuilds.SingleAsync(value => value.Id == seed.Id),
        _ => await db.AgileRoles.SingleAsync(value => value.Id == seed.Id)
    };
    private static async Task<Seed[]> SeedAsync(PartialUpdateSqlFixture fixture)
    {
        await using var db = fixture.CreateContext();
        db.SystemParameters.Add(new SystemParameter { Key = "SystemTimeZoneId", Value = "UTC" });
        var people = Enumerable.Range(1, 6).Select(index => new Person { EmployeeNumber = "P" + index, FirstName = "Persona", LastName = index.ToString() }).ToArray();
        var process = new BusinessProcess { Code = "PROC", Name = "Proceso", Status = "Active" };
        db.AddRange(people); db.Add(process); await db.SaveChangesAsync();
        var from = new DateTime(2020, 1, 1); var to = new DateTime(2035, 12, 31);
        var tribe = new AgileTribe { Code = "TRIBE", Name = "Tribe", Description = "Descripción", TribeOwnerPersonId = people[0].Id, StartDate = from, EndDate = to };
        var chapter = new AgileChapter { Code = "CHAPTER", Name = "Chapter", Description = "Descripción", ChapterLeadPersonId = people[3].Id };
        var guild = new AgileGuild { Code = "GUILD", Name = "Guild", Description = "Descripción", CommunityLeadPersonId = people[4].Id };
        var role = new AgileRole { Code = "ROLE", Name = "Role", Description = "Descripción", ValidFrom = from, ValidTo = to };
        db.AddRange(tribe, chapter, guild, role); await db.SaveChangesAsync();
        var squad = new AgileSquad { Code = "SQUAD", Name = "Squad", Objective = "Objetivo", TribeId = tribe.Id,
            ProductOwnerPersonId = people[1].Id, TechnicalLeadPersonId = people[2].Id, FunctionalOwnerPersonId = people[5].Id, StartDate = from, EndDate = to };
        db.Add(squad); db.Add(new AgileTribeBusinessProcess { AgileTribeId = tribe.Id, BusinessProcessId = process.Id });
        await db.SaveChangesAsync();
        return [new("Tribe", tribe.Id, tribe.PublicId), new("Squad", squad.Id, squad.PublicId), new("Chapter", chapter.Id, chapter.PublicId), new("Guild", guild.Id, guild.PublicId), new("Role", role.Id, role.PublicId)];
    }
    private sealed record Seed(string Kind, long Id, Guid PublicId);
    private sealed class FailingAudit : IAuditWriter
    {
        public Task WriteAsync(string action, string targetEntityType, Guid? targetEntityPublicId, object? oldValues = null,
            object? newValues = null, string result = "Success", string justification = "", CancellationToken cancellationToken = default,
            string? module = null, string? category = null, string? severity = null, string? eventType = null, string? message = null,
            string? errorCode = null, string? source = null, Guid? sysUserPublicIdOverride = null, string? usernameOverride = null)
            => throw new InvalidOperationException("Fallo de auditoría simulado.");
    }

    private sealed class ExecutionQueueCommandCounter : DbCommandInterceptor
    {
        public int ExecutionQueueReads { get; private set; }
        public List<string> ExecutionQueueCommands { get; } = [];

        public override InterceptionResult<DbDataReader> ReaderExecuting(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result
        )
        {
            Count(command);
            return result;
        }

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default
        )
        {
            Count(command);
            return ValueTask.FromResult(result);
        }

        private void Count(DbCommand command)
        {
            if (command.CommandText.Contains("ExecutionQueueItem", StringComparison.OrdinalIgnoreCase))
            {
                ExecutionQueueReads++;
                ExecutionQueueCommands.Add(command.CommandText);
            }
        }
    }
}
