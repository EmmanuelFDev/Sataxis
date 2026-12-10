using SATAxis.Infrastructure.Services.Sap;
using SATAxis.Sap.Contracts;

namespace SATAxis.Application.Tests;

public sealed class SapRoleChangePreconditionTests
{
    private const string Scope = "origen-canonico-de-prueba:revision-1";
    private static SapRoleChangeRequest Change() => new("ZSAXRFC01", "Z_OBJETIVO", "Revoke", "20260101", "99991231")
        { AccountSourceScope = Scope };
    private static SapRoleAssignment Role(string name) => new() { RoleName = name, ValidFrom = "20260101", ValidTo = "99991231" };
    private static SapBridgeResponse Read() => new()
    {
        Success = true, ConnectionVerified = true, NcoLoaded = true, Operation = SapBridgeProtocol.ReadUserRoles,
        AccountName = "ZSAXRFC01", Roles = [Role("Z_OBJETIVO"), Role("Z_AJENO")]
    };

    [Fact]
    public void StandardBapiReadNeverInventsStableIdentityOrExecutionPermission()
    {
        var read = Read();
        var preview = SapRoleChangePlanner.Create(Change(), read);
        Assert.True(preview.Success); Assert.True(preview.RequiresChange); Assert.True(preview.PreviewOnly);
        Assert.False(preview.CanExecute); Assert.NotNull(preview.ObservedState);
        Assert.Contains("AccountRecreationNotDetected", preview.Limitations);
        Assert.Contains("ExternalConcurrencyNotExcluded", preview.Limitations);
        var bound = SapRoleChangePlanner.Create(Change(), Read()).ObservedState;
        var repeated = SapRoleChangePlanner.Create(Change() with { ExpectedState = bound }, read);
        Assert.True(repeated.Success); Assert.False(repeated.CanExecute);
    }

    [Fact]
    public void SameRolesDoNotAllowReusingTheProposalForAnotherAccount()
    {
        var expected = SapRoleChangePlanner.Create(Change(), Read()).ObservedState;
        Assert.NotNull(expected);
        var current = Read(); var request = Change() with { ExpectedState = expected };
        current.AccountName = "OTRA"; request = request with { AccountName = "OTRA" };
        var result = SapRoleChangePlanner.Create(request, current);
        Assert.False(result.Success); Assert.Equal("AccountNameChanged", result.ErrorCode); Assert.Empty(result.Before); Assert.Empty(result.After);
    }

    [Fact]
    public void ConnectionOrConnectorSourceRevisionInvalidatesThePreviousProposal()
    {
        var expected = SapRoleChangePlanner.Create(Change(), Read()).ObservedState;
        var result = SapRoleChangePlanner.Create(Change() with { ExpectedState = expected, AccountSourceScope = "otro-origen:revision-2" }, Read());
        Assert.False(result.Success); Assert.Equal("AccountSourceChanged", result.ErrorCode); Assert.Empty(result.After);
    }

    [Theory]
    [InlineData("added")]
    [InlineData("removed")]
    [InlineData("from")]
    [InlineData("to")]
    [InlineData("origin")]
    [InlineData("case")]
    public void ChangesToUnrelatedAssignmentsInvalidateTheWholeSetReplacement(string change)
    {
        var expected = SapRoleChangePlanner.Create(Change(), Read()).ObservedState;
        var current = Read();
        if (change == "added") current.Roles = [..current.Roles, Role("Z_NUEVO")];
        if (change == "removed") current.Roles = [current.Roles[0]];
        if (change == "from") current.Roles[1].ValidFrom = "20261017";
        if (change == "to") current.Roles[1].ValidTo = "20271017";
        if (change == "origin") current.Roles[1].OriginFlag = "X";
        if (change == "case") current.Roles[1].RoleName = "z_ajeno";
        var result = SapRoleChangePlanner.Create(Change() with { ExpectedState = expected }, current);
        Assert.False(result.Success); Assert.Equal("ConcurrentRoleChange", result.ErrorCode); Assert.Empty(result.After);
    }

    [Fact]
    public void RowOrderDoesNotCauseConflictAndMatchingSnapshotsStillDoNotAuthorizeWriting()
    {
        var first = SapRoleChangePlanner.Create(Change(), Read());
        var read = Read(); Array.Reverse(read.Roles);
        var second = SapRoleChangePlanner.Create(Change() with { ExpectedState = first.ObservedState }, read);
        Assert.True(second.Success); Assert.True(second.RequiresChange); Assert.Equal(first.ObservedState, second.ObservedState);
        Assert.False(second.CanExecute); Assert.True(second.PreviewOnly);
        Assert.Contains("ExternalConcurrencyNotExcluded", second.Limitations);
        Assert.Equal("Z_AJENO", Assert.Single(second.After).RoleName);
    }

