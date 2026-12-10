using System.Linq.Expressions;
using System.Reflection;
using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Services;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed class SqlServerTextSearchTests
{
    [Fact]
    public void WhereContainsGeneratesAccentInsensitiveSqlForEverySelector()
    {
        var options = new DbContextOptionsBuilder<SataxisDbContext>()
            .UseSqlServer("Server=localhost;Database=SATAxis;Trusted_Connection=True;TrustServerCertificate=True")
            .Options;
        using var db = new SataxisDbContext(options);

        var query = SqlServerTextSearch.WhereContains(
            db.BusinessApplications,
            "configuracion",
            useSqlServerCollation: true,
            application => application.Name,
            application => application.Code);

        var sql = query.ToQueryString();
        Assert.Equal(2, Count(sql, "COLLATE Modern_Spanish_100_CI_AI"));
    }

    [Fact]
    public void GenericCrudSearchAppliesAccentInsensitiveCollationToTextProperties()
    {
        using var db = CreateDbContext();
        var method = typeof(CrudService<BusinessApplication>).GetMethod(
            "BuildSearchPredicate", BindingFlags.Static | BindingFlags.NonPublic);
        var predicate = Assert.IsAssignableFrom<Expression<Func<BusinessApplication, bool>>>(
            method!.Invoke(null, ["configuracion"]));

        var sql = db.BusinessApplications.Where(predicate).ToQueryString();

        Assert.Contains("COLLATE Modern_Spanish_100_CI_AI", sql, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void GenericCrudTextFilterAppliesAccentInsensitiveCollation()
    {
        using var db = CreateDbContext();
        var method = typeof(CrudService<BusinessApplication>).GetMethod(
            "ApplyFilters", BindingFlags.Static | BindingFlags.NonPublic);
        var query = Assert.IsAssignableFrom<IQueryable<BusinessApplication>>(method!.Invoke(null,
            [db.BusinessApplications, new Dictionary<string, string> { ["Name"] = "configuracion" }, true]));

        var sql = query.ToQueryString();

        Assert.Contains("COLLATE Modern_Spanish_100_CI_AI", sql, StringComparison.OrdinalIgnoreCase);
    }

    private static SataxisDbContext CreateDbContext()
    {
        var options = new DbContextOptionsBuilder<SataxisDbContext>()
            .UseSqlServer("Server=localhost;Database=SATAxis;Trusted_Connection=True;TrustServerCertificate=True")
            .Options;
        return new SataxisDbContext(options);
    }

    private static int Count(string value, string fragment) =>
        (value.Length - value.Replace(fragment, string.Empty, StringComparison.OrdinalIgnoreCase).Length) / fragment.Length;
}
