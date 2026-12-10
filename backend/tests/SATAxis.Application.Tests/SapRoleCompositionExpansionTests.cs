using SATAxis.Sap.Contracts;

namespace SATAxis.Application.Tests;

public sealed class SapRoleCompositionExpansionTests
{
    private static readonly string[] Names = ["P1", "P2", "S1", "S2", "AJENO"];
    private static readonly string[] Parents = ["P1", "P2"];
    private static SapRoleComposition[] Edges() => [new() { CompositeRoleName = "P1", ChildRoleName = "S1" },
        new() { CompositeRoleName = "P1", ChildRoleName = "S2" }, new() { CompositeRoleName = "P2", ChildRoleName = "S1" }];
    private static SapRoleAssignment Role(string name, string origin = "", string from = "20000101", string to = "99991231") =>
        new() { RoleName = name, OriginFlag = origin, ValidFrom = from, ValidTo = to };
    private static string[] Values(IEnumerable<SapRoleAssignment> roles) => roles.Select(row => $"{row.RoleName}|{row.ValidFrom}|{row.ValidTo}|{row.OriginFlag}").Order().ToArray();

    [Fact]
    public void GrantCalculatesObservedChildrenWithoutChangingInputOrUnrelatedRoles()
    {
        var before = new[] { Role("AJENO") }; var proposed = new[] { before[0], Role("P1") };
        var error = SapRoleCompositionExpansion.Prepare(before, proposed, Names, Parents, Edges(), out var result, out var fingerprint);
        Assert.Equal("", error); Assert.Equal(64, fingerprint.Length);
        Assert.Equal(Values([Role("AJENO"), Role("P1"), Role("S1", "C"), Role("S2", "C")]), Values(result));
        Assert.Equal(2, proposed.Length); Assert.DoesNotContain(proposed, row => row.OriginFlag == "C");
    }

    [Fact]
    public void RevokeRetainsSharedChildWithItsOtherPeriodAndDirectAssignment()
    {
        var before = new[] { Role("AJENO"), Role("P1"), Role("P2", from: "20010101", to: "20991231"),
            Role("S1", "C"), Role("S2", "C"), Role("S1", "C", "20010101", "20991231"), Role("S1", from: "20020101", to: "20881231") };
        var error = SapRoleCompositionExpansion.Prepare(before, before.Where(row => row.RoleName != "P1").ToArray(), Names, Parents, Edges(), out var result, out _);
        Assert.Equal("", error);
        Assert.Equal(Values([Role("AJENO"), Role("P2", from: "20010101", to: "20991231"), Role("S1", "C", "20010101", "20991231"), Role("S1", from: "20020101", to: "20881231")]), Values(result));
    }

    [Fact]
    public void SharedEqualPeriodHasOneChildAndSurvivesRemovingOneParent()
    {
        var before = new[] { Role("P1"), Role("P2"), Role("S1", "C"), Role("S2", "C") };
        Assert.Equal("", SapRoleCompositionExpansion.Prepare(before, before.Where(row => row.RoleName != "P1").ToArray(), Names, Parents, Edges(), out var result, out _));
        Assert.Equal(Values([Role("P2"), Role("S1", "C")]), Values(result));
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("orphan")]
    [InlineData("differentperiod")]
    public void IncompleteCurrentClosureCannotBeUsedToInventOrRemoveChildren(string variant)
    {
        var before = variant switch
        {
            "missing" => new[] { Role("P1"), Role("S1", "C") },
            "orphan" => new[] { Role("S1", "C") },
            _ => new[] { Role("P1"), Role("S1", "C", "20010101"), Role("S2", "C") }
        };
        Assert.Equal("UnresolvedCompositeState", SapRoleCompositionExpansion.Prepare(before, [], Names, Parents, Edges(), out _, out _));
    }

