using SATAxis.Application.Common;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed class SelectionChangeSetTests
{
    [Fact]
    public void Calculate_BothEmpty_ReturnsEmptySets()
    {
        var result = SelectionChangeSet.Calculate(
            Array.Empty<string>(),
            Array.Empty<string>());

        Assert.Empty(result.Requested);
        Assert.Empty(result.Added);
        Assert.Empty(result.Removed);
        Assert.Empty(result.Unchanged);
        Assert.Empty(result.Duplicates);
    }

    [Fact]
    public void Calculate_OnlyAdded_ReturnsAllInAddedAndRequested()
    {
        var result = SelectionChangeSet.Calculate(
            Array.Empty<string>(),
            new[] { "A", "B" });

        Assert.Equal(new[] { "A", "B" }, result.Requested);
        Assert.Equal(new[] { "A", "B" }, result.Added);
        Assert.Empty(result.Removed);
        Assert.Empty(result.Unchanged);
        Assert.Empty(result.Duplicates);
    }

    [Fact]
    public void Calculate_OnlyRemoved_ReturnsAllInRemoved()
    {
        var result = SelectionChangeSet.Calculate(
            new[] { "A", "B" },
            Array.Empty<string>());

        Assert.Empty(result.Requested);
        Assert.Empty(result.Added);
        Assert.Equal(new[] { "A", "B" }, result.Removed);
        Assert.Empty(result.Unchanged);
        Assert.Empty(result.Duplicates);
    }

    [Fact]
    public void Calculate_OnlyUnchanged_ReturnsAllInUnchanged()
    {
        var result = SelectionChangeSet.Calculate(
            new[] { "A", "B" },
            new[] { "A", "B" });

        Assert.Equal(new[] { "A", "B" }, result.Requested);
        Assert.Empty(result.Added);
        Assert.Empty(result.Removed);
        Assert.Equal(new[] { "A", "B" }, result.Unchanged);
        Assert.Empty(result.Duplicates);
    }

    [Fact]
    public void Calculate_SimultaneousAddedAndRemoved_CalculatesCorrectly()
    {
        var result = SelectionChangeSet.Calculate(
            new[] { "A", "B", "C" },
            new[] { "B", "C", "D", "D" });

        Assert.Equal(new[] { "B", "C", "D" }, result.Requested);
        Assert.Equal(new[] { "D" }, result.Added);
        Assert.Equal(new[] { "A" }, result.Removed);
        Assert.Equal(new[] { "B", "C" }, result.Unchanged);
        Assert.Equal(new[] { "D" }, result.Duplicates);
    }

    [Fact]
    public void Calculate_DuplicatesInRequested_NormalizesRequestedAndExposesDuplicates()
    {
        var result = SelectionChangeSet.Calculate(
            Array.Empty<int>(),
            new[] { 1, 2, 2, 3, 3, 3 });

        Assert.Equal(new[] { 1, 2, 3 }, result.Requested);
        Assert.Equal(new[] { 1, 2, 3 }, result.Added);
        Assert.Equal(new[] { 2, 3 }, result.Duplicates);
    }

    [Fact]
    public void Calculate_DuplicatesInCurrent_NormalizesCurrentWithoutAffectingUnchanged()
    {
        var result = SelectionChangeSet.Calculate(
            new[] { "A", "A", "B" },
            new[] { "B" });

        Assert.Equal(new[] { "B" }, result.Requested);
        Assert.Empty(result.Added);
        Assert.Equal(new[] { "A" }, result.Removed);
        Assert.Equal(new[] { "B" }, result.Unchanged);
        Assert.Empty(result.Duplicates);
    }

    [Fact]
    public void Calculate_StableOrder_PreservesRequestedAndCurrentOrder()
    {
        var result = SelectionChangeSet.Calculate(
            new[] { "Z", "Y", "X" },
            new[] { "B", "Y", "A" });

        Assert.Equal(new[] { "B", "Y", "A" }, result.Requested);
        Assert.Equal(new[] { "B", "A" }, result.Added);
        Assert.Equal(new[] { "Z", "X" }, result.Removed);
        Assert.Equal(new[] { "Y" }, result.Unchanged);
    }

    [Fact]
    public void Calculate_CustomComparer_UsesComparerForEquality()
    {
        var result = SelectionChangeSet.Calculate(
            new[] { "apple", "BANANA" },
            new[] { "Apple", "orange" },
            StringComparer.OrdinalIgnoreCase);

        Assert.Equal(new[] { "Apple", "orange" }, result.Requested);
        Assert.Equal(new[] { "orange" }, result.Added);
        Assert.Equal(new[] { "BANANA" }, result.Removed);
        Assert.Equal(new[] { "Apple" }, result.Unchanged);
    }

    [Fact]
    public void Calculate_NullArguments_ThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(() =>
            SelectionChangeSet.Calculate<string>(null!, Array.Empty<string>()));

        Assert.Throws<ArgumentNullException>(() =>
            SelectionChangeSet.Calculate<string>(Array.Empty<string>(), null!));
    }

    [Fact]
    public void Calculate_IdenticalSelections_ReturnsNoAddedOrRemoved()
    {
        var result = SelectionChangeSet.Calculate(
            new[] { 10, 20, 30 },
            new[] { 10, 20, 30 });

        Assert.Equal(new[] { 10, 20, 30 }, result.Requested);
        Assert.Empty(result.Added);
        Assert.Empty(result.Removed);
        Assert.Equal(new[] { 10, 20, 30 }, result.Unchanged);
        Assert.Empty(result.Duplicates);
    }

    [Fact]
    public void Calculate_RequestedEmptyWithCurrentItems_AllRemoved()
    {
        var result = SelectionChangeSet.Calculate(
            new[] { "One", "Two" },
            Array.Empty<string>());

        Assert.Empty(result.Requested);
        Assert.Empty(result.Added);
        Assert.Equal(new[] { "One", "Two" }, result.Removed);
        Assert.Empty(result.Unchanged);
    }
}
