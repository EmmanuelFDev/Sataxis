using SATAxis.Sap.TestDataSetup;

namespace SATAxis.Application.Tests;

public sealed class SapZonalScenarioTests
{
    [Theory]
    [InlineData("default", "_PR1")]
    [InlineData("Demo", "")]
    public void PhysicalScenarioHasTwoMissingTwoExcessAndTenExpectedPermissionsPresent(string set, string suffix)
    {
        var accounts = new[] { "JGARCIA", "LSOSA", "CSUAREZ", "FALVAREZ" };
        var targets = accounts.Select(account => SapZonalScenario.Target(set, account + suffix)).ToArray();
        Assert.Equal(4, targets.Select(target => target.EmployeeNumber).Distinct().Count());
        var counts = targets.Select(target => SapZonalScenario.Counts(target.PresentRoles)).ToArray();
        Assert.Equal(10, counts.Sum(value => value.Conformities));
        Assert.Equal(2, counts.Sum(value => value.Missing));
        Assert.Equal(2, counts.Sum(value => value.Excess));
        Assert.Equal(4, targets[0].PresentRoles.Length);
        Assert.Equal(3, targets[3].PresentRoles.Length);
        Assert.Equal("SAP_BC_SPOOL_ADMIN", SapZonalScenario.ExcessRoleName);
        Assert.Contains(SapZonalScenario.ExcessRoleName, targets[0].PresentRoles);
        Assert.Contains(SapZonalScenario.ExcessRoleName, targets[1].PresentRoles);
        Assert.DoesNotContain(SapZonalScenario.ExcessRoleName, targets[2].PresentRoles);
        Assert.DoesNotContain(SapZonalScenario.ExcessRoleName, targets[3].PresentRoles);
        Assert.Equal(new[] { "SAP_BC_ENDUSER", "SAP_BC_BATCH_ADMIN", "SAP_BC_SPOOL_ADMIN" }, targets[1].PresentRoles);
        Assert.Equal(new[] { "SAP_BC_ENDUSER", "SAP_BC_SRV_USER" }, targets[2].PresentRoles);
        foreach (var target in targets)
            Assert.All(SapZonalScenario.Assignments(target.PresentRoles), assignment =>
            {
                Assert.Contains(assignment.RoleName, SapZonalScenario.RoleNames);
                Assert.Equal("", assignment.OriginFlag);
                Assert.Equal("20000101", assignment.ValidFrom);
                Assert.Equal("99991231", assignment.ValidTo);
            });
    }

    [Theory]
    [InlineData("SAP_ALL")]
    [InlineData("SAP_BC_BMT_WFM_CONTROLLER")]
    public void ScenarioDoesNotAcceptAnotherExcessRole(string role)
        => Assert.Throws<ArgumentException>(() => SapZonalScenario.Counts(["SAP_BC_ENDUSER", role]));

    [Fact]
    public void ScenarioDoesNotCountRepeatedAssignmentsAsExcess()
        => Assert.Throws<ArgumentException>(() => SapZonalScenario.Counts(["SAP_BC_ENDUSER", "SAP_BC_ENDUSER"]));

    [Theory]
    [InlineData("default", "JGARCIA")]
    [InlineData("Demo", "JGARCIA_PR1")]
    [InlineData("Demo", "MACOSTA")]
    [InlineData("Demo", "SAP*")]
    [InlineData("Demo", "SVC_SATAXIS")]
    [InlineData("otro", "JGARCIA")]
    public void PhysicalScenarioRejectsOtherSetsPeopleAndTechnicalAccounts(string set, string account)
        => Assert.Throws<ArgumentException>(() => SapZonalScenario.Target(set, account));
}
