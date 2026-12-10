using System.Data;
using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SATAxis.Api.Controllers;
using SATAxis.Application.Agile;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Common;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class AgilePartialUpdateSqlTests
{
    public static IEnumerable<object[]> RenewableScheduleKinds()
        => new[] { "Tribe", "Squad", "Role", "Configuration" }.Select(x => new object[] { x });

    [LiveSqlServerTheory, MemberData(nameof(RenewableScheduleKinds)), Trait("Category", "LiveConnector")]
    public async Task AgileApprovedStartRestorationKeepsHistoryAndUsesItsNewAuthorization(string kind)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seeds = await SeedAsync(fixture);
        var seed = await RegistrationSeedAsync(fixture, seeds, kind, false);
        var start = DateTimeOffset.UtcNow.AddDays(1); var end = start.AddDays(2);
        await InitializeRenewableScheduleAsync(fixture, seed, start, end);
        await StartScheduleEditorAsync(fixture);
        long oldReceiptId; long oldBookId; byte[] oldVersion; string oldPayload;
        await using (var db = fixture.CreateContext())
        {
            await new AgileExpirationService(db).DiscoverDueAsync(DateTimeOffset.UtcNow);
            oldBookId = await db.ExecutionQueueItems.Where(x => x.EntityType.StartsWith("AgileStartAuthorization:" + RegistrationEntityType(kind) + ":"))
                .Select(x => x.Id).SingleAsync();
            await new AgileExpirationService(db).DiscoverDueAsync(start);
            var old = await db.ExecutionQueueItems.SingleAsync(x => x.EntityType.StartsWith("AgileActivation:"));
            oldReceiptId = old.Id;
            await new ExecutionQueueService(db).CancelByInternalIdAsync(old.Id, "Cancelación del inicio de prueba");
            await db.Entry(old).ReloadAsync(); oldVersion = old.RowVersion.ToArray(); oldPayload = old.PayloadJson;
        }
        await ApplySchedulePatchAsync(fixture, seed, new() { ["validFrom"] = start.AddDays(1).ToString("O") });
        var restoredRoot = await ApplySchedulePatchAsync(fixture, seed, new() { ["validFrom"] = start.ToString("O") });
        await using var verify = fixture.CreateContext();
        var type = $"AgileStartAuthorization:{RegistrationEntityType(kind)}:{start.UtcDateTime.Ticks}";
        var books = await verify.ExecutionQueueItems.Where(x => x.EntityType == type).OrderBy(x => x.Id).ToArrayAsync();
        Assert.Equal(2, books.Length); Assert.Equal(oldBookId, books[0].Id);
        using var payload = JsonDocument.Parse(books[1].PayloadJson);
        Assert.Equal(restoredRoot, payload.RootElement.GetProperty("authorizingTaskPublicId").GetGuid());
        await new AgileExpirationService(verify).DiscoverDueAsync(start);
        await new AgileExpirationService(verify).DiscoverDueAsync(start);
        var receipts = await verify.ExecutionQueueItems.Where(x => x.EntityType.StartsWith("AgileActivation:")).OrderBy(x => x.Id).ToArrayAsync();
        Assert.Equal(2, receipts.Length); Assert.Equal(oldReceiptId, receipts[0].Id);
        Assert.Equal(oldPayload, receipts[0].PayloadJson); Assert.Equal(oldVersion, receipts[0].RowVersion);
        Assert.Equal(books[1].Id, receipts[1].ParentExecutionQueueItemId);
        Assert.Equal(ExecutionQueueStatuses.Queued, receipts[1].Status);
        await new ExecutionQueueService(verify).CancelByInternalIdAsync(receipts[1].Id, "Cancelación operativa del inicio restaurado");
        await new AgileExpirationService(verify).DiscoverDueAsync(start);
        Assert.Equal(2, await verify.ExecutionQueueItems.CountAsync(x => x.EntityType.StartsWith("AgileActivation:")));
    }

    [LiveSqlServerTheory, MemberData(nameof(RenewableScheduleKinds)), Trait("Category", "LiveConnector")]
    public async Task AgileApprovedReactivationRenewsTheSameDatesWithoutRevivingOldReceipts(string kind)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seeds = await SeedAsync(fixture); var seed = await RegistrationSeedAsync(fixture, seeds, kind, false);
        var start = DateTimeOffset.UtcNow.AddDays(1); var end = start.AddDays(1);
        await InitializeRenewableScheduleAsync(fixture, seed, start, end);
        await StartScheduleEditorAsync(fixture);
        long oldExpiryId; string oldPayload;
        await using (var db = fixture.CreateContext())
        {
            await new AgileExpirationService(db).DiscoverDueAsync(DateTimeOffset.UtcNow);
            var expiry = await db.ExecutionQueueItems.SingleAsync(x => x.EntityType.StartsWith("AgileExpiration:"));
            oldExpiryId = expiry.Id; oldPayload = expiry.PayloadJson;
        }
        await ApplySchedulePatchAsync(fixture, seed, new() { ["status"] = "Inactivo" });
        var root = await ApplySchedulePatchAsync(fixture, seed, new() { ["status"] = "Activo" });
        await using var verify = fixture.CreateContext();
        var expirations = await verify.ExecutionQueueItems.Where(x => x.EntityType.StartsWith("AgileExpiration:")).OrderBy(x => x.Id).ToArrayAsync();
        Assert.Equal(2, expirations.Length); Assert.Equal(oldExpiryId, expirations[0].Id);
        Assert.Equal(ExecutionQueueStatuses.Cancelled, expirations[0].Status); Assert.Equal(oldPayload, expirations[0].PayloadJson);
        Assert.Equal(ExecutionQueueStatuses.Scheduled, expirations[1].Status);
        using var payload = JsonDocument.Parse(expirations[1].PayloadJson);
        Assert.Equal(root, payload.RootElement.GetProperty("authorizingTaskPublicId").GetGuid());
        Assert.Equal(0, payload.RootElement.GetProperty("requiredApprovalCount").GetInt32());
        Assert.Equal(2, await verify.ExecutionQueueItems.CountAsync(x => x.EntityType.StartsWith("AgileStartAuthorization:")));
        await new AgileExpirationService(verify).DiscoverDueAsync(DateTimeOffset.UtcNow);
        await new AgileExpirationService(verify).DiscoverDueAsync(DateTimeOffset.UtcNow);
        Assert.Equal(2, await verify.ExecutionQueueItems.CountAsync(x => x.EntityType.StartsWith("AgileExpiration:")));
    }

    private static async Task InitializeRenewableScheduleAsync(PartialUpdateSqlFixture fixture, Seed seed,
        DateTimeOffset start, DateTimeOffset end)
    {
        await using var db = fixture.CreateContext();
        var tribe = await db.AgileTribes.SingleAsync(); tribe.StartDate = null; tribe.EndDate = null;
        var squad = await db.AgileSquads.SingleAsync(); squad.StartDate = null; squad.EndDate = null;
        var role = await db.AgileRoles.SingleAsync(); role.ValidFrom = null; role.ValidTo = null;
        switch (seed.Kind)
        {
            case "Tribe": tribe.StartDate = start; tribe.EndDate = end; db.AgileSquads.Remove(squad); break;
            case "Squad": squad.StartDate = start; squad.EndDate = end; break;
            case "Role": role.ValidFrom = start; role.ValidTo = end; break;
            case "Configuration":
                var configuration = await db.AgileStructureRoleConfigurations.SingleAsync();
                configuration.ValidFrom = start; configuration.ValidTo = end; break;
        }
        await db.SaveChangesAsync();
    }

    private static async Task StartScheduleEditorAsync(PartialUpdateSqlFixture fixture)
    {
        await fixture.StartAsync(provider => new AgileEnterpriseController(Service(provider.GetRequiredService<SATAxis.Infrastructure.Data.SataxisDbContext>())));
        fixture.SetRole(SysRoleCodes.SuperAdministrator);
    }

    private async Task<Guid> ApplySchedulePatchAsync(PartialUpdateSqlFixture fixture, Seed seed, JsonObject changes)
    {
        string version;
        await using (var db = fixture.CreateContext())
            version = Convert.ToBase64String(await RegistrationVersionAsync(db, seed));
        var route = seed.Kind == "Configuration" ? $"/api/agile/structureroleconfigurations/{seed.PublicId}" : Route(seed);
        if (seed.Kind == "Role")
        {
            await using var requestDb = fixture.CreateContext();
            var role = await requestDb.AgileRoles.SingleAsync(x => x.Id == seed.Id);
            await Service(requestDb).SaveRoleModelAsync(seed.PublicId, new SaveAgileRoleModelRequest(role.Code, role.Name,
                role.Description, changes["status"]?.GetValue<string>() ?? role.Status,
                changes["validFrom"] is null ? role.ValidFrom : DateTimeOffset.Parse(changes["validFrom"]!.GetValue<string>(), System.Globalization.CultureInfo.InvariantCulture),
                role.ValidTo, "Programación Agile aprobada de prueba") { RowVersion = version });
        }
        else Assert.Equal(HttpStatusCode.OK, await fixture.SendAsync(HttpMethod.Patch, route,
            new JsonObject { ["rowVersion"] = version, ["operationReason"] = "Programación Agile aprobada de prueba",
                ["changes"] = changes.DeepClone() }.ToJsonString()));
        await using var applyDb = fixture.CreateContext();
        var queue = await applyDb.ExecutionQueueItems.Where(x => x.EntityType == RegistrationEntityType(seed.Kind) && x.EntityId == seed.Id)
            .OrderByDescending(x => x.Id).FirstAsync();
        Assert.Equal(UseCaseHttpStatus.Ok, (await new AccessChangeTaskApplicationService(applyDb, PartialUpdateSqlFixture.CurrentUser())
            .ApplyNowAsync(new([queue.PublicId]))).Status);
        var worker = "prueba-calendario-agile";
        var claimed = await new ExecutionQueueService(applyDb).ClaimNextAsync(worker, TimeSpan.FromMinutes(5));
        Assert.NotNull(claimed); Assert.Equal(queue.Id, claimed.Id);
        var after = (await applyDb.AccessChangeEntitySnapshots.SingleAsync(x => x.ExecutionQueueItemId == queue.Id)).AfterJson;
        var elapsed = System.Diagnostics.Stopwatch.StartNew();
        await SataxisEfTransaction.ExecuteAsync(applyDb, async ct =>
        {
            var service = new AccessImpactService(applyDb, PartialUpdateSqlFixture.Audit(applyDb), null!, null!);
            async Task Apply()
            {
                if (seed.Kind == "Configuration") await service.ApplyAgileStructureRoleConfigurationChangeByInternalIdAsync(seed.Id, after, queue.Id, ct);
                else await ApplyAsync(applyDb, seed, after, queue.Id);
            }
            await Apply(); await Apply();
            await using var progressDb = fixture.CreateContext(); progressDb.Database.SetCommandTimeout(5);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8));
            var progress = new ExecutionQueueService(progressDb);
            await progress.HeartbeatByInternalIdAsync(queue.Id, worker, TimeSpan.FromMinutes(5), timeout.Token);
            Assert.NotNull(await progress.UpdateOwnedProgressByInternalIdAsync(queue.Id, worker, TimeSpan.FromMinutes(5),
                new(43, 0, 1, "Programación aplicada todavía sin commit", "calendario"), timeout.Token));
            return true;
        }, isolationLevel: IsolationLevel.Serializable);
        _registrationOutput.WriteLine($"Calendario {seed.Kind}, con heartbeat/progreso antes del commit: {elapsed.ElapsedMilliseconds} ms.");
        await applyDb.Entry(queue).ReloadAsync(); Assert.Equal(43, queue.ProgressPercent);
        await new ExecutionQueueService(applyDb).CompleteOwnedByInternalIdAsync(queue.Id, worker, new(true));
        return queue.PublicId;
    }
}
