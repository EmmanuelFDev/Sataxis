using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Tests;

public sealed partial class TemporaryPrimaryMovementSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task MovementNowResolvesServerTimeAndStartsWhenTheApprovedTaskIsApplied()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        await using var db = fixture.CreateContext();
        var requester = new SysUser { Username = "prueba.movimiento.ahora", Email = "movimiento.ahora@example.invalid", IsActive = true };
        db.Add(requester);
        await db.SaveChangesAsync();
        var source = await db.PersonOrganizationalAssignments.SingleAsync();
        var clock = new MovementClock(DateTimeOffset.UtcNow);
        var service = Service(db, clock);
        var requestedAt = clock.Now;
        var command = new MovePersonOrganizationalAssignmentRequest(seed.Target, null,
            RowVersion: Convert.ToBase64String(source.RowVersion), Reason: "Traslado ahora", UseCurrentTime: true);
        Assert.Equal(UseCaseHttpStatus.Ok, (await service.PreviewMovementApprovalAsync(source.PublicId, command, requester.PublicId)).Status);
        clock.Now = clock.Now.AddMinutes(20);
        var savedAt = clock.Now;
        Assert.Equal(UseCaseHttpStatus.Created, (await service.MoveAsync(source.PublicId, command)).Status);
        Assert.Null((await db.PersonOrganizationalAssignments.AsNoTracking().SingleAsync()).ValidTo);
        var taskId = await RunningAsync(db, ExecutionOperationTypes.Move);
        clock.Now = clock.Now.AddMinutes(30);
        Assert.Equal(UseCaseHttpStatus.Ok, (await service.ApplyMovementByInternalIdAsync(source.Id, taskId)).Status);
        var movement = await db.PersonOrganizationalMovements.SingleAsync();
        Assert.Equal(savedAt, movement.RequestedStartAt);
        Assert.NotEqual(requestedAt, movement.RequestedStartAt);
        Assert.Equal(clock.Now, (await db.PersonOrganizationalAssignments.SingleAsync(row => row.Id == movement.SourceAssignmentId)).ValidTo);
        Assert.Equal(clock.Now, (await db.PersonOrganizationalAssignments.SingleAsync(row => row.Id == movement.TargetAssignmentId)).ValidFrom);
    }

    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    public async Task MovementRejectsMissingContradictoryOrExpiredScheduling(bool useCurrentTime, bool includesDate)
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        await using var db = fixture.CreateContext();
        var requester = new SysUser { Username = "prueba.movimiento.ahora", Email = "movimiento.ahora@example.invalid", IsActive = true };
        db.Add(requester);
        await db.SaveChangesAsync();
        var source = await db.PersonOrganizationalAssignments.SingleAsync();
        var clock = new MovementClock(DateTimeOffset.UtcNow);
        var command = new MovePersonOrganizationalAssignmentRequest(seed.Target,
            includesDate ? clock.Now.AddMinutes(-5) : null,
            RowVersion: Convert.ToBase64String(source.RowVersion), Reason: "Fecha inválida", UseCurrentTime: useCurrentTime);
        Assert.Equal(UseCaseHttpStatus.BadRequest, (await Service(db, clock).PreviewMovementApprovalAsync(source.PublicId, command, requester.PublicId)).Status);
        Assert.Equal(UseCaseHttpStatus.BadRequest, (await Service(db, clock).MoveAsync(source.PublicId, command)).Status);
        Assert.Empty(await db.ExecutionQueueItems.ToArrayAsync());
        Assert.Null((await db.PersonOrganizationalAssignments.AsNoTracking().SingleAsync()).ValidTo);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task MovementNowRejectsAnExpiredTemporaryReturn()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        await using var db = fixture.CreateContext();
        var requester = new SysUser { Username = "prueba.movimiento.ahora", Email = "movimiento.ahora@example.invalid", IsActive = true };
        db.Add(requester);
        await db.SaveChangesAsync();
        var source = await db.PersonOrganizationalAssignments.SingleAsync();
        var clock = new MovementClock(DateTimeOffset.UtcNow);
        var command = new MovePersonOrganizationalAssignmentRequest(seed.Target, null, true, clock.Now.AddMinutes(5),
            Convert.ToBase64String(source.RowVersion), "Traslado temporal ahora", UseCurrentTime: true);
        Assert.Equal(UseCaseHttpStatus.Ok, (await Service(db, clock).PreviewMovementApprovalAsync(source.PublicId, command, requester.PublicId)).Status);
        clock.Now = clock.Now.AddMinutes(10);
        Assert.Equal(UseCaseHttpStatus.BadRequest, (await Service(db, clock).MoveAsync(source.PublicId, command)).Status);
        Assert.Empty(await db.ExecutionQueueItems.ToArrayAsync());
    }

    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task MovementNowKeepsAccountDecisionsAcrossElapsedTimeButRevalidatesChangedCandidates(bool changeCandidate)
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedRecipientMovementAsync(fixture, applyMovement: false, directTarget: true);
        await using var db = fixture.CreateContext();
        var requester = new SysUser { Username = "prueba.movimiento.ahora", Email = "movimiento.ahora@example.invalid", IsActive = true };
        db.Add(requester);
        await db.SaveChangesAsync();
        var source = await db.PersonOrganizationalAssignments.SingleAsync();
        var targetId = await db.OrganizationUnitPositions.Where(row => row.Id == seed.Target.OrganizationUnitPositionId)
            .Select(row => row.PublicId).SingleAsync();
        var clock = new MovementClock(DateTimeOffset.UtcNow);
        var service = Service(db, clock);
        var command = new MovePersonOrganizationalAssignmentRequest(targetId, null,
            RowVersion: Convert.ToBase64String(source.RowVersion), Reason: "Ahora con Cuenta existente", UseCurrentTime: true);
        var preview = await service.PreviewMovementApprovalAsync(source.PublicId, command, requester.PublicId);
        Assert.Equal(UseCaseHttpStatus.Ok, preview.Status);
        var requirement = Assert.Single(Assert.IsType<ApprovalPreviewDto>(preview.Value).LogicalAccountRequirements!);
        Assert.Equal(LogicalAccountRequirementStatus.ReusableAccount, requirement.Status);
        clock.Now = clock.Now.AddMinutes(25);
        if (changeCandidate)
        {
            (await db.Accounts.SingleAsync()).Status = "Inactive";
            await db.SaveChangesAsync();
        }
        var decision = new LogicalAccountRequirementDecision(requirement.ApplicationId, requirement.ConnectorId,
            requirement.IsReturn, requirement.PreviewVersion, LogicalAccountDecisionMode.Reuse,
            ExistingAccountId: requirement.ReusableAccountId);
        var saved = await service.MoveAsync(source.PublicId, command with { LogicalAccountDecisions = [decision] });
        Assert.Equal(changeCandidate ? UseCaseHttpStatus.Conflict : UseCaseHttpStatus.Created, saved.Status);
        Assert.Null((await db.PersonOrganizationalAssignments.AsNoTracking().SingleAsync()).ValidTo);
    }
}
