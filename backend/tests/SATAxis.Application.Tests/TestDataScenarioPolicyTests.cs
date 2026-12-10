using SATAxis.Application.TestData.Sets.Default;
using SATAxis.Application.TestData;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed class TestDataScenarioPolicyTests
{
    [Fact]
    public void ScenarioContractIsEnterpriseSizedStableAndDeterministic()
    {
        Assert.Equal("enterprise-access-certification", TestDataScenarioPolicy.ScenarioId);
        Assert.Equal(1, TestDataScenarioPolicy.ScenarioRevision);
        Assert.Equal("SATAXIS-TEST-", TestDataScenarioPolicy.Prefix);
        Assert.Equal(200, TestDataScenarioPolicy.LastPersonSequence);
        Assert.Equal(194, TestDataScenarioPolicy.GeneratedPersonCount);
        Assert.Equal(13, TestDataScenarioPolicy.ReusedDocumentedPersonCount);
        Assert.Equal(5, TestDataScenarioPolicy.TerminatedPersonCount);
        Assert.Equal(194, TestDataScenarioPolicy.PersonCount);
        Assert.Equal(0, TestDataScenarioPolicy.CompanyCount);
        Assert.Equal(2, TestDataScenarioPolicy.GeneratedApplicationCount);
        Assert.Equal(13, TestDataScenarioPolicy.DocumentedApplicationCount);
        Assert.Equal(12, TestDataScenarioPolicy.CatalogOnlyApplicationCount);
        Assert.Equal(27, TestDataScenarioPolicy.ApplicationCount);
        Assert.Equal(3, TestDataScenarioPolicy.TechnicalPlatformCount);
        Assert.Equal(7, TestDataScenarioPolicy.BusinessProcessCount);
        Assert.Equal(14, TestDataScenarioPolicy.DocumentedApplicationBusinessProcessCount);
        Assert.Equal(7, TestDataScenarioPolicy.AgileTribeBusinessProcessCount);
        Assert.Equal(11, TestDataScenarioPolicy.BranchCount);
        Assert.Equal(11, TestDataScenarioPolicy.BranchStaffPerBranch);
        Assert.Equal(12, TestDataScenarioPolicy.BranchSequenceSlotCount);
        Assert.Equal(132, TestDataScenarioPolicy.BranchPersonSequenceCount);
        Assert.Equal(127, TestDataScenarioPolicy.BranchEmployeeCount);
        Assert.Equal(67, TestDataScenarioPolicy.HeadOfficeEmployeeCount);
        Assert.Equal(0, TestDataScenarioPolicy.CampaignCount);
        Assert.Equal(324, TestDataScenarioPolicy.MinimumAccountCount);
        Assert.Equal(11, TestDataScenarioPolicy.SatControlStageAccountCount);
        Assert.Equal(178, TestDataScenarioPolicy.SoftwareSecurityAccountCount);
        Assert.Equal(517, TestDataScenarioPolicy.TotalAccountCount);
        Assert.Equal(4, TestDataScenarioPolicy.SapAccountCount);
        Assert.Equal("SATAXIS-TEST-0001", TestDataScenarioPolicy.EmployeeNumber(1));
        Assert.Equal("SATAXIS-TEST-0200", TestDataScenarioPolicy.EmployeeNumber(200));
        Assert.Equal("jperez", TestDataScenarioPolicy.Username("José", "Pérez", 7));
        Assert.Equal("macosta", TestDataScenarioPolicy.UsernameStem("María", "Acosta"));
        Assert.Equal("jgarcia", TestDataScenarioPolicy.UniqueDirectoryUsername("Juan", "García", 1));
        Assert.Equal("jgarcia02", TestDataScenarioPolicy.UniqueDirectoryUsername("Juan", "García", 2));
        Assert.Equal("jgarcia_pr1", TestDataScenarioPolicy.PlatformUsername("jgarcia", "CORE"));
        Assert.Equal("jgarciasql_pr1", TestDataScenarioPolicy.PlatformUsername("jgarcia", "COMM"));
        Assert.Equal("jgarciasql_pr1", TestDataScenarioPolicy.PlatformUsername("jgarcia", "DATA"));
        Assert.Equal("jgarciasap_pr1", TestDataScenarioPolicy.PlatformUsername("jgarcia", "SAPFI"));
        Assert.Equal("jgarciacrm_pr1", TestDataScenarioPolicy.PlatformUsername("jgarcia", "CRM"));
        Assert.Equal(TestDataScenarioPolicy.Username("José", "Pérez", 7), TestDataScenarioPolicy.Username("José", "Pérez", 7));
    }

    [Fact]
    public void ScenarioContainsTheExpectedTerminatedPopulation()
    {
        Assert.Equal(TestDataScenarioPolicy.TerminatedPersonCount,
            Enumerable.Range(1, TestDataScenarioPolicy.LastPersonSequence)
                .Where(TestDataScenarioPolicy.IsIncludedPersonSequence)
                .Count(TestDataScenarioPolicy.IsTerminated));
    }

    [Fact]
    public void RemovedPeopleLeaveStableGapsWithoutChangingTheLastIdentities()
    {
        var included = Enumerable.Range(1, TestDataScenarioPolicy.LastPersonSequence)
            .Where(TestDataScenarioPolicy.IsIncludedPersonSequence).ToArray();
        Assert.Equal(TestDataScenarioPolicy.GeneratedPersonCount, included.Length);
        Assert.Equal(new[] { 52, 64, 76, 88, 100, 184 },
            Enumerable.Range(1, TestDataScenarioPolicy.LastPersonSequence).Except(included));
        Assert.Contains(200, included);
        Assert.Equal(new[] { 196, 197, 198, 199, 200 }, included.Where(TestDataScenarioPolicy.IsTerminated));
    }

    [Fact]
    public void InvalidPersonSequencesAreRejected()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => TestDataScenarioPolicy.EmployeeNumber(0));
        Assert.Throws<ArgumentOutOfRangeException>(() => TestDataScenarioPolicy.EmployeeNumber(201));
        Assert.Throws<ArgumentOutOfRangeException>(() => TestDataScenarioPolicy.Username("Ana", "Pérez", 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => TestDataScenarioPolicy.UniqueDirectoryUsername("Ana", "Pérez", 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => TestDataScenarioPolicy.IsTerminated(201));
    }
    [Fact]
    public void ScenarioCompletenessContractIsCentralizedAndExact()
    {
        Assert.False(TestDataScenarioPolicy.IsComplete(
            TestDataScenarioPolicy.PersonCount,
            2,
            TestDataScenarioPolicy.ApplicationCount,
            TestDataScenarioPolicy.CampaignCount));
        Assert.True(TestDataScenarioPolicy.IsComplete(
            TestDataScenarioPolicy.PersonCount,
            TestDataScenarioPolicy.TechnicalPlatformCount,
            TestDataScenarioPolicy.ApplicationCount,
            TestDataScenarioPolicy.CampaignCount));

        Assert.False(TestDataScenarioPolicy.IsComplete(
            TestDataScenarioPolicy.PersonCount,
            TestDataScenarioPolicy.TechnicalPlatformCount,
            TestDataScenarioPolicy.ApplicationCount,
            TestDataScenarioPolicy.CampaignCount + 1));
        Assert.False(TestDataScenarioPolicy.IsComplete(
            TestDataScenarioPolicy.PersonCount,
            TestDataScenarioPolicy.TechnicalPlatformCount,
            TestDataScenarioPolicy.ApplicationCount + 1,
            TestDataScenarioPolicy.CampaignCount));
    }

}
