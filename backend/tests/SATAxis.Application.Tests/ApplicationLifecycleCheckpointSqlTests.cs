using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SATAxis.Api.Controllers;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Batch;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Application.Tests;

public sealed class ApplicationLifecycleCheckpointSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public Task ApplicationDeletionRetainsPlatformAndProcessHistoryAndHasAnAtomicCheckpoint() => VerifyAsync(false);

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public Task ConnectorDeletionRetainsItsHistoryAndCannotReplayAgainstANewLink() => VerifyAsync(true);

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public Task ApplicationDeletionRejectsChangesToItsProfilePlatformsAndProcesses() => VerifyStaleAsync(false);

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public Task ConnectorDeletionRejectsChangesToItsLinkOwnerAndSiblingLinks() => VerifyStaleAsync(true);

    private static async Task VerifyAsync(bool connector)
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture, connector);
        await fixture.StartAsync(provider =>
        {
            var db = provider.GetRequiredService<SataxisDbContext>();
            return new BusinessApplicationsController(null!, null!,
                new BusinessApplicationManagementService(db, PartialUpdateSqlFixture.Audit(db)), null!, Service(db));
        });
        var route = $"/api/applications/{seed.ApplicationPublicId}"
            + (connector ? $"/connectors/{seed.ConnectorPublicId}" : "");
        Assert.Equal(HttpStatusCode.Unauthorized, await fixture.SendAsync(HttpMethod.Delete, route, ""));
        fixture.SetRole("SinPermiso");
        Assert.Equal(HttpStatusCode.Forbidden, await fixture.SendAsync(HttpMethod.Delete, route, ""));
        fixture.SetRole(SysRoleCodes.SuperAdministrator);
        var missingRoute = connector ? $"/api/applications/{seed.ApplicationPublicId}/connectors/{Guid.NewGuid()}"
            : $"/api/applications/{Guid.NewGuid()}";
        Assert.Equal(HttpStatusCode.NotFound, await fixture.SendAsync(HttpMethod.Delete, missingRoute, ""));
        if (connector)
            Assert.Equal(HttpStatusCode.NotFound, await fixture.SendAsync(HttpMethod.Delete,
                $"/api/applications/{seed.ApplicationPublicId}/connectors/{seed.ForeignConnectorPublicId}", ""));
        else
        {
            // Los vínculos de Plataforma y Proceso pertenecen al agregado, no exponen bajas independientes.
            foreach (var relation in new[] { "platforms", "processes" })
                Assert.Equal(HttpStatusCode.NotFound, await fixture.SendAsync(HttpMethod.Delete, $"{route}/{relation}/{Guid.NewGuid()}", ""));
        }
        Assert.Equal(HttpStatusCode.Created, await fixture.SendAsync(
            connector ? HttpMethod.Delete : HttpMethod.Post, connector ? route : route + "/delete", ""));
        var taskId = await StartTaskAsync(fixture, connector, seed);
        await AssertUnappliedAsync(fixture, connector, seed, taskId);

        // Un fallo posterior a persistir la auditoría debe revertir también las filas y el checkpoint.
        await using (var db = fixture.CreateContext())
        {
            var audit = new FailAfterPersistingAudit(PartialUpdateSqlFixture.Audit(db));
            await Assert.ThrowsAsync<InvalidOperationException>(() => ApplyAsync(db, connector, seed, taskId, audit));
            Assert.True(audit.Persisted);
        }
        await AssertUnappliedAsync(fixture, connector, seed, taskId);

        foreach (var field in new[] { "entityType", "entityId", "operationType", "operationVariant", "beforeJson", "afterJson", "baseRowVersion", "dryRun", "execute" })
        {
            string original;
            await using (var db = fixture.CreateContext())
            {
                var task = await db.ExecutionQueueItems.SingleAsync(x => x.Id == taskId);
                original = task.PayloadJson;
                var payload = JsonNode.Parse(original)!;
                payload[field] = field switch
                {
                    "entityId" => JsonValue.Create(seed.ApplicationId + 100000),
                    "dryRun" => JsonValue.Create(true),
                    "execute" => JsonValue.Create(false),
                    "beforeJson" or "afterJson" => JsonValue.Create("{}"),
                    "baseRowVersion" => JsonValue.Create(Convert.ToBase64String(new byte[8])),
                    _ => JsonValue.Create("Otra operación")
                };
                task.PayloadJson = payload.ToJsonString();
                await db.SaveChangesAsync();
            }
            await using (var db = fixture.CreateContext())
                await Assert.ThrowsAnyAsync<Exception>(() => ApplyAsync(db, connector, seed, taskId));
            await AssertUnappliedAsync(fixture, connector, seed, taskId);
            await using (var db = fixture.CreateContext())
            {
                (await db.ExecutionQueueItems.SingleAsync(x => x.Id == taskId)).PayloadJson = original;
                await db.SaveChangesAsync();
            }
        }

        // Aun si coinciden ambas copias, la propuesta sólo puede expresar la baja de esta entidad.
        string originalAfter;
        string originalPayload;
        await using (var db = fixture.CreateContext())
        {
            var snapshot = await db.AccessChangeEntitySnapshots.SingleAsync(x => x.ExecutionQueueItemId == taskId);
            var task = await db.ExecutionQueueItems.SingleAsync(x => x.Id == taskId);
            originalAfter = snapshot.AfterJson;
            originalPayload = task.PayloadJson;
            var after = JsonNode.Parse(snapshot.AfterJson)!;
            after[connector ? "Notes" : "Description"] = "Cambio no aprobado";
            snapshot.AfterJson = after.ToJsonString();
            var payload = JsonNode.Parse(task.PayloadJson)!;
            payload["afterJson"] = snapshot.AfterJson;
            task.PayloadJson = payload.ToJsonString();
            await db.SaveChangesAsync();
        }
        await using (var db = fixture.CreateContext())
            await Assert.ThrowsAsync<InvalidOperationException>(() => ApplyAsync(db, connector, seed, taskId));
        await AssertUnappliedAsync(fixture, connector, seed, taskId);
        await using (var db = fixture.CreateContext())
        {
            (await db.AccessChangeEntitySnapshots.SingleAsync(x => x.ExecutionQueueItemId == taskId)).AfterJson = originalAfter;
            (await db.ExecutionQueueItems.SingleAsync(x => x.Id == taskId)).PayloadJson = originalPayload;
            await db.SaveChangesAsync();
        }

        // Una dependencia incorporada después de aprobar conserva el bloqueo funcional.
        long blockerId;
        await using (var db = fixture.CreateContext())
        {
            var blocker = new TechnicalRole { MaterializationMode = TechnicalRoleMaterializationModes.PlatformEntitlement, Code = "BLOQUEO", Name = "Dependencia tardía", Status = "Inactive",
                BusinessApplicationId = seed.ApplicationId, ConnectorId = seed.ConnectorId };
            db.Add(blocker);
            await db.SaveChangesAsync();
            blockerId = blocker.Id;
        }
        await using (var db = fixture.CreateContext())
            Assert.Equal(UseCaseHttpStatus.Conflict, (await ApplyAsync(db, connector, seed, taskId)).Status);
        await AssertUnappliedAsync(fixture, connector, seed, taskId);
        await using (var db = fixture.CreateContext())
        {
            db.Remove(await db.TechnicalRoles.SingleAsync(x => x.Id == blockerId));
            await db.SaveChangesAsync();
        }
        await using (var db = fixture.CreateContext())
            Assert.Equal(UseCaseHttpStatus.Ok, (await ApplyAsync(db, connector, seed, taskId)).Status);

        DateTimeOffset appliedAt;
        byte[] version;
        int auditCount;
        await using (var db = fixture.CreateContext())
        {
            appliedAt = Assert.IsType<DateTimeOffset>((await db.AccessChangeEntitySnapshots.SingleAsync(x => x.ExecutionQueueItemId == taskId)).AppliedAt);
            auditCount = await db.AuditLogs.CountAsync();
            Assert.Equal(2, auditCount);
            Assert.Single(await db.AuditLogs.Where(x => x.Action == "Delete").ToArrayAsync());
            var app = await db.BusinessApplications.IgnoreQueryFilters().SingleAsync(x => x.Id == seed.ApplicationId);
            version = app.RowVersion.ToArray();
            Assert.NotEqual(seed.ApplicationVersion, version);
            Assert.Equal(!connector, app.IsDeleted);
            var processLinks = await db.BusinessApplicationBusinessProcesses.IgnoreQueryFilters().Where(x => x.BusinessApplicationId == seed.ApplicationId).ToListAsync();
            Assert.Equal(2, processLinks.Count);
            Assert.All(processLinks, link => Assert.Equal(!connector, link.IsDeleted));
            Assert.Equal(2, await db.TechnicalPlatforms.CountAsync());
            Assert.Equal(2, await db.BusinessProcesses.CountAsync());
            Assert.False((await db.BusinessApplications.SingleAsync(x => x.Id == seed.ForeignApplicationId)).IsDeleted);
            Assert.Equal(2, await db.BusinessApplicationBusinessProcesses.CountAsync(x => x.BusinessApplicationId == seed.ForeignApplicationId));
            Assert.Equal(2, await db.BusinessApplicationConnectors.CountAsync(x => x.BusinessApplicationId == seed.ForeignApplicationId));
            Assert.True((await db.TechnicalRoles.IgnoreQueryFilters().SingleAsync(x => x.Id == blockerId)).IsDeleted);
            if (connector)
            {
                var old = await db.BusinessApplicationConnectors.IgnoreQueryFilters().SingleAsync(x => x.Id == seed.LinkId);
                Assert.True(old.IsDeleted);
                Assert.Equal(seed.ConnectorId, old.ConnectorId);
                Assert.Equal(seed.LinkId, (await db.AccessDeviations.SingleAsync()).BusinessApplicationConnectorId);
                // La nueva incorporación usa otra fila; el reintento antiguo nunca la elimina.
                db.Add(new BusinessApplicationConnector { BusinessApplicationId = seed.ApplicationId, ConnectorId = seed.ConnectorId,
                    });
                await db.SaveChangesAsync();
                version = app.RowVersion.ToArray();
            }
        }
        await using (var db = fixture.CreateContext())
            Assert.Equal(UseCaseHttpStatus.Ok, (await ApplyAsync(db, connector, seed, taskId)).Status);
        await using (var db = fixture.CreateContext())
        {
            Assert.Equal(appliedAt, (await db.AccessChangeEntitySnapshots.SingleAsync(x => x.ExecutionQueueItemId == taskId)).AppliedAt);
            Assert.Equal(auditCount, await db.AuditLogs.CountAsync());
            Assert.Equal(version, (await db.BusinessApplications.IgnoreQueryFilters().SingleAsync(x => x.Id == seed.ApplicationId)).RowVersion);
            Assert.Single(await db.ExecutionQueueItems.ToListAsync());
            if (connector)
            {
                var current = await db.BusinessApplicationConnectors.SingleAsync(x => x.BusinessApplicationId == seed.ApplicationId);
                Assert.NotEqual(seed.LinkId, current.Id);
                Assert.Equal(seed.ConnectorId, current.ConnectorId);
            }
            (await db.ExecutionQueueItems.SingleAsync(x => x.Id == taskId)).EntityId += 100000;
            await db.SaveChangesAsync();
        }
        await using (var db = fixture.CreateContext())
            await Assert.ThrowsAsync<InvalidOperationException>(() => ApplyAsync(db, connector, seed, taskId));
    }

    private static async Task VerifyStaleAsync(bool connector)
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        foreach (var change in connector ? new[] { "profile", "link", "sibling" } : new[] { "profile", "process" })
        {
            var seed = await SeedAsync(fixture, connector);
            await using (var db = fixture.CreateContext())
                Assert.Equal(UseCaseHttpStatus.Created, (await PrepareAsync(db, connector, seed)).Status);
            var taskId = await StartTaskAsync(fixture, connector, seed);
            await using var stale = fixture.CreateContext();
            await stale.BusinessApplications.SingleAsync(x => x.Id == seed.ApplicationId);
            if (connector) await stale.BusinessApplicationConnectors.SingleAsync(x => x.Id == seed.LinkId);
            await using (var db = fixture.CreateContext())
            {
                if (change == "profile")
                    (await db.BusinessApplications.SingleAsync(x => x.Id == seed.ApplicationId)).Description = "Edición posterior";
                else if (change == "link")
                    (await db.BusinessApplicationConnectors.SingleAsync(x => x.Id == seed.LinkId)).UpdatedAt = DateTimeOffset.UtcNow.AddMinutes(1);
                else if (change == "sibling")
                    db.Add(new BusinessApplicationConnector { BusinessApplicationId = seed.ApplicationId, ConnectorId = seed.ForeignConnectorId });
                else
                    db.Remove(await db.BusinessApplicationBusinessProcesses.FirstAsync(x => x.BusinessApplicationId == seed.ApplicationId));
                await db.SaveChangesAsync();
            }
            await Assert.ThrowsAsync<ResourceVersionConflictException>(() => ApplyAsync(stale, connector, seed, taskId));
            await using (var db = fixture.CreateContext())
            {
                Assert.Null((await db.AccessChangeEntitySnapshots.SingleAsync(x => x.ExecutionQueueItemId == taskId)).AppliedAt);
                Assert.False((await db.BusinessApplications.SingleAsync(x => x.Id == seed.ApplicationId)).IsDeleted);
                await AssertRequestAuditWithoutDeletionAsync(db, connector, seed.ApplicationPublicId);
                if (connector) Assert.False((await db.BusinessApplicationConnectors.SingleAsync(x => x.Id == seed.LinkId)).IsDeleted);
            }
        }
    }

    private static async Task AssertUnappliedAsync(PartialUpdateSqlFixture fixture, bool connector, Seed seed, long taskId)
    {
        await using var db = fixture.CreateContext();
        Assert.Null((await db.AccessChangeEntitySnapshots.SingleAsync(x => x.ExecutionQueueItemId == taskId)).AppliedAt);
        Assert.Equal(seed.ApplicationVersion, (await db.BusinessApplications.SingleAsync(x => x.Id == seed.ApplicationId)).RowVersion);
        Assert.Equal(2, await db.BusinessApplicationBusinessProcesses.CountAsync(x => x.BusinessApplicationId == seed.ApplicationId));
        await AssertRequestAuditWithoutDeletionAsync(db, connector, seed.ApplicationPublicId);
        Assert.Single(await db.ExecutionQueueItems.ToListAsync());
        if (connector)
            Assert.Equal(seed.LinkVersion, (await db.BusinessApplicationConnectors.SingleAsync(x => x.Id == seed.LinkId)).RowVersion);
    }

    private static async Task AssertRequestAuditWithoutDeletionAsync(SataxisDbContext db, bool connector, Guid applicationId)
    {
        var expectedAction = connector ? "RequestBusinessApplicationConnectorDeletion" : "RequestBusinessApplicationDeletion";
        var entry = Assert.Single(await db.AuditLogs.Where(x => x.TargetEntityPublicId == applicationId).ToArrayAsync());
        Assert.Equal(expectedAction, entry.Action);
        Assert.False(await db.AuditLogs.AnyAsync(x => x.Action == "Delete"));
    }

    private static async Task<long> StartTaskAsync(PartialUpdateSqlFixture fixture, bool connector, Seed seed)
    {
        await using var db = fixture.CreateContext();
        var type = connector ? nameof(BusinessApplicationConnector) : nameof(BusinessApplication);
        var id = connector ? seed.LinkId : seed.ApplicationId;
        var task = await db.ExecutionQueueItems.SingleAsync(x => x.EntityType == type && x.EntityId == id);
        await using (var probe = fixture.CreateContext())
            await Assert.ThrowsAsync<InvalidOperationException>(() => ApplyAsync(probe, connector, seed, task.Id));
        task.Status = ExecutionQueueStatuses.Running;
        await db.SaveChangesAsync();
        return task.Id;
    }

    private static async Task<Seed> SeedAsync(PartialUpdateSqlFixture fixture, bool withConnector)
    {
        await using var db = fixture.CreateContext();
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var platforms = Enumerable.Range(1, 2).Select(i => new TechnicalPlatform { Code = $"P{i}{suffix}", Name = "Plataforma" }).ToArray();
        var processes = Enumerable.Range(1, 2).Select(i => new BusinessProcess { Code = $"B{i}{suffix}", Name = "Proceso" }).ToArray();
        var app = new BusinessApplication { Code = "A" + suffix, Name = "Aplicación", Description = "Histórica" };
        var foreign = new BusinessApplication { Code = "F" + suffix, Name = "Aplicación ajena" };
        db.AddRange(platforms); db.AddRange(processes); db.AddRange(app, foreign);
        await db.SaveChangesAsync();
        var connection = new TechnicalConnection { Code = "T" + suffix, Name = "Conexión ficticia", TechnicalPlatformId = platforms[0].Id };
        db.Add(connection);
        await db.SaveChangesAsync();
        var connectors = Enumerable.Range(1, 2).Select(i => new Connector { Code = $"C{i}{suffix}", Name = "Conector ficticio", TechnicalConnectionId = connection.Id }).ToArray();
        db.AddRange(connectors);
        await db.SaveChangesAsync();
        foreach (var application in new[] { app, foreign })
        {
            db.AddRange(processes.Select(p => new BusinessApplicationBusinessProcess { BusinessApplicationId = application.Id, BusinessProcessId = p.Id }));
        }
        db.AddRange(connectors.Select(c => new BusinessApplicationConnector { BusinessApplicationId = foreign.Id, ConnectorId = c.Id }));
        BusinessApplicationConnector? link = null;
        if (withConnector)
        {
            link = new BusinessApplicationConnector { BusinessApplicationId = app.Id, ConnectorId = connectors[0].Id,
                };
            db.Add(link);
        }
        await db.SaveChangesAsync();
        if (link is not null)
        {
            db.Add(new AccessDeviation { DeviationNumber = "H" + suffix, BusinessApplicationConnectorId = link.Id,
                Status = AccessDeviationStatuses.Closed, Description = "Referencia histórica" });
            await db.SaveChangesAsync();
        }
        return new(app.Id, app.PublicId, app.RowVersion.ToArray(), link?.Id ?? 0, link?.RowVersion.ToArray() ?? [],
            connectors[0].Id, connectors[0].PublicId, foreign.Id, connectors[1].Id, connectors[1].PublicId);
    }

    private sealed record Seed(long ApplicationId, Guid ApplicationPublicId, byte[] ApplicationVersion,
        long LinkId, byte[] LinkVersion, long ConnectorId, Guid ConnectorPublicId,
        long ForeignApplicationId, long ForeignConnectorId, Guid ForeignConnectorPublicId);
    private static TechnicalCatalogLifecycleService Service(SataxisDbContext db, IAuditWriter? audit = null) =>
        new(db, audit ?? PartialUpdateSqlFixture.Audit(db), new AccessChangeTaskApplicationService(db, PartialUpdateSqlFixture.CurrentUser()), null!);
    private static Task<UseCaseResponse> PrepareAsync(SataxisDbContext db, bool connector, Seed seed) => connector
        ? Service(db).DeleteBusinessApplicationConnectorAsync(seed.ApplicationPublicId, seed.ConnectorPublicId)
        : Service(db).DeleteBusinessApplicationAsync(seed.ApplicationPublicId);
    private static Task<UseCaseResponse> ApplyAsync(SataxisDbContext db, bool connector, Seed seed, long taskId, IAuditWriter? audit = null) => connector
        ? Service(db, audit).ApplyDeleteBusinessApplicationConnectorByInternalIdAsync(seed.LinkId, taskId)
        : Service(db, audit).ApplyDeleteBusinessApplicationByInternalIdAsync(seed.ApplicationId, taskId);

    private sealed class FailAfterPersistingAudit(IAuditWriter inner) : IAuditWriter
    {
        public bool Persisted { get; private set; }
        public async Task WriteAsync(string action, string targetEntityType, Guid? targetEntityPublicId,
            object? oldValues = null, object? newValues = null, string result = "Success", string justification = "",
            CancellationToken cancellationToken = default, string? module = null, string? category = null,
            string? severity = null, string? eventType = null, string? message = null, string? errorCode = null,
            string? source = null, Guid? sysUserPublicIdOverride = null, string? usernameOverride = null)
        {
            await inner.WriteAsync(action, targetEntityType, targetEntityPublicId, oldValues, newValues, result, justification,
                cancellationToken, module, category, severity, eventType, message, errorCode, source, sysUserPublicIdOverride, usernameOverride);
            Persisted = true;
            throw new InvalidOperationException("Fallo posterior a persistir auditoría.");
        }
    }
}
