using SATAxis.Infrastructure.Services.Sap;
using SATAxis.Sap.Contracts;

namespace SATAxis.Application.Tests;

public sealed class SapRoleChangePlannerTests
{
    private static SapRoleAssignment Role(string name = "Z_OBJETIVO", string from = "20261001", string to = "20261031", string origin = "") =>
        new() { RoleName = name, ValidFrom = from, ValidTo = to, OriginFlag = origin };

    private static SapBridgeResponse Read(params SapRoleAssignment[] roles) => new()
    {
        Success = true, ConnectionVerified = true, NcoLoaded = true, Operation = SapBridgeProtocol.ReadUserRoles,
        AccountName = "ZSAXRFC01", Roles = roles
    };

    private static SapRoleChangeRequest Change(string operation = "Grant", string from = "20261001", string to = "20261031") =>
        new("ZSAXRFC01", "Z_OBJETIVO", operation, from, to);

    private static string[] Values(IEnumerable<SapRoleAssignment> roles) => roles
        .Select(role => $"{role.RoleName}|{role.ValidFrom}|{role.ValidTo}|{role.OriginFlag}").ToArray();

    [Fact]
    public void GrantAddsIndependentDirectAssignmentWhenTheRoleIsAlreadyInherited()
    {
        var read = Read(Role("Z_PADRE", "20000101", "99991231"), Role(from: "20000101", to: "99991231", origin: "C"),
            Role("Z_HERMANO", "20000101", "99991231", "C"));
        var plan = SapRoleChangePlanner.Create(Change(), read);
        Assert.True(plan.Success); Assert.True(plan.RequiresChange);
        Assert.Equal(Values(read.Roles), Values(plan.After.Take(3)));
        Assert.Equal(Values([Role()]), Values(plan.After.Skip(3)));
        var repeated = SapRoleChangePlanner.Create(Change(), Read(plan.After.ToArray()));
        Assert.True(repeated.Success); Assert.False(repeated.RequiresChange);
        Assert.Equal(Values(plan.After), Values(repeated.After));
    }

    [Fact]
    public void RevokeRemovesOnlyTheDirectPeriodAndPreservesCompositeAndInheritedChildren()
    {
        var read = Read(Role("Z_PADRE", "20000101", "99991231"), Role(from: "20000101", to: "99991231", origin: "C"),
            Role("Z_HERMANO", "20000101", "99991231", "C"), Role());
        var plan = SapRoleChangePlanner.Create(Change("Revoke"), read);
        Assert.True(plan.Success); Assert.True(plan.RequiresChange);
        Assert.Equal(Values(read.Roles.Take(3)), Values(plan.After));
        Assert.Equal(4, read.Roles.Length);
        var repeated = SapRoleChangePlanner.Create(Change("Revoke"), Read(plan.After.ToArray()));
        Assert.True(repeated.Success); Assert.False(repeated.RequiresChange);
        Assert.Equal(Values(plan.After), Values(repeated.After));
    }

    [Fact]
    public void RevokeWithoutDirectAssignmentKeepsInheritedRoleAndItsParent()
    {
        var read = Read(Role("Z_PADRE"), Role(origin: "C"));
        var plan = SapRoleChangePlanner.Create(Change("Revoke"), read);
        Assert.True(plan.Success); Assert.False(plan.RequiresChange);
        Assert.Equal(Values(read.Roles), Values(plan.After));
    }

    [Fact]
    public void GrantPreservesUnrelatedPastFutureAndIndirectAssignmentsWithoutChangingTheRead()
    {
        var read = Read(Role("Z_AJENO", "20000101", "20001231"), Role("Z_FUTURO", "20270101", "99991231"),
            Role("Z_DERIVADO", "00000000", "99991231", "X"));
        var original = Values(read.Roles);
        var plan = SapRoleChangePlanner.Create(Change(), read);
        Assert.True(plan.Success); Assert.True(plan.RequiresChange); Assert.True(plan.PreviewOnly);
        Assert.Equal(original, Values(read.Roles)); Assert.Equal(original, Values(plan.Before));
        Assert.Equal(original, Values(plan.After.Take(3)));
        Assert.Equal("Z_OBJETIVO|20261001|20261031|", Values(plan.After)[3]);
        // Los snapshots no comparten los DTO mutables del transporte ni se alteran entre sí.
        read.Roles[0].RoleName = "CAMBIO_EXTERNO";
        Assert.Equal(original, Values(plan.Before));
        plan.After[0].RoleName = "CAMBIO_DEL_CONSUMIDOR";
        Assert.Equal(original, Values(plan.Before));
    }

    [Theory]
    [InlineData("20261001", "20261031")]
    [InlineData("20000101", "99991231")]
    public void GrantAlreadyCoveredDoesNotShortenOrDuplicateExistingValidity(string from, string to)
    {
        var read = Read(Role(from: from, to: to));
        var plan = SapRoleChangePlanner.Create(Change(), read);
        Assert.True(plan.Success); Assert.False(plan.RequiresChange);
        Assert.Equal(Values(read.Roles), Values(plan.After));
    }

