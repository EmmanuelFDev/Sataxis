using SATAxis.Application.AccountDiscovery;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed class AccountNamePolicyResolutionTests
{
    [Fact]
    public void GlobalIsDefaultAndIncludesItsCaseSetting()
    {
        var global = new AccountNamePolicy("{{EmployeeNumber}}", true);
        var effective = AccountNamePolicyResolver.Resolve(new(), global);
        Assert.Same(global, effective.Policy);
        Assert.Equal("Global", effective.Source);
    }

    [Fact]
    public void CustomReplacesGlobalCompletelyAndDisabledIgnoresBoth()
    {
        var global = new AccountNamePolicy("{{EmployeeNumber}}", true);
        var custom = new AccountNamePolicy("{{LastName}}", false);
        Assert.Same(custom, AccountNamePolicyResolver.Resolve(new("Custom", custom), global).Policy);
        Assert.Null(AccountNamePolicyResolver.Resolve(new("Disabled", custom), global).Policy);
        Assert.False(AccountNamePolicyResolver.Resolve(new(), null).InfersAccounts);
    }

    [Theory]
    [InlineData("Custom")]
    [InlineData("Unknown")]
    public void InvalidModeOrMissingCustomDoesNotFallBack(string mode)
        => Assert.Throws<AccountNamePolicyException>(() => AccountNamePolicyResolver.Resolve(new(mode), new("{{FirstName}}")));

    [Fact]
    public void FingerprintIncludesEffectiveSourceExpressionAndCase()
    {
        var baseline = AccountNamePolicyResolver.Resolve(new(), new("{{FirstName}}"));
        Assert.Equal(baseline.Fingerprint, AccountNamePolicyResolver.Resolve(new(), new("{{FirstName}}", false)).Fingerprint);
        Assert.NotEqual(baseline.Fingerprint, AccountNamePolicyResolver.Resolve(new(), new("{{FirstName}}", true)).Fingerprint);
        Assert.NotEqual(baseline.Fingerprint, AccountNamePolicyResolver.Resolve(new(), new("{{LastName}}", false)).Fingerprint);
        Assert.NotEqual(baseline.Fingerprint, AccountNamePolicyResolver.Resolve(new("Custom", new("{{FirstName}}")), null).Fingerprint);
    }

    [Fact]
    public void OnlyCompleteUniqueEvaluationAttributesAndDoesNotRequireAnotherProof()
    {
        var juan = Guid.NewGuid(); var other = Guid.NewGuid();
        var evaluations = new[] { new AccountPolicyOwnerEvaluation(juan, true), new AccountPolicyOwnerEvaluation(other, false) };
        var result = AccountPolicyAttribution.Resolve(evaluations, true);
        Assert.Equal("Unique", result.Status); Assert.Equal(juan, result.PersonId);
        Assert.Equal("Incomplete", AccountPolicyAttribution.Resolve(evaluations, false).Status);
        Assert.Equal("OwnerConflict", AccountPolicyAttribution.Resolve(evaluations, true, other).Status);
        Assert.Equal("Unique", AccountPolicyAttribution.Resolve(evaluations, true, juan).Status);
    }

    [Fact]
    public void PersonOutsideCampaignStillCausesAmbiguity()
    {
        var result = AccountPolicyAttribution.Resolve([
            new(Guid.NewGuid(), true), new(Guid.NewGuid(), true)], true);
        Assert.Equal("Ambiguous", result.Status); Assert.Null(result.PersonId); Assert.Equal(2, result.Candidates.Count);
    }

    [Fact]
    public void VerifiedExistingOwnerResolvesOnlyACompletePolicyCollisionWithThatCandidate()
    {
        var juan = Guid.NewGuid(); var julieta = Guid.NewGuid(); var unrelated = Guid.NewGuid();
        var candidates = new[] { new AccountPolicyOwnerEvaluation(juan, true), new AccountPolicyOwnerEvaluation(julieta, true) };
        var resolved = AccountPolicyAttribution.Resolve(candidates, true, juan);
        Assert.Equal("Unique", resolved.Status); Assert.Equal(juan, resolved.PersonId);
        Assert.Equal(2, resolved.Candidates.Count);
        Assert.Equal("OwnerConflict", AccountPolicyAttribution.Resolve(candidates, true, unrelated).Status);
        Assert.Equal("Incomplete", AccountPolicyAttribution.Resolve(candidates, false, juan).Status);
    }

    [Theory]
    [InlineData("MissingMainAccount")]
    [InlineData("PendingMainAccountChange")]
    [InlineData("EvaluationTimeout")]
    public void BlockedPossibleOwnerNeverCountsAsNonMatching(string error)
    {
        var result = AccountPolicyAttribution.Resolve([
            new(Guid.NewGuid(), true), new(Guid.NewGuid(), false, error)], true);
        Assert.Equal("Incomplete", result.Status); Assert.Null(result.PersonId);
    }
}
