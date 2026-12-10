using SATAxis.Domain.Common;

namespace SATAxis.Application.Tests;

public sealed class PersonFunctionPolicyTests
{
    private static readonly DateTime Today = new(2026, 9, 8);
    private static readonly PersonFunctionScope Tribe = new("AgileTribe", 1);
    private static readonly PersonFunctionScope Squad = new("AgileSquad", 2);
    private static readonly PersonFunctionScope Sibling = new("AgileSquad", 3);
    private static readonly Dictionary<PersonFunctionScope, HashSet<PersonFunctionScope>> Parents = new()
    {
        [Squad] = [Tribe],
        [Sibling] = [Tribe]
    };

    [Theory]
    [InlineData("AgileSquad")]
    [InlineData("TechnicalPlatform")]
    [InlineData("BusinessApplication")]
    public void DistinctAuthoritiesDependOnTheFlag(string type)
    {
        var scope = new PersonFunctionScope(type, 1);
        var rows = new[] { Authority(scope, "technical"), Authority(scope, "functional") };
        Assert.Single(PersonFunctionPolicy.Evaluate(rows, Parents, false, Today));
        Assert.Empty(PersonFunctionPolicy.Evaluate(rows, Parents, true, Today));
    }

    [Theory]
    [InlineData("AgileTribe")]
    [InlineData("AgileSquad")]
    [InlineData("AgileChapter")]
    [InlineData("AgileGuild")]
    public void OneAuthorityAndOneRoleCanCoexistButEachCategoryRemainsExclusive(string type)
    {
        var scope = new PersonFunctionScope(type, 1);
        var owner = Authority(scope, "owner");
        var firstRole = Role(scope, 1, "assignment-1");
        foreach (var pair in new[] { new[] { owner, firstRole }, new[] { firstRole, owner } })
        {
            Assert.Empty(PersonFunctionPolicy.Evaluate(pair, Parents, false, Today));
            Assert.Empty(PersonFunctionPolicy.Evaluate(pair, Parents, true, Today));
        }
        var secondRole = Role(scope, 2, "assignment-2");
        var rows = new[] { owner, firstRole, secondRole };
        var conflict = Assert.Single(PersonFunctionPolicy.Evaluate(rows, Parents, false, Today));
        Assert.Equal(firstRole, conflict.First);
        Assert.Equal(secondRole, conflict.Second);
        Assert.Empty(PersonFunctionPolicy.Evaluate(rows, Parents, true, Today));
        Assert.Equal(2, PersonFunctionPolicy.Evaluate([.. rows, Authority(scope, "other")], Parents, false, Today).Count);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void TribeAndSquadAreSymmetricForEveryFunctionKind(bool tribeRole, bool squadRole)
    {
        var parent = tribeRole ? Role(Tribe, 1, "parent-role") : Authority(Tribe, "owner");
        var child = squadRole ? Role(Squad, 2, "child-role") : Authority(Squad, "technical");
        foreach (var rows in new[] { new[] { parent, child }, new[] { child, parent } })
        {
            Assert.Single(PersonFunctionPolicy.Evaluate(rows, Parents, false, Today));
            Assert.Empty(PersonFunctionPolicy.Evaluate(rows, Parents, true, Today));
        }
    }

    [Fact]
    public void SiblingsAndAssociatedTechnicalEntitiesRemainIndependent()
    {
        Assert.Empty(PersonFunctionPolicy.Evaluate([Authority(Squad, "owner"), Authority(Sibling, "owner")], Parents, false, Today));
        Assert.Empty(PersonFunctionPolicy.Evaluate([
            Authority(new("BusinessApplication", 1), "owner"), Authority(new("TechnicalPlatform", 1), "owner")], Parents, false, Today));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ExactDuplicateRejectsOverlappingInstantsButAllowsAdjacentPeriods(bool allowMultiple)
    {
        var first = Role(Squad, 1, "first") with { StartDate = Today, EndDate = Today.AddDays(5) };
        var second = Role(Squad, 1, "second") with { StartDate = Today.AddDays(5), EndDate = Today.AddDays(10) };
        Assert.Empty(PersonFunctionPolicy.Evaluate([first, second], Parents, allowMultiple, Today));
        Assert.True(Assert.Single(PersonFunctionPolicy.Evaluate([first, second with
            { StartDate = second.StartDate!.Value.AddTicks(-1) }], Parents, allowMultiple, Today)).IsDuplicate);
    }

    [Fact]
    public void HistoryDoesNotPreventExclusivityButStillCannotBeDuplicated()
    {
        var first = Role(Squad, 1, "first") with { StartDate = Today.AddDays(-10), EndDate = Today.AddDays(-1) };
        var second = Role(Squad, 2, "second") with { StartDate = Today.AddDays(-10), EndDate = Today.AddDays(-1) };
        Assert.Empty(PersonFunctionPolicy.Evaluate([first, second], Parents, false, Today));
        Assert.Single(PersonFunctionPolicy.Evaluate([first, second with { FunctionKey = first.FunctionKey }], Parents, true, Today));
    }

    [Fact]
    public void ChangingSlotsInOneSnapshotDoesNotMixAlternativeVersions()
    {
        var actual = Authority(Squad, "technical");
        var proposed = Authority(Squad, "functional") with { AuthorityVersion = "propuesta:1" };
        Assert.Empty(PersonFunctionPolicy.Evaluate([actual, proposed], Parents, false, Today));
        Assert.Empty(PersonFunctionPolicy.Evaluate([actual, proposed, Role(Squad, 1, "role")], Parents, false, Today));
        Assert.Single(PersonFunctionPolicy.Evaluate([proposed, Authority(Squad, "owner") with { AuthorityVersion = "propuesta:1" }], Parents, false, Today));
    }

    [Fact]
    public void FormalHierarchyIncludesAncestorsButNotSiblings()
    {
        var root = new PersonFunctionScope("OrganizationUnit", 1);
        var middle = new PersonFunctionScope("OrganizationUnit", 2);
        var leaf = new PersonFunctionScope("OrganizationUnit", 3);
        var sibling = new PersonFunctionScope("OrganizationUnit", 4);
        var parents = new Dictionary<PersonFunctionScope, HashSet<PersonFunctionScope>>
        {
            [middle] = [root], [leaf] = [middle], [sibling] = [middle]
        };
        Assert.Single(PersonFunctionPolicy.Evaluate([Authority(root, "owner"), Authority(leaf, "owner")], parents, false, Today));
        Assert.Empty(PersonFunctionPolicy.Evaluate([Authority(leaf, "owner"), Authority(sibling, "owner")], parents, false, Today));
        Assert.Empty(PersonFunctionPolicy.Evaluate([Authority(root, "owner"), Authority(leaf, "owner")], parents, true, Today));
    }

    [Fact]
    public void DifferentPeopleAndTheSameRelationshipDoNotConflict()
    {
        var owner = Authority(Squad, "owner");
        Assert.Empty(PersonFunctionPolicy.Evaluate([owner, Authority(Squad, "technical") with { PersonId = 2 }], Parents, false, Today));
        Assert.Empty(PersonFunctionPolicy.Evaluate([owner, owner], Parents, false, Today));
        Assert.False(PersonFunctionPolicyParameters.DefaultAllowMultiple);
    }

    private static PersonFunctionOccupancy Authority(PersonFunctionScope scope, string function) =>
        new(1, scope, scope.EntityType, function, function, $"{scope}:{function}", AuthorityVersion: "actual");

    private static PersonFunctionOccupancy Role(PersonFunctionScope scope, long role, string relation) =>
        new(1, scope, scope.EntityType, $"AgileRole:{role}", "Rol Agile", relation);
}
