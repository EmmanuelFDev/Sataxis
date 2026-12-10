using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class PersonOrganizationalAssignmentExpirationTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("oversize")]
    public async Task ManualOrganizationalActionsApplyReasonModeWithoutCreatingWork(string? value)
    {
        var reason = value == "oversize" ? new string('x', 4001) : value;
        await using var db = CreateDatabase();
        var service = new PersonOrganizationalAssignmentLifecycleService(db, new NoOpAuditWriter(),
            new AccessChangeTaskApplicationService(db, new TestCurrentSysUserService()));
        var id = Guid.NewGuid();
        var at = DateTimeOffset.UtcNow.AddHours(1);
        var expected = value == "oversize" ? UseCaseHttpStatus.BadRequest : UseCaseHttpStatus.NotFound;
        Assert.Equal(expected, (await service.MoveAsync(id, new(id, at, Reason: reason))).Status);
        Assert.Equal(expected, (await service.CloseAsync(id, new(at, reason))).Status);
        Assert.Equal(expected, (await service.MakePrimaryAsync(id, new(at, reason))).Status);
        Assert.Equal(expected, (await service.CancelFutureAsync(id, new(reason))).Status);
        Assert.Equal(expected, (await service.CancelMovementAsync(id, new("version", reason!))).Status);
        Assert.Equal(expected, (await service.CancelClosureAsync(id, new("version", reason!))).Status);
        Assert.Empty(await db.ExecutionQueueItems.ToArrayAsync());
        Assert.Empty(await db.PersonOrganizationalAssignments.ToArrayAsync());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ImmediateCloseAndPrimaryChangePreserveUserReasonInQueueAndAudit(bool makePrimary)
    {
        await using var db = CreateDatabase();
        var person = new Person { EmployeeNumber = "MOTIVO", FirstName = "Prueba", LastName = "Motivo" };
        var unit = new OrganizationUnit { Code = "U-MOTIVO", Name = "Unidad", OrganizationUnitTypeId = 1 };
        var position = new Position { Code = "P-MOTIVO", Name = "Posición" };
        db.AddRange(person, unit, position);
        await db.SaveChangesAsync();
        var pair = new OrganizationUnitPosition { OrganizationUnitId = unit.Id, PositionId = position.Id };
        db.Add(pair);
        await db.SaveChangesAsync();
        var assignment = new PersonOrganizationalAssignment { PersonId = person.Id,
            OrganizationUnitPositionId = pair.Id, IsPrimary = !makePrimary,
            ValidFrom = DateTimeOffset.UtcNow.AddDays(-10), RowVersion = new byte[8] };
        db.Add(assignment);
        db.ActionGovernancePolicies.Add(new ActionGovernancePolicy { Code = "motivo-inmediato", Name = "Prueba inmediata",
            EntityType = nameof(PersonOrganizationalAssignment), OperationType = ExecutionOperationTypes.Delete,
            ExecutionMode = ActionExecutionModes.Immediate, RequiredApprovalCount = 0, Status = GovernancePolicyStatuses.Active });
        await db.SaveChangesAsync();
        await ExplicitGovernanceTestPolicies.ImmediateAsync(db, nameof(PersonOrganizationalAssignment));
        var audit = new NoOpAuditWriter();
        var service = new PersonOrganizationalAssignmentLifecycleService(db, audit,
            new AccessChangeTaskApplicationService(db, new TestCurrentSysUserService()));
        var at = DateTimeOffset.UtcNow.AddHours(1);
        using var authority = makePrimary ? new SATAxis.Infrastructure.Operations.PersonDefinitionExecution(db, person.Id, applying: true) : null;
        var response = makePrimary ? await service.MakePrimaryAsync(assignment.PublicId, new(at, "  Cambio solicitado\npor el responsable  "))
            : await service.CloseAsync(assignment.PublicId, new(at, "  Cambio solicitado\npor el responsable  "));
        Assert.Equal(makePrimary ? UseCaseHttpStatus.Ok : UseCaseHttpStatus.Created, response.Status);
        var root = await db.ExecutionQueueItems.SingleAsync();
        if (!makePrimary)
        {
            root.Status = ExecutionQueueStatuses.Running;
            await db.SaveChangesAsync();
            await service.ApplyCloseByInternalIdAsync(assignment.Id, at, root.Id);
        }
        using var payload = JsonDocument.Parse(root.PayloadJson);
        Assert.Equal("Cambio solicitado\npor el responsable", payload.RootElement.GetProperty("reason").GetString());
        using var values = JsonDocument.Parse(JsonSerializer.Serialize(audit.LastNewValues));
        Assert.Equal("Cambio solicitado\npor el responsable", values.RootElement.GetProperty("reason").GetString());
    }
}
