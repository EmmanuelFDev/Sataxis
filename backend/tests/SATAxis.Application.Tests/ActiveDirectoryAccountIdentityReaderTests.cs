using System.DirectoryServices.Protocols;
using SATAxis.Infrastructure.Services;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed class ActiveDirectoryAccountIdentityReaderTests
{
    [Fact]
    public void RequestProjectsOnlyIdentityAndNameAndRequiresPaging()
    {
        var request = ActiveDirectoryAccountIdentityReader.CreateRequest("DC=example,DC=test", "sAMAccountName", 1000);
        Assert.Equal(["objectSid", "objectGUID", "sAMAccountName"], request.Attributes.Cast<string>());
        Assert.Equal("(&(objectCategory=person)(objectClass=user))", request.Filter);
        Assert.Equal(SearchScope.Subtree, request.Scope);
        Assert.Equal(0, request.SizeLimit);
        Assert.True(Assert.Single(request.Controls.OfType<PageResultRequestControl>()).IsCritical);
    }

    [Fact]
    public void MissingPagingControlCannotBeTreatedAsComplete()
        => Assert.Throws<InvalidOperationException>(() => ActiveDirectoryAccountIdentityReader.RequirePageCookie([]));

    [Theory]
    [InlineData("name)(uid=*)")]
    [InlineData("")]
    [InlineData("*")]
    public void AttributeCannotInjectFiltersOrRequestEveryProperty(string attribute)
        => Assert.Throws<InvalidOperationException>(() => ActiveDirectoryAccountIdentityReader.CreateRequest("DC=example,DC=test", attribute, 1000));
}
