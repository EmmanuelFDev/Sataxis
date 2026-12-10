using SATAxis.Infrastructure.Services.Sap;
using SATAxis.Sap.Contracts;

namespace SATAxis.Application.Tests;

public sealed class SapRoleCatalogTests
{
    private static SapRoleClient Client() => new(SapRoleClientTests.AdapterPath, Path.GetTempPath());

    [Fact]
    public async Task CatalogIncludesUnassignedRolesWithoutClaimingAccountOrAssignmentCoverage()
    {
        var response = await Client().ReadRoleCatalogAsync(SapRoleClientTests.Configuration());
        Assert.True(response.Success); Assert.True(response.RoleCatalogComplete);
        Assert.Contains("Z_SIN_USUARIOS", response.RoleNames!);
        Assert.Empty(response.Roles); Assert.Empty(response.Accounts);
        Assert.Null(response.AccountNames); Assert.False(response.AccountInventoryComplete);
        Assert.False(response.MutationPossible);
        Assert.True(response.RoleCompositionComplete); Assert.Empty(response.CompositeRoleNames!); Assert.Empty(response.RoleCompositions!);
        Assert.True(SapBridgeProtocol.IsReadOperation(SapBridgeProtocol.ReadRoleCatalog));
    }

    [Theory]
    [InlineData("catalogpartial")]
    [InlineData("catalogduplicate")]
    [InlineData("catalogcase")]
    [InlineData("catalogspace")]
    [InlineData("catalognull")]
    [InlineData("cataloglong")]
    [InlineData("catalogcontrol")]
    [InlineData("catalogoverflow")]
    [InlineData("catalogmixed")]
    [InlineData("catalogassignment")]
    [InlineData("catalogfailure")]
    [InlineData("warning")]
    public async Task InvalidCatalogPublishesNoNamesOrCoverage(string mode)
    {
        var response = await Client().ReadRoleCatalogAsync(SapRoleClientTests.Configuration(mode));
        Assert.False(response.Success); Assert.Equal("InvalidResponse", response.ErrorCode);
        Assert.Null(response.RoleNames); Assert.False(response.RoleCatalogComplete);
    }

    [Fact]
    public async Task EmptyCatalogDiffersFromLimitOrAuthorizationFailure()
    {
        var empty = await Client().ReadRoleCatalogAsync(SapRoleClientTests.Configuration("catalogempty"));
        Assert.True(empty.Success); Assert.True(empty.RoleCatalogComplete); Assert.Empty(empty.RoleNames!);
        var limit = await Client().ReadRoleCatalogAsync(SapRoleClientTests.Configuration("cataloglimit"));
        Assert.False(limit.Success); Assert.Equal("RoleCatalogLimitExceeded", limit.ErrorCode);
        Assert.Null(limit.RoleNames); Assert.False(limit.RoleCatalogComplete);
        var rejected = await Client().ReadRoleCatalogAsync(SapRoleClientTests.Configuration("reject"));
        Assert.False(rejected.Success); Assert.Equal("AuthenticationRejected", rejected.ErrorCode);
        Assert.Null(rejected.RoleNames); Assert.False(rejected.RoleCatalogComplete);
    }

    [Fact]
    public async Task OtherOperationsCannotClaimCatalogCoverage()
    {
        var response = await Client().ReadUserRolesAsync(SapRoleClientTests.Configuration("catalogleak"), "JPEREZ");
        Assert.False(response.Success); Assert.Equal("InvalidResponse", response.ErrorCode);
        Assert.Null(response.RoleNames); Assert.False(response.RoleCatalogComplete);
    }

    [Fact]
    public async Task CatalogHonorsCancellation()
    {
        using var cancellation = new CancellationTokenSource(); cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            Client().ReadRoleCatalogAsync(SapRoleClientTests.Configuration(), cancellation.Token));
    }

    [Fact]
    public async Task CompositionIncludesEmptyCompositeRolesWithoutInventingUserAssignments()
    {
        var read = await Client().ReadRoleCatalogAsync(SapRoleClientTests.Configuration("compositionvalid"));
        Assert.True(read.Success); Assert.True(read.RoleCompositionComplete);
        Assert.Contains("Z_COMP_VACIO", read.CompositeRoleNames!); Assert.Equal(2, read.RoleCompositions!.Length);
        Assert.True(SapRoleCatalogValidation.IsConsistentComposition(read.RoleNames, read.CompositeRoleNames, read.RoleCompositions));
        Assert.Empty(read.Roles); Assert.Empty(read.Accounts); Assert.Null(read.AssignmentOrigins);
    }

    [Theory]
    [InlineData("compositionpartial")]
    [InlineData("compositionmissing")]
    [InlineData("compositionduplicate")]
    [InlineData("compositionoverflow")]
    public async Task IncompleteOrMalformedCompositionPublishesNoCatalog(string mode)
    {
        var read = await Client().ReadRoleCatalogAsync(SapRoleClientTests.Configuration(mode));
        Assert.False(read.Success); Assert.False(read.RoleCatalogComplete); Assert.False(read.RoleCompositionComplete);
        Assert.Null(read.RoleNames); Assert.Null(read.RoleCompositions); Assert.Null(read.CompositeRoleNames);
    }

    [Theory]
    [InlineData("compositionunknown")]
    [InlineData("compositionparent")]
    [InlineData("compositionnested")]
    [InlineData("compositionself")]
    [InlineData("compositionunknownparent")]
    public async Task InconsistentCompositionRemainsEvidenceButCannotBeUsedAsAValidGraph(string mode)
    {
        var read = await Client().ReadRoleCatalogAsync(SapRoleClientTests.Configuration(mode));
        Assert.True(read.Success); Assert.True(read.RoleCompositionComplete);
        Assert.NotEmpty(read.RoleCompositions!);
        Assert.False(SapRoleCatalogValidation.IsConsistentComposition(read.RoleNames, read.CompositeRoleNames, read.RoleCompositions));
        Assert.Empty(read.Roles); Assert.Empty(read.Accounts);
    }

    [Fact]
    public async Task CompositionCannotLeakIntoAnIdentityOrWriterRead()
    {
        var read = await Client().ReadUserRolesAsync(SapRoleClientTests.Configuration("compositionleak"), "JPEREZ");
        Assert.False(read.Success); Assert.Null(read.RoleCompositions); Assert.False(read.RoleCompositionComplete);
    }
}
