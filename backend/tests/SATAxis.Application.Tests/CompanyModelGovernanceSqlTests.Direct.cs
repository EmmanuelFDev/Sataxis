using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Application.Tests;

public sealed partial class CompanyModelGovernanceSqlTests
{
    [LiveSqlServerTheory, Trait("Category", "LiveSqlServer")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task IndependentCompanyVotesInEitherOrderKeepBothDeltas(bool reverse)
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var seed = fixture.CreateContext();
        var (requester, approver, company) = await SeedAsync(seed);
        async Task<Guid> Submit(int field)
        {
            await using var db = fixture.CreateContext();
            var result = await Service(db, requester).SaveLocalAsync(company.PublicId, Request(company, field), Guid.NewGuid(), default);
            var task = Assert.IsType<CompanyModelSaveResponse>(result.Value).GovernedTask!;
            Assert.Equal("PendingApproval", task.ApplicationStatus);
            return task.Id;
        }
        var name = await Submit(1);
        var description = await Submit(4);
        await Assert.ThrowsAsync<ResourceVersionConflictException>(() => Submit(1));
        var original = await seed.ModelChangeRequests.AsNoTracking().Include(x => x.Snapshot)
            .ToDictionaryAsync(x => x.PublicId, x => new { x.IntentHash, x.Snapshot.BaseSnapshotHash, x.Snapshot.BeforeJson, x.Snapshot.AfterJson });
        Assert.Equal(2, original.Count);
        foreach (var id in reverse ? new[] { description, name } : new[] { name, description })
        {
            await using var db = fixture.CreateContext();
            var flow = await db.ApprovalWorkflows.SingleAsync(x => x.SourceId == id);
            var decisions = new AccessChangeTaskApplicationService(db, new Actor(approver), audit: PartialUpdateSqlFixture.Audit(db));
            var response = await decisions.ApproveAsync(id, new("Revisión independiente", flow.PublicId));
            Assert.Equal("Applied", Assert.IsType<AccessChangeTaskDto>(response.Value).ApplicationStatus);
        }
        await using var verify = fixture.CreateContext();
        var saved = await verify.Companies.SingleAsync(x => x.Id == company.Id);
        Assert.Equal("Nombre nuevo", saved.Name);
        Assert.Equal("Descripción nueva", saved.Description);
        Assert.Equal(company.Code, saved.Code);
        Assert.Equal(2, await verify.ModelChangeAttempts.CountAsync(x => x.Result == "Applied"));
        foreach (var row in await verify.ModelChangeRequests.AsNoTracking().Include(x => x.Snapshot).ToArrayAsync())
        {
            var frozen = original[row.PublicId];
            Assert.Equal(frozen.IntentHash, row.IntentHash);
            Assert.Equal(frozen.BaseSnapshotHash, row.Snapshot.BaseSnapshotHash);
            Assert.Equal(frozen.BeforeJson, row.Snapshot.BeforeJson);
            Assert.Equal(frozen.AfterJson, row.Snapshot.AfterJson);
            Assert.False(string.IsNullOrWhiteSpace(row.Snapshot.EffectiveSnapshotHash));
        }
        await Assert.ThrowsAsync<ResourceVersionConflictException>(() => Submit(2));
    }

    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public async Task DirectModelChangeCompanyKeepsOmittedFieldsAfterApproval()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var (requester, approver, company) = await SeedAsync(db);
        var request = Request(company, 1);
        var result = await Service(db, requester).SaveLocalAsync(company.PublicId, request, Guid.NewGuid(), default);
        var task = Assert.IsType<CompanyModelSaveResponse>(result.Value).GovernedTask!;
        Assert.Equal("Original", (await db.Companies.AsNoTracking().SingleAsync(x => x.Id == company.Id)).Name);
        Assert.Equal("PendingApproval", task.ApplicationStatus);
        var flow = await db.ApprovalWorkflows.SingleAsync(x => x.SourceId == task.Id);
        var decisions = new AccessChangeTaskApplicationService(db, new Actor(approver), audit: PartialUpdateSqlFixture.Audit(db));
        var response = await decisions.ApproveAsync(task.Id, new("Aprobado", flow.PublicId));
        Assert.Equal("Applied", Assert.IsType<AccessChangeTaskDto>(response.Value).ApplicationStatus);
        await using var verify = fixture.CreateContext();
        var saved = await verify.Companies.SingleAsync(x => x.Id == company.Id);
        Assert.Equal("Nombre nuevo", saved.Name);
        Assert.Equal(company.Code, saved.Code);
        Assert.Equal("123", saved.TaxId);
        Assert.Equal("Conservar", saved.Description);
        Assert.Single(await verify.ModelChangeAttempts.Where(x => x.Result == "Applied").ToListAsync());
        Assert.Single(await verify.NotificationOccurrences.Where(x => x.EventKey == CatalogModelNotice.Key(task.Id)).ToListAsync());
        Assert.False(await verify.ExecutionQueueItems.AnyAsync(x => x.JobType != ExecutionQueueTypes.Notification));
    }
}
