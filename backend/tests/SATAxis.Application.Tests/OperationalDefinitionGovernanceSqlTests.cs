using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class OperationalDefinitionGovernanceSqlTests
{
    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData("code"), InlineData("name"), InlineData("description"), InlineData("category")]
    [InlineData("defaultFormat"), InlineData("queryType"), InlineData("isActive")]
    public async Task EveryReportBusinessFieldWaitsForItsPolicy(string field)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var seed = await SeedAsync(db);
        var request = Changed(PutReportDefinitionRequest.From(seed.Report), field, field == "isActive" ? false : "Nuevo");
        if (field == "defaultFormat") request = Changed(request, field, "PDF");
        var service = Reports(db, seed);
        Assert.NotNull(Assert.IsType<ReportDefinitionResponse>((await service.SaveDefinitionAsync(seed.Report.PublicId, request)).Value).GovernedTask);
        var task = await db.ExecutionQueueItems.SingleAsync(); await RunningAsync(db, task);
        Assert.Equal("Cambio de reporte solicitado", OperationReasonContinuation.FromPayload(task.PayloadJson, task.PublicId)?.Reason);
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.ApplyDefinitionByInternalTaskIdAsync(task.Id));
        Assert.Equal(seed.Report.RowVersion, (await db.ReportDefinitions.AsNoTracking().SingleAsync()).RowVersion);
        await ApproveAsync(db, seed, task); await service.ApplyDefinitionByInternalTaskIdAsync(task.Id);
        var applied = await db.ReportDefinitions.AsNoTracking().SingleAsync();
        Assert.Equal(JsonSerializer.Serialize(request.ToEntity().GetType().GetProperty(char.ToUpperInvariant(field[0]) + field[1..])!.GetValue(request.ToEntity())),
            JsonSerializer.Serialize(applied.GetType().GetProperty(char.ToUpperInvariant(field[0]) + field[1..])!.GetValue(applied)));
        var applyAudit = await db.AuditLogs.SingleAsync(x => x.Action == "ApplyReportDefinitionChange" && x.TargetEntityPublicId == seed.Report.PublicId);
        Assert.Equal("Cambio de reporte solicitado", applyAudit.Justification);
        using (var context = JsonDocument.Parse(applyAudit.OperationReasonContextJson))
            Assert.Equal(task.PublicId, context.RootElement.GetProperty("originTaskId").GetGuid());
        var modelAudit = await db.AuditLogs.SingleAsync(x => x.Action == "Update" && x.TargetEntityType == nameof(ReportDefinition));
        Assert.Equal(applyAudit.Justification, modelAudit.Justification);
        using (var context = JsonDocument.Parse(modelAudit.OperationReasonContextJson))
            Assert.Equal(task.PublicId, context.RootElement.GetProperty("originTaskId").GetGuid());
        var version = applied.RowVersion.ToArray(); await service.ApplyDefinitionByInternalTaskIdAsync(task.Id);
        Assert.Equal(version, (await db.ReportDefinitions.AsNoTracking().SingleAsync()).RowVersion);
    }

    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData("code"), InlineData("name"), InlineData("scheduleType"), InlineData("parametersJson")]
    [InlineData("notificationRecipientUserIds"), InlineData("isEnabled"), InlineData("jobType"), InlineData("cronExpression")]
    public async Task EveryJobBusinessFieldWaitsForItsPolicy(string field)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var seed = await SeedAsync(db); var service = Jobs(db, seed);
        var request = field switch
        {
            "isEnabled" => Changed(PutScheduledJobRequest.From(seed.Job), field, false),
            "notificationRecipientUserIds" => Changed(PutScheduledJobRequest.From(seed.Job), field, new[] { seed.Approver.PublicId }),
            "parametersJson" => Changed(PutScheduledJobRequest.From(seed.Job), field, "{\"filtro\":\"otro\"}"),
            "jobType" => Changed(Changed(PutScheduledJobRequest.From(seed.Job), field, "ConnectorRead"), "parametersJson", JsonSerializer.Serialize(new { connectorId = seed.Connector.PublicId })),
            "scheduleType" => Changed(PutScheduledJobRequest.From(seed.Job), field, "Hourly"),
            "cronExpression" => Changed(PutScheduledJobRequest.From(seed.Job), field, "0 10 * * *"),
            _ => Changed(PutScheduledJobRequest.From(seed.Job), field, "Nuevo")
        };
        if (field == "scheduleType") request = Changed(request, "parametersJson", "{\"startDate\":\"2030-01-01\",\"startTime\":\"10:00\"}");
        var result = await service.UpdateConfigurationAsync(seed.Job.PublicId, request);
        Assert.NotNull(Assert.IsType<ScheduledJobResponse>(result.Value).GovernedTask);
        var task = await db.ExecutionQueueItems.SingleAsync(); await RunningAsync(db, task);
        Assert.Contains("Cambio de proceso solicitado", task.PayloadJson);
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.ApplyConfigurationByInternalTaskIdAsync(task.Id));
        await ApproveAsync(db, seed, task); await service.ApplyConfigurationByInternalTaskIdAsync(task.Id);
        var saved = await db.ScheduledJobs.AsNoTracking().SingleAsync();
        var expected = request.ToEntity();
        Assert.Equal(expected.Code, saved.Code); Assert.Equal(expected.Name, saved.Name); Assert.Equal(expected.JobType, saved.JobType);
        Assert.Equal(expected.ScheduleType, saved.ScheduleType); Assert.Equal(expected.ParametersJson, saved.ParametersJson);
        Assert.Equal(expected.IsEnabled, saved.IsEnabled); Assert.Equal(expected.NotificationRecipientUserIds, saved.NotificationRecipientUserIds);
        Assert.Equal("Resultado previo", saved.LastResultMessage);
        var applyAudit = await db.AuditLogs.SingleAsync(x => x.Action == "ApplyScheduledJobConfiguration" && x.TargetEntityPublicId == seed.Job.PublicId);
        Assert.Equal("Cambio de proceso solicitado", applyAudit.Justification);
        using (var context = JsonDocument.Parse(applyAudit.OperationReasonContextJson))
            Assert.Equal(task.PublicId, context.RootElement.GetProperty("originTaskId").GetGuid());
        var modelAudit = await db.AuditLogs.SingleAsync(x => x.Action == "Update" && x.TargetEntityType == nameof(ScheduledJob));
        Assert.Equal(applyAudit.Justification, modelAudit.Justification);
        using (var context = JsonDocument.Parse(modelAudit.OperationReasonContextJson))
            Assert.Equal(task.PublicId, context.RootElement.GetProperty("originTaskId").GetGuid());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task GovernedJobRenameKeepsScheduleAndRecipientsWhenPermuted()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var seed = await SeedAsync(db);
        var job = seed.Job;
        job.ScheduleType = "Weekly";
        job.CronExpression = "0 8 * * MON,WED";
        job.ParametersJson = """{"startDate":"2030-01-01","startTime":"08:00","daysOfWeek":["MON","WED"]}""";
        job.NotificationRecipientUserIds = new[] { seed.Approver.PublicId, seed.Requester.PublicId }.Order().ToList();
        job.NextRunAt = DateTimeOffset.Parse("2030-01-14T08:00:00Z");
        await db.SaveChangesAsync();
        var original = PutScheduledJobRequest.From(job);
        var permuted = Changed(Changed(Changed(original, "cronExpression", "0 8 * * WED,MON"), "parametersJson",
            """{"daysOfWeek":["WED","MON"],"startTime":"08:00","startDate":"2030-01-01"}"""),
            "notificationRecipientUserIds", original.NotificationRecipientUserIds.AsEnumerable().Reverse().ToArray());
        var service = Jobs(db, seed);
        Assert.Null(Assert.IsType<ScheduledJobResponse>((await service.UpdateConfigurationAsync(job.PublicId, permuted)).Value).GovernedTask);
        Assert.Empty(await db.ExecutionQueueItems.ToListAsync());
        var result = await service.UpdateConfigurationAsync(job.PublicId, Changed(permuted, "name", "Nombre nuevo"));
        Assert.NotNull(Assert.IsType<ScheduledJobResponse>(result.Value).GovernedTask);
        var task = await db.ExecutionQueueItems.SingleAsync();
        await ApproveAsync(db, seed, task);
        await service.ApplyConfigurationByInternalTaskIdAsync(task.Id);
        var saved = await db.ScheduledJobs.AsNoTracking().SingleAsync();
        Assert.Equal("Nombre nuevo", saved.Name);
        Assert.Equal(original.CronExpression, saved.CronExpression);
        Assert.Equal(original.ParametersJson, saved.ParametersJson);
        Assert.Equal(original.NotificationRecipientUserIds, saved.NotificationRecipientUserIds);
        Assert.Equal(DateTimeOffset.Parse("2030-01-14T08:00:00Z"), saved.NextRunAt);
    }

    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData(true), InlineData(false)]
    public async Task MixedSaveKeepsIndependentApprovalsAndAppliesOnlyAfterBoth(bool job)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var seed = await SeedAsync(db);
        if (job) await Jobs(db, seed).UpdateConfigurationAsync(seed.Job.PublicId,
            Changed(Changed(PutScheduledJobRequest.From(seed.Job), "name", "Nuevo"), "isEnabled", false));
        else await Reports(db, seed).SaveDefinitionAsync(seed.Report.PublicId,
            Changed(Changed(PutReportDefinitionRequest.From(seed.Report), "name", "Nuevo"), "isActive", false));
        var task = await db.ExecutionQueueItems.SingleAsync(); var flows = await db.ApprovalWorkflows.OrderBy(x => x.Id).ToArrayAsync(); Assert.Equal(2, flows.Length);
        await new AccessChangeTaskApplicationService(db, new Actor(seed.Approver)).ApproveAsync(task.PublicId, new("Primera", flows[0].PublicId));
        await RunningAsync(db, task);
        await Assert.ThrowsAsync<InvalidOperationException>(() => ApplyAsync(db, seed, task, job));
        Assert.Equal("Original", job ? (await db.ScheduledJobs.AsNoTracking().SingleAsync()).Name : (await db.ReportDefinitions.AsNoTracking().SingleAsync()).Name);
        await ApproveAsync(db, seed, task); await ApplyAsync(db, seed, task, job);
        Assert.Equal("Nuevo", job ? (await db.ScheduledJobs.AsNoTracking().SingleAsync()).Name : (await db.ReportDefinitions.AsNoTracking().SingleAsync()).Name);
        Assert.Equal(2, await db.ApprovalWorkflowDecisions.CountAsync());
    }

    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData(true), InlineData(false)]
    public async Task CreationIsInertUntilApprovedAndCannotExecute(bool job)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var seed = await SeedAsync(db);
        Guid id;
        if (job)
        {
            var result = await Jobs(db, seed).CreateConfigurationAsync(new() { Code = "ALTA", Name = "Alta", JobType = "Report", ScheduleType = "Manual", IsEnabled = true },
                operationReason: "Alta de proceso aprobable");
            id = Assert.IsType<ScheduledJobResponse>(result.Value).Id;
            Assert.True((await db.ScheduledJobs.SingleAsync(x => x.PublicId == id)).CreationPending);
            Assert.False((await db.ScheduledJobs.SingleAsync(x => x.PublicId == id)).IsEnabled);
            await Assert.ThrowsAsync<InvalidOperationException>(() => Jobs(db, seed).RunNowAsync(id));
        }
        else
        {
            var result = await Reports(db, seed).CreateDefinitionAsync(new() {
                Code = "ALTA", Name = "Alta", IsActive = true, OperationReason = "Alta de reporte aprobable" });
            id = Assert.IsType<ReportDefinitionResponse>(result.Value).Id;
            Assert.True((await db.ReportDefinitions.SingleAsync(x => x.PublicId == id)).CreationPending);
            Assert.False((await db.ReportDefinitions.SingleAsync(x => x.PublicId == id)).IsActive);
        }
        var task = await db.ExecutionQueueItems.SingleAsync(); await ApproveAsync(db, seed, task); await ApplyAsync(db, seed, task, job);
        if (job) { var saved = await db.ScheduledJobs.SingleAsync(x => x.PublicId == id); Assert.False(saved.CreationPending); Assert.True(saved.IsEnabled); }
        else { var saved = await db.ReportDefinitions.SingleAsync(x => x.PublicId == id); Assert.False(saved.CreationPending); Assert.True(saved.IsActive); }
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task JobRuntimeProgressWhileWaitingDoesNotInvalidateOrOverwriteConfiguration()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var seed = await SeedAsync(db); var service = Jobs(db, seed);
        await service.UpdateConfigurationAsync(seed.Job.PublicId, Changed(PutScheduledJobRequest.From(seed.Job), "name", "Nuevo"));
        await using (var runtime = fixture.CreateContext())
        {
            var job = await runtime.ScheduledJobs.SingleAsync(); job.Status = "Completed"; job.LastResultMessage = "Resultado nuevo";
            job.LastRunAt = DateTimeOffset.Parse("2026-10-20T15:00:00Z"); job.NextRunAt = DateTimeOffset.Parse("2030-01-01T10:00:00Z");
            await runtime.SaveChangesAsync();
        }
        var task = await db.ExecutionQueueItems.SingleAsync(); await ApproveAsync(db, seed, task); await service.ApplyConfigurationByInternalTaskIdAsync(task.Id);
        var saved = await db.ScheduledJobs.AsNoTracking().SingleAsync(); Assert.Equal("Nuevo", saved.Name); Assert.Equal("Resultado nuevo", saved.LastResultMessage);
        Assert.Equal(DateTimeOffset.Parse("2030-01-01T10:00:00Z"), saved.NextRunAt);
    }

    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData(true), InlineData(false)]
    public async Task DeletionRequiresRunningApprovedOriginalCommandAndIsIdempotent(bool job)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var seed = await SeedAsync(db);
        if (job) await Jobs(db, seed).DeleteAsync(seed.Job.PublicId, operationReason: "Retiro de proceso solicitado");
        else await Reports(db, seed).DeleteDefinitionAsync(seed.Report.PublicId,
            operationReason: "Retiro de definición solicitado");
        var task = await db.ExecutionQueueItems.SingleAsync(); await RunningAsync(db, task);
        Task<UseCaseResponse> Delete() => job ? Jobs(db, seed).ApplyDeleteByInternalIdAsync(seed.Job.Id, task.Id) : Reports(db, seed).ApplyDeleteDefinitionByInternalIdAsync(seed.Report.Id, task.Id);
        await Assert.ThrowsAsync<InvalidOperationException>(Delete); await ApproveAsync(db, seed, task);
        Assert.Equal(UseCaseHttpStatus.Ok, (await Delete()).Status); Assert.Equal(UseCaseHttpStatus.Ok, (await Delete()).Status);
        Assert.True(job ? (await db.ScheduledJobs.IgnoreQueryFilters().SingleAsync()).IsDeleted : (await db.ReportDefinitions.IgnoreQueryFilters().SingleAsync()).IsDeleted);
        if (job)
        {
            var audit = await db.AuditLogs.SingleAsync(x => x.Action == "Delete" && x.TargetEntityPublicId == seed.Job.PublicId);
            Assert.Equal("Retiro de proceso solicitado", audit.Justification);
            using var context = JsonDocument.Parse(audit.OperationReasonContextJson);
            Assert.Equal(task.PublicId, context.RootElement.GetProperty("originTaskId").GetGuid());
        }
    }

    private static T Changed<T>(T request, string property, object value)
    {
        var node = JsonSerializer.SerializeToNode(request, Json)!; node[property] = JsonSerializer.SerializeToNode(value, Json);
        if (request is PutReportDefinitionRequest) node["operationReason"] = "Cambio de reporte solicitado";
        if (request is PutScheduledJobRequest) node["operationReason"] = "Cambio de proceso solicitado";
        return node.Deserialize<T>(Json)!;
    }
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static ScheduledJobService Jobs(SataxisDbContext db, Seed seed) => new(db, new ExecutionQueueService(db), new AccessChangeTaskApplicationService(db, new Actor(seed.Requester)), PartialUpdateSqlFixture.Audit(db));
    private static ReportService Reports(SataxisDbContext db, Seed seed) => new(db, tasks: new AccessChangeTaskApplicationService(db, new Actor(seed.Requester)), audit: PartialUpdateSqlFixture.Audit(db));
    private static Task ApplyAsync(SataxisDbContext db, Seed seed, ExecutionQueueItem task, bool job) => job
        ? Jobs(db, seed).ApplyConfigurationByInternalTaskIdAsync(task.Id) : Reports(db, seed).ApplyDefinitionByInternalTaskIdAsync(task.Id);
    private static async Task RunningAsync(SataxisDbContext db, ExecutionQueueItem task)
    { var current = await db.ExecutionQueueItems.SingleAsync(x => x.Id == task.Id); current.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync(); }
    private static async Task ApproveAsync(SataxisDbContext db, Seed seed, ExecutionQueueItem task)
    {
        var current = await db.ExecutionQueueItems.SingleAsync(x => x.Id == task.Id); current.Status = ExecutionQueueStatuses.Paused; await db.SaveChangesAsync();
        foreach (var flow in await db.ApprovalWorkflows.Where(x => x.SourceId == task.PublicId && x.IsCurrent && x.Status == "Pending").ToArrayAsync())
            Assert.Equal(UseCaseHttpStatus.Ok, (await new AccessChangeTaskApplicationService(db, new Actor(seed.Approver)).ApproveAsync(task.PublicId, new("Revisado", flow.PublicId))).Status);
        await RunningAsync(db, task);
    }
    private static async Task<Seed> SeedAsync(SataxisDbContext db)
    {
        var requester = new SysUser { Username = "solicita", DisplayName = "Solicitante", Email = "s@example.invalid", IsActive = true };
        var approver = new SysUser { Username = "aprueba", DisplayName = "Aprobador", Email = "a@example.invalid", IsActive = true };
        var role = new SysRole { Code = SysRoleCodes.IamAdministrator, Name = "Administrador", IsActive = true };
        var platform = new TechnicalPlatform { Code = "P1", Name = "Plataforma" };
        db.Add(platform); await db.SaveChangesAsync();
        var connection = new TechnicalConnection { Code = "TC1", Name = "ConexiÃ³n", TechnicalPlatformId = platform.Id };
        db.Add(connection); await db.SaveChangesAsync();
        var connector = new Connector { Code = "C1", Name = "Conector", TechnicalConnectionId = connection.Id };
        var job = new ScheduledJob { Code = "JOB", Name = "Original", JobType = "Report", ScheduleType = "Manual", IsEnabled = true, LastResultMessage = "Resultado previo" };
        var report = new ReportDefinition { Code = "REP", Name = "Original", IsActive = true };
        db.AddRange(requester, approver, role, connector, job, report, new SystemParameter { Key = "SystemTimeZoneId", Value = "UTC" }); await db.SaveChangesAsync();
        db.AddRange(new SysUserRole { SysUserId = requester.Id, SysRoleId = role.Id }, new SysUserRole { SysUserId = approver.Id, SysRoleId = role.Id });
        foreach (var entity in new[] { nameof(ScheduledJob), nameof(ReportDefinition) })
        foreach (var operation in ModelActionExecutionPolicies.Defaults.Where(x => x.EntityType == entity).Select(x => x.OperationType))
            db.Add(new ActionGovernancePolicy { Code = entity + operation, Name = "PolÃ­tica " + entity + operation, EntityType = entity, OperationType = operation,
                ExecutionMode = ActionExecutionModes.Governed, Status = GovernancePolicyStatuses.Active, RequiredApprovalCount = 1, ApprovalLevels = [new() { UserId = approver.PublicId }] });
        await db.SaveChangesAsync(); return new(requester, approver, connector, job, report);
    }
    private sealed record Seed(SysUser Requester, SysUser Approver, Connector Connector, ScheduledJob Job, ReportDefinition Report);
    private sealed class Actor(SysUser user) : ICurrentSysUserService
    {
        public long? SysUserId => user.Id; public Guid? SysUserPublicId => user.PublicId; public string Username => user.Username;
        public IReadOnlyList<string> Roles => [SysRoleCodes.IamAdministrator]; public string IpAddress => "127.0.0.1";
        public string UserAgent => "Prueba SQL de definiciÃ³n operativa"; public string CorrelationId => "definicion-operativa";
        public string RequestPath => "/api/scheduledjobs"; public string HttpMethod => "PUT";
    }
}
