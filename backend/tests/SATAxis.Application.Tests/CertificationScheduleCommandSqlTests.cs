using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SATAxis.Api.Controllers;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Certification;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Application.Tests;

public sealed class CertificationScheduleCommandSqlTests
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task OneTimeHttpContractIsCompleteVersionedAtomicAndIdempotent()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var id = await Seed(fixture);
        await fixture.StartAsync(provider => new CertificationWorkbenchController(
            CertificationDraftTestData.Service(provider.GetRequiredService<SataxisDbContext>()), null!));
        var route = $"/api/certificationworkbench/campaigns/{id}/schedule";
        var draft = await Read(fixture, id);
        var initial = new { startAt = DateTimeOffset.UtcNow.AddDays(2), rowVersion = draft.RowVersion };
        Assert.Equal(HttpStatusCode.Unauthorized, await fixture.SendAsync(HttpMethod.Post, route, Serialize(initial)));
        fixture.SetRole("Auditor");
        Assert.Equal(HttpStatusCode.Forbidden, await fixture.SendAsync(HttpMethod.Post, route, Serialize(initial)));
        fixture.SetRole(SysRoleCodes.SuperAdministrator);
        var invalid = JsonSerializer.SerializeToNode(initial, Json)!.AsObject(); invalid["status"] = "Scheduled";
        Assert.Equal(HttpStatusCode.BadRequest, await fixture.SendAsync(HttpMethod.Post, route, invalid.ToJsonString()));
        invalid.Remove("status"); invalid["requestedProperties"] = new JsonArray("status");
        Assert.Equal(HttpStatusCode.BadRequest, await fixture.SendAsync(HttpMethod.Post, route, invalid.ToJsonString()));
        var accepted = await fixture.SendAsync(HttpMethod.Post, route, Serialize(initial));
        Assert.True(accepted == HttpStatusCode.Accepted, $"{accepted}: {fixture.LastResponseBody}");
        var repeated = await fixture.SendAsync(HttpMethod.Post, route, Serialize(initial));
        Assert.True(repeated == HttpStatusCode.Accepted, $"{repeated}: {fixture.LastResponseBody}");
        var before = await Read(fixture, id);
        var put = Schedule(before, before.StartDate!.Value.AddDays(1));
        var full = JsonSerializer.SerializeToNode(put, Json)!.AsObject();
        foreach (var key in full.Select(x => x.Key).Where(x => x is not "reason" and not "operationReason"))
        {
            var missing = (JsonObject)full.DeepClone(); missing.Remove(key);
            Assert.Equal(HttpStatusCode.BadRequest, await fixture.SendAsync(HttpMethod.Put, route, missing.ToJsonString()));
        }
        foreach (var field in new[] { "executionMode", "scheduleType", "scopeDefinition", "status", "recurrenceRevision", "evaluationVersion", "isDeleted", "requestedProperties" })
        {
            var extra = (JsonObject)full.DeepClone(); extra[field] = "Ajeno";
            Assert.Equal(HttpStatusCode.BadRequest, await fixture.SendAsync(HttpMethod.Put, route, extra.ToJsonString()));
        }
        foreach (var version in new string?[] { null, "", "inválida", "AQ==" })
        {
            var malformed = (JsonObject)full.DeepClone(); malformed["rowVersion"] = version;
            Assert.Equal(HttpStatusCode.BadRequest, await fixture.SendAsync(HttpMethod.Put, route, malformed.ToJsonString()));
        }
        Assert.Equal(HttpStatusCode.BadRequest, await fixture.SendAsync(HttpMethod.Put, route,
            full.ToJsonString().Replace("\"reason\":", "\"Reason\":\"Duplicado\",\"reason\":")));
        var optionalReason = JsonSerializer.SerializeToNode(Schedule(before, before.StartDate.Value), Json)!.AsObject();
        optionalReason.Remove("reason");
        Assert.Equal(HttpStatusCode.OK, await fixture.SendAsync(HttpMethod.Put, route, optionalReason.ToJsonString()));
        Assert.Equal(HttpStatusCode.OK, await fixture.SendAsync(HttpMethod.Put, route, Serialize(Schedule(before, before.StartDate.Value))));
        Assert.Equal(before.RowVersion, (await Read(fixture, id)).RowVersion);
        Assert.Equal(HttpStatusCode.OK, await fixture.SendAsync(HttpMethod.Put, route, full.ToJsonString()));
        var after = await Read(fixture, id);
        Assert.NotEqual(before.RowVersion, after.RowVersion); Assert.Equal(before.ScopeJson, after.ScopeJson);
        Assert.Equal(before.EvaluationVersion, after.EvaluationVersion);
        Assert.Equal(HttpStatusCode.Conflict, await fixture.SendAsync(HttpMethod.Put, route, full.ToJsonString()));
        await using (var db = fixture.CreateContext())
        {
            var queue = Assert.Single(await db.ExecutionQueueItems.ToListAsync());
            Assert.Equal(after.StartDate, queue.AvailableAt);
            Assert.Equal(2, await db.CertificationCampaignEvents.CountAsync());
            var audits = await db.AuditLogs.ToListAsync(); Assert.Equal(2, audits.Count);
            Assert.Equal(string.Empty, audits[0].Justification);
            Assert.Contains("Absent", audits[0].OperationReasonContextJson);
            Assert.Equal("Cambio de agenda", audits[1].Justification);
            Assert.Contains("changedProperties", Serialize(audits)); Assert.Contains("startAt", Serialize(audits));
        }
        await using (var evidence = fixture.CreateContext())
        {
            (await evidence.ExecutionQueueItems.SingleAsync()).ResultJson = "{\"evidence\":\"Evidencia previa de agenda\"}";
            await evidence.SaveChangesAsync();
        }
        var cancelRoute = $"/api/certificationworkbench/campaigns/{id}/cancel";
        Assert.Equal(HttpStatusCode.Conflict, await fixture.SendAsync(HttpMethod.Post, cancelRoute, Control(before)));
        Assert.Equal(HttpStatusCode.OK, await fixture.SendAsync(HttpMethod.Post, cancelRoute, Control(after)));
        await using var verify = fixture.CreateContext();
        Assert.Equal(CertificationCampaignStatuses.Cancelled, (await verify.CertificationCampaigns.SingleAsync()).Status);
        Assert.Equal(ExecutionQueueStatuses.Cancelled, (await verify.ExecutionQueueItems.SingleAsync()).Status);
        Assert.Equal(3, await verify.AuditLogs.CountAsync());
        using var result = JsonDocument.Parse((await verify.ExecutionQueueItems.SingleAsync()).ResultJson!);
        Assert.Equal("Evidencia previa de agenda", result.RootElement.GetProperty("evidence").GetString());
        await AssertCampaignNoticesAsync(verify, id, 3);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task RecurrenceNoOpPreservesRevisionJobsAndHistoryAndCommandsRejectStaleVersions()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync(); var id = await Seed(fixture);
        await fixture.StartAsync(provider => new CertificationWorkbenchController(
            CertificationDraftTestData.Service(provider.GetRequiredService<SataxisDbContext>()), null!));
        fixture.SetRole(SysRoleCodes.SuperAdministrator);
        await Activate(fixture, id, recurring: true);
        var before = await Read(fixture, id);
        await using (var db = fixture.CreateContext())
        {
            db.Add(new CertificationCampaignRun { CertificationCampaignId = before.Id, RunNumber = "HISTORIA",
                Status = CertificationCampaignRunStatuses.Verified, RecurrenceRevision = before.RecurrenceRevision,
                ScopeSnapshotJson = "{\"historia\":true}", EvaluationVersion = before.EvaluationVersion });
            db.Add(new ExecutionQueueItem { EntityType = nameof(CertificationCampaign), EntityId = before.Id,
                JobType = CertificationCampaignQueueJobTypes.Execute, Status = ExecutionQueueStatuses.Scheduled,
                PayloadJson = Serialize(new { scheduledOccurrenceAt = before.NextOccurrenceAt }),
                AvailableAt = before.NextOccurrenceAt!.Value });
            db.Add(new ExecutionQueueItem { EntityType = nameof(Person), EntityId = before.OwnerPersonId,
                JobType = CertificationCampaignQueueJobTypes.Execute, Status = ExecutionQueueStatuses.Scheduled,
                PayloadJson = Serialize(new { scheduledOccurrenceAt = before.NextOccurrenceAt }), AvailableAt = before.NextOccurrenceAt.Value });
            await db.SaveChangesAsync();
        }
        var original = await Snapshot(fixture);
        await using (var db = fixture.CreateContext())
        {
            var service = CertificationDraftTestData.Service(db);
            Assert.Equal(UseCaseHttpStatus.Ok, (await service.ReprogramScheduledAsync(id, Element(Schedule(before)), default)).Status);
            Assert.Equal(UseCaseHttpStatus.Conflict, (await service.ReprogramScheduledAsync(id, Element(Schedule(before, DateTimeOffset.UtcNow.AddDays(3))), default)).Status);
        }
        Assert.Equal(original, await Snapshot(fixture));
        foreach (var command in new[] { "reprogram", "pause", "resume", "cancel" })
        {
            var current = await Read(fixture, id);
            var route = $"/api/certificationworkbench/campaigns/{id}/" + (command == "reprogram" ? "schedule" : $"recurrence/{command}");
            var method = command == "reprogram" ? HttpMethod.Put : HttpMethod.Post;
            var body = command == "reprogram" ? Serialize(Schedule(current, recurringDays: 4)) : Control(current);
            foreach (var field in new[] { "scopeDefinition", "status", "recurrenceRevision", "isDeleted" })
            {
                var extra = JsonNode.Parse(body)!.AsObject(); extra[field] = "Ajeno";
                Assert.Equal(HttpStatusCode.BadRequest, await fixture.SendAsync(method, route, extra.ToJsonString()));
            }
            Assert.Equal(HttpStatusCode.OK, await fixture.SendAsync(method, route, body));
            Assert.Equal(HttpStatusCode.Conflict, await fixture.SendAsync(method, route, body));
        }
        await using var verify = fixture.CreateContext();
        var run = await verify.CertificationCampaignRuns.SingleAsync();
        Assert.Equal("{\"historia\":true}", run.ScopeSnapshotJson); Assert.Equal(before.RecurrenceRevision, run.RecurrenceRevision);
        Assert.Equal(before.EvaluationVersion, run.EvaluationVersion);
        Assert.Equal(ExecutionQueueStatuses.Cancelled, (await verify.ExecutionQueueItems.SingleAsync(x => x.EntityType == nameof(CertificationCampaign))).Status);
        Assert.Equal(ExecutionQueueStatuses.Scheduled, (await verify.ExecutionQueueItems.SingleAsync(x => x.EntityType == nameof(Person))).Status);
        Assert.Equal(5, await verify.AuditLogs.CountAsync());
        await AssertCampaignNoticesAsync(verify, id, 5);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task EveryAgendaCommandRollsBackCampaignQueueEventAndVersionWhenAuditFails()
    {
        foreach (var command in new[] { "activateOnce", "activateRecurring", "reprogramOnce", "reprogramRecurring", "cancelOnce", "pause", "resume", "cancel" })
        {
            await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync(); var id = await Seed(fixture);
            var recurring = !command.EndsWith("Once", StringComparison.Ordinal);
            if (!command.StartsWith("activate", StringComparison.Ordinal)) await Activate(fixture, id, recurring);
            if (command is "reprogramRecurring" or "pause" or "cancel")
            {
                var campaign = await Read(fixture, id); await using var queueSetup = fixture.CreateContext();
                queueSetup.Add(new ExecutionQueueItem { EntityType = nameof(CertificationCampaign), EntityId = campaign.Id,
                    JobType = CertificationCampaignQueueJobTypes.Execute, Status = ExecutionQueueStatuses.Scheduled,
                    PayloadJson = Serialize(new { scheduledOccurrenceAt = campaign.NextOccurrenceAt }), AvailableAt = campaign.NextOccurrenceAt!.Value });
                await queueSetup.SaveChangesAsync();
            }
            if (command == "resume")
            {
                var active = await Read(fixture, id); await using var setup = fixture.CreateContext();
                Assert.Equal(UseCaseHttpStatus.Ok, (await CertificationDraftTestData.Service(setup)
                    .PauseRecurrenceAsync(id, Element(new { reason = "Preparar pausa", rowVersion = active.RowVersion }), default)).Status);
            }
            var current = await Read(fixture, id); var before = await Snapshot(fixture);
            await using (var db = fixture.CreateContext())
            {
                var service = CertificationDraftTestData.Service(db, new FailingAudit());
                await Assert.ThrowsAsync<InvalidOperationException>(() => command switch
                {
                    "activateOnce" or "activateRecurring" => service.ScheduleDraftAsync(id, Initial(current, recurring), default),
                    "reprogramOnce" => service.ReprogramScheduledAsync(id, Element(Schedule(current, current.StartDate!.Value.AddDays(1))), default),
                    "reprogramRecurring" => service.ReprogramScheduledAsync(id, Element(Schedule(current, recurringDays: 4)), default),
                    "cancelOnce" => service.CancelScheduledAsync(id, Element(new { reason = "Prueba", rowVersion = current.RowVersion }), default),
                    _ => ControlCommand(service, id, command, Element(new { reason = "Prueba", rowVersion = current.RowVersion }))
                });
            }
            Assert.Equal(before, await Snapshot(fixture));
        }
    }

    private static Task<UseCaseResponse> ControlCommand(CertificationWorkbenchApplicationService service, Guid id, string command, JsonElement body)
        => command switch { "pause" => service.PauseRecurrenceAsync(id, body, default), "resume" => service.ResumeRecurrenceAsync(id, body, default),
            _ => service.CancelRecurrenceAsync(id, body, default) };

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task UnchangedPastAgendaRemainsNoOpButNewPastStartIsRejected()
    {
        foreach (var recurring in new[] { false, true })
        {
            await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync(); var id = await Seed(fixture);
            await Activate(fixture, id, recurring);
            await using (var setup = fixture.CreateContext())
            {
                var campaign = await setup.CertificationCampaigns.SingleAsync();
                if (recurring) campaign.RecurrenceStartLocal = DateTime.UtcNow.Date.AddDays(-2).AddHours(12);
                else
                {
                    campaign.StartDate = DateTimeOffset.UtcNow.AddHours(-1);
                    (await setup.ExecutionQueueItems.SingleAsync()).AvailableAt = campaign.StartDate.Value;
                }
                await setup.SaveChangesAsync();
            }
            var current = await Read(fixture, id); var before = await Snapshot(fixture);
            await using var db = fixture.CreateContext(); var service = CertificationDraftTestData.Service(db);
            var unchanged = Schedule(current, recurring ? null : current.StartDate);
            Assert.Equal(UseCaseHttpStatus.Ok, (await service.ReprogramScheduledAsync(id, Element(unchanged), default)).Status);
            var invalid = recurring ? Schedule(current, recurringDays: -3) : Schedule(current, current.StartDate!.Value.AddHours(-1));
            Assert.Equal(UseCaseHttpStatus.BadRequest, (await service.ReprogramScheduledAsync(id, Element(invalid), default)).Status);
            Assert.Equal(before, await Snapshot(fixture));
        }
    }

    private static PutCertificationCampaignScheduleRequest Schedule(CertificationCampaign campaign, DateTimeOffset? once = null, int? recurringDays = null)
        => new() { RowVersion = campaign.RowVersion, Reason = "Cambio de agenda", StartAt = once?.ToString("O"),
            RecurrenceFrequency = once.HasValue ? null : campaign.RecurrenceFrequency,
            RecurrenceWeekDay = once.HasValue ? null : NullIfEmpty(campaign.RecurrenceWeekDay),
            RecurrenceDayMode = once.HasValue ? null : NullIfEmpty(campaign.RecurrenceDayMode),
            RecurrenceDayOfMonth = once.HasValue ? null : campaign.RecurrenceDayOfMonth,
            RecurrenceWeekOrdinal = once.HasValue ? null : NullIfEmpty(campaign.RecurrenceWeekOrdinal),
            RecurrenceMonthInterval = once.HasValue ? null : campaign.RecurrenceMonthInterval,
            RecurrenceMonth = once.HasValue ? null : campaign.RecurrenceMonth,
            RecurrenceStartLocal = once.HasValue ? null : (recurringDays.HasValue ? LocalStart(recurringDays.Value) : campaign.RecurrenceStartLocal?.ToString("yyyy-MM-ddTHH:mm:ss")),
            RecurrenceEndLocalDate = once.HasValue ? null : campaign.RecurrenceEndLocalDate?.ToString("yyyy-MM-dd"),
            RecurrenceMaxOccurrences = once.HasValue ? null : campaign.RecurrenceMaxOccurrences };
    private static string? NullIfEmpty(string? value) => string.IsNullOrWhiteSpace(value) ? null : value;
    private static string LocalStart(int days) => DateTime.UtcNow.Date.AddDays(days).AddHours(12).ToString("yyyy-MM-ddTHH:mm:ss");
    private static JsonElement Initial(CertificationCampaign campaign, bool recurring) => recurring
        ? Element(new { rowVersion = campaign.RowVersion, recurrenceFrequency = "Daily", recurrenceStartLocal = LocalStart(2), recurrenceMaxOccurrences = 10 })
        : Element(new { rowVersion = campaign.RowVersion, startAt = DateTimeOffset.UtcNow.AddDays(2) });
    private static async Task Activate(PartialUpdateSqlFixture fixture, Guid id, bool recurring)
    {
        var campaign = await Read(fixture, id); await using var db = fixture.CreateContext();
        Assert.Equal(UseCaseHttpStatus.Accepted, (await CertificationDraftTestData.Service(db).ScheduleDraftAsync(id, Initial(campaign, recurring), default)).Status);
    }
    private static string Serialize(object value) => JsonSerializer.Serialize(value, Json);
    private static JsonElement Element(object value) => JsonSerializer.SerializeToElement(value, Json);
    private static string Control(CertificationCampaign campaign) => Serialize(new { reason = "Cancelar", rowVersion = campaign.RowVersion });
    private static async Task<CertificationCampaign> Read(PartialUpdateSqlFixture fixture, Guid id)
    { await using var db = fixture.CreateContext(); return await db.CertificationCampaigns.AsNoTracking().SingleAsync(x => x.PublicId == id); }
    private static async Task<string> Snapshot(PartialUpdateSqlFixture fixture)
    {
        await using var db = fixture.CreateContext();
        return Serialize(new { campaigns = await db.CertificationCampaigns.AsNoTracking().ToListAsync(),
            jobs = await db.ExecutionQueueItems.AsNoTracking().ToListAsync(), events = await db.CertificationCampaignEvents.AsNoTracking().ToListAsync(),
            audits = await db.AuditLogs.AsNoTracking().ToListAsync(), runs = await db.CertificationCampaignRuns.AsNoTracking().ToListAsync(),
            notices = await db.NotificationOccurrences.AsNoTracking().OrderBy(x => x.Id).ToListAsync(),
            receipts = await db.UserNotifications.AsNoTracking().OrderBy(x => x.Id).ToListAsync() });
    }
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task PendingOccurrenceCancelledFromWorkerKeepsItsOwnFinalNotice()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync(); var id = await Seed(fixture);
        await using (var db = fixture.CreateContext())
        {
            var draft = await db.CertificationCampaigns.SingleAsync();
            Assert.Equal(UseCaseHttpStatus.Accepted, (await CertificationDraftTestData.Service(db)
                .ScheduleDraftAsync(id, Initial(draft, false), default)).Status);
            var job = await db.ExecutionQueueItems.SingleAsync();
            await new SATAxis.Infrastructure.Services.ExecutionQueueService(db, PartialUpdateSqlFixture.CurrentUser())
                .CancelByInternalIdAsync(job.Id, "Cancelación individual desde el Worker");
        }
        await using var verify = fixture.CreateContext();
        var cancelled = await verify.ExecutionQueueItems.SingleAsync();
        await IndependentProcessNotice.QueueAsync(verify, cancelled, default); await verify.SaveChangesAsync();
        var facts = await verify.NotificationOccurrences.ToArrayAsync();
        Assert.Equal(2, facts.Length);
        Assert.Single(facts, x => x.SourceType == "Catalog" && x.ResourceId == id);
        var result = Assert.Single(facts, x => x.EventKey.StartsWith(IndependentProcessNotice.Prefix));
        Assert.Equal("ProcessResult", result.Kind); Assert.Contains("cancelada", result.Title);
        Assert.Equal(cancelled.PublicId, result.ExecutionId);
        Assert.DoesNotContain(facts, x => x.Kind == "ProcessStarted");
        Assert.Equal(2, await verify.UserNotifications.CountAsync());
    }

    [Theory, InlineData(true, 0), InlineData(false, 1)]
    public void AgendaCleanupKeepsTheResultOfAnEvaluationThatAlreadyStarted(bool hasStartDate, int attempts)
    {
        const string evidence = "{\"evidence\":\"Resultado del intento anterior\"}";
        var job = new ExecutionQueueItem { EntityType = nameof(CertificationCampaign), JobType = CertificationCampaignQueueJobTypes.Execute,
            Status = ExecutionQueueStatuses.Cancelled, StartedAt = hasStartDate ? DateTimeOffset.UtcNow : null,
            Attempts = attempts, ResultJson = evidence };
        CertificationWorkbenchCampaignQueueService.RecordAgendaCancellation(job);
        Assert.Equal(evidence, job.ResultJson);
        Assert.False(CertificationWorkbenchCampaignQueueService.IsUnstartedAgendaCancellation(job));
    }

    private static async Task AssertCampaignNoticesAsync(SataxisDbContext db, Guid campaignId, int expectedCount)
    {
        foreach (var job in await db.ExecutionQueueItems.Where(x => x.Status == ExecutionQueueStatuses.Cancelled).ToArrayAsync())
            await IndependentProcessNotice.QueueAsync(db, job, default);
        await db.SaveChangesAsync();
        var facts = await db.NotificationOccurrences.AsNoTracking()
            .Where(x => x.SourceType == "Catalog" && x.ResourceType == nameof(CertificationCampaign) && x.ResourceId == campaignId)
            .ToArrayAsync();
        Assert.Equal(expectedCount, facts.Length);
        Assert.All(facts, fact =>
        {
            Assert.Equal("ProcessResult", fact.Kind);
            Assert.NotNull(fact.ContextJson);
        });
        Assert.Equal(expectedCount, await db.NotificationOccurrences.CountAsync());
        var factIds = facts.Select(x => x.Id).ToArray();
        var ownerUserId = await db.SysUsers.Select(x => x.Id).SingleAsync();
        var receipts = await db.UserNotifications.AsNoTracking()
            .Where(x => factIds.Contains(x.NotificationOccurrenceId)).ToArrayAsync();
        Assert.Equal(expectedCount, receipts.Length);
        Assert.All(receipts, receipt => Assert.Equal(ownerUserId, receipt.RecipientSysUserId));
    }
    private static async Task<Guid> Seed(PartialUpdateSqlFixture fixture)
    {
        await using var db = fixture.CreateContext();
        var company = new Company { Code = "AGENDA", Name = "Empresa" };
        foreach (var operation in new[] { ExecutionOperationTypes.Create, ExecutionOperationTypes.UpdateAttributes,
            ExecutionOperationTypes.Schedule, ExecutionOperationTypes.RunManually, ExecutionOperationTypes.PauseSchedule,
            ExecutionOperationTypes.ResumeSchedule, ExecutionOperationTypes.CancelSchedule })
            db.Add(new ActionGovernancePolicy { Code = "TEST-" + operation, Name = "Agenda inmediata de prueba", EntityType = nameof(CertificationCampaign),
                OperationType = operation, ExecutionMode = ActionExecutionModes.Immediate, Status = GovernancePolicyStatuses.Active });

        db.AddRange(company, new SystemParameter { Key = "SystemTimeZoneId", Value = "UTC" }); await db.SaveChangesAsync();
        var person = new Person { EmployeeNumber = "AGENDA", FirstName = "Persona", LastName = "Responsable", CompanyId = company.Id, Email = "agenda@example.test" };
        db.Add(person); await db.SaveChangesAsync(); await CertificationDraftTestData.AddPermissionAsync(db);
        db.Add(new SysUser { Username = "agenda", DisplayName = "Agenda", Email = person.Email, PersonId = person.Id, IsActive = true });
        db.Add(new Account { PersonId = person.Id, TechnicalPlatformId = await db.TechnicalPlatforms.Select(x => x.Id).SingleAsync(),
            Username = "agenda", NormalizedUsername = "AGENDA", Status = "Active" });
        var campaign = new CertificationCampaign { Code = "AGENDA", Name = "Campaña", CompanyId = company.Id,
            OwnerPersonId = person.Id, Status = CertificationCampaignStatuses.Draft, Schedule = "Draft", EvaluationVersion = CertificationEvaluationVersions.Current,
            ScopeJson = Serialize(new { scopeDefinition = CertificationDraftTestData.Scope(), executionMode = "RunNow" }) };
        db.Add(campaign); await db.SaveChangesAsync(); return campaign.PublicId;
    }
    private sealed class FailingAudit : IAuditWriter
    {
        public Task WriteAsync(string action, string targetEntityType, Guid? targetEntityPublicId, object? oldValues = null, object? newValues = null,
            string result = "Success", string justification = "", CancellationToken cancellationToken = default, string? module = null, string? category = null,
            string? severity = null, string? eventType = null, string? message = null, string? errorCode = null, string? source = null,
            Guid? sysUserPublicIdOverride = null, string? usernameOverride = null) => throw new InvalidOperationException("Fallo de auditoría simulado.");
    }
}
