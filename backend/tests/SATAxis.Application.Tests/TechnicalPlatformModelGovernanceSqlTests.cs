using System.Net;
using System.Net.Http.Json;
using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SATAxis.Api.Controllers;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Batch;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;
using SATAxis.Worker.QueueProcessing;

namespace SATAxis.Application.Tests;

// Sólo usa una base temporal del fixture. No consulta la instalación ni plataformas externas.
public sealed partial class TechnicalPlatformModelGovernanceSqlTests
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task PublicPlatformCreationReservesAnInactiveDraftAndRejectsTechnicalFields()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var (requester, approver, _, owner) = await SeedAsync(db);
        approver.PersonId = owner.Id;
        var creationPolicy = Policy(ExecutionOperationTypes.Create, approver);
        creationPolicy.Flows = [new(Guid.NewGuid(), "Alta técnica", [ExecutionOperationTypes.Create],
            [new() { SourceId = "Platform.Technical.Proposed" }])];
        db.Add(creationPolicy);
        await db.SaveChangesAsync();
        await fixture.StartAsync(provider =>
        {
            var context = provider.GetRequiredService<SataxisDbContext>();
            return new TechnicalPlatformsController(new CrudService<TechnicalPlatform>(context, PartialUpdateSqlFixture.Audit(context)), null!,
                new AccessCatalogPublicBoundaryService(context), null!, Service(context, requester));
        });
        var definition = new SaveTechnicalPlatformRequest("HTTP", "Alta HTTP", "Application", "Conservar", "Medium", owner.PublicId, null, null, "Development", "Active")
            { OperationReason = "Alta de Plataforma" };
        Assert.Equal(HttpStatusCode.Unauthorized, await fixture.SendAsync(HttpMethod.Post, "/api/technicalplatforms", JsonSerializer.Serialize(definition, Json)));
        fixture.SetRole(SysRoleCodes.SuperAdministrator);
        var malicious = JsonSerializer.SerializeToNode(definition, Json)!.AsObject(); malicious["creationPending"] = false;
        Assert.Equal(HttpStatusCode.BadRequest, await fixture.SendAsync(HttpMethod.Post, "/api/technicalplatforms", malicious.ToJsonString()));
        using var response = await fixture.Client.PostAsJsonAsync("/api/technicalplatforms", definition, Json);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var draft = (await response.Content.ReadFromJsonAsync<TechnicalPlatformResponse>(Json))!;
        Assert.True(draft.CreationPending); Assert.Equal("Inactive", draft.Status); Assert.NotNull(draft.GovernedTask);
        var task = await db.ExecutionQueueItems.SingleAsync();
        Assert.Equal("Create", task.OperationType);
        var flow = await db.ApprovalWorkflows.SingleAsync(x => x.SourceId == task.PublicId);
        var obligation = Assert.Single(flow.Resolution!.Obligations);
        Assert.Equal(approver.PublicId, obligation.UserId);
        Assert.Equal($"Platform.Technical:{task.EntityId}", Assert.Single(obligation.Responsibilities));
        Assert.Equal(HttpStatusCode.OK, await fixture.SendAsync(HttpMethod.Get, $"/api/technicalplatforms/{draft.Id}", ""));
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task EveryPlatformAttributeWaitsForApprovalAndAppliesOnceThroughWorker()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var (requester, approver, platform, owner) = await SeedAsync(db);
        var model = Service(db, requester);
        for (var field = 0; field < 9; field++)
        {
            db.ChangeTracker.Clear();
            var before = await ReadAsync(db, platform.PublicId);
            Assert.Null(Assert.IsType<TechnicalPlatformResponse>((await model.SaveAsync(before.Id, PutTechnicalPlatformRequest.From(before))).Value).GovernedTask);
            var node = JsonSerializer.SerializeToNode(PutTechnicalPlatformRequest.From(before), Json)!.AsObject();
            var names = new[] { "code", "name", "type", "description", "criticality", "technicalOwnerPersonId", "functionalOwnerPersonId", "securityOwnerPersonId", "environment" };
            var ownerId = field == 6 ? await db.Persons.Where(x => x.EmployeeNumber == "RESP2").Select(x => x.PublicId).SingleAsync()
                : field == 7 ? await db.Persons.Where(x => x.EmployeeNumber == "RESP3").Select(x => x.PublicId).SingleAsync() : owner.PublicId;
            node[names[field]] = field is >= 5 and <= 7 ? JsonValue.Create(ownerId) : JsonValue.Create(new[] { "NUEVO", "Nuevo nombre", "Database", "Nueva descripción", "High", "", "", "", "Development" }[field]);
            await Assert.ThrowsAsync<ValidationException>(() => model.SaveAsync(before.Id, node.Deserialize<PutTechnicalPlatformRequest>(Json)!));
            Assert.Equal(field, await db.ExecutionQueueItems.CountAsync());
            node["operationReason"] = "Adecuar la Plataforma al cambio solicitado";
            var request = node.Deserialize<PutTechnicalPlatformRequest>(Json)!;
            var prepared = Assert.IsType<TechnicalPlatformResponse>((await model.SaveAsync(before.Id, request)).Value);
            Assert.Equal(before.RowVersion, prepared.RowVersion);
            Assert.Equal(before.Name, prepared.Name);
            var task = await db.ExecutionQueueItems.SingleAsync(x => x.PublicId == prepared.GovernedTask!.Id);
            Assert.Equal(ExecutionOperationTypes.UpdateAttributes, task.OperationType);
            using (var payload = JsonDocument.Parse(task.PayloadJson))
                Assert.Equal(request.OperationReason, payload.RootElement.GetProperty("reason").GetString());
            Assert.DoesNotContain("operationReason", (await db.AccessChangeEntitySnapshots.SingleAsync(x => x.ExecutionQueueItemId == task.Id)).AfterJson, StringComparison.OrdinalIgnoreCase);
            await Assert.ThrowsAsync<InvalidOperationException>(() => model.SaveAsync(before.Id, request));
            task = await db.ExecutionQueueItems.SingleAsync(x => x.PublicId == prepared.GovernedTask!.Id);
            await ApproveAsync(db, approver, task);
            task.Status = ExecutionQueueStatuses.Running;
            await db.SaveChangesAsync();
            var queued = (await new ExecutionQueueService(db).GetByInternalIdAsync(task.Id))!;
            var handler = new AccessImpactQueueJobHandler(null!, null!, null!, null!, null!, null!, null!, technicalPlatforms: model);
            await handler.HandleAsync(new ExecutionQueueJobContext(queued, QueuePayload.Parse(queued.PayloadJson), new Runtime()), CancellationToken.None);
            var after = await ReadAsync(db, before.Id);
            Assert.Equal(JsonSerializer.Serialize(request.ToSaveRequest() with { OperationReason = null }, Json), JsonSerializer.Serialize(PutTechnicalPlatformRequest.From(after).ToSaveRequest(), Json));
            Assert.NotEqual(before.RowVersion, after.RowVersion);
            var appliedAudit = await db.AuditLogs.OrderByDescending(x => x.Id)
                .FirstAsync(x => x.Action == "Update" && x.TargetEntityType == nameof(TechnicalPlatform));
            Assert.Equal(request.OperationReason, appliedAudit.Justification);
            using (var reasonContext = JsonDocument.Parse(appliedAudit.OperationReasonContextJson))
            {
                Assert.Equal("HumanReused", reasonContext.RootElement.GetProperty("origin").GetString());
                Assert.Equal(task.PublicId.ToString(), reasonContext.RootElement.GetProperty("originTaskId").GetString());
            }
            await model.ApplyByInternalTaskIdAsync(task.Id);
            Assert.Equal(after.RowVersion, (await ReadAsync(db, before.Id)).RowVersion);
            await Assert.ThrowsAsync<ResourceVersionConflictException>(() => model.SaveAsync(before.Id, request));
            task = await db.ExecutionQueueItems.SingleAsync(x => x.PublicId == prepared.GovernedTask!.Id);
            task.Status = ExecutionQueueStatuses.Completed;
            await db.SaveChangesAsync();
        }
        Assert.Equal(9, await db.ExecutionQueueItems.CountAsync());
        Assert.Equal(9, await db.AuditLogs.CountAsync(x => x.Action == "Update" && x.TargetEntityType == nameof(TechnicalPlatform)));
    }

    [LiveSqlServerTheory, InlineData(false), InlineData(true), Trait("Category", "LiveConnector")]
    public async Task MixedAttributesAndStatusApplyTogetherAfterEveryIndependentFlow(bool attributesImmediate)
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var (requester, approver, platform, _) = await SeedAsync(db);
        if (attributesImmediate)
        {
            var policy = await db.ActionGovernancePolicies.SingleAsync();
            policy.ExecutionMode = ActionExecutionModes.Immediate; policy.RequiredApprovalCount = 0; policy.ApprovalLevels = [];
        }
        db.Add(Policy(ExecutionOperationTypes.Deactivate, approver));
        await db.SaveChangesAsync();
        var before = await ReadAsync(db, platform.PublicId);
        var node = JsonSerializer.SerializeToNode(PutTechnicalPlatformRequest.From(before), Json)!.AsObject();
        node["name"] = "Nombre mixto"; node["status"] = "Inactive";
        node["operationReason"] = "Ajustar la Plataforma y suspender su uso";
        var model = Service(db, requester);
        var saved = Assert.IsType<TechnicalPlatformResponse>((await model.SaveAsync(before.Id, node.Deserialize<PutTechnicalPlatformRequest>(Json)!)).Value);
        var task = await db.ExecutionQueueItems.SingleAsync(x => x.PublicId == saved.GovernedTask!.Id);
        var flows = await db.ApprovalWorkflows.Where(x => x.SourceId == task.PublicId && x.IsCurrent).OrderBy(x => x.Id).ToArrayAsync();
        Assert.Equal(attributesImmediate ? 1 : 2, flows.Length);
        for (var i = 0; i < flows.Length; i++)
        {
            if (i == 1)
            {
                task.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
                await Assert.ThrowsAsync<InvalidOperationException>(() => model.ApplyByInternalTaskIdAsync(task.Id));
                db.ChangeTracker.Clear(); task = await db.ExecutionQueueItems.SingleAsync(x => x.PublicId == saved.GovernedTask!.Id);
                task.Status = ExecutionQueueStatuses.Paused; await db.SaveChangesAsync();
            }
            var unchanged = await ReadAsync(db, before.Id);
            Assert.Equal("Original", unchanged.Name); Assert.Equal("Active", unchanged.Status); Assert.Equal(before.RowVersion, unchanged.RowVersion);
            Assert.Equal(UseCaseHttpStatus.Ok, (await new AccessChangeTaskApplicationService(db, new Actor(approver))
                .ApproveAsync(task.PublicId, new("Revisado", flows[i].PublicId))).Status);
        }
        task.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        await model.ApplyByInternalTaskIdAsync(task.Id);
        var effective = await ReadAsync(db, before.Id);
        Assert.Equal("Nombre mixto", effective.Name); Assert.Equal("Inactive", effective.Status);
        Assert.Equal(flows.Length, await db.ApprovalWorkflowDecisions.CountAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task PlatformHttpAliasesPreserveEffectiveResponseAndStrictVersionedIntent()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var (requester, _, platform, _) = await SeedAsync(db);
        await fixture.StartAsync(provider =>
        {
            var context = provider.GetRequiredService<SataxisDbContext>();
            return new TechnicalPlatformsController(new CrudService<TechnicalPlatform>(context, PartialUpdateSqlFixture.Audit(context)), null!,
                new AccessCatalogPublicBoundaryService(context), null!, Service(context, requester));
        });
        var route = $"/api/technicalplatforms/{platform.PublicId}";
        Assert.Equal(HttpStatusCode.Unauthorized, await fixture.SendAsync(HttpMethod.Patch, route, "{}"));
        fixture.SetRole(SysRoleCodes.ConnectorOperator);
        Assert.Equal(HttpStatusCode.Forbidden, await fixture.SendAsync(HttpMethod.Patch, route, "{}"));
        fixture.SetRole(SysRoleCodes.SuperAdministrator);
        var before = await ReadAsync(db, platform.PublicId);
        var put = JsonSerializer.SerializeToNode(PutTechnicalPlatformRequest.From(before), Json)!.AsObject();
        put["name"] = "Propuesta HTTP";
        put["operationReason"] = "Actualizar el nombre de la Plataforma";
        foreach (var method in new[] { HttpMethod.Put, HttpMethod.Post, HttpMethod.Patch })
        {
            var json = method == HttpMethod.Patch ? JsonSerializer.Serialize(new { rowVersion = before.RowVersion, operationReason = "Actualizar el nombre de la Plataforma", changes = new { name = "Propuesta HTTP" } }, Json) : put.ToJsonString();
            using var response = await fixture.Client.SendAsync(new HttpRequestMessage(method, method == HttpMethod.Post ? route + "/update" : route)
                { Content = new StringContent(json, System.Text.Encoding.UTF8, "application/json") });
            Assert.Equal(method == HttpMethod.Put ? HttpStatusCode.OK : HttpStatusCode.BadRequest, response.StatusCode);
            if (method == HttpMethod.Put)
            {
                var result = (await response.Content.ReadFromJsonAsync<TechnicalPlatformResponse>(Json))!;
                Assert.Equal("Original", result.Name); Assert.Equal(before.RowVersion, result.RowVersion); Assert.NotNull(result.GovernedTask);
            }
        }
        Assert.Equal(HttpStatusCode.BadRequest, await fixture.SendAsync(HttpMethod.Patch, route,
            JsonSerializer.Serialize(new { rowVersion = before.RowVersion, changes = new { creationPending = false } }, Json)));
        Assert.Single(await db.ExecutionQueueItems.ToListAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task DirectModelChangePlatformCreateAndMixedSaveAreAtomicAndDoNotCreateQueueWork()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var (requester, _, platform, _) = await SeedAsync(db);
        db.ActionGovernancePolicies.RemoveRange(await db.ActionGovernancePolicies.ToArrayAsync());
        foreach (var operation in new[] { "Create", "UpdateAttributes", "Activate", "Deactivate", "Delete" })
            db.Add(new ActionGovernancePolicy { Code = "DIRECTA_" + operation, Name = "Prueba inmediata", EntityType = nameof(TechnicalPlatform),
                OperationType = operation, ExecutionMode = ActionExecutionModes.Immediate, Status = GovernancePolicyStatuses.Active });
        await db.SaveChangesAsync();
        var model = Service(db, requester);
        var created = Assert.IsType<TechnicalPlatformResponse>((await model.CreateLocalAsync(new("OTRA", "Otra", "Application", "", "Medium", null, null, null, "Development", "Active"), Guid.NewGuid(), default)).Value);
        Assert.False(created.CreationPending); Assert.Equal(ModelChangeRequestStatuses.Applied, created.GovernedTask!.ApplicationStatus); Assert.Equal("Active", created.Status);
        var before = await ReadAsync(db, platform.PublicId);
        var node = JsonSerializer.SerializeToNode(PutTechnicalPlatformRequest.From(before), Json)!.AsObject();
        node["name"] = "Cambio directo"; node["status"] = "Inactive";
        var result = Assert.IsType<TechnicalPlatformResponse>((await model.SaveLocalAsync(before.Id, node.Deserialize<PutTechnicalPlatformRequest>(Json)!, Guid.NewGuid(), default)).Value);
        Assert.Equal("Cambio directo", result.Name); Assert.Equal("Inactive", result.Status);
        Assert.Equal(ModelChangeRequestStatuses.Applied, result.GovernedTask!.ApplicationStatus);
        var audit = PartialUpdateSqlFixture.Audit(db);
        var tasks = new AccessChangeTaskApplicationService(db, new Actor(requester), audit: audit);
        var lifecycle = new TechnicalCatalogLifecycleService(db, audit, tasks, new AccessImpactPopulationQuery(db));
        var deletion = await lifecycle.DeleteLocalTechnicalPlatformAsync(created.Id, "Baja de prueba", Guid.NewGuid(), default);
        Assert.Equal(ModelChangeRequestStatuses.Applied, Assert.IsType<AccessChangeTaskDto>(deletion.Value).ApplicationStatus);
        Assert.False(await db.ExecutionQueueItems.AnyAsync(x => x.JobType != ExecutionQueueTypes.Notification));
    }

    private static TechnicalPlatformModelService Service(SataxisDbContext db, SysUser user, IAuditWriter? audit = null) => new(db,
        new CrudService<TechnicalPlatform>(db, audit ?? PartialUpdateSqlFixture.Audit(db)), new AccessCatalogPublicBoundaryService(db),
        new AccessChangeTaskApplicationService(db, new Actor(user)), audit ?? PartialUpdateSqlFixture.Audit(db));
    private static TechnicalCatalogLifecycleService Lifecycle(SataxisDbContext db, SysUser user, IAuditWriter? audit = null) => new(db,
        audit ?? PartialUpdateSqlFixture.Audit(db), new AccessChangeTaskApplicationService(db, new Actor(user)), new AccessImpactPopulationQuery(db));
    private static async Task<TechnicalPlatformResponse> ReadAsync(SataxisDbContext db, Guid id) => await new AccessCatalogPublicBoundaryService(db)
        .ToResponseAsync(await db.TechnicalPlatforms.AsNoTracking().SingleAsync(x => x.PublicId == id));
    private static async Task ApproveAsync(SataxisDbContext db, SysUser approver, ExecutionQueueItem task)
    {
        foreach (var flow in await db.ApprovalWorkflows.AsNoTracking().Where(x => x.SourceId == task.PublicId && x.IsCurrent).ToArrayAsync())
            Assert.Equal(UseCaseHttpStatus.Ok, (await new AccessChangeTaskApplicationService(db, new Actor(approver))
                .ApproveAsync(task.PublicId, new("Revisado", flow.PublicId))).Status);
    }
    private static ActionGovernancePolicy Policy(string operation, SysUser approver) => new()
    {
        Code = "PLAT_" + operation, Name = "Aprobar " + operation, EntityType = nameof(TechnicalPlatform), OperationType = operation,
        ExecutionMode = ActionExecutionModes.Governed, Status = GovernancePolicyStatuses.Active, RequiredApprovalCount = 1,
        ApprovalLevels = [new() { UserId = approver.PublicId }]
    };
    private static async Task<(SysUser Requester, SysUser Approver, TechnicalPlatform Platform, Person Owner)> SeedAsync(SataxisDbContext db)
    {
        var role = new SysRole { Code = SysRoleCodes.SuperAdministrator, Name = "Administrador", IsActive = true };
        var requester = new SysUser { Username = "solicitante", DisplayName = "Solicitante", Email = "solicitante@example.invalid", IsActive = true };
        var approver = new SysUser { Username = "aprobador", DisplayName = "Aprobador", Email = "aprobador@example.invalid", IsActive = true };
        var platform = new TechnicalPlatform { Code = "PLAT", Name = "Original", Description = "Conservar" };
        var owner = new Person { EmployeeNumber = "RESP", FirstName = "Responsable", LastName = "Prueba", Email = "responsable@example.invalid" };
        db.AddRange(role, requester, approver, platform, owner, new SystemParameter { Key = "SystemTimeZoneId", Value = "UTC" });
        db.AddRange(new Person { EmployeeNumber = "RESP2", FirstName = "Responsable", LastName = "Funcional", Email = "funcional@example.invalid" },
            new Person { EmployeeNumber = "RESP3", FirstName = "Responsable", LastName = "Seguridad", Email = "seguridad@example.invalid" });
        await db.SaveChangesAsync();
        db.AddRange(new SysUserRole { SysUserId = requester.Id, SysRoleId = role.Id }, new SysUserRole { SysUserId = approver.Id, SysRoleId = role.Id }, Policy("UpdateAttributes", approver));
        await db.SaveChangesAsync();
        return (requester, approver, platform, owner);
    }
    private sealed class Actor(SysUser user) : ICurrentSysUserService
    {
        public long? SysUserId => user.Id;
        public Guid? SysUserPublicId => user.PublicId;
        public string Username => user.Username;
        public IReadOnlyList<string> Roles => [SysRoleCodes.SuperAdministrator];
        public string IpAddress => "127.0.0.1";
        public string UserAgent => "Prueba SQL aislada de Plataforma";
        public string CorrelationId => "gobierno-plataforma";
        public string RequestPath => "/api/technicalplatforms";
        public string HttpMethod => "PATCH";
    }
    private sealed class Runtime : IExecutionQueueJobRuntime
    {
        public CancellationToken Token => CancellationToken.None;
        public Task EnsureCanContinueAsync(CancellationToken cancellationToken) => Task.CompletedTask;
        public Task UpdateProgressAsync(int? percent, long? current, long? total, string message, CancellationToken cancellationToken,
            string? checkpointToken = null) => Task.CompletedTask;
    }
}