    [Theory]
    [InlineData("unknownchild")]
    [InlineData("nested")]
    [InlineData("self")]
    public void RelevantInvalidCompositionIsRejected(string variant)
    {
        var edges = Edges(); edges[0].ChildRoleName = variant == "unknownchild" ? "MISSING" : variant == "nested" ? "P2" : "P1";
        Assert.Equal("InconsistentRoleComposition", SapRoleCompositionExpansion.Prepare([], [Role("P1")], Names, Parents, edges, out _, out _));
    }

    [Fact]
    public void UnrelatedCatalogInconsistencyDoesNotInventChildrenForTheAffectedParent()
    {
        var edges = Edges().Append(new SapRoleComposition { CompositeRoleName = "OTHER", ChildRoleName = "MISSING" }).ToArray();
        Assert.Equal("", SapRoleCompositionExpansion.Prepare([], [Role("P1")], Names, Parents, edges, out var result, out _));
        Assert.Equal(Values([Role("P1"), Role("S1", "C"), Role("S2", "C")]), Values(result));
    }

    [Theory]
    [InlineData("organization")]
    [InlineData("zerodate")]
    [InlineData("lowercase")]
    public void UnsupportedOriginOrValidityDoesNotEnterCompositeWriting(string variant)
    {
        var row = Role(variant == "lowercase" ? "ajeno" : "AJENO", variant == "organization" ? "X" : "", variant == "zerodate" ? "00000000" : "20000101");
        Assert.Equal("UnresolvedAssignmentOrigin", SapRoleCompositionExpansion.Prepare([row], [row, Role("P1")], Names, Parents, Edges(), out _, out _));
    }

