using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SATAxis.Api.Controllers;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Common;
using SATAxis.Application.Matrices;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class MatrixFieldCommandSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public async Task FieldAdditionAndTemplateDescriptionKeepBothVotesInEitherOrder()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var seed = fixture.CreateContext();
        var role = new SysRole { Code = SysRoleCodes.SuperAdministrator, Name = "Administrador", IsActive = true };
        var requester = new SysUser { Username = "solicitante", Email = "solicitante@example.invalid", IsActive = true };
        var approver = new SysUser { Username = "aprobador", Email = "aprobador@example.invalid", IsActive = true };
        var template = new MatrixTemplate { Code = "P195", Name = "Prueba de Campos", MatrixType = "ByUser" };
        seed.AddRange(role, requester, approver, template, new SystemParameter { Key = "SystemTimeZoneId", Value = "UTC" });
        await seed.SaveChangesAsync();
        seed.AddRange(new SysUserRole { SysUserId = requester.Id, SysRoleId = role.Id },
            new SysUserRole { SysUserId = approver.Id, SysRoleId = role.Id },
            new MatrixTemplateField { MatrixTemplateId = template.Id, InternalName = "base", DisplayName = "Base" },
            new ActionGovernancePolicy { Code = "P195", Name = "Cambios de Plantilla", EntityType = nameof(MatrixTemplate),
                OperationType = ExecutionOperationTypes.UpdateAttributes, ExecutionMode = ActionExecutionModes.Governed,
                Status = GovernancePolicyStatuses.Active, RequiredApprovalCount = 1, ApprovalLevels = [new() { UserId = approver.PublicId }] });
        await seed.SaveChangesAsync();

        foreach (var fieldsFirst in new[] { true, false })
        {
            var field = fieldsFirst ? "primero" : "segundo";
            var current = (await Service(seed).GetDefinitionAsync(template.PublicId))!;
            var request = PutMatrixTemplateRequest.From(current);
            async Task<Guid?> Submit(bool add, bool conflict = false)
            {
                await using var db = fixture.CreateContext();
                var service = Service(db);
                if (add)
                {
                    var result = await service.AddFieldAsync(template.PublicId, new(template.PublicId, field, field, "Text", false, fieldsFirst ? 2 : 3, "")
                        { RowVersion = request.RowVersion, OperationReason = "Agregar Campo de prueba" });
                    return Check(result.Status, result.Error, result.Value?.GovernedTask);
                }
                var edit = await service.SaveDefinitionAsync(template.PublicId,
                    request.ToSaveRequest() with { Description = field, OperationReason = "Aclarar descripción" }, request);
                return Check(edit.Status, edit.Error, edit.Value?.GovernedTask);

                Guid? Check(OperationStatus status, string? error, AccessChangeTaskDto? task)
                {
                    Assert.True(status == (conflict ? OperationStatus.Conflict : OperationStatus.Success), $"{status}: {error}");
                    if (conflict) { Assert.Null(task); return null; }
                    Assert.Equal("PendingApproval", task!.ApplicationStatus);
                    return task.Id;
                }
            }

            var first = (await Submit(fieldsFirst))!.Value;
            var second = (await Submit(!fieldsFirst))!.Value;
            await Submit(true, conflict: true);
            await Submit(false, conflict: true);
            foreach (var id in new[] { second, first })
            {
                await using var db = fixture.CreateContext();
                var flow = await db.ApprovalWorkflows.SingleAsync(x => x.SourceId == id);
                var votes = new AccessChangeTaskApplicationService(db, new LocalModelChangeTestActor(approver), audit: PartialUpdateSqlFixture.Audit(db));
                var result = await votes.ApproveAsync(id, new("Revisión independiente", flow.PublicId));
                Assert.Equal("Applied", Assert.IsType<AccessChangeTaskDto>(result.Value).ApplicationStatus);
            }
            var saved = (await Service(seed).GetDefinitionAsync(template.PublicId))!;
            Assert.Equal(field, saved.Description);
            Assert.Equal(current.Fields.Count + 1, saved.Fields.Count);
            Assert.Contains(saved.Fields, item => item.InternalName == field);
            Assert.All(current.Fields, original => Assert.Contains(original, saved.Fields));
        }
        Assert.Equal(4, await seed.ModelChangeAttempts.CountAsync(x => x.Result == "Applied"));
        Assert.Equal(4, await seed.ApprovalWorkflowDecisions.CountAsync());
        Assert.False(await seed.ExecutionQueueItems.AnyAsync());

        MatrixTemplateApplicationService Service(SataxisDbContext db)
        {
            var audit = PartialUpdateSqlFixture.Audit(db);
            var actor = new LocalModelChangeTestActor(requester).ForSubmission();
            return new(db, new MatrixPublicBoundaryService(db), new AccessChangeTaskApplicationService(db, actor, audit: audit), audit);
        }
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task FieldCommandRequiresItsParentVersionAndAuditsAtomically()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        Guid id; byte[] version;
        LocalModelChangeTestActor actor;
        await using (var db = fixture.CreateContext())
        {
            await ExplicitGovernanceTestPolicies.ImmediateAsync(db, nameof(MatrixTemplate));
            actor = await LocalModelChangeTestActor.CreateAsync(db);
            var template = new MatrixTemplate { Code = "PLANTILLA", Name = "Plantilla de prueba", MatrixType = "ByUser" };
            db.Add(template); await db.SaveChangesAsync(); id = template.PublicId; version = template.RowVersion;
        }
        await fixture.StartAsync(provider =>
        {
            var db = provider.GetRequiredService<SataxisDbContext>();
            var boundary = new MatrixPublicBoundaryService(db);
            return new MatrixTemplatesController(new CrudService<MatrixTemplate>(db, PartialUpdateSqlFixture.Audit(db)),
                Service(db), boundary, null!);
        });
        fixture.SetRole(SysRoleCodes.SuperAdministrator);
        var request = new SaveMatrixTemplateFieldRequest(id, "campo", "Campo", "Text", false, 1, "Prueba") { RowVersion = version };
        var route = $"/api/matrixtemplates/{id}/fields";
        Assert.Equal(HttpStatusCode.NotFound, await Send(request with { MatrixTemplateId = Guid.NewGuid() }));
        Assert.Equal(HttpStatusCode.NotFound, await Send(request with { RowVersion = [] }));
        Assert.Equal(HttpStatusCode.NotFound, await Send(request));
        // El controlador está deshabilitado; el contrato interno conserva versión y atomicidad.
        Assert.Equal(OperationStatus.ValidationError, await Apply(request with { MatrixTemplateId = Guid.NewGuid() }));
        Assert.Equal(OperationStatus.ValidationError, await Apply(request with { RowVersion = [] }));
        Assert.Equal(OperationStatus.Success, await Apply(request));
        Assert.Equal(OperationStatus.Conflict, await Apply(request with { InternalName = "otro" }));
        await using (var db = fixture.CreateContext())
        {
            var template = await db.MatrixTemplates.SingleAsync(x => x.PublicId == id);
            Assert.NotEqual(version, template.RowVersion);
            version = template.RowVersion.ToArray();
            Assert.Single(await db.MatrixTemplateFields.ToArrayAsync());
            var history = await db.ModelChangeRequests.SingleAsync();
            Assert.Equal("Applied", history.Status);
            Assert.Null(history.ExecutionQueueItemId);
            var auditCount = await db.AuditLogs.CountAsync();
            Assert.True(auditCount > 0);
            await Assert.ThrowsAsync<InvalidOperationException>(() => Service(db, new FailingAudit()).AddFieldAsync(id,
                    request with { RowVersion = version, InternalName = "rollback" }));
            Assert.Equal(auditCount, await db.AuditLogs.CountAsync());
        }
        await using (var db = fixture.CreateContext())
        {
            Assert.Equal(version, (await db.MatrixTemplates.SingleAsync(x => x.PublicId == id)).RowVersion);
            Assert.Single(await db.MatrixTemplateFields.ToArrayAsync());
            Assert.Single(await db.ModelChangeRequests.ToArrayAsync());
        }
        Task<HttpStatusCode> Send(SaveMatrixTemplateFieldRequest body) => fixture.SendAsync(HttpMethod.Post, route, JsonSerializer.Serialize(body, new JsonSerializerOptions(JsonSerializerDefaults.Web)));
        async Task<OperationStatus> Apply(SaveMatrixTemplateFieldRequest body)
        {
            await using var db = fixture.CreateContext();
            return (await Service(db).AddFieldAsync(id, body)).Status;
        }
        MatrixTemplateApplicationService Service(SataxisDbContext db, IAuditWriter? writer = null)
        {
            var audit = writer ?? PartialUpdateSqlFixture.Audit(db);
            return new(db, new MatrixPublicBoundaryService(db), new AccessChangeTaskApplicationService(db, actor.ForSubmission(), audit: audit), audit);
        }
    }

    private sealed class FailingAudit : IAuditWriter
    {
        public Task WriteAsync(string action, string targetEntityType, Guid? targetEntityPublicId, object? oldValues = null,
            object? newValues = null, string result = "Success", string justification = "", CancellationToken cancellationToken = default,
            string? module = null, string? category = null, string? severity = null, string? eventType = null, string? message = null,
            string? errorCode = null, string? source = null, Guid? sysUserPublicIdOverride = null, string? usernameOverride = null)
            => throw new InvalidOperationException("Fallo simulado de auditoría del Campo.");
    }
}
