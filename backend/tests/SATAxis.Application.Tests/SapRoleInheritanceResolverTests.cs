using SATAxis.Sap.Contracts;

namespace SATAxis.Application.Tests;

public sealed class SapRoleInheritanceResolverTests
{
    private static SapRoleAssignment Role(string name, string flag = "", string from = "20260101", string to = "99991231") =>
        new() { RoleName = name, OriginFlag = flag, ValidFrom = from, ValidTo = to };
    private static SapRoleAssignmentOrigin[] Origins(SapRoleAssignment[] roles) => roles.Select(row => new SapRoleAssignmentOrigin
        { RoleName = row.RoleName, ValidFrom = row.ValidFrom, ValidTo = row.ValidTo, CompositeFlag = row.OriginFlag == "C" ? "X" : "" }).ToArray();
    private static SapRoleComposition[] Edges() => [new() { CompositeRoleName = "P1", ChildRoleName = "S1" },
        new() { CompositeRoleName = "P2", ChildRoleName = "S1" }];
    private static string Resolve(SapRoleAssignment[] roles, out SapRoleInheritanceEvidence[] evidence, out string fingerprint) =>
        SapRoleInheritanceResolver.Resolve(roles, Origins(roles), ["P1", "P2", "S1"], ["P1", "P2"], Edges(), out evidence, out fingerprint);

    [Fact]
    public void SharedChildRecordsBothObservedParentsWithoutDuplicatingTheAssignment()
    {
        var roles = new[] { Role("P2"), Role("S1", "C"), Role("P1") };
        Assert.Equal("Resolved", Resolve(roles, out var evidence, out var fingerprint));
        Assert.Equal(new[] { "P1", "P2" }, evidence.Select(row => row.CompositeRoleName));
        Assert.All(evidence, row => { Assert.Equal("S1", row.RoleName); Assert.Equal("20260101", row.ValidFrom); Assert.Equal("99991231", row.ValidTo); });
        Assert.Equal(64, fingerprint.Length); Assert.Single(roles.Where(row => row.OriginFlag == "C"));
        Assert.Equal("Resolved", Resolve(roles.Reverse().ToArray(), out _, out var reordered)); Assert.Equal(fingerprint, reordered);
    }

    [Fact]
    public void DirectChildWithIdenticalPeriodKeepsItsOriginAndRecordsBothParentsAsInformation()
    {
        var roles = new[] { Role("P1"), Role("P2"), Role("S1") };
        Assert.Equal("Resolved", Resolve(roles, out var evidence, out _));
        Assert.Equal(new[] { "P1", "P2" }, evidence.Select(row => row.CompositeRoleName));
        Assert.All(evidence, row => { Assert.Equal("S1", row.RoleName); Assert.Equal("20260101", row.ValidFrom); Assert.Equal("99991231", row.ValidTo); });
        Assert.All(roles, row => Assert.Equal("", row.OriginFlag));
        var inconsistent = Origins(roles); inconsistent[2].CompositeFlag = "X";
        Assert.Equal("UnresolvedAssignmentOrigin", SapRoleInheritanceResolver.Resolve(roles, inconsistent,
            ["P1", "P2", "S1"], ["P1", "P2"], Edges(), out evidence, out _));
        Assert.Empty(evidence);
    }

    [Fact]
    public void DistinctParentPeriodsRemainDistinctAndDirectChildIsNotAttributedToAParent()
    {
        var roles = new[] { Role("P1"), Role("P2", from: "20250101", to: "20991231"), Role("S1", "C"),
            Role("S1", "C", "20250101", "20991231"), Role("S1", from: "20240101", to: "20881231") };
        Assert.Equal("Resolved", Resolve(roles, out var evidence, out _));
        Assert.Equal(2, evidence.Length); Assert.DoesNotContain(evidence, row => row.ValidFrom == "20240101");
        Assert.Equal("20250101", evidence.Single(row => row.CompositeRoleName == "P2").ValidFrom);
    }

