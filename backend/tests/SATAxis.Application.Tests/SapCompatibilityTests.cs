using SATAxis.Infrastructure.Services.Sap;
using SATAxis.Sap.Contracts;

namespace SATAxis.Application.Tests;

public sealed class SapCompatibilityTests
{
    [Theory]
    [InlineData("BAPI_USER_GET_DETAIL")]
    [InlineData("BAPI_USER_ACTGROUPS_ASSIGN")]
    [InlineData("BAPI_TRANSACTION_COMMIT")]
    [InlineData("PRGN_RFC_CHANGE_USERS_IN_AGRS")]
    [InlineData("RFC_READ_TABLE")]
    public void ExtraFieldsDoNotInvalidateConsumedContractButBreakingChangesDo(string function)
    {
        var fields = SapRfcCompatibilityContract.RequiredFields(function).ToList();
        fields.Add(new() { Path = "NEW_OPTIONAL_PARAMETER", DataType = "CHAR", Length = 80, Direction = "IMPORT" });
        Assert.Equal("", SapRfcCompatibilityContract.Validate(function, fields));
        var required = fields[0];
        fields.RemoveAt(0);
        Assert.Contains(required.Path, SapRfcCompatibilityContract.Validate(function, fields));
        fields.Insert(0, required);
        var type = required.DataType;
        required.DataType = "XSTRING";
        Assert.Contains(required.Path, SapRfcCompatibilityContract.Validate(function, fields));
        required.DataType = type;
        var direction = required.Direction;
        required.Direction = "CHANGING";
        Assert.Contains(required.Path, SapRfcCompatibilityContract.Validate(function, fields));
        required.Direction = direction;
        var leaf = fields.First(x => x.Length != 0);
        leaf.Length++;
        Assert.Contains(leaf.Path, SapRfcCompatibilityContract.Validate(function, fields));
    }

    [Fact]
    public void MissingOrAmbiguousMetadataFailsClosed()
    {
        const string function = "BAPI_USER_GET_DETAIL";
        var fields = SapRfcCompatibilityContract.RequiredFields(function);
        Assert.NotEqual("", SapRfcCompatibilityContract.Validate(function, null!));
        Assert.NotEqual("", SapRfcCompatibilityContract.Validate(function, [..fields, fields[0]]));
        Assert.NotEqual("", SapRfcCompatibilityContract.Validate(function, [..fields, null!]));
        Assert.Throws<ArgumentException>(() => SapRfcCompatibilityContract.RequiredFields("CUSTOM_WRITE"));
    }

    [Fact]
    public void ProtocolClassifiesDiagnosticAsReadOnly()
    {
        Assert.True(SapBridgeProtocol.IsReadOperation(SapBridgeProtocol.InspectCompatibility));
        Assert.True(SapBridgeProtocol.IsSupportedOperation(SapBridgeProtocol.InspectCompatibility));
        Assert.DoesNotContain("BAPI_TRANSACTION_ROLLBACK", SapRfcCompatibilityContract.Functions);
    }

    [Theory]
    [InlineData("inspect", "3.0.2.0")]
    [InlineData("newpackage", "3.1.8.0")]
    public async Task ReportCrossesRealPipeWithoutBindingClientToProvider(string host, string version)
    {
        var result = await Client().InspectCompatibilityAsync(SapRoleClientTests.Configuration(host));
        Assert.True(result.Success, result.Message);
        Assert.True(result.ConnectionVerified);
        Assert.False(result.MutationPossible);
        Assert.Equal(version, result.NcoVersion);
        Assert.NotNull(result.Compatibility);
        Assert.True(SapCompatibilityReport.IsValid(result.Compatibility));
        Assert.Equal(10, result.Compatibility.Checks.Length);
        Assert.False(result.Compatibility.WriteOperationsVerified);
        Assert.False(result.Compatibility.CompleteInventoryVerified);
        Assert.Empty(result.Roles);
        Assert.Empty(result.Accounts);
    }

    [Theory]
    [InlineData("compatmissing")]
    [InlineData("compatwrite")]
    [InlineData("compatpartial")]
    [InlineData("compatduplicate")]
    [InlineData("compatcontradictory")]
    [InlineData("unverified")]
    public async Task RejectsIncompleteContradictoryOrWriteClaims(string host)
    {
        var result = await Client().InspectCompatibilityAsync(SapRoleClientTests.Configuration(host));
        Assert.False(result.Success);
        Assert.Equal("InvalidResponse", result.ErrorCode);
        Assert.Null(result.Compatibility);
    }

    [Fact]
    public async Task PreservesFailedPrerequisiteWithoutClaimingCompatibility()
    {
        var result = await Client().InspectCompatibilityAsync(SapRoleClientTests.Configuration("compatfailure"));
        Assert.False(result.Success);
        Assert.Equal("CompatibilityPrerequisiteFailed", result.ErrorCode);
        Assert.Equal("AuthorizationRejected", result.Compatibility!.Checks[0].ErrorCode);
        Assert.False(result.Compatibility.Checks[0].Passed);
    }

    [Fact]
    public async Task RemovesPasswordEvenFromDiagnosticMessages()
    {
        var configuration = SapRoleClientTests.Configuration("compatsecret");
        var result = await Client().InspectCompatibilityAsync(configuration);
        Assert.True(result.Success);
        Assert.DoesNotContain(configuration["password"], result.Compatibility!.Checks[0].Message);
    }

    [Theory]
    [InlineData("AuthorizationRejected", "authorizationdenied")]
    [InlineData("AuthenticationRejected", "reject")]
    public async Task FailingBeforeReportDoesNotBecomeInvalidSuccess(string error, string host)
    {
        var result = await Client().InspectCompatibilityAsync(SapRoleClientTests.Configuration(host));
        Assert.False(result.Success);
        Assert.Equal(error, result.ErrorCode);
        Assert.Null(result.Compatibility);
    }

    private static SapRoleClient Client() => new(SapRoleClientTests.AdapterPath, Path.GetTempPath());
}
