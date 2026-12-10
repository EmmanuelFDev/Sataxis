using System.DirectoryServices.Protocols;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class ActiveDirectoryMembershipTests
{
    [Theory]
    [InlineData("512", "S-1-5-21-111-222-333-512")]
    [InlineData("513", "S-1-5-21-111-222-333-513")]
    public void PrimaryGroupUsesAccountDomainAndItsOwnRid(string rid, string expected)
    {
        if (!OperatingSystem.IsWindows()) return;
        Assert.Equal(expected, ActiveDirectoryMembershipReader.PrimaryGroupSid("S-1-5-21-111-222-333-1001", rid));
    }

    [Theory]
    [InlineData("")]
    [InlineData("0")]
    [InlineData("-1")]
    [InlineData("513)(objectClass=*)")]
    public void MissingOrInvalidPrimaryGroupIsNotAbsence(string value)
        => Assert.Throws<InvalidOperationException>(() =>
            ActiveDirectoryMembershipReader.PrimaryGroupSid("S-1-5-21-111-222-333-1001", value));

    [Theory]
    [InlineData(49, "autenticación")]
    [InlineData(50, "permisos")]
    [InlineData(81, "conectar")]
    [InlineData(85, "tiempo")]
    public void OperationDiagnosticsKeepLdapCauseWithoutNativeDetails(int code, string expected)
    {
        var message = AccessImpactService.BuildSafePlatformExecutionFailureMessage("AD_PRUEBA",
            new LdapException(code, "password=secreto"));
        Assert.Contains(expected, message, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("secreto", message);
    }
}
