using SATAxis.Infrastructure.Services.Sap;
using SATAxis.Sap.Contracts;

namespace SATAxis.Application.Tests;

public sealed class SapRoleInventoryReadTests
{
    private static SapRoleClient Client() => new(SapRoleClientTests.AdapterPath, Path.GetTempPath());

    [Theory]
    [InlineData("inventoryaddresswarning", "069")]
    [InlineData("inventorycompanywarning", "076")]
    public async Task InventoryPreservesOnlyProvenUnrelatedWarningsWithoutRelaxingIdentityOrWriter(string mode, string number)
    {
        var configuration = SapRoleClientTests.Configuration(mode);
        var inventory = await Client().ReadUserRoleInventoryAsync(configuration, "JPEREZ");
        Assert.True(SapRoleInventoryReadValidation.IsCompleteRead(inventory, "JPEREZ"));
        Assert.Single(inventory.Roles); Assert.Equal(number, Assert.Single(inventory.Returns).Number);
        Assert.False(SapRoleChangePrecondition.IsCompleteRead(inventory, "JPEREZ"));
        var strict = await Client().ReadUserRolesAsync(configuration, "JPEREZ");
        Assert.False(strict.Success); Assert.Empty(strict.Roles);
        var plan = await Client().PrepareRoleChangeAsync(configuration, new("JPEREZ", "Z_OTRO", "Grant", "20260101", "99991231"));
        Assert.False(plan.Success); Assert.False(plan.CanExecute);
    }

    [Theory]
    [InlineData("warning")]
    [InlineData("inventoryaddresserror")]
    [InlineData("inventoryotherclass")]
    [InlineData("operation")]
    [InlineData("unverified")]
    [InlineData("invaliddate")]
    [InlineData("inventoryleak")]
    [InlineData("catalogleak")]
    [InlineData("originmissing")]
    [InlineData("originpartial")]
    [InlineData("originduplicate")]
    [InlineData("originchangedrole")]
    [InlineData("originchangedperiod")]
    [InlineData("origininvalidflag")]
    public async Task InventoryRejectsOtherWarningsErrorsOrMismatchedEvidence(string mode)
    {
        var response = await Client().ReadUserRoleInventoryAsync(SapRoleClientTests.Configuration(mode), "JPEREZ");
        Assert.False(response.Success); Assert.False(SapRoleInventoryReadValidation.IsCompleteRead(response, "JPEREZ"));
        Assert.Empty(response.Roles);
        Assert.Null(response.AssignmentOrigins); Assert.False(response.AssignmentOriginsComplete);
    }

    [Theory]
    [InlineData("origincomposite", "", "X", "")]
    [InlineData("indirect", "X", "", "")]
    [InlineData("originexcluded", "", "", "X")]
    [InlineData("originunknown", "", "?", "")]
    public async Task InventoryPreservesDistinctOriginIndicatorsWithoutChangingBapiEvidence(string mode, string organization, string composite, string excluded)
    {
        var read = await Client().ReadUserRoleInventoryAsync(SapRoleClientTests.Configuration(mode), "JPEREZ");
        Assert.True(read.Success); Assert.True(SapRoleInventoryReadValidation.IsCompleteRead(read, "JPEREZ"));
        var origin = Assert.Single(read.AssignmentOrigins!);
        Assert.Equal(organization, origin.OrganizationFlag); Assert.Equal(composite, origin.CompositeFlag); Assert.Equal(excluded, origin.ExcludedFlag);
        Assert.Equal(mode == "indirect" ? "X" : "", Assert.Single(read.Roles).OriginFlag);
        Assert.False(SapRoleChangePrecondition.IsCompleteRead(read, "JPEREZ"));
    }

    [Fact]
    public async Task EmptyInventoryRequiresAnExplicitCompleteEmptyOriginRead()
    {
        var read = await Client().ReadUserRoleInventoryAsync(SapRoleClientTests.Configuration(), "SIN_ROLES");
        Assert.True(read.Success); Assert.Empty(read.Roles); Assert.Empty(read.AssignmentOrigins!); Assert.True(read.AssignmentOriginsComplete);
        read.AssignmentOrigins = null;
        Assert.False(SapRoleInventoryReadValidation.IsCompleteRead(read, "SIN_ROLES"));
    }

    [Fact]
    public async Task InventoryOriginEvidenceCannotLeakIntoTheWriterContract()
    {
        var read = await Client().ReadUserRolesAsync(SapRoleClientTests.Configuration("originleak"), "JPEREZ");
        Assert.False(read.Success); Assert.Null(read.AssignmentOrigins); Assert.False(read.AssignmentOriginsComplete);
    }
}
