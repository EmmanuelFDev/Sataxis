using SATAxis.Application.Certification;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed class CertificationScopeTypeClassifierTests
{
    [Theory]
    [InlineData(CertificationTechnicalDimensionTypes.Application)]
    [InlineData(CertificationTechnicalDimensionTypes.TechnicalPlatform)]
    [InlineData(CertificationTechnicalDimensionTypes.TechnicalRole)]
    [InlineData(CertificationTechnicalDimensionTypes.TechnicalPermission)]
    [InlineData("Account")]
    [InlineData("criticalpermissions")]
    public void TechnicalScopeTypesAreRecognizedIgnoringCase(
        string scopeType
    )
    {
        Assert.True(CertificationScopeTypeClassifier.IsTechnical(scopeType));
    }

    [Theory]
    [InlineData(CertificationOrganizationalDimensionTypes.Person)]
    [InlineData("ByPerson")]
    [InlineData("personapplication")]
    [InlineData("PersonTechnicalPlatform")]
    public void PersonScopeTypesAreRecognizedIgnoringCase(
        string scopeType
    )
    {
        Assert.True(CertificationScopeTypeClassifier.IsPerson(scopeType));
    }

    [Fact]
    public void UnrelatedScopeTypeIsNotTechnicalOrPerson()
    {
        Assert.False(CertificationScopeTypeClassifier.IsTechnical("OrganizationUnit"));
        Assert.False(CertificationScopeTypeClassifier.IsTechnical(null));
        Assert.False(CertificationScopeTypeClassifier.IsPerson("OrganizationUnit"));
    }
}