    [Theory]
    [InlineData("Grant")]
    [InlineData("Revoke")]
    public void RepeatingAnExactChangeIsIdempotentWithoutTouchingOtherPeriods(string operation)
    {
        var before = new List<SapRoleAssignment> { Role("Z_AJENO"), Role(from: "20270101", to: "20271231") };
        if (operation == "Revoke") before.Add(Role());
        var request = Change(operation);
        var first = SapRoleChangePlanner.Create(request, Read(before.ToArray()));
        Assert.True(first.Success); Assert.True(first.RequiresChange);
        var repeated = SapRoleChangePlanner.Create(request, Read(first.After.ToArray()));
        Assert.True(repeated.Success); Assert.False(repeated.RequiresChange);
        Assert.Equal(Values(first.After), Values(repeated.After));
        Assert.Contains(first.After, value => value.RoleName == "Z_AJENO");
        Assert.Contains(first.After, value => value.RoleName == "Z_OBJETIVO" && value.ValidFrom == "20270101");
    }

    [Theory]
    [InlineData("Grant", "20260901", "20261015")]
    [InlineData("Grant", "20261015", "20261130")]
    [InlineData("Grant", "20261010", "20261020")]
    [InlineData("Revoke", "20260901", "20261015")]
    [InlineData("Revoke", "20261015", "20261130")]
    [InlineData("Revoke", "20000101", "99991231")]
    public void PartialOverlapsNeverWidenOrDeleteAnExistingPeriod(string operation, string from, string to)
    {
        var read = Read(Role(from: from, to: to));
        var original = Values(read.Roles);
        var result = SapRoleChangePlanner.Create(Change(operation), read);
        Assert.False(result.Success); Assert.Equal("OverlappingValidity", result.ErrorCode);
        Assert.Empty(result.After); Assert.Equal(original, Values(read.Roles));
    }

    [Theory]
    [InlineData("Grant", "X")]
    [InlineData("Revoke", "X")]
    [InlineData("Grant", "?")]
    [InlineData("Revoke", "?")]
    public void OriginFlagsAreNotAssumedToBeDirectlyWritable(string operation, string origin)
    {
        var result = SapRoleChangePlanner.Create(Change(operation), Read(Role(origin: origin)));
        Assert.False(result.Success); Assert.Equal("UnresolvedAssignmentOrigin", result.ErrorCode); Assert.Empty(result.After);
    }

    [Theory]
    [InlineData("Grant")]
    [InlineData("Revoke")]
    public void InitialDatesOnTheTargetAreNotAssignedAnInventedMeaning(string operation)
    {
        var result = SapRoleChangePlanner.Create(Change(operation), Read(Role(from: "00000000")));
        Assert.False(result.Success); Assert.Equal("UnresolvedValidity", result.ErrorCode);
    }

    [Theory]
    [InlineData("failure")]
    [InlineData("unverified")]
    [InlineData("nco")]
    [InlineData("sample")]
    [InlineData("account")]
    [InlineData("warning")]
    [InlineData("errorcode")]
    [InlineData("duplicate")]
    [InlineData("malformed")]
    [InlineData("accounts")]
    public void IncompleteOrWrongSourceNeverBecomesAnEmptyValidChange(string mode)
    {
        var read = Read(Role());
        switch (mode)
        {
            case "failure": read.Success = false; break;
            case "unverified": read.ConnectionVerified = false; break;
            case "nco": read.NcoLoaded = false; break;
            case "sample": read.Operation = SapBridgeProtocol.PreviewUserRoles; break;
            case "account": read.AccountName = "OTRA_CUENTA"; break;
            case "warning": read.Returns = [new() { Type = "W" }]; break;
            case "errorcode": read.ErrorCode = "SapReturn"; break;
            case "duplicate": read.Roles = [Role(), Role()]; break;
            case "malformed": read.Roles[0].ValidTo = "20260230"; break;
            case "accounts": read.Accounts = [new() { AccountName = "OTRA" }]; break;
        }
        var result = SapRoleChangePlanner.Create(Change("Revoke"), read);
        Assert.False(result.Success); Assert.False(result.RequiresChange); Assert.Equal("IncompleteRead", result.ErrorCode);
        Assert.Empty(result.Before); Assert.Empty(result.After);
    }

    [Fact]
    public void NameCasingDifferencesDoNotCreateAnotherAssignment()
    {
        var result = SapRoleChangePlanner.Create(Change(), Read(Role("z_objetivo")));
        Assert.False(result.Success); Assert.Equal("AmbiguousRoleName", result.ErrorCode);
    }

    [Theory]
    [InlineData("Grant", "20261031", "20261001")]
    [InlineData("Grant", "00000000", "99991231")]
    [InlineData("Revoke", "20261001", "00000000")]
    [InlineData("Grant", "2026-10-01", "20261031")]
    [InlineData("Revoke", "20260230", "20261031")]
    [InlineData("Rollback", "20261001", "20261031")]
    public void AmbiguousRequestsAreRejectedBeforeReadingSap(string operation, string from, string to)
        => Assert.Throws<ArgumentException>(() => SapRoleChangePlanner.Validate(Change(operation, from, to)));