    [Fact]
    public void AddingAndRemovingParentPreservesExistingDirectChildWithIdenticalPeriod()
    {
        Assert.Equal("", SapRoleCompositionExpansion.Prepare([Role("S1")], [Role("S1"), Role("P1")], Names, Parents, Edges(), out var granted, out _));
        Assert.Equal(Values([Role("P1"), Role("S1"), Role("S2", "C")]), Values(granted));
        Assert.Equal("", SapRoleCompositionExpansion.Prepare(granted, granted.Where(row => row.RoleName != "P1").ToArray(), Names, Parents, Edges(), out var revoked, out _));
        Assert.Equal(Values([Role("S1")]), Values(revoked));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void SamePeriodOriginTransitionPreservesParentAndRequiresOnlyTheChildOriginChange(bool grantDirect)
    {
        var current = new[] { Role("P1"), Role("S1", grantDirect ? "C" : ""), Role("S2", "C") };
        // El plan de alta conserva la fila heredada y agrega la directa; el de baja sólo quita la directa.
        var proposed = grantDirect ? current.Append(Role("S1")).ToArray() : current.Where(row => row.RoleName != "S1").ToArray();
        Assert.Equal("", SapRoleCompositionExpansion.Prepare(current, proposed, Names, Parents, Edges(), out var result, out var fingerprint));
        Assert.NotEmpty(fingerprint);
        var change = Assert.Single(SapRoleOriginTransition.Changes(current, result));
        Assert.Equal("S1", change.RoleName); Assert.Equal(grantDirect ? "" : "C", change.OriginFlag);
        Assert.True(SapRoleAssignmentValidation.AreEquivalent(result, SapRoleOriginTransition.ApplyToSnapshot(current, result)));
        var origins = current.Select(row => new SapRoleAssignmentOrigin { RoleName = row.RoleName, ValidFrom = row.ValidFrom,
            ValidTo = row.ValidTo, CompositeFlag = row.OriginFlag == "C" ? "X" : "" }).ToArray();
        Assert.Equal("", SapRoleCompositionExpansion.Prepare(current, current, Names, Parents, Edges(), out _, out fingerprint));
        var replacement = new[] { Role("P1"), Role("S1", grantDirect ? "" : "C"), Role("S2", "C") };
        Assert.Equal("", SapRoleWriteOriginValidation.ValidateComposition(current, replacement, origins, fingerprint, Names, Parents, Edges()));
    }

    [Fact]
    public void CoincidentDirectChildRemainsDirectForEveryParentAndUnrelatedChange()
    {
        var current = new[] { Role("P1"), Role("P2"), Role("S1"), Role("S2", "C") };
        Assert.Equal("", SapRoleCompositionExpansion.Prepare(current, [..current, Role("AJENO")], Names, Parents, Edges(), out var result, out _));
        Assert.Equal(Values([..current, Role("AJENO")]), Values(result));
        Assert.Equal("", SapRoleCompositionExpansion.Prepare(current, current.Where(row => row.RoleName != "P1").ToArray(), Names, Parents, Edges(), out result, out _));
        Assert.Equal(Values([Role("P2"), Role("S1")]), Values(result));
    }

    [Fact]
    public void EmptyCompositeIsSupportedAndFingerprintDetectsAChangedCatalogRegardlessOfOrdering()
    {
        Assert.Equal("", SapRoleCompositionExpansion.Prepare([], [Role("P1")], Names, Parents, [], out var result, out var initial));
        Assert.Equal("P1", Assert.Single(result).RoleName);
        Assert.Equal("", SapRoleCompositionExpansion.Prepare([], [Role("P1")], Names.Reverse().ToArray(), Parents.Reverse().ToArray(), [], out _, out var reordered));
        Assert.Equal(initial, reordered);
        Assert.Equal("", SapRoleCompositionExpansion.Prepare([], [Role("P1")], Names, Parents, Edges(), out _, out var changed));
        Assert.NotEqual(initial, changed);
    }

    [Fact]
    public void DerivedExpansionCannotExceedTheAssignmentLimit()
    {
        var before = Enumerable.Range(0, SapRoleAssignmentValidation.MaximumAssignments - 1).Select(i => Role("R" + i)).ToArray();
        var names = before.Select(row => row.RoleName).Concat(Names).ToArray();
        Assert.Equal("TooManyAssignments", SapRoleCompositionExpansion.Prepare(before, [..before, Role("P1")], names, Parents, Edges(), out _, out _));
    }

    [Fact]
    public void CompositionRequiresCompleteCatalogAndDoesNotTreatMissingDataAsEmpty()
    {
        Assert.Equal("IncompleteCompositionRead", SapRoleCompositionExpansion.Prepare([], [Role("P1")], Names, Parents, null, out _, out _));
    }

    [Theory]
    [InlineData("C", "X", "", "", true)]
    [InlineData("", "", "", "", true)]
    [InlineData("C", "", "", "", false)]
    [InlineData("", "X", "", "", false)]
    [InlineData("C", "X", "X", "", false)]
    [InlineData("C", "X", "", "X", false)]
    [InlineData("X", "", "X", "", false)]
    public void BapiAndAgrUsersMustAgreeOnTheActualOrigin(string bapi, string composite, string organization, string excluded, bool expected)
    {
        var row = Role("S1", bapi);
        Assert.Equal(expected, SapRoleCompositionExpansion.HasMatchingOrigins([row], [new() { RoleName = row.RoleName,
            ValidFrom = row.ValidFrom, ValidTo = row.ValidTo, CompositeFlag = composite, OrganizationFlag = organization, ExcludedFlag = excluded }]));
    }

    [Fact]
    public void WriterRejectsAChangedCatalogAndAProposalThatOmittedARequiredChild()
    {
        Assert.Equal("", SapRoleCompositionExpansion.Prepare([], [Role("P1")], Names, Parents, Edges(), out var expanded, out var fingerprint));
        Assert.Equal("", SapRoleWriteOriginValidation.ValidateComposition([], expanded, [], fingerprint, Names, Parents, Edges()));
        Assert.Equal("ConcurrentCompositionChange", SapRoleWriteOriginValidation.ValidateComposition([], expanded, [], fingerprint, Names, Parents, Edges().Skip(1).ToArray()));
        Assert.Equal("InvalidCompositeProposal", SapRoleWriteOriginValidation.ValidateComposition([], [Role("P1")], [], fingerprint, Names, Parents, Edges()));
        Assert.Equal("UnsupportedCompositeRole", SapRoleWriteOriginValidation.ValidateComposition([], expanded, [], null, Names, Parents, Edges()));
    }
}
