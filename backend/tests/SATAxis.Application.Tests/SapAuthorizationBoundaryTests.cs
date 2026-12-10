using SATAxis.Infrastructure.Services.Sap;
using SATAxis.Sap.Contracts;

namespace SATAxis.Application.Tests;

public sealed class SapAuthorizationBoundaryTests
{
    [Theory]
    [InlineData(SapBridgeProtocol.ReadAccountNames)]
    [InlineData(SapBridgeProtocol.ReadRoleCatalog)]
    [InlineData(SapBridgeProtocol.ReadUserRoles)]
    [InlineData(SapBridgeProtocol.ReadUserRoleInventory)]
    [InlineData(SapBridgeProtocol.PreviewUserRoles)]
    public async Task SuccessfulConnectionDoesNotTurnAuthorizationDenialIntoAbsenceEvidence(string operation)
    {
        var client = new SapRoleClient(SapRoleClientTests.AdapterPath, Path.GetTempPath());
        var configuration = SapRoleClientTests.Configuration("authorizationdenied");
        var connection = await client.TestConnectionAsync(configuration);
        Assert.True(connection.Success);
        Assert.True(connection.ConnectionVerified);

        var result = await (operation switch
        {
            SapBridgeProtocol.ReadAccountNames => client.ReadAccountInventoryAsync(configuration),
            SapBridgeProtocol.ReadRoleCatalog => client.ReadRoleCatalogAsync(configuration),
            SapBridgeProtocol.ReadUserRoles => client.ReadUserRolesAsync(configuration, "ZSAXRFC01"),
            SapBridgeProtocol.ReadUserRoleInventory => client.ReadUserRoleInventoryAsync(configuration, "ZSAXRFC01"),
            SapBridgeProtocol.PreviewUserRoles => client.PreviewUserRolesAsync(configuration),
            _ => throw new ArgumentOutOfRangeException(nameof(operation))
        });

        Assert.False(result.Success);
        Assert.Equal("AuthorizationRejected", result.ErrorCode);
        Assert.Equal("SAP.Middleware.Connector.RfcAbapRuntimeException", result.TechnicalErrorType);
        Assert.False(result.MutationPossible);
        Assert.False(result.AccountInventoryComplete);
        Assert.False(result.RoleCatalogComplete);
        Assert.False(result.RoleCompositionComplete);
        Assert.False(result.AssignmentOriginsComplete);
        Assert.Empty(result.Roles);
        Assert.Empty(result.Accounts);
        Assert.Null(result.AccountNames);
        Assert.Null(result.RoleNames);
        Assert.Null(result.AssignmentOrigins);
        Assert.Null(result.RoleCompositions);
    }
}
