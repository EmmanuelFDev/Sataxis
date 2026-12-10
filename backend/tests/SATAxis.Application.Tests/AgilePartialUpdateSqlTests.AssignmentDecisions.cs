using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Agile;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class AgilePartialUpdateSqlTests
{
    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData("AssignRelation", false), InlineData("AssignRelation", true)]
    [InlineData("UpdateAttributes", false), InlineData("UpdateAttributes", true)]
    [InlineData("RemoveRelation", false), InlineData("RemoveRelation", true)]
    public async Task AgileAssignmentCommandNotifiesItsOwnApproverAndWaitsForTheExactDecision(string operation, bool approve)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync(); var seeds = await SeedAsync(fixture);
        await RegistrationSeedAsync(fixture, seeds, "Configuration", false);
        await using var db = fixture.CreateContext(); var (requester, approver) = await DecisionActorsAsync(db);
        var person = await db.Persons.OrderBy(x => x.Id).FirstAsync(); var chapter = seeds.Single(x => x.Kind == "Chapter");
        var role = seeds.Single(x => x.Kind == "Role"); var start = DateTimeOffset.UtcNow.AddMonths(-1); var end = DateTimeOffset.UtcNow.AddYears(1);
        PersonAgileRoleAssignment? original = null;
        if (operation != "AssignRelation")
        {
            original = new() { PersonId = person.Id, StructureType = "Chapter", ChapterId = chapter.Id, AgileRoleId = role.Id,
                Status = "Activo", AssignmentMode = "Temporal", StartDate = start, EndDate = end };
            db.Add(original);
        }
        var authority = ModelBusinessActionScopes.Resolve(new(nameof(PersonAgileRoleAssignment), operation),
            operation == "UpdateAttributes" ? "AgileAssignmentClose" : null, "Chapter");
        db.Add(DecisionPolicy(authority.EntityType, authority.OperationType, approver)); await db.SaveChangesAsync();
        var service = DecisionService(db, requester); var changedEnd = DateTimeOffset.UtcNow.AddMonths(1);
        if (operation == "AssignRelation")
            await service.CreatePersonAgileRoleAssignmentAsync(new SavePersonAgileRoleAssignmentRequest(person.PublicId,
                "Chapter", chapter.PublicId, role.PublicId, "Temporal", start, end, "Asignación con aprobación propia"));
        else if (operation == "RemoveRelation")
            await service.RemovePersonAgileRoleAssignmentAsync(original!.PublicId, "Retiro con decisión propia", rowVersion: Convert.ToBase64String(original.RowVersion));
        else Assert.Equal(UseCaseHttpStatus.Created, (await service.PlanAssignmentAsync(original!.PublicId,
            AgileAssignmentPlanOperations.Close, new(Convert.ToBase64String(original.RowVersion), "Cierre con decisión propia", changedEnd))).Status);
        db.ChangeTracker.Clear(); var task = await db.ExecutionQueueItems.SingleAsync();
        Assert.Equal(nameof(PersonAgileRoleAssignment), task.EntityType); Assert.Equal(operation, task.OperationType);
        var assignment = await db.PersonAgileRoleAssignments.SingleAsync(); var pending = await DecisionAssignmentStateAsync(fixture, assignment.Id);
        var impact = new AccessImpactService(db, PartialUpdateSqlFixture.Audit(db), null!, null!,
            AgileGovernedLifecycleRuntimeTests.RecipientAccessWithoutExternalEffects(),
            modelTasks: new AccessChangeTaskApplicationService(db, new DecisionActor(requester), audit: PartialUpdateSqlFixture.Audit(db)));
        async Task Apply()
        {
            if (operation == "UpdateAttributes")
            {
                var response = await service.ApplyAssignmentPlanAsync(assignment.Id, task.Id);
                if (response.Status != UseCaseHttpStatus.Ok) throw new InvalidOperationException(JsonSerializer.Serialize(response.Value));
                return;
            }
            var request = new AccessImpactRequest(Execute: true, DryRun: false, Reason: "Ejecución de prueba")
                { InternalOriginExecutionQueueItemId = task.Id };
            var responseAccess = operation == "AssignRelation"
                ? await impact.ApplyPersonAgileRoleAssignmentByInternalIdAsync(assignment.Id, request)
                : await impact.RemovePersonAgileRoleAssignmentByInternalIdAsync(assignment.Id, request);
            if (responseAccess?.Success != true) throw new InvalidOperationException(responseAccess?.Message ?? "No se aplicó la asignación.");
        }
        await DecideCommandAsync(db, task, approver, approve, Apply, async () =>
            Assert.Equal(pending, await DecisionAssignmentStateAsync(fixture, assignment.Id)));
        await using var verify = fixture.CreateContext(); var saved = await verify.PersonAgileRoleAssignments.IgnoreQueryFilters().SingleAsync();
        var evidence = await verify.AccessChangeEntitySnapshots.SingleAsync(); Assert.Equal(approve, evidence.AppliedAt.HasValue);
        Assert.Equal(start, saved.StartDate);
        if (!approve)
        {
            Assert.True(operation == "AssignRelation" ? saved.IsDeleted || saved.Status != "Activo" : !saved.IsDeleted);
            Assert.Equal(end, saved.EndDate); return;
        }
        Assert.Equal(operation == "RemoveRelation", saved.IsDeleted);
        if (operation != "RemoveRelation") Assert.Equal("Activo", saved.Status);
        Assert.Equal(operation == "UpdateAttributes" ? changedEnd : end, saved.EndDate);
        Assert.Single(await verify.ApprovalWorkflows.ToArrayAsync());
        var applied = await DecisionAssignmentStateAsync(fixture, assignment.Id); var audits = await verify.AuditLogs.CountAsync();
        await Apply(); Assert.Equal(applied, await DecisionAssignmentStateAsync(fixture, assignment.Id));
        Assert.Equal(audits, await verify.AuditLogs.CountAsync());
        Assert.Equal(evidence.AppliedAt, (await verify.AccessChangeEntitySnapshots.AsNoTracking().SingleAsync()).AppliedAt);
    }

    private static async Task<string> DecisionAssignmentStateAsync(PartialUpdateSqlFixture fixture, long id)
    {
        await using var db = fixture.CreateContext(); var row = await db.PersonAgileRoleAssignments.IgnoreQueryFilters().SingleAsync(x => x.Id == id);
        return JsonSerializer.Serialize(new { row.Status, row.IsDeleted, row.StartDate, row.EndDate,
            row.RemovalReason, row.RemovalRequestedAt, row.RemovalCompletedAt, Version = Convert.ToBase64String(row.RowVersion) });
    }
}
