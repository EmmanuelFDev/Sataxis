using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Configuration;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.TestData.Sets.Default;

namespace SATAxis.Application.Tests;

public sealed class TestDataSetManifestTests
{
    [Theory]
    [InlineData("{")]
    [InlineData("null")]
    [InlineData("{\"entities\":null}")]
    [InlineData("{\"entities\":{\"Person\":null}}")]
    [InlineData("{\"entities\":{\"Person\":[0]}}")]
    public async Task InvalidManifestCannotBeMistakenForAnEmptySet(string manifest)
    {
        await using var db = new SataxisDbContext(new DbContextOptionsBuilder<SataxisDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        db.SystemParameters.Add(new SystemParameter { Key = "DemoDataManifest", Value = manifest, ValueType = "String" });
        await db.SaveChangesAsync();
        var set = new DefaultTestDataSet(db, null!, null!, null!, null!, null!);
        await Assert.ThrowsAsync<TestDataSetConflictException>(() => set.GetStatusAsync());
        Assert.Equal(manifest, (await db.SystemParameters.SingleAsync()).Value);
    }
}
