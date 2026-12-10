using SATAxis.Infrastructure.Services;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed class MatrixImportValidityTests
{
    [Theory]
    [InlineData("2026-11-30", "")]
    [InlineData("2026-11-30T18:00", "")]
    [InlineData("30/11/2026 18:00 -03:00", "")]
    [InlineData("2026-02-30T18:00:00Z", "")]
    [InlineData("", "2026-11-30T18:00:00+15:00")]
    [InlineData("2026-11-30T18:00:00Z", "2026-11-30T18:00:00Z")]
    [InlineData("2026-11-30T18:00:00-03:00", "2026-11-30T20:00:00Z")]
    public void InvalidOrAmbiguousValidityCannotBecomeAPermanentRow(string start, string end)
        => Assert.Throws<InvalidOperationException>(() => MatrixImportValidity.Read(new Dictionary<string, string>
            { ["ValidFrom"] = start, ["ValidTo"] = end }));

    [Theory]
    [InlineData("2026-11-30T18:00-03:00", "2026-12-01T00:00Z")]
    [InlineData("2026-11-30T21:00:00Z", "2026-12-01T00:00:00.0000000+00:00")]
    public void ExplicitZonesRepresentTheSameActualPeriod(string start, string end)
    {
        var result = MatrixImportValidity.Read(new Dictionary<string, string> { ["validfrom"] = start, ["VALIDTO"] = end });
        Assert.Equal(DateTimeOffset.Parse("2026-11-30T21:00:00Z"), result.ValidFrom);
        Assert.Equal(DateTimeOffset.Parse("2026-12-01T00:00:00Z"), result.ValidTo);
    }

    [Fact]
    public void MissingOrEmptyLimitsStayOpenAndRepeatedValidityColumnsAreRejected()
    {
        Assert.Equal(new MatrixImportValidity(null, null), MatrixImportValidity.Read(new Dictionary<string, string>()));
        Assert.Equal(new MatrixImportValidity(null, null), MatrixImportValidity.Read(new Dictionary<string, string> { ["ValidFrom"] = " ", ["ValidTo"] = "" }));
        Assert.False(MatrixImportValidity.ValidateColumns(["ValidTo", "VALIDTO"], out var message));
        Assert.Contains("repetida", message);
        Assert.Throws<InvalidOperationException>(() => MatrixImportValidity.Read(new Dictionary<string, string> { ["ValidTo"] = "", ["VALIDTO"] = "" }));
    }
}
