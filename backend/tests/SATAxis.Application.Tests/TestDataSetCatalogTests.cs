using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.TestData;
using SATAxis.Application.TestData.Sets.Default;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.TestData;

namespace SATAxis.Application.Tests;

public sealed class TestDataSetCatalogTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData(" DEFAULT ")]
    public void EmptyOrExplicitDefaultResolvesTheSameDefinition(string? identifier)
    {
        using var db = CreateDatabase();
        var set = new MinimalTestDataSet(db, DefaultTestDataSetDefinition.Value);
        Assert.Same(set, new TestDataSetCatalog([set]).Resolve(identifier));
    }

    [Fact]
    public void HumanLabelsAndUnicodeAreIdentifiersWithoutInterpretingThemAsPaths()
    {
        using var db = CreateDatabase();
        var set = new MinimalTestDataSet(db, Definition("DÉMO / Norte"));
        var catalog = new TestDataSetCatalog([new MinimalTestDataSet(db, DefaultTestDataSetDefinition.Value), set]);
        Assert.Same(set, catalog.Resolve("  de\u0301mo / norte  "));
        Assert.Throws<ValidationException>(() => catalog.Resolve("../../Default"));
    }

    [Fact]
    public void RegistryRejectsMissingDefaultDuplicateIdsAndInvalidDefinitions()
    {
        using var db = CreateDatabase();
        MinimalTestDataSet Set(TestDataSetDefinition definition) => new(db, definition);
        var defaultSet = Set(DefaultTestDataSetDefinition.Value);
        Assert.Throws<ValidationException>(() => new TestDataSetCatalog([]));
        Assert.Throws<ValidationException>(() => new TestDataSetCatalog([Set(Definition("DEMO"))]));
        Assert.Throws<ValidationException>(() => new TestDataSetCatalog([defaultSet, defaultSet]));
        Assert.Throws<ValidationException>(() => new TestDataSetCatalog([defaultSet, Set(Definition("DEMO")), Set(Definition("demo"))]));
        Assert.Throws<ValidationException>(() => new TestDataSetCatalog([defaultSet, Set(Definition(""))]));
        Assert.Throws<ValidationException>(() => new TestDataSetCatalog([defaultSet, Set(Definition(" OTRO "))]));
        Assert.Throws<ValidationException>(() => new TestDataSetCatalog([defaultSet, Set(Definition("OTRO") with { ExpectedCounts = new(-1, 0, 0, 0) })]));
    }

    [Fact]
    public void PublicIdsPreserveDefaultAndSeparateOtherSetsIncludingInteriorSpaces()
    {
        var original = TestDataPublicIds.For<Person>("SATAXIS-TEST-0001");
        Assert.Equal(original, TestDataPublicIds.ForSet<Person>(null, "SATAXIS-TEST-0001"));
        Assert.Equal(original, TestDataPublicIds.ForSet<Person>(" DEFAULT ", "SATAXIS-TEST-0001"));
        var demo = TestDataPublicIds.ForSet<Person>("DEMO", "SATAXIS-TEST-0001");
        Assert.NotEqual(original, demo);
        Assert.Equal(demo, TestDataPublicIds.ForSet<Person>(" demo ", "SATAXIS-TEST-0001"));
        Assert.NotEqual(demo, TestDataPublicIds.ForSet<Person>("PR1", "SATAXIS-TEST-0001"));
        Assert.NotEqual(TestDataPublicIds.ForSet<Person>("DEMO Norte", "persona"), TestDataPublicIds.ForSet<Person>("DEMO  Norte", "persona"));
    }

    internal static TestDataSetDefinition Definition(string identifier)
        => new(identifier, identifier, "Set exclusivo de pruebas", false, 1, new(1, 0, 0, 0));

    private static SataxisDbContext CreateDatabase()
        => new(new DbContextOptionsBuilder<SataxisDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
}
