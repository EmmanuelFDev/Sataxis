using SATAxis.Sap.Contracts;

namespace SATAxis.Application.Tests;

public sealed class SapRoleOriginTransitionTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void IntermediateSnapshotChangesOnlyExistingChildOriginAndPreservesPendingPeriod(bool grant)
    {
        var current = new[] { Role("PADRE"), Role("HIJO", grant ? "C" : ""), Role("HERMANO", "C"),
            Role("HIJO", "", "20900101", "20901231") };
        var proposed = new[] { Role("PADRE"), Role("HIJO", grant ? "" : "C"), Role("HERMANO", "C") };
        var change = Assert.Single(SapRoleOriginTransition.Changes(current, proposed));
        Assert.Equal("HIJO", change.RoleName); Assert.Equal(grant ? "" : "C", change.OriginFlag);
        var intermediate = SapRoleOriginTransition.ApplyToSnapshot(current, proposed);
        Assert.True(SapRoleAssignmentValidation.AreEquivalent(proposed.Append(current[3]).ToArray(), intermediate));
        Assert.Empty(SapRoleOriginTransition.Changes(intermediate, proposed));
        Assert.Equal(grant ? "C" : "", current[1].OriginFlag);
        change.OriginFlag = "X";
        Assert.Equal(grant ? "" : "C", intermediate[1].OriginFlag);
    }

    [Fact]
    public void AddingRemovingOrReschedulingRowsDoesNotInventAnOriginTransition()
    {
        Assert.Empty(SapRoleOriginTransition.Changes([Role("OTRO"), Role("HIJO", "C")],
            [Role("OTRO"), Role("NUEVO"), Role("HIJO", "", "20261018", "99991231")]));
    }

    [Fact]
    public void UnrelatedUnknownOriginCanBePreservedButCannotBeChanged()
    {
        Assert.Empty(SapRoleOriginTransition.Changes([Role("OTRO", "X")], [Role("OTRO", "X"), Role("NUEVO")]));
        Assert.Throws<ArgumentException>(() => SapRoleOriginTransition.Changes([Role("OTRO", "X")], [Role("OTRO")]));
    }

    [Fact]
    public void DuplicatedPhysicalKeysAreNotAnUnambiguousIntermediateState()
    {
        Assert.Throws<ArgumentException>(() => SapRoleOriginTransition.Changes([Role("HIJO"), Role("HIJO", "C")], [Role("HIJO")]));
        Assert.Throws<ArgumentException>(() => SapRoleOriginTransition.Changes([Role("HIJO")], [Role("HIJO"), Role("HIJO", "C")]));
    }

    private static SapRoleAssignment Role(string name, string origin = "", string from = "20000101", string to = "99991231") =>
        new() { RoleName = name, OriginFlag = origin, ValidFrom = from, ValidTo = to };
}
