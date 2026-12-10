using SATAxis.Sap.Contracts;

namespace SATAxis.Application.Tests;

public sealed class SapRoleAssignmentValidationTests
{
    [Fact]
    public void WholeSetComparisonIncludesValidityAndOriginAndIgnoresOnlyOrder()
    {
        var a = new SapRoleAssignment { RoleName = "Z_A", ValidFrom = "20260101", ValidTo = "99991231" };
        var b = new SapRoleAssignment { RoleName = "Z_B", ValidFrom = "20260101", ValidTo = "99991231", OriginFlag = "X" };
        Assert.True(SapRoleAssignmentValidation.AreEquivalent([a, b], [b, a]));
        Assert.False(SapRoleAssignmentValidation.AreEquivalent([a, b], [a]));
        Assert.False(SapRoleAssignmentValidation.AreEquivalent([a, a], [a, a]));
        Assert.False(SapRoleAssignmentValidation.AreEquivalent(null, []));
        Assert.False(SapRoleAssignmentValidation.AreEquivalent([a], [new() { RoleName = "Z_A", ValidFrom = "20260102", ValidTo = "99991231" }]));
        Assert.False(SapRoleAssignmentValidation.AreEquivalent([a], [new() { RoleName = "Z_A", ValidFrom = "20260101", ValidTo = "99991231", OriginFlag = "X" }]));
    }

    [Fact]
    public void RoleSetsKeepDistinctValidityAndOriginsButRejectExactDuplicates()
    {
        SapRoleAssignment Role(string from = "20260101", string origin = "") => new()
            { RoleName = "Z_ROL", ValidFrom = from, ValidTo = "99991231", OriginFlag = origin };
        Assert.True(SapRoleAssignmentValidation.IsValidSet([]));
        Assert.True(SapRoleAssignmentValidation.IsValidSet([Role(), Role("20270101"), Role(origin: "X")]));
        Assert.False(SapRoleAssignmentValidation.IsValidSet([Role(), Role()]));
        Assert.False(SapRoleAssignmentValidation.IsValidSet([null!]));
        Assert.False(SapRoleAssignmentValidation.IsValidSet(null));
    }

    [Fact]
    public void RoleSetsRejectExcessBeforeAcceptingExternalEvidence()
    {
        var roles = Enumerable.Range(0, 10001).Select(index => new SapRoleAssignment
            { RoleName = "R" + index, ValidFrom = "20260101", ValidTo = "99991231" }).ToArray();
        Assert.False(SapRoleAssignmentValidation.IsValidSet(roles));
        Assert.True(SapRoleAssignmentValidation.IsValidSet(roles[..10000]));
    }

    [Theory]
    [InlineData("2000-01-01", "20000101")]
    [InlineData("9999-12-31", "99991231")]
    [InlineData("0000-00-00", "00000000")]
    [InlineData("00000000", "00000000")]
    [InlineData("20240229", "20240229")]
    public void NormalizesNcoDatesWithoutLosingSapSentinels(string value, string expected)
        => Assert.Equal(expected, SapRoleAssignmentValidation.NormalizeDate(value));

    [Theory]
    [InlineData("")]
    [InlineData("2026-02-30")]
    [InlineData("20230229")]
    [InlineData("01/01/2000")]
    [InlineData("2000-1-01")]
    [InlineData("20000101 ")]
    public void RejectsMalformedDates(string value)
        => Assert.Throws<FormatException>(() => SapRoleAssignmentValidation.NormalizeDate(value));

    [Fact]
    public void ReversedValidityAndMissingOriginAreNotAcceptedAsEvidence()
    {
        var role = new SapRoleAssignment { RoleName = "Z_ROL", ValidFrom = "20260101", ValidTo = "20251231" };
        Assert.False(SapRoleAssignmentValidation.IsValid(role));
        role.ValidTo = "99991231"; Assert.True(SapRoleAssignmentValidation.IsValid(role));
        role.OriginFlag = null!; Assert.False(SapRoleAssignmentValidation.IsValid(role));
    }
}
