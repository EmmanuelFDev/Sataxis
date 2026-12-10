using System.Text.Json;
using SATAxis.Infrastructure.Services.Sap;
using SATAxis.Sap.Contracts;

namespace SATAxis.Application.Tests;

public sealed class SapRoleWriteSqlTests
{
    private static SapRoleChangeRequest Change(string operation = "Grant") => new("ZSAXRFC01", "Z_OBJETIVO", operation, "20260101", "99991231")
        { AccountSourceScope = "origen-canonico-de-prueba" };

    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public async Task MissingGrantRoleIsRejectedBeforeSubmissionAndReleasesSqlExclusion()
    {
        await using var database = new PartialUpdateSqlFixture(); await database.InitializeAsync();
        await using var db = database.CreateContext(); using var target = new Target();
        var client = new SapRoleClient(SapRoleClientTests.AdapterPath, Path.GetTempPath());
        var before = await client.ReadUserRolesAsync(target.Configuration(), "ZSAXRFC01");
        var submitted = false;
        var service = new SapRoleWriteService(db, client);
        var result = await service.ExecuteOptimisticAsync(target.Configuration(), Change() with { RoleName = "Z_INEXISTENTE" },
            beforeMutation: _ => { submitted = true; return Task.CompletedTask; });
        Assert.Equal("Rejected", result.Status); Assert.Equal("RoleNotFound", result.ErrorCode);
        Assert.False(result.MutationPossible); Assert.False(result.Retryable); Assert.False(submitted);
        Assert.Equal(0, target.Attempts);
        var after = await client.ReadUserRolesAsync(target.Configuration(), "ZSAXRFC01");
        Assert.True(SapRoleAssignmentValidation.AreEquivalent(before.Roles, after.Roles));
        // Una revocación ya satisfecha conserva la idempotencia aunque no exista el rol.
        var revoke = await service.ExecuteOptimisticAsync(target.Configuration(), Change("Revoke") with { RoleName = "Z_INEXISTENTE" });
        Assert.Equal("NoChange", revoke.Status); Assert.Equal(0, target.Attempts);
        await using var released = await SapRoleWriteLock.TryAcquireAsync(db, "001", "ZSAXRFC01", CancellationToken.None);
        Assert.NotNull(released);
    }

    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public async Task LifecycleUsesRealSqlExclusionAndFreshProcessesWithoutLosingUnrelatedRoles()
    {
        await using var database = new PartialUpdateSqlFixture(); await database.InitializeAsync();
        await using var db = database.CreateContext(); using var target = new Target();
        var service = new SapRoleWriteService(db, new(SapRoleClientTests.AdapterPath, Path.GetTempPath()));
        var grant = await service.ExecuteOptimisticAsync(target.Configuration(), Change());
        Assert.True(grant.Success, grant.Message); Assert.Equal("Applied", grant.Status); Assert.True(grant.MutationPossible);
        Assert.Equal(2, grant.Observed.Count); Assert.Contains(grant.Observed, r => r.RoleName == "Z_AJENO" && r.OriginFlag == "X");
        var noChange = await service.ExecuteOptimisticAsync(target.Configuration(), Change());
        Assert.Equal("NoChange", noChange.Status); Assert.False(noChange.MutationPossible); Assert.Equal(1, target.Attempts);
        var revoke = await service.ExecuteOptimisticAsync(target.Configuration(), Change("Revoke"));
        Assert.Equal("Applied", revoke.Status); Assert.Equal("Z_AJENO", Assert.Single(revoke.Observed).RoleName);
        Assert.Equal(2, target.Attempts); Assert.False(revoke.Retryable);
    }

    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public async Task ConcurrentSataxisWriterIsRejectedBeforeSendingSapEvenWithAnotherSource()
    {
        await using var database = new PartialUpdateSqlFixture(); await database.InitializeAsync();
        await using var firstDb = database.CreateContext(); await using var secondDb = database.CreateContext();
        using var target = new Target();
        var first = new SapRoleWriteService(firstDb, new(SapRoleClientTests.AdapterPath, Path.GetTempPath()));
        var second = new SapRoleWriteService(secondDb, new(SapRoleClientTests.AdapterPath, Path.GetTempPath()));
        var active = first.ExecuteOptimisticAsync(target.Configuration("sapwritehold"), Change());
        try
        {
            await target.WaitUntilEnteredAsync();
            var blocked = await second.ExecuteOptimisticAsync(target.Configuration(), Change() with { AccountSourceScope = "otro-conector", AccountName = "zsaxrfc01" });
            Assert.Equal("AccountBusy", blocked.ErrorCode); Assert.False(blocked.MutationPossible); Assert.Equal(1, target.Attempts);
            await using var other = await SapRoleWriteLock.TryAcquireAsync(secondDb, "001", "OTRA", CancellationToken.None);
            Assert.NotNull(other);
        }
        finally { target.Release(); }
        Assert.Equal("Applied", (await active).Status);
        Assert.Equal("Applied", (await second.ExecuteOptimisticAsync(target.Configuration(), Change("Revoke"))).Status);
    }

    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public async Task ConflictsAndUncertainEffectsNeverTriggerAnotherWriteOrAutomaticRestoration()
    {
        await using var database = new PartialUpdateSqlFixture(); await database.InitializeAsync();
        await using var db = database.CreateContext();
        foreach (var mode in new[] { "sapwriteconflict", "sapwritewarning", "sapwritebadverification", "sapwritecrash", "sapwritewait" })
        {
            using var target = new Target();
            var service = new SapRoleWriteService(db, new(SapRoleClientTests.AdapterPath, Path.GetTempPath(), TimeSpan.FromSeconds(2)));
            var result = await service.ExecuteOptimisticAsync(target.Configuration(mode), Change());
            Assert.False(result.Success); Assert.False(result.Retryable); Assert.Equal(1, target.Attempts);
            Assert.Equal(mode != "sapwriteconflict", result.MutationPossible);
            Assert.Equal(mode == "sapwriteconflict" ? "Conflict" : "Uncertain", result.Status);
            if (mode is "sapwritecrash" or "sapwritewait") Assert.False(string.IsNullOrWhiteSpace(result.TechnicalErrorType));
            Assert.DoesNotContain("Clave ficticia", JsonSerializer.Serialize(result));
        }
    }

    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public async Task CancellationAfterExternalWriteRemainsUncertainAndDoesNotRepeatOrRestore()
    {
        await using var database = new PartialUpdateSqlFixture(); await database.InitializeAsync();
        await using var db = database.CreateContext(); using var target = new Target();
        using var cancellation = new CancellationTokenSource();
        var service = new SapRoleWriteService(db, new(SapRoleClientTests.AdapterPath, Path.GetTempPath()));
        var active = service.ExecuteOptimisticAsync(target.Configuration("sapwritewait"), Change(), cancellation.Token);
        await target.WaitUntilEnteredAsync(); cancellation.Cancel();
        var result = await active;
        Assert.Equal("Uncertain", result.Status); Assert.True(result.MutationPossible); Assert.False(result.Retryable);
        Assert.Equal(1, target.Attempts);
        await using var released = await SapRoleWriteLock.TryAcquireAsync(db, "001", "ZSAXRFC01", CancellationToken.None);
        Assert.NotNull(released);
    }

    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public async Task StaleProposalIsRejectedBeforeInvokingAssignment()
    {
        await using var database = new PartialUpdateSqlFixture(); await database.InitializeAsync();
        await using var db = database.CreateContext(); using var target = new Target();
        var client = new SapRoleClient(SapRoleClientTests.AdapterPath, Path.GetTempPath());
        var proposal = await client.PrepareRoleChangeAsync(target.Configuration(), Change());
        target.AddExternalRole();
        var result = await new SapRoleWriteService(db, client).ExecuteOptimisticAsync(target.Configuration(), Change() with { ExpectedState = proposal.ObservedState });
        Assert.Equal("ConcurrentRoleChange", result.ErrorCode); Assert.Equal(0, target.Attempts); Assert.False(result.MutationPossible);
    }

    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public async Task CompositeOriginOrRoleRejectsTheWriteWithoutMutationOrAutomaticRetry()
    {
        await using var database = new PartialUpdateSqlFixture(); await database.InitializeAsync();
        await using var db = database.CreateContext();
        foreach (var mode in new[] { "sapwritecompositeorigin", "sapwritecompositerole" })
        {
            using var target = new Target();
            var client = new SapRoleClient(SapRoleClientTests.AdapterPath, Path.GetTempPath());
            var before = await client.ReadUserRolesAsync(target.Configuration(), "ZSAXRFC01");
            var result = await new SapRoleWriteService(db, client).ExecuteOptimisticAsync(target.Configuration(mode), Change());
            Assert.Equal("Rejected", result.Status); Assert.False(result.MutationPossible); Assert.False(result.Retryable);
            Assert.Equal(mode == "sapwritecompositeorigin" ? "UnresolvedAssignmentOrigin" : "UnsupportedCompositeRole", result.ErrorCode);
            Assert.Equal(1, target.Attempts);
            var after = await client.ReadUserRolesAsync(target.Configuration(), "ZSAXRFC01");
            Assert.True(SapRoleAssignmentValidation.AreEquivalent(before.Roles, after.Roles));
            await using var released = await SapRoleWriteLock.TryAcquireAsync(db, "001", "ZSAXRFC01", CancellationToken.None);
            Assert.NotNull(released);
        }
    }

    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public async Task CompositeGrantAndRevokeVerifyTheDerivedSetUnderTheSameSqlExclusion()
    {
        await using var database = new PartialUpdateSqlFixture(); await database.InitializeAsync();
        await using var db = database.CreateContext(); using var target = new Target([]);
        var service = new SapRoleWriteService(db, new(SapRoleClientTests.AdapterPath, Path.GetTempPath()));
        var change = Change() with { RoleName = "Z_P1" };
        var grant = await service.ExecuteOptimisticAsync(target.Configuration("sapwritepfcg"), change);
        Assert.Equal("Applied", grant.Status); Assert.Equal(3, grant.Observed.Count);
        Assert.Contains(grant.Proposed, row => row.RoleName == "Z_P1" && row.OriginFlag == "");
        Assert.Contains(grant.Proposed, row => row.RoleName == "Z_S1" && row.OriginFlag == "C");
        Assert.Contains(grant.Proposed, row => row.RoleName == "Z_S2" && row.OriginFlag == "C");
        var revoke = await service.ExecuteOptimisticAsync(target.Configuration("sapwritepfcg"), change with { Operation = "Revoke" });
        Assert.Equal("Applied", revoke.Status); Assert.Empty(revoke.Observed); Assert.Equal(2, target.Attempts);
        await using var released = await SapRoleWriteLock.TryAcquireAsync(db, "001", "ZSAXRFC01", CancellationToken.None);
        Assert.NotNull(released);
    }

    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public async Task ChangedCompositionRejectsBeforeMutationAndDoesNotRetry()
    {
        await using var database = new PartialUpdateSqlFixture(); await database.InitializeAsync();
        await using var db = database.CreateContext(); using var target = new Target([]);
        var client = new SapRoleClient(SapRoleClientTests.AdapterPath, Path.GetTempPath());
        var result = await new SapRoleWriteService(db, client).ExecuteOptimisticAsync(target.Configuration("sapwritepfcgchanged"), Change() with { RoleName = "Z_P1" });
        Assert.Equal("Conflict", result.Status); Assert.Equal("ConcurrentCompositionChange", result.ErrorCode);
        Assert.False(result.MutationPossible); Assert.False(result.Retryable); Assert.Equal(1, target.Attempts);
        Assert.Empty((await client.ReadUserRolesAsync(target.Configuration(), "ZSAXRFC01")).Roles);
    }

    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public async Task IndependentAccountsEnterTwoControlledSapWritesBeforeEitherReturns()
    {
        await using var database = new PartialUpdateSqlFixture();
        await database.InitializeAsync();
        await using var firstDb = database.CreateContext();
        await using var secondDb = database.CreateContext();
        using var left = new Target();
        using var right = new Target();
        var first = new SapRoleWriteService(firstDb, new(SapRoleClientTests.AdapterPath, Path.GetTempPath()));
        var second = new SapRoleWriteService(secondDb, new(SapRoleClientTests.AdapterPath, Path.GetTempPath()));
        var sendLeft = first.ExecuteOptimisticAsync(left.Configuration("sapwritehold"), Change());
        var sendRight = second.ExecuteOptimisticAsync(right.Configuration("sapwritehold"), Change() with { AccountName = "ZSAXRFC02" });
        try
        {
            await Task.WhenAll(left.WaitUntilEnteredAsync(), right.WaitUntilEnteredAsync());
            Assert.False(sendLeft.IsCompleted);
            Assert.False(sendRight.IsCompleted);
            Assert.Equal(1, left.Attempts);
            Assert.Equal(1, right.Attempts);
        }
        finally
        {
            left.Release();
            right.Release();
            await Task.WhenAll(sendLeft, sendRight);
        }
        Assert.Equal("Applied", (await sendLeft).Status);
        Assert.Equal("Applied", (await sendRight).Status);
        Assert.Equal(1, left.Attempts);
        Assert.Equal(1, right.Attempts);
    }

