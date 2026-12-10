using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class ActiveDirectoryGroupCoverageTests
{
    [Theory]
    [InlineData("memberOf;range=0-1499")]
    [InlineData("memberOf;range=1500-*")]
    [InlineData("MEMBEROF;RANGE=0-*")]
    public void RangedMembershipKeepsPositiveEvidenceWithoutProvingAbsence(string attribute)
    {
        var observation = ConnectorCaptureService.ReadActiveDirectoryGroups(
            new Dictionary<string, IReadOnlyList<string>>
            {
                [attribute] = ["CN=Grupo conocido,DC=example", "CN=Otro grupo,DC=example"],
                ["memberOffice"] = ["No es una membresía"]
            }, "memberOf");

        Assert.False(observation.Complete);
        Assert.Equal(2, observation.Values.Count);
        Assert.Contains("CN=Grupo conocido,DC=example", observation.Values);
    }

    [Fact]
    public void OrdinaryMembershipAndEmptyMembershipKeepTheirCompleteContract()
    {
        var observation = ConnectorCaptureService.ReadActiveDirectoryGroups(
            new Dictionary<string, IReadOnlyList<string>> { ["MEMBEROF"] = ["CN=Grupo,DC=example"] }, "memberOf");
        Assert.True(observation.Complete);
        Assert.Single(observation.Values);
        var empty = ConnectorCaptureService.ReadActiveDirectoryGroups(
            new Dictionary<string, IReadOnlyList<string>>(), "memberOf");
        Assert.True(empty.Complete);
        Assert.Empty(empty.Values);
    }
}
