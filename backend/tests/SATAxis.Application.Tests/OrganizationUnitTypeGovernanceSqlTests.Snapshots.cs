using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Tests;

public sealed partial class OrganizationUnitTypeGovernanceSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task TypeDefinitionSnapshotsKeepCommandMetadataSeparateAcrossSuccessiveChanges()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var data = await SeedAsync(db, approvals: false);
        var model = Service(db, data);
        var created = Assert.IsType<OrganizationUnitTypeResponse>((await model.CreateAsync(
            new(null, "FOTOGRAFIA", "Primero", "Conservar", "Inactive", "Alta humana"))).Value);
        await ApplyAsync();
        foreach (var (name, status) in new[] { ("Segundo", "Inactive"), ("Segundo", "Active"), ("Segundo", "Inactive") })
        {
            db.ChangeTracker.Clear();
            var current = await db.OrganizationUnitTypes.AsNoTracking().SingleAsync(x => x.PublicId == created.Id);
            var response = await model.SaveAsync(created.Id, new PutOrganizationUnitTypeRequest
            {
                RowVersion = current.RowVersion, CompanyId = null, Code = current.Code, Name = name,
                Description = current.Description, Status = status, OperationReason = "Cambio humano"
            });
            Assert.NotNull(Assert.IsType<OrganizationUnitTypeResponse>(response.Value).GovernedTask);
            await ApplyAsync();
            await using var verify = fixture.CreateContext();
            var saved = await verify.OrganizationUnitTypes.SingleAsync(x => x.PublicId == created.Id);
            Assert.Equal(name, saved.Name); Assert.Equal(status, saved.Status);
        }

        async Task ApplyAsync()
        {
            var task = await db.ExecutionQueueItems.OrderByDescending(x => x.Id).FirstAsync();
            var snapshot = await db.AccessChangeEntitySnapshots.AsNoTracking().SingleAsync(x => x.ExecutionQueueItemId == task.Id);
            foreach (var json in new[] { snapshot.BeforeJson, snapshot.AfterJson })
            {
                using var definition = JsonDocument.Parse(json);
                var fields = definition.RootElement.EnumerateObject().Select(x => x.Name).Order().ToArray();
                if (fields.Length > 0) Assert.Equal(new[] { "code", "companyId", "description", "name", "status" }, fields);
            }
            using var payload = JsonDocument.Parse(task.PayloadJson);
            Assert.False(string.IsNullOrWhiteSpace(payload.RootElement.GetProperty("reason").GetString()));
            Assert.True(payload.RootElement.TryGetProperty("reasonContext", out _));
            await RunningAsync(db, task); await model.ApplyByInternalTaskIdAsync(task.Id);
            db.ChangeTracker.Clear();
            var completed = await db.ExecutionQueueItems.SingleAsync(x => x.Id == task.Id);
            completed.Status = ExecutionQueueStatuses.Completed; await db.SaveChangesAsync(); db.ChangeTracker.Clear();
        }
    }
}