    [Theory]
    [InlineData("orphan")]
    [InlineData("period")]
    [InlineData("missingchild")]
    [InlineData("allchildrenmissing")]
    [InlineData("zero")]
    [InlineData("unknownrole")]
    [InlineData("collision")]
    public void InconsistentObservationDoesNotGuessParentage(string variant)
    {
        SapRoleAssignment[] roles = [Role("P1"), Role("S1", "C")];
        if (variant == "orphan") roles = [roles[1]];
        if (variant == "period") roles[1].ValidFrom = "20260102";
        if (variant == "missingchild") roles = [Role("P1"), Role("P2", "C")];
        if (variant == "allchildrenmissing") roles = [Role("P1")];
        if (variant == "zero") roles[0].ValidFrom = "00000000";
        if (variant == "unknownrole") roles = [..roles, Role("AJENO")];
        if (variant == "collision") roles = [..roles, Role("S1")];
        Assert.NotEqual("Resolved", Resolve(roles, out var evidence, out var fingerprint));
        Assert.Empty(evidence); Assert.Empty(fingerprint);
    }

    [Theory]
    [InlineData("organization")]
    [InlineData("excluded")]
    [InlineData("unknown")]
    [InlineData("missingflag")]
    public void NonPfcgOrDisagreeingOriginsCannotBeResolved(string variant)
    {
        SapRoleAssignment[] roles = [Role("P1"), Role("S1", "C")]; var origins = Origins(roles);
        if (variant == "organization") origins[1].OrganizationFlag = "X";
        if (variant == "excluded") origins[1].ExcludedFlag = "X";
        if (variant == "unknown") origins[1].CompositeFlag = "?";
        if (variant == "missingflag") origins[1].CompositeFlag = "";
        Assert.Equal("UnresolvedAssignmentOrigin", SapRoleInheritanceResolver.Resolve(roles, origins,
            ["P1", "S1"], ["P1"], [Edges()[0]], out var evidence, out var fingerprint));
        Assert.Empty(evidence); Assert.Empty(fingerprint);
    }

    [Fact]
    public void CatalogAloneDoesNotInventAssignmentsAndSimpleReadsNeedNoCatalog()
    {
        SapRoleAssignment[] roles = [Role("S1")];
        Assert.Equal("NotRequired", Resolve(roles, out var evidence, out _)); Assert.Empty(evidence);
        Assert.Equal("NotRequired", SapRoleInheritanceResolver.Resolve(roles, Origins(roles), null, null, null, out evidence, out _)); Assert.Empty(evidence);
        roles = [Role("P1"), Role("S1", "C")];
        Assert.Equal("IncompleteCompositionRead", SapRoleInheritanceResolver.Resolve(roles, Origins(roles), null, null, null, out evidence, out _)); Assert.Empty(evidence);
    }

    [Fact]
    public void SharedParentFanOutHasItsOwnBoundAndNeverReturnsPartialProvenance()
    {
        // 4.509 asignaciones y 4.500 aristas válidas producen 13.500 procedencias.
        string[] parents = ["P1", "P2", "P3"];
        var children = Enumerable.Range(0, 1500).Select(i => "S" + i).ToArray();
        var edges = parents.SelectMany(parent => children.Select(child => new SapRoleComposition { CompositeRoleName = parent, ChildRoleName = child })).ToArray();
        var roles = Enumerable.Range(0, 3).SelectMany(i => parents.Select(parent => Role(parent, from: "2026010" + (i + 1)))
            .Concat(children.Select(child => Role(child, "C", "2026010" + (i + 1))))).ToArray();
        Assert.Equal("TooManyInheritanceOrigins", SapRoleInheritanceResolver.Resolve(roles, Origins(roles), [..parents, ..children], parents, edges, out var evidence, out var fingerprint));
        Assert.Empty(evidence); Assert.Empty(fingerprint);
    }
}
