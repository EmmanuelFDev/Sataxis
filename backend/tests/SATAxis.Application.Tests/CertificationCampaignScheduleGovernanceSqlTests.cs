using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Auth;
using SATAxis.Application.Certification;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;
using SATAxis.Worker.QueueProcessing;

namespace SATAxis.Application.Tests;

public sealed partial class CertificationCampaignScheduleGovernanceSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task SchedulingPreservesTheDraftUntilApprovalAndCanApplyWithoutAnHttpSessionOnlyOnce()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var seed = await SeedAsync(db); var service = Service(db, seed.Requester);
        var beforeVersion = seed.Campaign.RowVersion.ToArray(); var start = DateTimeOffset.UtcNow.AddDays(5);
        var request = JsonSerializer.SerializeToElement(new { startAt = start, rowVersion = Convert.ToBase64String(beforeVersion), reason = "Programar campaña de prueba" });
        var result = await service.ScheduleDraftAsync(seed.Campaign.PublicId, request, default);
        Assert.Equal(UseCaseHttpStatus.Accepted, result.Status); Assert.Equal(CertificationCampaignStatuses.Draft, seed.Campaign.Status);
        Assert.Equal(beforeVersion, seed.Campaign.RowVersion); Assert.Null(seed.Campaign.StartDate);
        var task = await db.ExecutionQueueItems.SingleAsync(); Assert.Equal(ExecutionOperationTypes.Schedule, task.OperationType);
        Assert.Equal(UseCaseHttpStatus.Conflict, (await service.PatchDraftAsync(seed.Campaign.PublicId,
            JsonSerializer.SerializeToElement(new { rowVersion = Convert.ToBase64String(beforeVersion), changes = new { description = "No pisar propuesta" } }), default)).Status);
        var detail = await new AccessChangeTaskApplicationService(db, new Actor(seed.Approver)).GetByIdAsync(task.PublicId);
        Assert.Contains(detail!.ChangeContext!.Changes, x => x.Field == "Estado" && x.Before == "Borrador" && x.After == "Programada");
        task.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        await Assert.ThrowsAsync<InvalidOperationException>(() => Service(db, null).ApplyScheduleByInternalTaskIdAsync(task.Id));
        db.ChangeTracker.Clear(); task = await db.ExecutionQueueItems.SingleAsync(); task.Status = ExecutionQueueStatuses.Paused; await db.SaveChangesAsync();
        await ApproveAsync(db, seed.Approver, task);
        seed.Connection.ConfigurationJson = "{\"baseUrl\":\"https://corregido.example.invalid\"}";
        await db.SaveChangesAsync();
        task.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        var item = (await new ExecutionQueueService(db).GetByInternalIdAsync(task.Id))!;
        var handler = new AccessImpactQueueJobHandler(null!, null!, null!, null!, null!, null!, null!, certificationWorkbench: Service(db, null));
        var context = new ExecutionQueueJobContext(item, QueuePayload.Parse(item.PayloadJson), new CampaignQueueRuntime());
        Assert.NotNull(await handler.HandleAsync(context, default)); Assert.NotNull(await handler.HandleAsync(context, default));
        await using var verify = fixture.CreateContext(); var saved = await verify.CertificationCampaigns.SingleAsync();
        Assert.Equal(CertificationCampaignStatuses.Scheduled, saved.Status); Assert.Equal(start, saved.StartDate);
        var execution = await verify.ExecutionQueueItems.SingleAsync(x => x.JobType == CertificationCampaignQueueJobTypes.Execute);
        Assert.Equal(start, execution.AvailableAt); Assert.Equal(seed.Requester.Id, execution.RequestedBySysUserId);
        Assert.NotNull((await verify.AccessChangeEntitySnapshots.SingleAsync()).AppliedAt);
        var audit = await verify.AuditLogs.SingleAsync(x => x.Action == "CertificationCampaignScheduled");
        Assert.Equal("Programar campaña de prueba", audit.Justification);
        using var reasonContext = JsonDocument.Parse(audit.OperationReasonContextJson);
        Assert.Equal(task.PublicId, reasonContext.RootElement.GetProperty("originTaskId").GetGuid());
    }

    private static CertificationWorkbenchApplicationService Service(SataxisDbContext db, SysUser? user, IAuditWriter? audit = null)
    {
        var actor = new Actor(user);
        return new(new EfApplicationDataSession(db), new AgileGovernanceStore(db), new ExecutionQueueService(db, actor),
            new CertificationScopeResolver(db, null!), new EffectiveAccessCalculationService(db), actor,
            audit ?? PartialUpdateSqlFixture.Audit(db), tasks: new AccessChangeTaskApplicationService(db, actor));
    }

    private static async Task CompleteSetupScheduleAsync(SataxisDbContext db, CertificationCampaign campaign)
    {
        var task = await db.ExecutionQueueItems.Where(x => x.JobType == ExecutionQueueTypes.OperationalCatalogLifecycle
            && x.EntityId == campaign.Id).OrderBy(x => x.Id).LastAsync();
        Assert.False(await db.ApprovalWorkflows.AnyAsync(x => x.SourceId == task.PublicId));
        task.Status = ExecutionQueueStatuses.Running;
        await db.SaveChangesAsync();
        await Service(db, null).ApplyScheduleByInternalTaskIdAsync(task.Id);
        await db.Entry(task).ReloadAsync();
        task.Status = ExecutionQueueStatuses.Completed;
        await db.SaveChangesAsync();
        await db.Entry(campaign).ReloadAsync();
    }

    private static async Task<Seed> SeedAsync(SataxisDbContext db, bool immediate = false)
    {
        var company = new Company { Code = "EMPRESA", Name = "Empresa de prueba" };
        var platform = new TechnicalPlatform { Code = "PLATAFORMA", Name = "Plataforma de prueba", Status = "Active" };
        var role = new SysRole { Code = SysRoleCodes.SuperAdministrator, Name = "Administrador", IsActive = true };
        db.AddRange(company, platform, role, new SystemParameter { Key = "SystemTimeZoneId", Value = "UTC" }); await db.SaveChangesAsync();
        var person = new Person { EmployeeNumber = "RESPONSABLE", FirstName = "Ana", LastName = "Responsable", Email = "ana@example.invalid", CompanyId = company.Id };
        var connection = new TechnicalConnection { Code = "CONEXION", Name = "Conexión de prueba", Status = "Active",
            Type = TechnicalConnectionTypes.GenericRestApi, TechnicalPlatformId = platform.Id };
        db.AddRange(person, connection); await db.SaveChangesAsync();
        var requester = new SysUser { Username = "solicitante", PersonId = person.Id, DisplayName = person.FullName, Email = person.Email, IsActive = true };
        var approver = new SysUser { Username = "aprobador", DisplayName = "Aprobador", Email = "aprobador@example.invalid", IsActive = true };
        db.AddRange(requester, approver, new Account { PersonId = person.Id, TechnicalPlatformId = platform.Id, Username = "cuenta", NormalizedUsername = "CUENTA", Status = "Active" },
            new Connector { Code = "CONECTOR", Name = "Conector de prueba", Status = "Active", ReadOnlyMode = true, TechnicalConnectionId = connection.Id });
        await db.SaveChangesAsync();
        db.AddRange(new SysUserRole { SysUserId = requester.Id, SysRoleId = role.Id },
            new SysUserRole { SysUserId = approver.Id, SysRoleId = role.Id });
        foreach (var op in new[] { ExecutionOperationTypes.Schedule, ExecutionOperationTypes.RunManually,
            ExecutionOperationTypes.PauseSchedule, ExecutionOperationTypes.ResumeSchedule, ExecutionOperationTypes.CancelSchedule,
            ExecutionOperationTypes.UpdateAttributes })
            db.Add(new ActionGovernancePolicy { Code = op, Name = "Gobierno " + op, EntityType = nameof(CertificationCampaign), OperationType = op,
                ExecutionMode = immediate ? ActionExecutionModes.Immediate : ActionExecutionModes.Governed, Status = GovernancePolicyStatuses.Active,
                RequiredApprovalCount = immediate ? 0 : 1, ApprovalLevels = immediate ? [] : [new() { UserId = approver.PublicId }] });
        if (immediate)
            db.Add(new ActionGovernancePolicy { Code = "Crear", Name = "Crear Campaña directamente", EntityType = nameof(CertificationCampaign),
                OperationType = ExecutionOperationTypes.Create, ExecutionMode = ActionExecutionModes.Immediate,
                Status = GovernancePolicyStatuses.Active });
        var scope = JsonSerializer.Serialize(new { scopeType = "Person", primaryScopeType = "Person", personIds = new[] { person.PublicId } });
        var campaign = new CertificationCampaign { Code = "CAMPANA", Name = "Campaña de prueba", Description = "Conservar",
            ScopeJson = scope, Status = CertificationCampaignStatuses.Draft, Schedule = "Draft", OwnerPersonId = person.Id, CompanyId = company.Id };
        db.Add(campaign); await db.SaveChangesAsync();
        return new(campaign, requester, approver, person, connection);
    }

    private static async Task ApproveAsync(SataxisDbContext db, SysUser approver, ExecutionQueueItem task, Guid? workflowId = null)
    {
        var workflow = workflowId ?? await db.ApprovalWorkflows.Where(x => x.SourceId == task.PublicId).Select(x => x.PublicId).SingleAsync();
        Assert.Equal(UseCaseHttpStatus.Ok, (await new AccessChangeTaskApplicationService(db, new Actor(approver))
            .ApproveAsync(task.PublicId, new("Revisado", workflow))).Status);
    }

    private sealed class CampaignQueueRuntime : IExecutionQueueJobRuntime
    {
        public CancellationToken Token => CancellationToken.None;
        public Task UpdateProgressAsync(int? percent, long? current, long? total, string message, CancellationToken cancellationToken,
            string? checkpointToken = null) => Task.CompletedTask;
        public Task EnsureCanContinueAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }

    private sealed record Seed(CertificationCampaign Campaign, SysUser Requester, SysUser Approver, Person Owner, TechnicalConnection Connection);
    private sealed class Actor(SysUser? user, IReadOnlyList<string>? roles = null) : ICurrentSysUserService
    {
        public Guid? ModelSubmissionKey { get; init; }
        public long? SysUserId => user?.Id;
        public Guid? SysUserPublicId => user?.PublicId;
        public string Username => user?.Username ?? "SATAxis Worker";
        public IReadOnlyList<string> Roles => roles ?? (user is null ? [] : [SysRoleCodes.SuperAdministrator]);
        public string IpAddress => "127.0.0.1";
        public string UserAgent => "Prueba SQL de gobierno de Campañas";
        public string CorrelationId => "gobierno-campanas";
        public string RequestPath => "/api/certificationworkbench";
        public string HttpMethod => "POST";
    }
}
