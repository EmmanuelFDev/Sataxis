using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SATAxis.Api.Controllers;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Application.Tests;

public sealed partial class TemporaryPrimaryMovementSqlTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FutureCancellationHttpValidatesReasonAndPreservesItThroughExecution(bool immediate)
    {
        await using var fixture = new PartialUpdateSqlFixture
        {
            ConfigureServices = services => services.PostConfigure<ApiBehaviorOptions>(options =>
                // Este contrato no es PutRequest/PatchRequest: conservar, como la API,
                // las validaciones del modelo en lugar del normalizador de ediciones.
                options.InvalidModelStateResponseFactory = context =>
                    new BadRequestObjectResult(new ValidationProblemDetails(context.ModelState)
                    {
                        Title = "La solicitud contiene datos inválidos.", Status = 400
                    }))
        };
        await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        Guid assignmentId;
        await using (var db = fixture.CreateContext())
        {
            db.Add(new SystemParameter
            {
                Key = GovernanceParameterKeys.OperationReasonMode,
                Value = nameof(OperationReasonMode.Required)
            });
            var assignment = new PersonOrganizationalAssignment
            {
                PersonId = (await db.Persons.SingleAsync()).Id,
                OrganizationUnitPositionId = (await db.OrganizationUnitPositions.SingleAsync(x => x.PublicId == seed.Target)).Id,
                IsPrimary = false, ValidFrom = DateTimeOffset.UtcNow.AddDays(2),
                ValidTo = DateTimeOffset.UtcNow.AddDays(3), AssignmentSource = "Manual"
            };
            db.Add(assignment);
            if (immediate)
                db.Add(new ActionGovernancePolicy
                {
                    Code = "QA-CANCEL-HTTP", Name = "Cancelación inmediata de prueba",
                    EntityType = nameof(Person), OperationType = ExecutionOperationTypes.RemoveOrganizationalAssignment,
                    ExecutionMode = ActionExecutionModes.Immediate, Status = GovernancePolicyStatuses.Active
                });
            await db.SaveChangesAsync();
            assignmentId = assignment.PublicId;
        }
        await fixture.StartAsync(provider => new PersonOrganizationalAssignmentsController(
            Service(provider.GetRequiredService<SataxisDbContext>()), null!, null!));
        fixture.SetRole(SysRoleCodes.SuperAdministrator);
        var route = $"/api/personorganizationalassignments/{assignmentId}/cancel";
        foreach (var reason in new string?[] { null, "", "   ", new('x', OperationReasonRules.MaximumLength + 1) })
        {
            Assert.Equal(HttpStatusCode.BadRequest, await fixture.SendAsync(HttpMethod.Post, route, JsonSerializer.Serialize(new { reason })));
            Assert.True(fixture.LastResponseBody.Contains(reason?.Length > OperationReasonRules.MaximumLength
                ? OperationReasonRules.MaximumLength.ToString()
                : "Debe indicar un motivo."), fixture.LastResponseBody);
            Assert.DoesNotContain("validation metadata", fixture.LastResponseBody);
        }
        Assert.Equal(HttpStatusCode.BadRequest, await fixture.SendAsync(HttpMethod.Post, route, "{}"));
        await using (var check = fixture.CreateContext())
        {
            Assert.True(await check.PersonOrganizationalAssignments.AnyAsync(x => x.PublicId == assignmentId));
            Assert.Empty(await check.ExecutionQueueItems.ToArrayAsync());
        }
        const string validReason = "Se canceló la cobertura temporal.\nSe conserva el puesto principal.";
        var status = await fixture.SendAsync(HttpMethod.Post, route, JsonSerializer.Serialize(new { reason = validReason }));
        Assert.True(status == (immediate ? HttpStatusCode.OK : HttpStatusCode.Created), fixture.LastResponseBody);
        await using (var db = fixture.CreateContext())
        {
            if (!immediate)
            {
                var task = await db.ExecutionQueueItems.SingleAsync();
                using var payload = JsonDocument.Parse(task.PayloadJson);
                Assert.Equal(validReason, payload.RootElement.GetProperty("reason").GetString());
                task.Status = ExecutionQueueStatuses.Running;
                await db.SaveChangesAsync();
                Assert.Equal(UseCaseHttpStatus.Ok,
                    (await Service(db).ApplyCancelFutureByInternalIdAsync(task.EntityId!.Value, task.Id)).Status);
            }
        }
        await using var verify = fixture.CreateContext();
        Assert.False(await verify.PersonOrganizationalAssignments.IgnoreQueryFilters().AnyAsync(x => x.PublicId == assignmentId));
        var original = Assert.Single(await verify.PersonOrganizationalAssignments.ToArrayAsync());
        Assert.True(original.IsPrimary);
        Assert.Null(original.ValidTo);
        var audit = await verify.AuditLogs.SingleAsync(x => x.TargetEntityPublicId == assignmentId && x.Action == "Delete");
        using var values = JsonDocument.Parse(audit.NewValuesJson);
        Assert.Equal(validReason, values.RootElement.GetProperty("reason").GetString());
    }
}