    [Fact]
    public void SnapshotCannotBeChangedThroughMutableReadOrPlanDtos()
    {
        var read = Read(); var plan = SapRoleChangePlanner.Create(Change(), read);
        var expected = plan.ObservedState; Assert.NotNull(expected);
        read.AccountName = "OTRA";
        read.Roles[0].RoleName = "CAMBIO"; plan.Before[0].RoleName = "OTRO"; plan.After[0].ValidFrom = "20261017";
        var again = SapRoleChangePlanner.Create(Change() with { ExpectedState = expected }, Read());
        Assert.True(again.Success); Assert.Equal(expected, again.ObservedState);
        Assert.Equal("ZSAXRFC01", expected.AccountName);
        Assert.Equal("Z_AJENO", Assert.Single(again.After).RoleName);
    }

    [Theory]
    [InlineData("warning")]
    [InlineData("duplicate")]
    [InlineData("sample")]
    [InlineData("error")]
    [InlineData("rolesnull")]
    public void IncompleteReadsNeverProduceOrSatisfyAPrecondition(string mode)
    {
        var expected = SapRoleChangePlanner.Create(Change(), Read()).ObservedState;
        var current = Read();
        if (mode == "warning") current.Returns = [new() { Type = "W" }];
        if (mode == "duplicate") current.Roles = [current.Roles[0], current.Roles[0]];
        if (mode == "sample") current.Operation = SapBridgeProtocol.PreviewUserRoles;
        if (mode == "error") current.Success = false;
        if (mode == "rolesnull") current.Roles = null!;
        Assert.Null(SapRoleChangePrecondition.Capture(Scope, current));
        var result = SapRoleChangePlanner.Create(Change() with { ExpectedState = expected }, current);
        Assert.False(result.Success); Assert.Equal("IncompleteRead", result.ErrorCode); Assert.Null(result.ObservedState); Assert.Empty(result.After);
    }

    [Theory]
    [InlineData("inspect")]
    [InlineData("newpackage")]
    public async Task ContractAndPreconditionsWorkAcrossThePrivatePipeWithoutDependingOnNcoVersion(string mode)
    {
        var client = new SapRoleClient(SapRoleClientTests.AdapterPath, Path.GetTempPath());
        var request = Change() with { Operation = "Grant" };
        var first = await client.PrepareRoleChangeAsync(SapRoleClientTests.Configuration(mode), request);
        Assert.True(first.Success); Assert.NotNull(first.ObservedState);
        var second = await client.PrepareRoleChangeAsync(SapRoleClientTests.Configuration(mode), request with { ExpectedState = first.ObservedState });
        Assert.True(second.Success); Assert.Equal(first.ObservedState, second.ObservedState); Assert.False(second.CanExecute);
        Assert.DoesNotContain("Clave ficticia", System.Text.Json.JsonSerializer.Serialize(second));
    }

    [Fact]
    public async Task StandardReadDetectsChangesToUnrelatedRolesThroughThePrivatePipe()
    {
        var client = new SapRoleClient(SapRoleClientTests.AdapterPath, Path.GetTempPath());
        var first = await client.PrepareRoleChangeAsync(SapRoleClientTests.Configuration("inspect"), Change());
        Assert.True(first.Success); Assert.NotNull(first.ObservedState);
        var result = await client.PrepareRoleChangeAsync(SapRoleClientTests.Configuration("changedroles"), Change() with { ExpectedState = first.ObservedState });
        Assert.False(result.Success); Assert.Equal("ConcurrentRoleChange", result.ErrorCode); Assert.Empty(result.After);
    }

    [Theory]
    [InlineData("Grant")]
    [InlineData("Revoke")]
    public void OverlappingValidityObservedInIdesRequiresReview(string operation)
    {
        var read = Read();
        read.Roles = [new() { RoleName = "Z_OBJETIVO", ValidFrom = "20000101", ValidTo = "20991231" },
            new() { RoleName = "Z_OBJETIVO", ValidFrom = "20010101", ValidTo = "99991231" }];
        var result = SapRoleChangePlanner.Create(Change() with { Operation = operation }, read);
        Assert.False(result.Success); Assert.Equal("AmbiguousRoleValidity", result.ErrorCode); Assert.Empty(result.After);
    }

    [Fact]
    public async Task ExpectedSnapshotWithoutCanonicalSourceFailsBeforeOpeningAnRfcProcess()
    {
        var expected = SapRoleChangePlanner.Create(Change(), Read()).ObservedState;
        var client = new SapRoleClient("ejecutable-inexistente", "carpeta-inexistente");
        await Assert.ThrowsAsync<ArgumentException>(() => client.PrepareRoleChangeAsync(new Dictionary<string, string>(),
            Change() with { AccountSourceScope = "", ExpectedState = expected }));
    }
}
