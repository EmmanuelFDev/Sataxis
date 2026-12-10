using SATAxis.Application.Agile;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class AgileOverviewPaginationTests
{
    [Fact]
    public void PageContainsCompleteRootSubtreesWithoutDuplicatingOtherRoots()
    {
        var tribe = Node("Tribe:1", "Tribe");
        var squad = Node("Squad:1", "Squad", tribe.Key);
        var nestedSquad = Node("Squad:2", "Squad", squad.Key);
        var chapter = Node("Chapter:1", "Chapter");
        var guild = Node("Guild:1", "Guild");
        var nodes = new[] { tribe, squad, nestedSquad, chapter, guild };

        var first = AgileEnterpriseService.PaginateOverviewNodes(nodes, 1, 2);
        var second = AgileEnterpriseService.PaginateOverviewNodes(nodes, 2, 2);

        Assert.Equal(3, first.Total);
        Assert.Equal(new[] { tribe.Key, squad.Key, nestedSquad.Key, chapter.Key },
            first.Nodes.Select(node => node.Key));
        Assert.Equal(new[] { guild.Key }, second.Nodes.Select(node => node.Key));
        Assert.Empty(first.Nodes.Select(node => node.Key).Intersect(second.Nodes.Select(node => node.Key)));
    }

    [Fact]
    public void PageAndSizeAreNormalizedAgainstAvailableRoots()
    {
        var nodes = new[] { Node("Tribe:1", "Tribe"), Node("Guild:1", "Guild") };

        var result = AgileEnterpriseService.PaginateOverviewNodes(nodes, 99, 0);

        Assert.Equal(1, result.Page);
        Assert.Equal(10, result.PageSize);
        Assert.Equal(2, result.Total);
        Assert.Equal(2, result.Nodes.Count);
    }

    [Fact]
    public void KindFilterIncludesDescendantsButDoesNotRestoreAncestors()
    {
        var tribe = Node("Tribe:1", "Tribe");
        var squad = Node("Squad:1", "Squad", tribe.Key);
        var nestedSquad = Node("Squad:2", "Squad", squad.Key);
        var chapter = Node("Chapter:1", "Chapter");
        var nodes = new[] { tribe, squad, nestedSquad, chapter };

        var tribes = AgileEnterpriseService.FilterOverviewNodesByKind(nodes, "Tribe");
        var squads = AgileEnterpriseService.FilterOverviewNodesByKind(nodes, "Squad");

        Assert.Equal(new[] { tribe.Key, squad.Key, nestedSquad.Key }, tribes.Select(node => node.Key));
        Assert.Equal(new[] { squad.Key, nestedSquad.Key }, squads.Select(node => node.Key));
        Assert.DoesNotContain(chapter, tribes);
        Assert.DoesNotContain(chapter, squads);
        Assert.DoesNotContain(tribe, squads);
    }

    [Fact]
    public void SortOrdersRootsAndChildrenWithoutChangingRelationships()
    {
        var tribeZulu = Node("Tribe:2", "Tribe") with { Name = "Zulu" };
        var tribeAlpha = Node("Tribe:1", "Tribe") with { Name = "Alpha" };
        var squadBeta = Node("Squad:2", "Squad", tribeAlpha.Key) with { Name = "Beta" };
        var squadAlpha = Node("Squad:1", "Squad", tribeAlpha.Key) with { Name = "Alpha Squad" };

        var result = AgileEnterpriseService.SortOverviewNodes(
            new[] { tribeZulu, squadBeta, tribeAlpha, squadAlpha }, "name", "asc");

        Assert.Equal(new[] { tribeAlpha.Key, squadAlpha.Key, squadBeta.Key, tribeZulu.Key },
            result.Select(node => node.Key));
        Assert.Equal(tribeAlpha.Key, squadAlpha.ParentKey);
        Assert.Equal(tribeAlpha.Key, squadBeta.ParentKey);
    }

    [Fact]
    public void TypeSortUsesTheAgileHierarchyOrderAndThenName()
    {
        var guild = Node("Guild:1", "Guild") with { Name = "Guild" };
        var chapter = Node("Chapter:1", "Chapter") with { Name = "Chapter" };
        var tribe = Node("Tribe:1", "Tribe") with { Name = "Tribe" };
        var squadZulu = Node("Squad:2", "Squad", tribe.Key) with { Name = "Zulu" };
        var squadAlpha = Node("Squad:1", "Squad", tribe.Key) with { Name = "Alpha" };

        var result = AgileEnterpriseService.SortOverviewNodes(
            new[] { guild, chapter, squadZulu, tribe, squadAlpha }, "kind", "asc");

        Assert.Equal(
            new[] { tribe.Key, squadAlpha.Key, squadZulu.Key, chapter.Key, guild.Key },
            result.Select(node => node.Key));
        Assert.All(result.Where(node => node.Kind == "Squad"), node => Assert.Equal(tribe.Key, node.ParentKey));
    }

    private static AgileTransverseNode Node(string key, string kind, string parentKey = "") => new(
        key,
        kind,
        Guid.NewGuid(),
        key,
        key,
        parentKey,
        string.Empty,
        "Activo",
        0,
        0,
        0);
}
