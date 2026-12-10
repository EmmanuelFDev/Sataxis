using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SATAxis.Api.Controllers;
using SATAxis.Api.Security;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class BusinessApplicationConnectorRegressionTests
{
    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData("AcceptRisk"), InlineData("MarkFalsePositive")]
    public async Task DirectModelChangeDeviationWaitsForVoteAndBlocksCompetingActions(string operation)
    {
        await using var fixture = new PartialUpdateSqlFixture
        {
            ConfigureServices = services => services.AddHttpContextAccessor()
        };
        await fixture.InitializeAsync();
        await using var setup = fixture.CreateContext();
        var (db, definition) = await CreateExternalResolutionTestContextAsync("CommandLine", "CommandLine", "consulta", setup.Database.GetConnectionString());
        await using (db)
        {
            var seed = await ManualSeedAsync(db, definition);
            await fixture.StartAsync(provider =>
            {
                var context = provider.GetRequiredService<SataxisDbContext>();
                var requestUser = new CurrentSysUserService(provider.GetRequiredService<IHttpContextAccessor>());
                var audit = PartialUpdateSqlFixture.Audit(context);
                return new AccessDeviationsController(new AccessReconciliationService(context, audit),
                    new AccessCatalogPublicBoundaryService(context), null!,
                    new CrudService<AccessDeviation>(context, audit), null!, ManualService(context, seed.Requester, requestUser.ModelSubmissionKey));
            });
            fixture.SetRole(SysRoleCodes.Auditor);
            var deviation = await db.AccessDeviations.AsNoTracking().SingleAsync();
            var version = deviation.RowVersion.ToArray();
            var route = operation == "AcceptRisk" ? "acceptrisk" : "falsepositive";
            var status = await fixture.SendAsync(HttpMethod.Post, $"/api/accessdeviations/{deviation.PublicId:D}/{route}",
                JsonSerializer.Serialize(new AccessDeviationActionRequest { Comment = "Revisado", RowVersion = version }));
            Assert.True(status is HttpStatusCode.OK or HttpStatusCode.Accepted, fixture.LastResponseBody);
            using var response = JsonDocument.Parse(fixture.LastResponseBody);
            Assert.Equal(JsonValueKind.Object, response.RootElement.GetProperty("governedTask").ValueKind);
            Assert.Equal(AccessDeviationStatuses.Open, (await db.AccessDeviations.AsNoTracking().SingleAsync()).Status);
            var task = await db.ModelChangeRequests.SingleAsync();
            Assert.Equal(ModelChangeRequestStatuses.PendingApproval, task.Status);
            Assert.Null(task.ExecutionQueueItemId);
            var context = await ManualRemediationService(db, seed.Requester).GetDeviationContextAsync(deviation.PublicId);
            Assert.Equal(task.PublicId, context!.GovernedTask!.Id);
            Assert.False(context.CanStartNewDecision);
            Assert.Contains(context.GovernedTask.Resources!, x => x.Kind == "accessDeviation" && x.Id == deviation.PublicId);
            Assert.Contains(context.GovernedTask.Resources!, x => x.Kind == "person" && x.Id == seed.Person.PublicId);
            var opposite = operation == "AcceptRisk" ? "MarkFalsePositive" : "AcceptRisk";
            await Assert.ThrowsAsync<InvalidOperationException>(() => ManualService(db, seed.Requester, Guid.NewGuid()).RequestDeviationDecisionAsync(deviation.PublicId,
                opposite, new() { Comment = "Decisión incompatible", RowVersion = version }));
            await Assert.ThrowsAsync<InvalidOperationException>(() => new AccessReconciliationService(db, PartialUpdateSqlFixture.Audit(db))
                .AssignAccessDeviationAsync(deviation.PublicId, new() { Comment = "Revisar de nuevo", RowVersion = version }));
            var center = new UserNotificationCenterService(db, new ManualActor(seed.Approver));
            var notice = Assert.Single((await center.ListAsync(new() { RequiresAction = true }, false, default)).Items);
            Assert.True(notice.CanApprove); Assert.Equal("Ana Prueba", notice.Event!.Resource);
            Assert.Contains(notice.Event.Facts, x => x.Label == "Cuenta" && x.Value.Contains("uno"));
            Assert.Equal("accessDeviation", notice.Event.PrimaryResource!.Kind);
            var detail = (await center.DetailAsync(notice.Id, default))!;
            Assert.Contains(detail.Resources!, x => x.Kind == "accessDeviation" && x.Id == deviation.PublicId);
            Assert.Contains(detail.Resources!, x => x.Kind == "person" && x.Id == seed.Person.PublicId);
            Assert.Contains(detail.Context!.Changes, x => x.Field == "Estado" && x.After == (operation == "AcceptRisk" ? "Riesgo aceptado" : "Falso positivo"));
            var vote = await db.ApprovalWorkflows.AsNoTracking().SingleAsync(x => x.SourceId == task.PublicId);
            var approval = await new AccessChangeTaskApplicationService(db, new ManualActor(seed.Approver), audit: PartialUpdateSqlFixture.Audit(db))
                .ApproveAsync(task.PublicId, new("Revisado", vote.PublicId));
            Assert.Equal("Applied", Assert.IsType<AccessChangeTaskDto>(approval.Value).ApplicationStatus);
            var saved = await db.AccessDeviations.AsNoTracking().SingleAsync();
            Assert.Equal(operation == "AcceptRisk" ? "AcceptedRisk" : "FalsePositive", saved.Status);
            var resolutionAudit = await db.AuditLogs.SingleAsync(x => x.TargetEntityPublicId == deviation.PublicId
                && x.Action == "AccessDeviation" + saved.Status);
            var reasonContext = OperationReasonContextStorage.Read(resolutionAudit.OperationReasonContextJson)!;
            Assert.Equal("HumanReused", reasonContext.Origin);
            Assert.Equal(seed.Requester.PublicId, reasonContext.AuthorUserId);
            Assert.Equal(seed.Requester.PublicId, reasonContext.InitiatorUserId);
            Assert.Equal(task.PublicId, reasonContext.OriginTaskId);
            Assert.Equal("Revisado", resolutionAudit.Justification);
            Assert.False(await db.ExecutionQueueItems.AnyAsync(x => x.JobType != ExecutionQueueTypes.Notification));
            Assert.Empty(await db.AccessRemediationTasks.ToArrayAsync());
        }
    }
}
