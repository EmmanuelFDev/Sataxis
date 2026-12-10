using System.Runtime.CompilerServices;
using SATAxis.Application.AccountDiscovery;
using SATAxis.Infrastructure.AccountDiscovery;

namespace SATAxis.Application.Tests;

public sealed class AccountDiscoveryComparisonTests
{
    private static AccountDiscoveryComparisonService Service() => new(typeof(SATAxis.Worker.ExecutionQueueWorker).Assembly.Location);

    [Fact]
    public async Task EnumerationIsSharedAcrossPeopleAndOnlySelectedMatchesAreRetained()
    {
        var juan = Guid.NewGuid(); var maria = Guid.NewGuid(); var other = Guid.NewGuid(); var started = 0;
        var result = await Service().CompareAsync(Source(), [Input(juan, "jperez"), Input(maria, "mperez"), Input(other, "externa")], new HashSet<Guid> { juan, maria });
        Assert.Equal(1, started); Assert.True(result.EnumerationComplete); Assert.Equal(515, result.EnumeratedCount);
        Assert.Equal(2, result.BatchCount); Assert.Equal(2, result.Matches.Count);
        Assert.All(result.Matches, x => Assert.Equal("Unique", x.Status));
        Assert.DoesNotContain(result.Matches, x => x.PersonId == other);
        async IAsyncEnumerable<EnumeratedAccountIdentity> Source()
        {
            started++; await Task.Yield();
            for (var i = 0; i < 512; i++) yield return new(i.ToString(), "sincoincidencia" + i);
            yield return new("juan", "jperez"); yield return new("maria", "mperez"); yield return new("other", "externa");
        }
    }

    [Fact]
    public async Task APersonOutsideTheCampaignCanMakeAnAccountAmbiguous()
    {
        var selected = Guid.NewGuid(); var outside = Guid.NewGuid();
        var result = await Service().CompareAsync(Source([new("id", "jperez")]), [Input(selected, "jperez"), Input(outside, "jperez")], new HashSet<Guid> { selected });
        var match = Assert.Single(result.Matches); Assert.Equal("Ambiguous", match.Status); Assert.Null(match.PersonId);
        Assert.Equal(2, match.CandidatePersonIds.Count);
    }

    [Fact]
    public async Task MissingInputIsNotConvertedToANonMatchingOwner()
    {
        var selected = Guid.NewGuid(); var blocked = Guid.NewGuid();
        var result = await Service().CompareAsync(Source([new("id", "jperez")]),
            [Input(selected, "jperez"), new(blocked, null, "1", ErrorCode: "MissingMainAccount", Error: "Falta principal")], new HashSet<Guid> { selected });
        Assert.True(result.EnumerationComplete); Assert.Equal("Incomplete", Assert.Single(result.Matches).Status);
        Assert.Equal("Falta principal", result.PersonErrors[blocked]);
    }

    [Fact]
    public async Task LaterEvaluationErrorInvalidatesUniquenessFromPreviousBatches()
    {
        var selected = Guid.NewGuid(); var outside = Guid.NewGuid();
        var pattern = AccountNamePolicyTemplate.Parse(new("{{Regex(\"(a+)+\")}}{{LastName}}"))
            .Bind(new Dictionary<string, string?> { ["LastName"] = "z" });
        var names = Enumerable.Range(0, 512).Select(i => new EnumeratedAccountIdentity(i.ToString(), "jperez"))
            .Append(new("later", new string('a', 2000) + "!"));
        var result = await Service().CompareAsync(Source(names), [Input(selected, "jperez"), new(outside, pattern, "1")], new HashSet<Guid> { selected });
        Assert.True(result.EnumerationComplete); Assert.True(result.PersonErrors.ContainsKey(outside));
        Assert.Equal(512, result.Matches.Count); Assert.All(result.Matches, x => Assert.Equal("Incomplete", x.Status));
    }

    [Fact]
    public async Task ConfirmedMissingMainAccountOutsideScopeDoesNotInvalidateTheSelectedOwner()
    {
        var selected = Guid.NewGuid(); var outside = Guid.NewGuid();
        var missing = MissingMainAccount(outside);
        var result = await Service().CompareAsync(Source([new("id", "jperez")]),
            [Input(selected, "jperez"), missing], new HashSet<Guid> { selected });
        var match = Assert.Single(result.Matches);
        Assert.True(result.EnumerationComplete);
        Assert.Equal("Unique", match.Status);
        Assert.Equal(selected, match.PersonId);
        Assert.Equal(new[] { selected }, match.CandidatePersonIds);
        Assert.Empty(result.PersonErrors);
        Assert.Equal("MissingMainAccount", missing.ErrorCode);
        Assert.Null(missing.Pattern);
    }

