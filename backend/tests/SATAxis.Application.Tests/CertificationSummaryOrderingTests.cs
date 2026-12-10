using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class CertificationSummaryOrderingTests
{
    [Fact]
    public void SqlLabelKeysKeepNaturalNumbersLeadingZeroesAndSpanishBaseCollation()
    {
        string[] source = ["Área 10", "Área 2", "Área 02", "Área 1b10", "Área 1b2", "Área 1", "área 001", "Área ０２", "Área ٢"];
        var comparer = Comparer<byte[]>.Create((left, right) => left.AsSpan().SequenceCompareTo(right));
        var actual = source.OrderBy(CertificationSummaryOrdering.LabelKey, comparer).ToArray();
        Assert.Equal(new[] { "Área 1", "área 001", "Área 1b2", "Área 1b10", "Área 2", "Área 02", "Área ０２", "Área ٢", "Área 10" }, actual);
        Assert.Equal(CertificationSummaryOrdering.LabelKey("Área 2"), CertificationSummaryOrdering.LabelKey("área 0002"));
        Assert.True(comparer.Compare(CertificationSummaryOrdering.LabelKey("Área 99999999999999999999"),
            CertificationSummaryOrdering.LabelKey("Área 100000000000000000000")) < 0);
    }
}
