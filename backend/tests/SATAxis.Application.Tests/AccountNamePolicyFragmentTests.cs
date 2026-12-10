using SATAxis.Application.AccountDiscovery;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed class AccountNamePolicyFragmentTests
{
    [Theory]
    [InlineData(")|(?:")]
    [InlineData("))|(?:(?:")]
    public void AFragmentCannotEscapeTheTemplateGroups(string fragment)
    {
        var pattern = new AccountNamePattern([new("Regex", fragment), new("Literal", "Perez")], false,
            new Dictionary<string, string> { ["Apellido"] = "Perez" });
        Assert.ThrowsAny<ArgumentException>(() => new AccountNamePatternMatcher(pattern, TimeSpan.FromMilliseconds(100)));
    }

    [Fact]
    public void NativeBalancingGroupsRemainAvailable()
    {
        var pattern = new AccountNamePattern([new("Regex", "(?<x>a)+(?<-x>b)+(?(x)(?!))"), new("Literal", "Perez")], true,
            new Dictionary<string, string> { ["Apellido"] = "Perez" });
        var matcher = new AccountNamePatternMatcher(pattern, TimeSpan.FromMilliseconds(100));
        Assert.True(matcher.IsMatch("aabbPerez"));
        Assert.False(matcher.IsMatch("aabPerez"));
        Assert.False(matcher.IsMatch("aabbPerez-extra"));
    }
}
