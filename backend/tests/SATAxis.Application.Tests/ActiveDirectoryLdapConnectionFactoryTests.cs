using System.DirectoryServices.Protocols;
using SATAxis.Infrastructure.Services;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed class ActiveDirectoryLdapConnectionFactoryTests
{
    [Theory]
    [InlineData("Negotiate", "nova.com.ar", "NOVA", "nova.com.ar")]
    [InlineData("Kerberos", "nova.com.ar", "NOVA", "nova.com.ar")]
    [InlineData("Ntlm", "nova.com.ar", "NOVA", "NOVA")]
    [InlineData("Basic", "nova.com.ar", "NOVA", "NOVA")]
    [InlineData(null, "example.test", "EXAMPLE", "example.test")]
    [InlineData(" Windows_Integrated ", " example.test ", " EXAMPLE ", "example.test")]
    [InlineData("Ntlm", " example.test ", " EXAMPLE ", "EXAMPLE")]
    public void ResolveCredentialDomainUsesTheDomainRequiredByTheAuthenticationProtocol(
        string? authenticationType,
        string domainDns,
        string domainNetbios,
        string expected
    )
    {
        var actual = ActiveDirectoryLdapConnectionFactory.ResolveCredentialDomain(
            authenticationType,
            domainDns,
            domainNetbios);

        Assert.Equal(expected, actual);
    }

    [Fact]
    public void ResolveCredentialDomainFallsBackWhenThePreferredDomainIsMissing()
    {
        Assert.Equal("NOVA", ActiveDirectoryLdapConnectionFactory.ResolveCredentialDomain("Negotiate", null, "NOVA"));
        Assert.Equal("nova.com.ar", ActiveDirectoryLdapConnectionFactory.ResolveCredentialDomain("Ntlm", "nova.com.ar", null));
    }

    [Theory]
    [InlineData(AuthType.Negotiate)]
    [InlineData(AuthType.Kerberos)]
    public void BuildCredentialUsesUpnForDnsDomainWithWindowsAuthentication(AuthType authenticationType)
    {
        var credential = ActiveDirectoryLdapConnectionFactory.BuildCredential(
            authenticationType,
            "administrador",
            "password",
            "nova.com.ar");

        Assert.Equal("administrador@nova.com.ar", credential.UserName);
        Assert.Equal(string.Empty, credential.Domain);
    }

    [Fact]
    public void BuildCredentialKeepsNetbiosDomainForNtlm()
    {
        var credential = ActiveDirectoryLdapConnectionFactory.BuildCredential(
            AuthType.Ntlm,
            "administrador",
            "password",
            "NOVA");

        Assert.Equal("administrador", credential.UserName);
        Assert.Equal("NOVA", credential.Domain);
    }

    [Theory]
    [InlineData("NOVA\\administrador", "administrador", "NOVA")]
    [InlineData("administrador@nova.com.ar", "administrador@nova.com.ar", "")]
    [InlineData(" administrador@custom.example ", "administrador@custom.example", "")]
    [InlineData("CN=Service,OU=Accounts,DC=example,DC=test", "CN=Service,OU=Accounts,DC=example,DC=test", "")]
    public void BuildCredentialPreservesExplicitQualifiedUser(
        string configuredUser,
        string expectedUser,
        string expectedDomain)
    {
        var credential = ActiveDirectoryLdapConnectionFactory.BuildCredential(
            AuthType.Negotiate,
            configuredUser,
            "password",
            "ignored.example");

        Assert.Equal(expectedUser, credential.UserName);
        Assert.Equal(expectedDomain, credential.Domain);
    }

    [Theory]
    [InlineData(AuthType.Basic)]
    [InlineData(AuthType.Ntlm)]
    public void NonKerberosProtocolsDoNotRewriteTheUserAsUpn(AuthType authenticationType)
    {
        var credential = ActiveDirectoryLdapConnectionFactory.BuildCredential(authenticationType, "user", "fake-password", "example.test");
        Assert.Equal("user", credential.UserName);
        Assert.Equal("example.test", credential.Domain);
        Assert.Equal("fake-password", credential.Password);
    }

    [Fact]
    public void NegotiateWithoutDomainKeepsTheUnqualifiedIdentity()
    {
        var credential = ActiveDirectoryLdapConnectionFactory.BuildCredential(AuthType.Negotiate, " user ", "fake-password", null);
        Assert.Equal("user", credential.UserName);
        Assert.Empty(credential.Domain);
        Assert.Null(ActiveDirectoryLdapConnectionFactory.ResolveCredentialDomain(null, " ", null));
    }
}
