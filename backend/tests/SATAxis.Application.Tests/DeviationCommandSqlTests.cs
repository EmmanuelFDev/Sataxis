using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SATAxis.Api.Controllers;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class DeviationCommandSqlTests
{
    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData("falsepositive", ExecutionOperationTypes.MarkFalsePositive, "acceptrisk", AccessDeviationStatuses.FalsePositive)]
    [InlineData("acceptrisk", ExecutionOperationTypes.AcceptRisk, "falsepositive", AccessDeviationStatuses.AcceptedRisk)]
    public async Task ResolutionCommandsRequireVersionPreserveEvidenceAndCannotReopenResults(
        string command, string operation, string otherCommand, string resolvedStatus)
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        Guid id; byte[] version;
        await using (var db = fixture.CreateContext())
        {
            var deviation = new AccessDeviation { DeviationNumber = "DESV-1", DeviationType = "MissingAccess",
                Status = AccessDeviationStatuses.Open, Description = "Evidencia original" };
            var policy = await db.ActionGovernancePolicies.SingleOrDefaultAsync(x => x.EntityType == nameof(AccessDeviation)
                && x.OperationType == operation && x.Status == GovernancePolicyStatuses.Active);
            if (policy is null)
            {
                policy = new ActionGovernancePolicy { Code = $"PRUEBA-{operation}", Name = "Resolución inmediata de prueba",
                    EntityType = nameof(AccessDeviation), OperationType = operation, Status = GovernancePolicyStatuses.Active };
                db.Add(policy);
            }
            policy.ExecutionMode = ActionExecutionModes.Immediate;
            policy.RequiredApprovalCount = 0;
            policy.ApprovalLevels = [];
            db.Add(deviation); await db.SaveChangesAsync(); id = deviation.PublicId; version = deviation.RowVersion;
        }
        await fixture.StartAsync(provider =>
        {
            var db = provider.GetRequiredService<SataxisDbContext>(); var audit = PartialUpdateSqlFixture.Audit(db);
            var actor = PartialUpdateSqlFixture.CurrentUser();
            var queue = new ExecutionQueueService(db, actor, audit);
            var tasks = new AccessChangeTaskApplicationService(db, actor, audit: audit);
            var effective = new EffectiveAccessCalculationService(db);
            var governance = new AccessGovernancePolicyService(db);
            var recipients = new ApplicationConnectorAccountRecipientAccessService(db, effective, governance, audit, queue,
                modelTasks: tasks, requester: actor);
            var reconciliation = new AccessReconciliationService(db, audit);
            var publicBoundary = new AccessCatalogPublicBoundaryService(db);
            var impact = new AccessImpactService(db, audit, effective, null!);
            var remediation = new AccessRemediationTaskService(db, audit, impact, actor, queue, governance, tasks);
            var manual = new ManualBusinessActionService(db, audit, tasks, remediation, reconciliation, publicBoundary, recipients,
                new ScheduledJobService(db, queue), provider.GetRequiredService<IResourcePermissionEvaluator>());
            return new AccessDeviationsController(reconciliation, publicBoundary, recipients,
                new CrudService<AccessDeviation>(db, audit), null!, manual);
        });
        fixture.SetRole(SysRoleCodes.SuperAdministrator);
        var request = new AccessDeviationActionRequest(Comment: "Revisar evidencia") { RowVersion = version };
        Assert.Equal(HttpStatusCode.BadRequest, await Send("assign", request with { RowVersion = [] }));
        Assert.Equal(HttpStatusCode.BadRequest, await Send("assign", request with { AssignedSysUserPublicId = Guid.NewGuid() }));
        using (var response = await fixture.Client.PostAsJsonAsync($"/api/accessdeviations/{id}/assign", request))
            Assert.True(response.StatusCode == HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.Conflict, await Send(command, request));
        await using (var db = fixture.CreateContext())
        {
            version = (await db.AccessDeviations.SingleAsync(x => x.PublicId == id)).RowVersion;
            await Assert.ThrowsAsync<InvalidOperationException>(() => new AccessReconciliationService(db, new FailingAudit())
                .AcceptRiskAsync(id, request with { RowVersion = version }));
        }
        await using (var db = fixture.CreateContext())
        {
            var current = await db.AccessDeviations.SingleAsync(x => x.PublicId == id);
            Assert.Equal(AccessDeviationStatuses.InReview, current.Status);
            Assert.Equal(version, current.RowVersion);
            Assert.Equal("Evidencia original", current.Description);
            Assert.Single(await db.AuditLogs.ToArrayAsync());
        }
        Assert.Equal(HttpStatusCode.BadRequest, await Send(command, request with { RowVersion = version, DueDate = DateTimeOffset.UtcNow }));
        Assert.Equal(HttpStatusCode.OK, await Send(command, request with { RowVersion = version }));
        await using (var db = fixture.CreateContext()) version = (await db.AccessDeviations.SingleAsync(x => x.PublicId == id)).RowVersion;
        Assert.Equal(HttpStatusCode.OK, await Send(command, request with { RowVersion = version }));
        Assert.Equal(HttpStatusCode.Conflict, await Send(command, request with { RowVersion = version, Comment = "Otro motivo" }));
        Assert.Equal(HttpStatusCode.Conflict, await Send(otherCommand, request with { RowVersion = version }));
        Assert.Equal(HttpStatusCode.Conflict, await Send("assign", request with { RowVersion = version }));
        await using (var db = fixture.CreateContext())
        {
            Assert.Equal(2, await db.AuditLogs.CountAsync());
            Assert.Empty(await db.ExecutionQueueItems.ToArrayAsync());
            var current = await db.AccessDeviations.SingleAsync(x => x.PublicId == id);
            Assert.Equal(version, current.RowVersion);
            Assert.Equal(resolvedStatus, current.Status);
            Assert.Equal("Evidencia original", current.Description);
            Assert.Equal(request.Comment, current.ResolutionNotes);
        }
        Task<HttpStatusCode> Send(string command, AccessDeviationActionRequest body)
            => fixture.SendAsync(HttpMethod.Post, $"/api/accessdeviations/{id}/{command}", JsonSerializer.Serialize(body, new JsonSerializerOptions(JsonSerializerDefaults.Web)));
    }

    private sealed class FailingAudit : IAuditWriter
    {
        public Task WriteAsync(string action, string targetEntityType, Guid? targetEntityPublicId, object? oldValues = null,
            object? newValues = null, string result = "Success", string justification = "", CancellationToken cancellationToken = default,
            string? module = null, string? category = null, string? severity = null, string? eventType = null, string? message = null,
            string? errorCode = null, string? source = null, Guid? sysUserPublicIdOverride = null, string? usernameOverride = null)
            => throw new InvalidOperationException("Fallo simulado de auditoría de la Desviación.");
    }
}
