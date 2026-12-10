using SATAxis.Application.Operations;

namespace SATAxis.Application.Tests;

public sealed class AccountCreationParametersTests
{
    [Theory]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData("valor-invalido", false)]
    [InlineData("false", false)]
    [InlineData("true", true)]
    [InlineData("TRUE", true)]
    public void AccountReuseOnReplicationUsesFalseAsSafeDefault(string? value, bool expected)
    {
        Assert.Equal(expected, AccountCreationParameters.IsAccountReuseOnReplicationEnabled(value));
    }
}
