using System.DirectoryServices.Protocols;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class ActiveDirectoryConnectionFailureTests
{
    [Theory]
    [InlineData(49, "rechazó la autenticación")]
    [InlineData(50, "permisos suficientes")]
    [InlineData(81, "Revise la red")]
    [InlineData(91, "Revise la red")]
    [InlineData(85, "tiempo de conexión")]
    [InlineData(80, "Revise la configuración")]
    public void ConnectionFailureKeepsTheCodeAndAUsefulSpanishDiagnosisWithoutBindDetails(
        int code, string diagnosis)
    {
        var result = ActiveDirectoryLdapConnectionFactory.DescribeConnectionFailure(
            new LdapException(code, "Provider diagnostic with sensitive bind details"));

        Assert.Equal(code, result.ErrorCode);
        Assert.Contains(diagnosis, result.Message, StringComparison.Ordinal);
        Assert.Contains($"Código LDAP: {code}.", result.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("sensitive", result.ToString(), StringComparison.Ordinal);
        Assert.Null(result.InnerException);
    }
}
