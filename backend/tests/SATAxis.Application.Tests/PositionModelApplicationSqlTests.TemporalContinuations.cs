using System.Data;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class PositionModelApplicationSqlTests
{
    public static IEnumerable<object[]> ContinuedFormalModels() =>
        from kind in new[] { "Position", "Unit", "LegacyUnit" }
        from activating in new[] { false, true }
        from continuedBefore in new[] { false, true }
        select new object[] { kind, activating, continuedBefore };

    [LiveSqlServerTheory, MemberData(nameof(ContinuedFormalModels)), Trait("Category", "LiveConnector")]
    public async Task FormalStateKeepsBoundRolesAcrossAuthorizedContinuationsAndFreezesItsRetry(
        string kind, bool activating, bool continuedBefore)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync(); await using var db = fixture.CreateContext();
        var seed = await SeedAsync(db); await AssignAsync(db, seed, 0);
        var source = await db.PersonOrganizationalAssignments.SingleAsync();
        db.Add(new PersonAdditionalLaborRoleAssignment { PersonId = source.PersonId, PersonOrganizationalAssignmentId = source.Id,
            LaborRoleId = seed.Roles[1].Id, ValidFrom = DateTimeOffset.UtcNow.AddDays(-4) });
        var unit = await db.OrganizationUnits.SingleAsync(x => x.Id == seed.Pairs[0].OrganizationUnitId);
        if (kind == "Position") seed.Position.Status = activating ? "Inactive" : "Active";
        else unit.Status = activating ? "Inactive" : "Active";
        await db.SaveChangesAsync();
        if (continuedBefore) await ContinueFormalPeriodAsync(db, source);
        var task = await PrepareContinuedFormalStateAsync(db, seed, kind, activating); await RunAsync(db, task);
        if (!continuedBefore) await ContinueFormalPeriodAsync(db, source);
        var timer = System.Diagnostics.Stopwatch.StartNew();
        await SataxisEfTransaction.ExecuteAsync(db, async ct =>
        {
            if (activating) await new SoDActivationGuard(db).ExecuteAsync(task.Id, async token =>
                { await ApplyContinuedFormalStateAsync(db, task, kind, token); return true; }, ct);
            else await ApplyContinuedFormalStateAsync(db, task, kind, ct);
            await AssertProgressAsync(fixture, task.Id); return true;
        }, isolationLevel: IsolationLevel.Serializable);
        output.WriteLine($"Continuidad {kind}, activar={activating}, previa={continuedBefore}, con heartbeat/progreso antes del commit: {timer.Elapsed.TotalMilliseconds:F0} ms.");
        db.ChangeTracker.Clear(); var snapshot = await db.AccessChangeEntitySnapshots.SingleAsync(); Assert.NotNull(snapshot.AppliedAt);
        var frozen = snapshot.ApplicationCheckpointJson;
        var checkpoint = PolicyAccessReconciliationCheckpoint.Read(frozen)!;
        var scope = checkpoint.PersonScopes[seed.People[0].Id];
        Assert.Equal(new[] { seed.Permissions[0].Id, seed.Permissions[1].Id, seed.Permissions[2].Id }.Order(), scope.TechnicalPermissionIds.Order());
        Assert.Equal(scope.TechnicalPermissionIds.Order(), (activating ? scope.GrantTechnicalPermissionIds! : scope.RemovedTechnicalPermissionIds!).Order());
        Assert.Empty(activating ? scope.RemovedTechnicalPermissionIds! : scope.GrantTechnicalPermissionIds!);
        Assert.DoesNotContain(seed.Permissions[4].Id, scope.TechnicalPermissionIds);
        await AssignAsync(db, seed, 1);
        await ApplyContinuedFormalStateAsync(db, task, kind, CancellationToken.None);
        db.ChangeTracker.Clear(); Assert.Equal(frozen, (await db.AccessChangeEntitySnapshots.SingleAsync()).ApplicationCheckpointJson);
        Assert.Empty(await db.ApprovalWorkflows.ToArrayAsync());
        var notice = Assert.Single(await db.NotificationOccurrences.Where(notice => notice.SourceType == "Catalog" && notice.SourceId == task.PublicId).ToArrayAsync());
        Assert.Equal("ProcessStarted", notice.Kind);
    }

    [LiveSqlServerTheory, InlineData(false), InlineData(true), Trait("Category", "LiveConnector")]
    public async Task UnitCannotRemoveAPositionWhoseContinuationIsCurrentOrFuture(bool future)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync(); await using var db = fixture.CreateContext();
        var seed = await SeedAsync(db); await AssignAsync(db, seed, 0);
        var source = await db.PersonOrganizationalAssignments.SingleAsync();
        await ContinueFormalPeriodAsync(db, source, future);
        var unit = await db.OrganizationUnits.SingleAsync(x => x.Id == seed.Pairs[0].OrganizationUnitId);
        var command = (await FormalUnitRequestAsync(db, seed)) with
        { Positions = [], PositionVersions = [new(seed.Pairs[0].PublicId, seed.Pairs[0].RowVersion)] };
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => new OrganizationTreeAdministrationService(db, null!,
            new AccessChangeTaskApplicationService(db, PartialUpdateSqlFixture.CurrentUser()), PartialUpdateSqlFixture.Audit(db))
            .UpdateAsync("unit", unit.PublicId, command));
        Assert.Contains("asignaciones", error.Message); Assert.Empty(await db.ExecutionQueueItems.ToArrayAsync());
        Assert.True(await db.OrganizationUnitPositions.AnyAsync(x => x.Id == seed.Pairs[0].Id));
    }

    [LiveSqlServerTheory, InlineData("OtherPair"), InlineData("OtherPerson"), InlineData("Deleted"), InlineData("Cycle"), Trait("Category", "LiveConnector")]
    public async Task FormalContinuationNeverInheritsAnUnrelatedOrDeletedSource(string change)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync(); await using var db = fixture.CreateContext();
        var seed = await SeedAsync(db); await AssignAsync(db, seed, 0); var source = await db.PersonOrganizationalAssignments.SingleAsync();
        db.Add(new PersonAdditionalLaborRoleAssignment { PersonId = source.PersonId, PersonOrganizationalAssignmentId = source.Id, LaborRoleId = seed.Roles[1].Id });
        await db.SaveChangesAsync(); var task = await PrepareContinuedFormalStateAsync(db, seed, "Position", false); await RunAsync(db, task);
        var continuation = await ContinueFormalPeriodAsync(db, source);
        if (change == "OtherPair") source.OrganizationUnitPositionId = seed.Pairs[1].Id;
        else if (change == "OtherPerson") source.PersonId = seed.People[1].Id;
        else if (change == "Deleted") source.IsDeleted = true;
        else source.ContinuationOfAssignmentId = continuation.Id;
        await db.SaveChangesAsync();
        if (change == "Cycle")
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() => Models(db).ApplyProposedModelByInternalTaskIdAsync(task.Id));
            db.ChangeTracker.Clear(); Assert.Null((await db.AccessChangeEntitySnapshots.SingleAsync()).AppliedAt);
            Assert.Equal("Active", (await db.Positions.SingleAsync()).Status); return;
        }
        await Models(db).ApplyProposedModelByInternalTaskIdAsync(task.Id); db.ChangeTracker.Clear();
        var scope = PolicyAccessReconciliationCheckpoint.Read((await db.AccessChangeEntitySnapshots.SingleAsync()).ApplicationCheckpointJson)!.PersonScopes[seed.People[0].Id];
        Assert.DoesNotContain(seed.Permissions[1].Id, scope.TechnicalPermissionIds);
        Assert.Contains(seed.Permissions[0].Id, scope.RemovedTechnicalPermissionIds!);
    }

    private static async Task<PersonOrganizationalAssignment> ContinueFormalPeriodAsync(SataxisDbContext db,
        PersonOrganizationalAssignment source, bool future = false)
    {
        var boundary = DateTimeOffset.UtcNow.AddHours(future ? 1 : -1); source.ValidTo = boundary;
        source.ClosureReason = PersonOrganizationalAssignmentClosureReasons.Movement;
        var continuation = new PersonOrganizationalAssignment { PersonId = source.PersonId, OrganizationUnitPositionId = source.OrganizationUnitPositionId,
            ValidFrom = boundary, ContinuationOfAssignmentId = source.Id, IsPrimary = source.IsPrimary };
        db.Add(continuation); await db.SaveChangesAsync(); return continuation;
    }

    private static async Task<ExecutionQueueItem> PrepareContinuedFormalStateAsync(SataxisDbContext db, Seed seed, string kind, bool activating)
    {
        var status = activating ? "Active" : "Inactive";
        var tasks = new AccessChangeTaskApplicationService(db, PartialUpdateSqlFixture.CurrentUser());
        if (kind == "Position")
        {
            var current = (await Models(db).GetAsync(seed.Position.PublicId))!;
            await Models(db).SaveAsync(current.Id, new(current.Code, current.Name, current.Description, current.Criticality,
                status, current.LaborRoles.Select(x => x.Id).ToArray(), current.RowVersion, "Cambio con continuidad autorizada"));
        }
        else
        {
            var unit = await db.OrganizationUnits.SingleAsync(x => x.Id == seed.Pairs[0].OrganizationUnitId);
            if (kind == "Unit") await new OrganizationTreeAdministrationService(db, null!, tasks, PartialUpdateSqlFixture.Audit(db))
                .UpdateAsync("unit", unit.PublicId, await FormalUnitRequestAsync(db, seed, status: status));
            else
            {
                var before = OrganizationUnitUpdateSnapshot.Capture(unit); var after = before with { Status = status };
                var intent = GovernedProfileUpdateIntent.Describe(before, after, ["status"], OrganizationUnitUpdateSnapshot.PublicPropertyName);
                after = after with { UpdateIntent = intent };
                await tasks.PrepareEntityAsync(new(nameof(OrganizationUnit), unit.Id, ExecutionQueueTypes.AccessModelReconciliation,
                    activating ? ExecutionOperationTypes.Activate : ExecutionOperationTypes.Deactivate,
                    "Cambiar estado de Unidad", "Continuidad autorizada", JsonSerializer.Serialize(before), JsonSerializer.Serialize(after), [seed.People[0].Id],
                    UpdateIntent: intent, BaseRowVersion: Convert.ToBase64String(before.RowVersion)));
            }
        }
        return await db.ExecutionQueueItems.SingleAsync();
    }

    private static async Task ApplyContinuedFormalStateAsync(SataxisDbContext db, ExecutionQueueItem task, string kind, CancellationToken ct)
    {
        if (kind == "Position") await Models(db).ApplyProposedModelByInternalTaskIdAsync(task.Id, ct);
        else if (kind == "Unit") await new OrganizationTreeAdministrationService(db, null!,
            new AccessChangeTaskApplicationService(db, PartialUpdateSqlFixture.CurrentUser()), PartialUpdateSqlFixture.Audit(db))
            .ApplyModelByInternalTaskIdAsync(task.Id, ct);
        else
        {
            var snapshot = await db.AccessChangeEntitySnapshots.SingleAsync(x => x.ExecutionQueueItemId == task.Id, ct);
            Assert.Equal(UseCaseHttpStatus.Ok, (await Deletions(db).ApplyOrganizationUnitStateChangeByInternalIdAsync(task.EntityId!.Value, snapshot.AfterJson, task.Id, ct)).Status);
        }
    }
}