    private sealed class Target : IDisposable
    {
        private readonly string id = Guid.NewGuid().ToString("N");
        private readonly string path;
        internal Target(SapRoleAssignment[]? initial = null)
        {
            path = Path.Combine(Path.GetTempPath(), "SATAxisSapWriteTest_" + id + ".json");
            File.WriteAllText(path, JsonSerializer.Serialize(initial ?? [new SapRoleAssignment { RoleName = "Z_AJENO", ValidFrom = "20000101", ValidTo = "99991231", OriginFlag = "X" }]));
        }
        internal Dictionary<string, string> Configuration(string mode = "sapwrite")
        {
            var values = SapRoleClientTests.Configuration(mode); values["username"] = id; return values;
        }
        internal int Attempts => File.Exists(path + ".attempts") ? File.ReadAllLines(path + ".attempts").Length : 0;
        internal void Release() => File.WriteAllText(path + ".release", "Continuar");
        internal async Task WaitUntilEnteredAsync()
        {
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            while (!File.Exists(path + ".entered")) await Task.Delay(20, deadline.Token);
        }
        internal void AddExternalRole()
        {
            var roles = JsonSerializer.Deserialize<SapRoleAssignment[]>(File.ReadAllText(path))!;
            File.WriteAllText(path, JsonSerializer.Serialize(roles.Append(new() { RoleName = "Z_EXTERNO", ValidFrom = "20260101", ValidTo = "99991231" })));
        }
        public void Dispose()
        {
            foreach (var suffix in new[] { "", ".attempts", ".entered", ".release" }) File.Delete(path + suffix);
        }
    }
}
