using SATAxis.Application.Auditing;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed class AuditEventClassifierTests
{
    [Theory]
    [InlineData(
        "/api/auth/login",
        "Other",
        "Other",
        "AUT"
    )]
    [InlineData(
        "/api/persons",
        "Other",
        "Other",
        "IAM"
    )]
    [InlineData(
        "/api/securitymatrix",
        "Other",
        "Other",
        "MTX"
    )]
    [InlineData(
        "/api/certificationcampaigns",
        "Other",
        "Other",
        "CRT"
    )]
    [InlineData(
        "/api/accesspolicyexceptions",
        "Other",
        "Other",
        "RMD"
    )]
    [InlineData(
        "/api/unknown",
        "Other",
        "AuditLog",
        "AUD"
    )]
    public void ResolveModuleClassifiesKnownFunctionalAreas(
        string path,
        string action,
        string targetEntityType,
        string expectedModule
    )
    {
        var module = AuditEventClassifier.ResolveModule(
            null,
            action,
            targetEntityType,
            path
        );

        Assert.Equal(
            expectedModule,
            module
        );
    }

    [Fact]
    public void ExplicitClassificationValuesAreTrimmedAndNormalized()
    {
        var module = AuditEventClassifier.ResolveModule(
            " iam ",
            "Other",
            "Other",
            "/api/unknown"
        );
        var category = AuditEventClassifier.ResolveCategory(
            " Categoría personalizada ",
            "Other",
            "Other",
            "/api/unknown"
        );
        var severity = AuditEventClassifier.ResolveSeverity(
            " advertencia ",
            "Success",
            "Other"
        );

        Assert.Equal(
            "IAM",
            module
        );
        Assert.Equal(
            "Categoría personalizada",
            category
        );
        Assert.Equal(
            "W",
            severity
        );
    }

    [Theory]
    [InlineData(
        "LoginFailed",
        "Security"
    )]
    [InlineData(
        "ConnectorRun",
        "DataLoad"
    )]
    [InlineData(
        "Update",
        "DataChange"
    )]
    [InlineData(
        "AutomatedRemediationRun",
        "Remediation"
    )]
    [InlineData(
        "CertificationCampaignStarted",
        "Certification"
    )]
    public void ResolveEventTypePreservesKnownMappings(
        string action,
        string expectedEventType
    )
    {
        var eventType = AuditEventClassifier.ResolveEventType(action);

        Assert.Equal(
            expectedEventType,
            eventType
        );
    }

    [Fact]
    public void StableActionProducesExpectedEventCode()
    {
        var code = AuditEventClassifier.BuildCode(
            "CRT",
            "CertificationCampaignStarted",
            "Information"
        );

        Assert.Equal(
            "CRT0000050I",
            code
        );
    }

    [Theory]
    [InlineData(
        "LoginSucceeded",
        "SysUser",
        "Success",
        "Inicio de sesión correcto sobre SysUser. Resultado: Correcto."
    )]
    [InlineData(
        "HttpDeleteAction",
        "Account",
        "Failed",
        "Solicitud de baja sobre Account. Resultado: Error."
    )]
    public void BuildMessagePreservesSpanishOperationalText(
        string action,
        string targetEntityType,
        string result,
        string expectedMessage
    )
    {
        var message = AuditEventClassifier.BuildMessage(
            action,
            targetEntityType,
            result
        );

        Assert.Equal(
            expectedMessage,
            message
        );
    }
}
