using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Configuration;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class ReportViewTests
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    [Fact]
    public async Task OnlyTheOwnerCanReadACompletedPageAndRolesAreRevalidated()
    {
        await using var db = NewDb();
        var (owner, other) = await SeedAsync(db);
        var page = await new ReportService(db).QueryAsync(new("PLATFORM_CHANGE_EVIDENCE"));
        var job = Job(owner, ExecutionQueueStatuses.Completed);
        job.ResultJson = JsonSerializer.Serialize(new { page }, Json);
        job.FinishedAt = DateTimeOffset.UtcNow;
        db.Add(job); await db.SaveChangesAsync();
        var service = new ReportService(db, currentSysUser: new Actor(owner));
        var result = await service.FindViewAsync(job.PublicId);
        Assert.Equal("Completed", result!.Status);
        Assert.Equal(page.ReportCode, result.Page!.ReportCode);
        Assert.Equal(page.Total, result.Page.Total);
        var queueDetails = await new ExecutionQueueService(db, new Actor(owner)).GetAsync(job.PublicId);
        Assert.NotNull(queueDetails);
        foreach (var status in new[] { ExecutionQueueStatuses.Queued, ExecutionQueueStatuses.Running,
                     ExecutionQueueStatuses.Failed, ExecutionQueueStatuses.Completed })
        {
            var actions = ExecutionQueueActionPolicy.Evaluate(queueDetails with { Status = status }, true);
            Assert.False(actions.CanPause.Allowed);
            Assert.False(actions.CanResume.Allowed);
            Assert.False(actions.CanRetry.Allowed);
            Assert.False(actions.CanCloseAdministrative.Allowed);
            Assert.Equal(status is ExecutionQueueStatuses.Queued or ExecutionQueueStatuses.Running, actions.CanCancel.Allowed);
        }
        using (var publicQueue = JsonDocument.Parse(JsonSerializer.Serialize(queueDetails, Json)))
        {
            Assert.Equal("{}", publicQueue.RootElement.GetProperty("payloadJson").GetString());
            Assert.Equal("{}", publicQueue.RootElement.GetProperty("resultJson").GetString());
        }
        Assert.Null(await new ReportService(db, currentSysUser: new Actor(other)).FindViewAsync(job.PublicId));
        db.SysUserRoles.RemoveRange(await db.SysUserRoles.Where(role => role.SysUserId == owner.Id).ToListAsync());
        await db.SaveChangesAsync();
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.FindViewAsync(job.PublicId));
    }

    [Fact]
    public async Task ExpiredResultsAreRejectedBeforeParsingTheirContents()
    {
        await using var db = NewDb();
        var (owner, _) = await SeedAsync(db);
        var job = Job(owner, ExecutionQueueStatuses.Completed);
        job.FinishedAt = DateTimeOffset.UtcNow.AddMinutes(-6);
        job.PayloadJson = "contenido vencido inválido";
        job.ResultJson = "resultado vencido inválido";
        db.Add(job); await db.SaveChangesAsync();
        var result = await new ReportService(db, currentSysUser: new Actor(owner)).FindViewAsync(job.PublicId);
        Assert.Equal("Expired", result!.Status);
        Assert.Null(result.Page);
    }

    [Fact]
    public async Task WorkerUsesThePersistedRequesterAndAcceptsOnlyAnActiveViewJob()
    {
        await using var db = NewDb();
        var (owner, _) = await SeedAsync(db);
        var job = Job(owner, ExecutionQueueStatuses.Running);
        db.Add(job); await db.SaveChangesAsync();
        var worker = new ReportService(db);
        var page = await worker.GenerateViewAsync(job.PublicId);
        Assert.Equal("PLATFORM_CHANGE_EVIDENCE", page.ReportCode);
        Assert.Empty(page.Items);
        job.Status = ExecutionQueueStatuses.Cancelled; await db.SaveChangesAsync();
        await Assert.ThrowsAsync<InvalidOperationException>(() => worker.GenerateViewAsync(job.PublicId));
    }

    [Fact]
    public async Task ViewJobsCannotInvokeAnUnmigratedProviderThroughTheirPayload()
    {
        await using var db = NewDb();
        var (owner, _) = await SeedAsync(db);
        var job = Job(owner, ExecutionQueueStatuses.Running);
        job.PayloadJson = job.PayloadJson.Replace("PLATFORM_CHANGE_EVIDENCE", "APPROVAL_HISTORY", StringComparison.Ordinal);
        db.Add(job); await db.SaveChangesAsync();
        await Assert.ThrowsAsync<ArgumentException>(() => new ReportService(db).GenerateViewAsync(job.PublicId));
    }

    private static SataxisDbContext NewDb() => new(new DbContextOptionsBuilder<SataxisDbContext>()
        .UseInMemoryDatabase("report-view-" + Guid.NewGuid().ToString("N")).Options);

    private static async Task<(SysUser Owner, SysUser Other)> SeedAsync(SataxisDbContext db)
    {
        var owner = new SysUser { Username = "usuario-vista", IsActive = true };
        var other = new SysUser { Username = "otro-usuario", IsActive = true };
        var role = new SysRole { Code = SysRoleCodes.SuperAdministrator, Name = "Administrador", IsActive = true };
        db.AddInitialRoleGrants(role);
        db.AddRange(owner, other, role);
        db.Add(new SystemParameter { Key = SystemTimeZoneParameter.Key, Value = "UTC" });
        await db.SaveChangesAsync();
        db.AddRange(new SysUserRole { SysUserId = owner.Id, SysRoleId = role.Id }, new SysUserRole { SysUserId = other.Id, SysRoleId = role.Id });
        await db.SaveChangesAsync();
        return (owner, other);
    }

    private static ExecutionQueueItem Job(SysUser owner, string status) => new()
    {
        JobType = ExecutionQueueTypes.ReportGeneration, QueueName = ExecutionQueueNames.ReportViews,
        RequestSource = ReportViewContracts.RequestSource, RequestedBySysUserId = owner.Id, Status = status,
        PayloadJson = JsonSerializer.Serialize(new
        {
            purpose = ReportViewContracts.RequestSource, reportCode = "PLATFORM_CHANGE_EVIDENCE",
            query = new ReportQueryRequest("PLATFORM_CHANGE_EVIDENCE"), definitionVersion = "", version = 1
        }, Json)
    };

    private sealed class Actor(SysUser user) : ICurrentSysUserService
    {
        public long? SysUserId => user.Id;
        public Guid? SysUserPublicId => user.PublicId;
        public string Username => user.Username;
        public IReadOnlyList<string> Roles => [SysRoleCodes.SuperAdministrator];
        public string IpAddress => "127.0.0.1";
        public string UserAgent => "Prueba";
        public string CorrelationId => "Prueba";
        public string RequestPath => "/api/reports/views";
        public string HttpMethod => "GET";
    }
}
