using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Batch;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class PositionModelApplicationSqlTests
{
    [LiveSqlServerTheory, InlineData(false, false, false), InlineData(false, false, true), InlineData(false, true, false), InlineData(false, true, true),
        InlineData(true, false, false), InlineData(true, false, true), InlineData(true, true, false), InlineData(true, true, true), Trait("Category", "LiveConnector")]
    public async Task UnitActivationRespectsPreviouslyAuthorizedStartsAndEnds(bool legacy, bool additional, bool ending)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync(); await using var db = fixture.CreateContext();
        var seed = await SeedAsync(db); await AssignAsync(db, seed, 0);
        var unit = await db.OrganizationUnits.SingleAsync(x => x.Id == seed.Pairs[0].OrganizationUnitId); unit.Status = "Inactive";
        var boundary = DateTimeOffset.UtcNow.AddSeconds(10);
        if (additional)
        {
            var assignment = await db.PersonOrganizationalAssignments.SingleAsync();
            db.Add(new PersonAdditionalLaborRoleAssignment { PersonId = seed.People[0].Id, LaborRoleId = seed.Roles[4].Id,
                PersonOrganizationalAssignmentId = assignment.Id, ValidFrom = ending ? boundary.AddDays(-1) : boundary, ValidTo = ending ? boundary : null });
        }
        else
        {
            var link = await db.OrganizationUnitPositionLaborRoles.SingleAsync(x => x.OrganizationUnitPositionId == seed.Pairs[0].Id);
            link.ValidFrom = ending ? boundary.AddDays(-1) : boundary; link.ValidTo = ending ? boundary : null;
        }
        await db.SaveChangesAsync(); var tasks = new AccessChangeTaskApplicationService(db, PartialUpdateSqlFixture.CurrentUser());
        if (legacy)
        {
            var before = OrganizationUnitUpdateSnapshot.Capture(unit); var after = before with { Status = "Active" };
            var intent = GovernedProfileUpdateIntent.Describe(before, after, ["status"], OrganizationUnitUpdateSnapshot.PublicPropertyName);
            after = after with { UpdateIntent = intent };
            await tasks.PrepareEntityAsync(new(nameof(OrganizationUnit), unit.Id, ExecutionQueueTypes.AccessModelReconciliation, ExecutionOperationTypes.Activate,
                "Activar Unidad", "Activación de la Unidad", JsonSerializer.Serialize(before), JsonSerializer.Serialize(after), [seed.People[0].Id],
                UpdateIntent: intent, BaseRowVersion: Convert.ToBase64String(before.RowVersion)));
        }
        else await new OrganizationTreeAdministrationService(db, null!, tasks, PartialUpdateSqlFixture.Audit(db)).UpdateAsync("unit", unit.PublicId,
            await FormalUnitRequestAsync(db, seed, status: "Active"));
        var task = await db.ExecutionQueueItems.SingleAsync(); await RunAsync(db, task);
        var wait = boundary - DateTimeOffset.UtcNow; if (wait > TimeSpan.Zero) await Task.Delay(wait + TimeSpan.FromMilliseconds(25));
        var timer = System.Diagnostics.Stopwatch.StartNew();
        await new SoDActivationGuard(db).ExecuteAsync(task.Id, async ct =>
        {
            if (legacy)
            {
                var snapshot = await db.AccessChangeEntitySnapshots.SingleAsync();
                Assert.Equal(UseCaseHttpStatus.Ok, (await Deletions(db).ApplyOrganizationUnitStateChangeByInternalIdAsync(unit.Id, snapshot.AfterJson, task.Id, ct)).Status);
            }
            else await new OrganizationTreeAdministrationService(db, null!, tasks, PartialUpdateSqlFixture.Audit(db)).ApplyModelByInternalTaskIdAsync(task.Id, ct);
            await AssertProgressAsync(fixture, task.Id); return true;
        });
        output.WriteLine($"Activación de Unidad legacy={legacy}, adicional={additional}, vencimiento={ending}, con progreso antes del commit: {timer.Elapsed.TotalMilliseconds:F0} ms.");
        db.ChangeTracker.Clear(); var applied = await db.AccessChangeEntitySnapshots.SingleAsync(); Assert.NotNull(applied.AppliedAt);
        var checkpoint = PolicyAccessReconciliationCheckpoint.Read(applied.ApplicationCheckpointJson)!;
        var scope = checkpoint.PersonScopes[seed.People[0].Id]; Assert.Contains(seed.Permissions[0].Id, scope.GrantTechnicalPermissionIds!);
        Assert.Equal(!ending, scope.GrantTechnicalPermissionIds!.Contains(seed.Permissions[additional ? 4 : 2].Id));
        Assert.Empty(scope.RemovedTechnicalPermissionIds!); Assert.Empty(await db.ApprovalWorkflows.ToArrayAsync());
        Assert.Single(await db.ExecutionQueueItems.ToArrayAsync()); Assert.Equal("Active", (await db.OrganizationUnits.SingleAsync(x => x.Id == unit.Id)).Status);
        if (legacy)
        {
            var appliedAudit = await db.AuditLogs.SingleAsync(x => x.Action == ExecutionOperationTypes.Activate
                && x.TargetEntityPublicId == unit.PublicId);
            Assert.Equal("Activación de la Unidad", appliedAudit.Justification);
            using var reasonContext = JsonDocument.Parse(appliedAudit.OperationReasonContextJson);
            Assert.Equal(task.PublicId.ToString(), reasonContext.RootElement.GetProperty("originTaskId").GetString());
        }
    }
}
