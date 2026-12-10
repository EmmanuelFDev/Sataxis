using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class MatrixBaselineDashboardTests
{
    [Theory]
    [InlineData(SecurityMatrixStatuses.Draft)]
    [InlineData(SecurityMatrixStatuses.Loaded)]
    [InlineData(SecurityMatrixStatuses.PendingApproval)]
    [InlineData(SecurityMatrixStatuses.Approved)]
    [InlineData(SecurityMatrixStatuses.Rejected)]
    public async Task ExecutiveDashboardOmitsMatricesEvenWithAPublishedBaseline(string draftStatus)
    {
        await using var db = new SataxisDbContext(new DbContextOptionsBuilder<SataxisDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var group = new MatrixGroup { Id = 1, Code = "GRUPO", Name = "Grupo" }; db.Add(group); await db.SaveChangesAsync();
        var matrix = new SecurityMatrix { Id = 11, MatrixGroupId = group.Id, Code = "VIGENTE", Name = "Vigente", IsBaseline = true, Status = draftStatus };
        db.Add(matrix); db.Add(new SecurityMatrix { Id = 12, MatrixGroupId = group.Id, Code = "NUEVA", Name = "Nueva", Status = SecurityMatrixStatuses.Draft });
        await db.SaveChangesAsync();
        var published = new SecurityMatrixVersion { Id = 101, SecurityMatrixId = matrix.Id, VersionNumber = 1, Status = SecurityMatrixVersionStatuses.Published };
        var draft = new SecurityMatrixVersion { Id = 102, SecurityMatrixId = matrix.Id, VersionNumber = 2, Status = draftStatus };
        db.AddRange(published, draft); await db.SaveChangesAsync();
        matrix.CurrentVersionId = draft.Id; matrix.PublishedVersionId = published.Id; await db.SaveChangesAsync();
        var dashboard = new ExecutiveDashboardQueryService(new EfApplicationDataSession(db), new AgileGovernanceStore(db),
            NullLogger<ExecutiveDashboardQueryService>.Instance);
        var result = JsonSerializer.SerializeToElement(await dashboard.GetAsync("today", null, null, default));
        Assert.False(result.TryGetProperty("matrices", out _));
        Assert.False(result.ToString().Contains("matricesTotal", StringComparison.Ordinal));
    }
}