    [Fact]
    public void AccountAndRoleNamesRequireExactBoundedValues()
    {
        foreach (var request in new[] { Change() with { AccountName = " USUARIO" }, Change() with { AccountName = new string('U', 13) },
            Change() with { AccountName = "USU\nARIO" }, Change() with { RoleName = " Z_ROL" }, Change() with { RoleName = new string('R', 31) } })
            Assert.Throws<ArgumentException>(() => SapRoleChangePlanner.Validate(request));
    }

    [Fact]
    public void GrantCannotExceedTheAssignmentLimit()
    {
        var roles = Enumerable.Range(0, 10000).Select(index => Role("R" + index)).ToArray();
        var result = SapRoleChangePlanner.Create(Change(), Read(roles));
        Assert.False(result.Success); Assert.Equal("TooManyAssignments", result.ErrorCode); Assert.Empty(result.After);
    }

    [Theory]
    [InlineData("inspect")]
    [InlineData("newpackage")]
    public async Task ClientPreparesThroughTheReadProtocolWithoutSendingAWritingOperation(string host)
    {
        var client = new SapRoleClient(SapRoleClientTests.AdapterPath, Path.GetTempPath());
        var plan = await client.PrepareRoleChangeAsync(SapRoleClientTests.Configuration(host), Change());
        Assert.True(plan.Success, plan.Message); Assert.True(plan.PreviewOnly); Assert.True(plan.RequiresChange);
        Assert.Equal("Z_ROL", Assert.Single(plan.Before).RoleName); Assert.Equal(2, plan.After.Count);
        // El plan requiere una respuesta ReadUserRoles de la misma Cuenta; no acepta un Grant disfrazado.
        Assert.DoesNotContain("Clave ficticia", System.Text.Json.JsonSerializer.Serialize(plan));
    }

    [Theory]
    [InlineData("inheritance", "Grant")]
    [InlineData("inheritancecoincident", "Revoke")]
    public async Task ClientPreparesIdenticalPeriodOriginChangeWithCompositionEvidence(string mode, string operation)
    {
        var client = new SapRoleClient(SapRoleClientTests.AdapterPath, Path.GetTempPath());
        var request = new SapRoleChangeRequest("JPEREZ", "Z_ROL", operation, "20260101", "99991231");
        var plan = await client.PrepareRoleChangeAsync(SapRoleClientTests.Configuration(mode), request);
        Assert.True(plan.Success, plan.Message); Assert.True(plan.RequiresChange);
        Assert.NotEmpty(plan.CompositionFingerprint);
        var change = Assert.Single(SapRoleOriginTransition.Changes(plan.Before.ToArray(), plan.After.ToArray()));
        Assert.Equal("Z_ROL", change.RoleName); Assert.Equal(operation == "Grant" ? "" : "C", change.OriginFlag);
    }

    [Theory]
    [InlineData("reject")]
    [InlineData("warning")]
    [InlineData("invaliddate")]
    [InlineData("duplicateroles")]
    [InlineData("excessroles")]
    public async Task FailedReadsDoNotProduceAProposedReplacementSet(string host)
    {
        var client = new SapRoleClient(SapRoleClientTests.AdapterPath, Path.GetTempPath());
        var result = await client.PrepareRoleChangeAsync(SapRoleClientTests.Configuration(host), Change());
        Assert.False(result.Success); Assert.Empty(result.Before); Assert.Empty(result.After);
    }

    [Fact]
    public async Task ReadFailureKeepsTechnicalEvidenceWithoutProposingChanges()
    {
        var client = new SapRoleClient(SapRoleClientTests.AdapterPath, Path.GetTempPath());
        var result = await client.PrepareRoleChangeAsync(SapRoleClientTests.Configuration("readerror"), Change());
        Assert.False(result.Success); Assert.Empty(result.Before); Assert.Empty(result.After);
        Assert.Equal("SapReturn", result.ErrorCode);
        Assert.Equal("RfcAbapException", result.TechnicalErrorType);
        var message = Assert.Single(result.Returns);
        Assert.Equal("E", message.Type); Assert.Equal("01", message.Id); Assert.Equal("124", message.Number);
    }

    [Fact]
    public async Task InvalidRequestAndCancellationDoNotBecomePlans()
    {
        var client = new SapRoleClient(SapRoleClientTests.AdapterPath, Path.GetTempPath());
        await Assert.ThrowsAsync<ArgumentException>(() => client.PrepareRoleChangeAsync(new Dictionary<string, string>(), Change("Execute")));
        using var cancellation = new CancellationTokenSource(TimeSpan.FromMilliseconds(600));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => client.PrepareRoleChangeAsync(SapRoleClientTests.Configuration("wait"), Change(), cancellation.Token));
        Assert.True((await client.ProbeAsync()).Success);
    }
}
