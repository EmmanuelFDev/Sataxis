using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Application.Tests;

public sealed class BusinessProcessRelationshipModelTests
{
    [Fact]
    public void ModelUsesExplicitTribeAndApplicationLinksWithoutSquadOrPlatformInheritance()
    {
        using var db = CreateDatabase();
        var tribeLink = db.Model.FindEntityType(typeof(AgileTribeBusinessProcess));
        var applicationLink = db.Model.FindEntityType(typeof(BusinessApplicationBusinessProcess));

        Assert.NotNull(tribeLink);
        Assert.NotNull(applicationLink);
        Assert.All(tribeLink!.GetForeignKeys(), foreignKey => Assert.Equal(DeleteBehavior.NoAction, foreignKey.DeleteBehavior));
        Assert.All(applicationLink!.GetForeignKeys(), foreignKey => Assert.Equal(DeleteBehavior.NoAction, foreignKey.DeleteBehavior));
        Assert.Contains(tribeLink.GetIndexes(), index => index.IsUnique
            && index.Properties.Select(property => property.Name).SequenceEqual(new[] { "AgileTribeId", "BusinessProcessId" }));
        Assert.Contains(applicationLink.GetIndexes(), index => index.IsUnique
            && index.Properties.Select(property => property.Name).SequenceEqual(new[] { "BusinessApplicationId", "BusinessProcessId" }));

        Assert.Null(db.Model.FindEntityType(typeof(AgileTribe))!.FindProperty("BusinessDomain"));
        Assert.Null(db.Model.FindEntityType(typeof(AgileSquad))!.FindNavigation("BusinessProcessLinks"));
        Assert.Null(db.Model.FindEntityType(typeof(TechnicalPlatform))!.FindNavigation("BusinessProcessLinks"));
    }

    private static SataxisDbContext CreateDatabase()
    {
        var options = new DbContextOptionsBuilder<SataxisDbContext>()
            .UseInMemoryDatabase($"business-process-model-{Guid.NewGuid():N}")
            .Options;
        return new SataxisDbContext(options);
    }
}
