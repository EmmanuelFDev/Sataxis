using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SATAxis.Api.Controllers;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;
using SATAxis.Worker.QueueProcessing;

namespace SATAxis.Application.Tests;

public sealed partial class CompanyModelGovernanceSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task CompanyHttpPatchReturnsEffectiveValuesAndPreservesApprovedPartialIntent()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var (requester, approver, company) = await SeedAsync(db);
        await fixture.StartAsync(provider =>
        {
            var context = provider.GetRequiredService<SataxisDbContext>();
            return new CompaniesController(new CrudService<Company>(context, PartialUpdateSqlFixture.Audit(context)),
                null!, Service(context, requester));
        });
        fixture.SetRole(SysRoleCodes.SuperAdministrator);
        var route = $"/api/companies/{company.PublicId}";
        var version = company.RowVersion.ToArray();
        var invalid = JsonSerializer.Serialize(new { rowVersion = version, changes = new { name = "" } });
        Assert.Equal(HttpStatusCode.BadRequest, await fixture.SendAsync(HttpMethod.Patch, route, invalid));
        var unexplained = JsonSerializer.Serialize(new { rowVersion = version, changes = new { name = "Sin motivo" } });
        Assert.Equal(HttpStatusCode.BadRequest, await fixture.SendAsync(HttpMethod.Patch, route, unexplained));
        Assert.Empty(await db.ExecutionQueueItems.ToListAsync());
        using var response = await fixture.Client.PatchAsJsonAsync(route,
            new { rowVersion = version, operationReason = "Cambio institucional", changes = new { name = "Nombre aprobado", code = company.Code } });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var saved = (await response.Content.ReadFromJsonAsync<CompanyModelSaveResponse>())!;
        Assert.Equal("Original", saved.Name);
        Assert.Equal(version, saved.RowVersion);
        Assert.NotNull(saved.GovernedTask);
        var task = await db.ExecutionQueueItems.SingleAsync(x => x.PublicId == saved.GovernedTask!.Id);
        using (var payload = JsonDocument.Parse(task.PayloadJson))
            Assert.Equal("Cambio institucional", payload.RootElement.GetProperty("reason").GetString());
        Assert.Equal(ExecutionQueueStatuses.Paused, task.Status);
        var decisions = new AccessChangeTaskApplicationService(db, new Actor(approver));
        Assert.Equal(UseCaseHttpStatus.Ok, (await decisions.ApproveAsync(task.PublicId, new("Revisado"))).Status);
        Assert.Equal(UseCaseHttpStatus.Ok,
            (await decisions.ApplyNowAsync(new AccessChangeTaskSelectionRequest([task.PublicId]))).Status);
        task.Status = ExecutionQueueStatuses.Running;
        await db.SaveChangesAsync();
        await Service(db, requester).ApplyByInternalTaskIdAsync(task.Id);
        await using var verify = fixture.CreateContext();
        var effective = await verify.Companies.SingleAsync(x => x.PublicId == company.PublicId);
        Assert.Equal("Nombre aprobado", effective.Name);
        Assert.Equal(company.Code, effective.Code);
        Assert.Equal(company.Description, effective.Description);
        var audit = await verify.AuditLogs.SingleAsync(x => x.Action == "Update" && x.TargetEntityType == nameof(Company));
        Assert.Equal("Cambio institucional", audit.Justification);
        using (var reasonContext = JsonDocument.Parse(audit.OperationReasonContextJson))
        {
            Assert.Equal("HumanReused", reasonContext.RootElement.GetProperty("origin").GetString());
            Assert.Equal(task.PublicId, reasonContext.RootElement.GetProperty("originTaskId").GetGuid());
        }
        using var auditJson = JsonDocument.Parse(audit.NewValuesJson);
        var intent = auditJson.RootElement.GetProperty("context").EnumerateObject()
            .Single(x => x.Name.Equals("UpdateIntent", StringComparison.OrdinalIgnoreCase)).Value;
        Assert.Equal(new[] { "code", "name" }, Values("RequestedProperties").Order());
        Assert.Equal(new[] { "name" }, Values("ChangedProperties"));
        string[] Values(string property) => intent.EnumerateObject()
            .Single(x => x.Name.Equals(property, StringComparison.OrdinalIgnoreCase)).Value
            .EnumerateArray().Select(x => x.GetString()!).ToArray();
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task EveryCompanyAttributeWaitsForApprovalAndWorkerApplicationWithoutChangingOtherFields()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var (requester, approver, company) = await SeedAsync(db);
        var companyId = company.PublicId;
        var model = Service(db, requester);
        var noOp = await model.SaveAsync(company.PublicId, Request(company));
        Assert.Null(Assert.IsType<CompanyModelSaveResponse>(noOp.Value).GovernedTask);
        Assert.Empty(await db.ExecutionQueueItems.ToArrayAsync());
        for (var field = 0; field < 5; field++)
        {
            db.ChangeTracker.Clear();
            company = await db.Companies.SingleAsync(x => x.PublicId == companyId);
            var originalVersion = company.RowVersion.ToArray();
            var request = Request(company, field);
            var prepared = await model.SaveAsync(company.PublicId, request);
            var response = Assert.IsType<CompanyModelSaveResponse>(prepared.Value);
            Assert.NotNull(response.GovernedTask);
            Assert.Equal(company.Name, response.Name);
            Assert.Equal(originalVersion, response.RowVersion);
            var task = await db.ExecutionQueueItems.SingleAsync(x => x.PublicId == response.GovernedTask!.Id);
            Assert.Equal("Actualizar Empresa", AccessTaskOperationLabels.Model(task.JobType, task.OperationType, task.EntityType));
            var flow = await db.ApprovalWorkflows.SingleAsync(x => x.SourceId == task.PublicId);
            await Assert.ThrowsAsync<InvalidOperationException>(() => model.SaveAsync(company.PublicId, request));
            db.ChangeTracker.Clear();
            task = await db.ExecutionQueueItems.SingleAsync(x => x.Id == task.Id);
            task.Status = ExecutionQueueStatuses.Running;
            await db.SaveChangesAsync();
            await Assert.ThrowsAsync<InvalidOperationException>(() => model.ApplyByInternalTaskIdAsync(task.Id));
            db.ChangeTracker.Clear();
            task = await db.ExecutionQueueItems.SingleAsync(x => x.Id == task.Id);
            task.Status = ExecutionQueueStatuses.Paused;
            await db.SaveChangesAsync();
            Assert.Equal(UseCaseHttpStatus.Ok, (await new AccessChangeTaskApplicationService(db, new Actor(approver))
                .ApproveAsync(task.PublicId, new("Atributo revisado", flow.PublicId))).Status);
            task.Status = ExecutionQueueStatuses.Running;
            await db.SaveChangesAsync();
            var queued = (await new ExecutionQueueService(db).GetByInternalIdAsync(task.Id))!;
            var handler = new AccessImpactQueueJobHandler(null!, null!, null!, null!, null!, null!, null!, companies: model);
            await handler.HandleAsync(new ExecutionQueueJobContext(queued, QueuePayload.Parse(queued.PayloadJson), new Runtime()), CancellationToken.None);
            await using (var verify = fixture.CreateContext())
            {
                var saved = await verify.Companies.SingleAsync(x => x.PublicId == companyId);
                Assert.Equal(request.Code, saved.Code);
                Assert.Equal(request.Name, saved.Name);
                Assert.Equal(request.LegalName, saved.LegalName);
                Assert.Equal(request.TaxId, saved.TaxId);
                Assert.Equal(request.Description, saved.Description);
                Assert.NotEqual(originalVersion, saved.RowVersion);
                Assert.NotNull((await verify.AccessChangeEntitySnapshots.SingleAsync(x => x.ExecutionQueueItemId == task.Id)).AppliedAt);
                originalVersion = saved.RowVersion.ToArray();
            }
            await model.ApplyByInternalTaskIdAsync(task.Id);
            Assert.Equal(originalVersion, (await db.Companies.AsNoTracking().SingleAsync(x => x.PublicId == companyId)).RowVersion);
            task.Status = ExecutionQueueStatuses.Completed;
            await db.SaveChangesAsync();
        }
        await using var final = fixture.CreateContext();
        Assert.Equal(5, await final.ExecutionQueueItems.CountAsync());
        Assert.Equal(5, await final.ApprovalWorkflowDecisions.CountAsync());
        Assert.Equal(5, await final.AuditLogs.CountAsync(x => x.Action == "Update" && x.TargetEntityType == nameof(Company)));
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task CompanyGovernedApplicationRollsBackAuditFailureAndRejectsAChangedBaseVersion()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var (requester, approver, company) = await SeedAsync(db);
        var originalVersion = company.RowVersion.ToArray();
        var model = Service(db, requester);
        var prepared = Assert.IsType<CompanyModelSaveResponse>((await model.SaveAsync(company.PublicId, Request(company, 4))).Value);
        var task = await db.ExecutionQueueItems.SingleAsync(x => x.PublicId == prepared.GovernedTask!.Id);
        var flow = await db.ApprovalWorkflows.SingleAsync();
        await new AccessChangeTaskApplicationService(db, new Actor(approver)).ApproveAsync(task.PublicId, new("Revisado", flow.PublicId));
        task.Status = ExecutionQueueStatuses.Running;
        await db.SaveChangesAsync();
        var auditCount = await db.AuditLogs.CountAsync();
        await Assert.ThrowsAsync<InvalidOperationException>(() => Service(db, requester,
            new FailingAfterAudit(PartialUpdateSqlFixture.Audit(db))).ApplyByInternalTaskIdAsync(task.Id));
        await using (var verify = fixture.CreateContext())
        {
            var unchanged = await verify.Companies.SingleAsync(x => x.PublicId == company.PublicId);
            Assert.Equal("Conservar", unchanged.Description);
            Assert.Equal(originalVersion, unchanged.RowVersion);
            Assert.Null((await verify.AccessChangeEntitySnapshots.SingleAsync()).AppliedAt);
            Assert.Equal(auditCount, await verify.AuditLogs.CountAsync());
            unchanged.Name = "Cambio concurrente";
            await verify.SaveChangesAsync();
        }
        await Assert.ThrowsAsync<ResourceVersionConflictException>(() => model.ApplyByInternalTaskIdAsync(task.Id));
        await using var final = fixture.CreateContext();
        var preserved = await final.Companies.SingleAsync(x => x.PublicId == company.PublicId);
        Assert.Equal("Cambio concurrente", preserved.Name);
        Assert.Equal("Conservar", preserved.Description);
        Assert.Null((await final.AccessChangeEntitySnapshots.SingleAsync()).AppliedAt);
    }

    private static CompanyModelService Service(SataxisDbContext db, SysUser user, IAuditWriter? audit = null) => new(db,
        new CrudService<Company>(db, audit ?? PartialUpdateSqlFixture.Audit(db)), new AccessChangeTaskApplicationService(db, new Actor(user)),
        audit ?? PartialUpdateSqlFixture.Audit(db));

    private static PutCompanyRequest Request(Company company, int field = -1) => new()
    {
        RowVersion = company.RowVersion, Code = field == 0 ? "NUEVO" : company.Code,
        Name = field == 1 ? "Nombre nuevo" : company.Name, LegalName = field == 2 ? "Razón social nueva" : company.LegalName,
        TaxId = field == 3 ? null : company.TaxId, Description = field == 4 ? "Descripción nueva" : company.Description,
        OperationReason = "Cambio institucional de prueba"
    };

    private static async Task<(SysUser Requester, SysUser Approver, Company Company)> SeedAsync(SataxisDbContext db)
    {
        var role = new SysRole { Code = SysRoleCodes.SuperAdministrator, Name = "Administrador", IsActive = true };
        var requester = new SysUser { Username = "solicitante", DisplayName = "Solicitante", Email = "solicitante@example.invalid", IsActive = true };
        var approver = new SysUser { Username = "aprobador", DisplayName = "Aprobador", Email = "aprobador@example.invalid", IsActive = true };
        var company = new Company { Code = "EMPRESA", Name = "Original", LegalName = "Razón social", TaxId = "123", Description = "Conservar" };
        db.AddRange(role, requester, approver, company, new SystemParameter { Key = "SystemTimeZoneId", Value = "UTC" });
        await db.SaveChangesAsync();
        db.AddRange(new SysUserRole { SysUserId = requester.Id, SysRoleId = role.Id }, new SysUserRole { SysUserId = approver.Id, SysRoleId = role.Id },
            new ActionGovernancePolicy { Code = "ATRIBUTOS_EMPRESA", Name = "Atributos de Empresa", EntityType = nameof(Company),
                OperationType = ExecutionOperationTypes.UpdateAttributes, ExecutionMode = ActionExecutionModes.Governed,
                Status = GovernancePolicyStatuses.Active, RequiredApprovalCount = 1, ApprovalLevels = [new() { UserId = approver.PublicId }] });
        await db.SaveChangesAsync();
        return (requester, approver, company);
    }

    private sealed class Runtime : IExecutionQueueJobRuntime
    {
        public CancellationToken Token => CancellationToken.None;
        public Task EnsureCanContinueAsync(CancellationToken cancellationToken) => Task.CompletedTask;
        public Task UpdateProgressAsync(int? percent, long? current, long? total, string message,
            CancellationToken cancellationToken, string? checkpointToken = null) => Task.CompletedTask;
    }

    private sealed class FailingAfterAudit(IAuditWriter inner) : IAuditWriter
    {
        public async Task WriteAsync(string action, string targetEntityType, Guid? targetEntityPublicId, object? oldValues = null, object? newValues = null,
            string result = "Success", string justification = "", CancellationToken cancellationToken = default, string? module = null, string? category = null,
            string? severity = null, string? eventType = null, string? message = null, string? errorCode = null, string? source = null,
            Guid? sysUserPublicIdOverride = null, string? usernameOverride = null)
        {
            await inner.WriteAsync(action, targetEntityType, targetEntityPublicId, oldValues, newValues, result, justification,
                cancellationToken, module, category, severity, eventType, message, errorCode, source, sysUserPublicIdOverride, usernameOverride);
            throw new InvalidOperationException("Fallo posterior a la auditoría para comprobar rollback.");
        }
    }

    private sealed class Actor(SysUser user) : ICurrentSysUserService
    {
        public long? SysUserId => user.Id;
        public Guid? SysUserPublicId => user.PublicId;
        public string Username => user.Username;
        public IReadOnlyList<string> Roles => [SysRoleCodes.SuperAdministrator];
        public string IpAddress => "127.0.0.1";
        public string UserAgent => "Prueba de cambios de Empresa";
        public string CorrelationId => "cambios-empresa";
        public string RequestPath => "/api/companies";
        public string HttpMethod => "PATCH";
    }
}
