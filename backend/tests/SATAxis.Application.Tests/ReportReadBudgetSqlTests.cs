using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class ReportReadBudgetSqlTests
{
    [LiveSqlServerTheory, Trait("Category", "LiveSqlServer")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EfAndRawReadersRejectAnOversizedLobAndReleaseTheScope(bool raw)
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var company = new Company { Code = "READ-BUDGET", Name = "Original" };
        db.Companies.Add(company);
        await db.SaveChangesAsync();
        company.Name = "Cambio pendiente";
        db.ChangeTracker.DetectChanges();
        var originalVersion = company.RowVersion.ToArray();
        const string oversized = "SELECT REPLICATE(CONVERT(nvarchar(max),N'ñ'),2500000) AS [Value]";
        using (ReportReadBudget.Begin())
        {
            var error = await Assert.ThrowsAsync<InvalidOperationException>(() => SataxisEfTransaction.ExecuteReadOnlyAsync(db, async ct =>
            {
                if (raw) await AgileRawSqlStore.QueryAsync(db, oversized, ct);
                else await db.Database.SqlQueryRaw<string>(oversized).ToListAsync(ct);
                return true;
            }));
            Assert.Contains("capacidad de lectura", error.Message);
        }
        Assert.Equal(7, await db.Database.SqlQueryRaw<int>("SELECT CAST(7 AS int) AS [Value]").SingleAsync());
        Assert.Null(ReportReadBudget.Current);
        Assert.Equal(EntityState.Modified, db.Entry(company).State);
        Assert.Equal("Original", db.Entry(company).Property(row => row.Name).OriginalValue);
        Assert.Equal(originalVersion, db.Entry(company).Property(row => row.RowVersion).OriginalValue);
        Assert.Null(db.Database.CurrentTransaction);
        await db.SaveChangesAsync();
        Assert.Equal("Cambio pendiente", await db.Companies.AsNoTracking().Where(row => row.Id == company.Id).Select(row => row.Name).SingleAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public async Task AWindowCannotAccumulateAnUnlimitedNumberOfSmallAuxiliaryRows()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        using var budget = ReportReadBudget.Begin();
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => AgileRawSqlStore.QueryAsync(db,
            "SELECT TOP(40000) CONVERT(nvarchar(20),ROW_NUMBER() OVER(ORDER BY a.object_id,b.object_id)) AS [Value] FROM sys.all_objects a CROSS JOIN sys.all_objects b",
            CancellationToken.None));
        Assert.Contains("capacidad de lectura", error.Message);
    }

    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public async Task TheBoundedRowPreservesTypesNullsRandomColumnAccessAndMultipleResults()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        await db.Database.OpenConnectionAsync();
        using var budget = ReportReadBudget.Begin();
        await using var command = db.Database.GetDbConnection().CreateCommand();
        command.CommandText = "SELECT N'ámbito' AS [First],CAST(12 AS bigint) AS [Second],CAST(NULL AS nvarchar(max)) AS [Missing],"
            + "REPLICATE(CONVERT(nvarchar(max),N'ñ😀<&>'),3000) AS [Wide],CONVERT(varbinary(max),REPLICATE(CONVERT(varchar(max),'x'),12000)) AS [Binary];"
            + " SELECT CAST(3.50 AS decimal(10,2)) AS [Amount]";
        await using var reader = await ReportReadBudget.ExecuteReaderAsync(command, CancellationToken.None);
        Assert.True(await reader.ReadAsync());
        Assert.Equal(12L, reader.GetInt64(1));
        Assert.Equal("ámbito", reader.GetString(0));
        Assert.True(reader.IsDBNull(2));
        Assert.Equal(string.Concat(Enumerable.Repeat("ñ😀<&>", 3000)), reader.GetString(3));
        Assert.Equal(Enumerable.Repeat((byte)'x', 12000), reader.GetFieldValue<byte[]>(4));
        Assert.Equal("ámbito", reader.GetFieldValue<string>(0));
        Assert.False(await reader.ReadAsync());
        Assert.True(await reader.NextResultAsync());
        Assert.True(await reader.ReadAsync());
        Assert.Equal(3.50m, reader.GetDecimal(0));
        Assert.False(await reader.ReadAsync());
    }
}
