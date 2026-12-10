using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class CertificationActiveDirectoryAbsenceTests
{
    [Theory]
    [InlineData(true, 0, 0, "Verified", "dominio", "DC=prueba,DC=invalid", true)]
    [InlineData(false, 0, 0, "Verified", "dominio", "DC=prueba,DC=invalid", false)]
    [InlineData(true, 1, 0, "Verified", "dominio", "DC=prueba,DC=invalid", false)]
    [InlineData(true, 2, 0, "Verified", "dominio", "DC=prueba,DC=invalid", false)]
    [InlineData(true, 0, 1, "Verified", "dominio", "DC=prueba,DC=invalid", false)]
    [InlineData(true, 0, 0, "NotFound", "dominio", "DC=prueba,DC=invalid", false)]
    [InlineData(true, 0, 0, "Ambiguous", "dominio", "DC=prueba,DC=invalid", false)]
    [InlineData(true, 0, 0, "Verified", "origen-cambiado", "DC=prueba,DC=invalid", false)]
    [InlineData(true, 0, 0, "Verified", "dominio", "DC=otro,DC=invalid", false)]
    public void OnlyCompleteExactIdentitySearchInItsVerifiedDomainProvesAbsence(
        bool succeeded, int matches, int referrals, string status, string scope, string domain, bool expected)
    {
        var link = new AccountTechnicalConnection
        {
            ExternalAccountId = "S-1-5-21-100-200-300-400", ExternalAccountIdType = "SID",
            ExternalScope = "dominio", ResolutionStatus = status,
            ResolutionEvidenceJson = "{\"distinguishedName\":\"CN=Cuenta,OU=Prueba,DC=prueba,DC=invalid\"}"
        };
        Assert.Equal(expected, ConnectorCaptureService.CanConfirmActiveDirectoryAccountAbsence(link, scope, domain, succeeded, matches, referrals));
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("{\"distinguishedName\":null}")]
    [InlineData("{\"distinguishedName\":123}")]
    [InlineData("evidencia inválida")]
    public void MissingOrInvalidHistoricalDomainNeverProvesAccountAbsence(string evidence)
    {
        var link = new AccountTechnicalConnection
        {
            ExternalAccountId = "S-1-5-21-100-200-300-400", ExternalAccountIdType = "SID",
            ExternalScope = "dominio", ResolutionStatus = "Verified", ResolutionEvidenceJson = evidence
        };
        Assert.False(ConnectorCaptureService.CanConfirmActiveDirectoryAccountAbsence(link, "dominio", "DC=prueba,DC=invalid", true, 0, 0));
    }
}
