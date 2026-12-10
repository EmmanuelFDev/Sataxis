using System.ComponentModel.DataAnnotations;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SATAxis.Api.Controllers;
using SATAxis.Api.Security;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Batch;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class TechnicalPlatformModelGovernanceSqlTests
{
    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DirectModelChangePlatformValidatesHumanReasonBeforeWritingAndKeepsItOutsideTheDefinition(bool legacyDeleteRoute)
    {
        await using var fixture = new PartialUpdateSqlFixture
        {
            ConfigureServices = services => services.AddHttpContextAccessor()
        };
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var (requester, _, platform, _) = await SeedAsync(db);
        db.ActionGovernancePolicies.RemoveRange(await db.ActionGovernancePolicies.ToArrayAsync());
        foreach (var operation in new[] { "Create", "UpdateAttributes", "Activate", "Deactivate", "Delete" })
            db.Add(new ActionGovernancePolicy { Code = "DIRECTA_" + operation, Name = "Cambio inmediato",
                EntityType = nameof(TechnicalPlatform), OperationType = operation,
                ExecutionMode = ActionExecutionModes.Immediate, Status = GovernancePolicyStatuses.Active });
        var general = new SystemParameter { Key = GovernanceParameterKeys.OperationReasonMode, Value = "Required" };
        db.Add(general); await db.SaveChangesAsync();
        var model = Service(db, requester);
        var creation = new SaveTechnicalPlatformRequest("OTRA", "Otra", "Application", "", "Medium",
            null, null, null, "Development", "Active");
        await Assert.ThrowsAsync<ValidationException>(() => model.CreateLocalAsync(creation, Guid.NewGuid(), default));
        Assert.False(await db.TechnicalPlatforms.AnyAsync(x => x.Code == "OTRA"));
        var created = Assert.IsType<TechnicalPlatformResponse>((await model.CreateLocalAsync(creation with
            { OperationReason = " Alta por nueva plataforma " }, Guid.NewGuid(), default)).Value);
        Assert.Equal("Alta por nueva plataforma", (await db.AuditLogs.SingleAsync(x =>
            x.Action == "RequestTechnicalPlatformChange" && x.TargetEntityPublicId == created.Id)).Justification);

        var before = await ReadAsync(db, platform.PublicId);
        var node = JsonSerializer.SerializeToNode(PutTechnicalPlatformRequest.From(before), Json)!.AsObject();
        node["name"] = "Cambio inmediato";
        await Assert.ThrowsAsync<ValidationException>(() => model.SaveLocalAsync(before.Id,
            node.Deserialize<PutTechnicalPlatformRequest>(Json)!, Guid.NewGuid(), default));
        Assert.Equal(before.RowVersion, (await ReadAsync(db, before.Id)).RowVersion);
        foreach (var mode in new[] { "Hidden", "Optional", "Required" })
        {
            general.Value = mode; await db.SaveChangesAsync();
            before = await ReadAsync(db, before.Id);
            node = JsonSerializer.SerializeToNode(PutTechnicalPlatformRequest.From(before), Json)!.AsObject();
            node["name"] = "Cambio " + mode;
            node["operationReason"] = "Cambio humano " + mode;
            await model.SaveLocalAsync(before.Id, node.Deserialize<PutTechnicalPlatformRequest>(Json)!, Guid.NewGuid(), default);
            var audit = await db.AuditLogs.OrderByDescending(x => x.Id).FirstAsync(x =>
                x.Action == "RequestTechnicalPlatformChange" && x.TargetEntityPublicId == before.Id);
            Assert.Equal("Cambio humano " + mode, audit.Justification);
            Assert.False(string.IsNullOrWhiteSpace(audit.OperationReasonContextJson));
            Assert.DoesNotContain("operationReason", audit.NewValuesJson!, StringComparison.OrdinalIgnoreCase);
        }
        await Assert.ThrowsAsync<ValidationException>(() => model.CreateLocalAsync(creation with
            { Code = "LARGO", OperationReason = new string('x', 4001) }, Guid.NewGuid(), default));
        Assert.False(await db.TechnicalPlatforms.AnyAsync(x => x.Code == "LARGO"));
        await fixture.StartAsync(provider =>
        {
            var context = provider.GetRequiredService<SataxisDbContext>();
            var current = new CurrentSysUserService(provider.GetRequiredService<IHttpContextAccessor>());
            var actor = new LocalModelChangeTestActor(requester) { ModelSubmissionKey = current.ModelSubmissionKey };
            var writer = PartialUpdateSqlFixture.Audit(context);
            var tasks = new AccessChangeTaskApplicationService(context, actor, audit: writer);
            var lifecycle = new TechnicalCatalogLifecycleService(context, writer, tasks, new AccessImpactPopulationQuery(context));
            return new TechnicalPlatformsController(new CrudService<TechnicalPlatform>(context, writer), null!,
                new AccessCatalogPublicBoundaryService(context), lifecycle, null!);
        });
        fixture.SetRole(SysRoleCodes.SuperAdministrator);
        var route = $"/api/technicalplatforms/{created.Id}" + (legacyDeleteRoute ? "/delete" : "");
        var method = legacyDeleteRoute ? HttpMethod.Post : HttpMethod.Delete;
        Assert.Equal(HttpStatusCode.BadRequest, await fixture.SendAsync(method, route, "{}"));
        Assert.False((await db.TechnicalPlatforms.IgnoreQueryFilters().SingleAsync(x => x.PublicId == created.Id)).IsDeleted);
        using var deletion = await fixture.Client.SendAsync(new HttpRequestMessage(method, route)
        {
            Content = JsonContent.Create(new { operationReason = "Retirar plataforma de prueba" })
        });
        Assert.Equal(HttpStatusCode.OK, deletion.StatusCode);
        var receipt = Assert.IsType<AccessChangeTaskDto>(await deletion.Content.ReadFromJsonAsync<AccessChangeTaskDto>());
        Assert.Equal(ModelChangeRequestStatuses.Applied, receipt.ApplicationStatus);
        Assert.Null(receipt.WorkerJobId);
        Assert.NotNull(receipt.Snapshot!.EffectiveJson);
        Assert.Equal("Retirar plataforma de prueba", (await db.AuditLogs.SingleAsync(x =>
            x.Action == "RequestTechnicalPlatformDeletion" && x.TargetEntityPublicId == created.Id)).Justification);
        Assert.Equal("Retirar plataforma de prueba", (await db.AuditLogs.SingleAsync(x =>
            x.Action == "ApplyModelChange" && x.TargetEntityPublicId == receipt.Id)).Justification);
        Assert.False(await db.ExecutionQueueItems.AnyAsync(x => x.JobType != ExecutionQueueTypes.Notification));
    }
}