    [Fact]
    public async Task OutsideEligibleCollisionRemainsAmbiguousEvenWithAnotherPersonWithoutAMainAccount()
    {
        var selected = Guid.NewGuid(); var outside = Guid.NewGuid(); var missing = Guid.NewGuid();
        var result = await Service().CompareAsync(Source([new("id", "jperez")]),
            [Input(selected, "jperez"), Input(outside, "jperez"), MissingMainAccount(missing)], new HashSet<Guid> { selected });
        var match = Assert.Single(result.Matches);
        Assert.Equal("Ambiguous", match.Status);
        Assert.Null(match.PersonId);
        Assert.Equal(2, match.CandidatePersonIds.Count);
        Assert.Contains(selected, match.CandidatePersonIds);
        Assert.Contains(outside, match.CandidatePersonIds);
        Assert.DoesNotContain(missing, match.CandidatePersonIds);
        Assert.Empty(result.PersonErrors);
    }

    [Theory]
    [InlineData("PendingMainAccountChange")]
    [InlineData("MainAccountIdentityConflict")]
    [InlineData("AmbiguousMainAccount")]
    [InlineData("MissingPolicyInput")]
    public async Task UncertainOutsideInputsStillInvalidateUniqueness(string status)
    {
        var selected = Guid.NewGuid(); var outside = Guid.NewGuid();
        var uncertain = new AccountDiscoveryPersonInput(outside, null, "",
            new(outside, null, null, null, status, "La fuente no está acreditada.", []), status, "La fuente no está acreditada.");
        var result = await Service().CompareAsync(Source([new("id", "jperez")]),
            [Input(selected, "jperez"), uncertain], new HashSet<Guid> { selected });
        Assert.Equal("Incomplete", Assert.Single(result.Matches).Status);
        Assert.Contains(outside, result.PersonErrors.Keys);
    }

    [Fact]
    public async Task SelectedPersonWithoutMainAccountKeepsItsIncidentAndDoesNotReadTheSource()
    {
        var selected = Guid.NewGuid(); var outside = Guid.NewGuid(); var started = false;
        var result = await Service().CompareAsync(Source(),
            [MissingMainAccount(selected), Input(outside, "jperez")], new HashSet<Guid> { selected });
        Assert.False(started);
        Assert.False(result.EnumerationComplete);
        Assert.Contains(selected, result.PersonErrors.Keys);
        Assert.Empty(result.Matches);
        async IAsyncEnumerable<EnumeratedAccountIdentity> Source()
        { started = true; await Task.Yield(); yield return new("id", "jperez"); }
    }

    [Fact]
    public async Task PrincipalAppearingOutsideScopeInvalidatesEarlierMatches()
    {
        var selected = Guid.NewGuid(); var outside = Guid.NewGuid(); var validations = 0;
        var names = Enumerable.Range(0, 513).Select(i => new EnumeratedAccountIdentity(i.ToString(), "jperez"));
        var result = await Service().CompareAsync(Source(names),
            [Input(selected, "jperez"), MissingMainAccount(outside)], new HashSet<Guid> { selected },
            validateDependencies: _ => Task.FromResult<IReadOnlyDictionary<Guid, string>>(
                ++validations >= 3 ? new Dictionary<Guid, string> { [outside] = "Apareció una Cuenta principal fuera del alcance." }
                    : new Dictionary<Guid, string>()));
        Assert.True(result.EnumerationComplete);
        Assert.Equal(513, result.EnumeratedCount);
        Assert.Equal(2, result.BatchCount);
        Assert.Contains(outside, result.PersonErrors.Keys);
        Assert.Equal(513, result.Matches.Count);
        Assert.All(result.Matches, match => { Assert.Equal("Incomplete", match.Status); Assert.Null(match.PersonId); });
    }

    [Fact]
    public async Task MissingMainAccountWithAPendingTaskIsNotAConfirmedExclusion()
    {
        var selected = Guid.NewGuid(); var outside = Guid.NewGuid();
        var uncertain = new AccountDiscoveryPersonInput(outside, null, "",
            new(outside, null, null, null, "MissingMainAccount", "Falta principal.", [Guid.NewGuid()]),
            "MissingMainAccount", "Falta principal.");
        var result = await Service().CompareAsync(Source([new("id", "jperez")]),
            [Input(selected, "jperez"), uncertain], new HashSet<Guid> { selected });
        Assert.Equal("Incomplete", Assert.Single(result.Matches).Status);
        Assert.Contains(outside, result.PersonErrors.Keys);
    }

    [Fact]
    public async Task PartialEnumerationKeepsPositiveEvidenceButNeverClaimsCompleteness()
    {
        var person = Guid.NewGuid();
        var result = await Service().CompareAsync(Source(), [Input(person, "jperez")], new HashSet<Guid> { person });
        Assert.False(result.EnumerationComplete); Assert.NotNull(result.Error); Assert.Equal(512, result.Matches.Count);
        Assert.All(result.Matches, x => Assert.Equal("Unique", x.Status));
        async IAsyncEnumerable<EnumeratedAccountIdentity> Source()
        {
            await Task.Yield(); for (var i = 0; i < 512; i++) yield return new(i.ToString(), "jperez");
            throw new IOException("Origen interrumpido");
        }
    }

    [Fact]
    public async Task ADependencyChangeStopsComparisonBeforeTheNextBatch()
    {
        var person = Guid.NewGuid(); var validations = 0;
        var names = Enumerable.Range(0, 513).Select(i => new EnumeratedAccountIdentity(i.ToString(), "jperez"));
        var result = await Service().CompareAsync(Source(names), [Input(person, "jperez")], new HashSet<Guid> { person },
            validateDependencies: _ => ++validations == 3
                ? Task.FromException<IReadOnlyDictionary<Guid, string>>(new AccountNamePolicyException("Cambió la política durante la lectura."))
                : Task.FromResult<IReadOnlyDictionary<Guid, string>>(new Dictionary<Guid, string>()));
        Assert.Equal(3, validations); Assert.False(result.EnumerationComplete);
        Assert.Equal(513, result.EnumeratedCount); Assert.Equal(512, result.ComparedCount);
        Assert.Equal(1, result.BatchCount); Assert.Equal(512, result.Matches.Count);
        Assert.Contains("política", result.Error);
        Assert.DoesNotContain(result.Matches, x => x.Identity.ExternalId == "512");
    }

    [Fact]
    public async Task ChangedPrincipalIsNotUsedAgainAndTheSharedEnumerationContinuesForOtherPeople()
    {
        var first = Guid.NewGuid(); var second = Guid.NewGuid(); var validations = 0;
        var names = Enumerable.Range(0, 512).Select(i => new EnumeratedAccountIdentity(i.ToString(), "jperez"))
            .Append(new("stale", "jperez")).Append(new("valid", "mlopez"));
        var result = await Service().CompareAsync(Source(names), [Input(first, "jperez"), Input(second, "mlopez")],
            new HashSet<Guid> { first, second }, validateDependencies: _ => Task.FromResult<IReadOnlyDictionary<Guid, string>>(
                ++validations >= 3 ? new Dictionary<Guid, string> { [first] = "La principal cambió." } : new Dictionary<Guid, string>()));
        Assert.True(result.EnumerationComplete); Assert.Equal(514, result.EnumeratedCount); Assert.Equal(2, result.BatchCount);
        Assert.Contains(first, result.PersonErrors.Keys);
        Assert.DoesNotContain(result.Matches, x => x.Identity.ExternalId == "stale");
        Assert.Contains(result.Matches, x => x.Identity.ExternalId == "valid" && x.CandidatePersonIds.Contains(second));
        Assert.All(result.Matches, x => Assert.Equal("Incomplete", x.Status));
    }

    [Fact]
    public async Task NoValidSelectedEvaluationDoesNotReadTheSource()
    {
        var person = Guid.NewGuid(); var started = false;
        var result = await Service().CompareAsync(Source(), [new(person, null, "1", ErrorCode: "MissingMainAccount")], new HashSet<Guid> { person });
        Assert.False(started); Assert.False(result.EnumerationComplete); Assert.Equal(0, result.EnumeratedCount);
        async IAsyncEnumerable<EnumeratedAccountIdentity> Source()
        { started = true; await Task.Yield(); yield return new("id", "jperez"); }
    }

    private static AccountDiscoveryPersonInput MissingMainAccount(Guid person) => new(person, null, "",
        new(person, null, null, null, "MissingMainAccount", "Falta Cuenta principal.", []),
        "MissingMainAccount", "Falta Cuenta principal.");

    private static AccountDiscoveryPersonInput Input(Guid person, string username) => new(person,
        AccountNamePolicyTemplate.Parse(new("{{FirstName}}" )).Bind(new Dictionary<string, string?> { ["FirstName"] = username }), "1");

    private static async IAsyncEnumerable<EnumeratedAccountIdentity> Source(IEnumerable<EnumeratedAccountIdentity> identities,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    { await Task.Yield(); foreach (var identity in identities) { cancellationToken.ThrowIfCancellationRequested(); yield return identity; } }
}
