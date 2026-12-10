using SATAxis.Application.Auditing;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed class AuditHttpRequestClassifierTests
{
    [Theory]
    [InlineData(
        "POST",
        "/api/matrix/import",
        "HttpPostAction"
    )]
    [InlineData(
        "POST",
        "/api/connectors/run",
        "HttpPostAction"
    )]
    [InlineData(
        "POST",
        "/api/certificationcampaigns",
        "HttpPostAction"
    )]
    [InlineData(
        "POST",
        "/api/certificationworkbench/campaigns/42/recurrence/cancel",
        "HttpPostAction"
    )]
    [InlineData(
        "POST",
        "/api/accessremediationtasks/42/approve",
        "HttpPostAction"
    )]
    [InlineData(
        "GET",
        "/api/reports/export",
        "ExportOrDownload"
    )]
    [InlineData(
        "DELETE",
        "/api/accounts/10",
        "HttpDeleteAction"
    )]
    public void ResolveActionDoesNotInferBusinessEventsFromHttpPath(
        string method,
        string path,
        string expectedAction
    )
    {
        var action = AuditHttpRequestClassifier.ResolveAction(
            method,
            path
        );

        Assert.Equal(
            expectedAction,
            action
        );
    }

    [Theory]
    [InlineData(
        "/api/connectors/run",
        "ConnectorRun",
        "CargaInformacion"
    )]
    [InlineData(
        "/api/certificationcampaigns",
        "CertificationCampaignStarted",
        "Certificacion"
    )]
    [InlineData(
        "/api/accessremediationtasks",
        "RemediationCreated",
        "Remediacion"
    )]
    [InlineData(
        "/api/accounts/10",
        "HttpReadAction",
        "Actividad"
    )]
    public void ResolveCategoryPreservesHttpAuditMappings(
        string path,
        string action,
        string expectedCategory
    )
    {
        var category = AuditHttpRequestClassifier.ResolveCategory(
            path,
            action
        );

        Assert.Equal(
            expectedCategory,
            category
        );
    }

    [Theory]
    [InlineData(
        "/api/systemparameters",
        "HttpReadAction",
        "CFG"
    )]
    [InlineData(
        "/api/accounts/10",
        "HttpReadAction",
        "IAM"
    )]
    [InlineData(
        "/api/accessdeviations",
        "HttpReadAction",
        "CRT"
    )]
    [InlineData(
        "/api/auditlogs/10",
        "HttpReadAction",
        "AUD"
    )]
    [InlineData(
        "/api/unknown/10",
        "HttpReadAction",
        "SYS"
    )]
    public void ResolveModulePreservesHttpAuditMappings(
        string path,
        string action,
        string expectedModule
    )
    {
        var module = AuditHttpRequestClassifier.ResolveModule(
            path,
            action
        );

        Assert.Equal(
            expectedModule,
            module
        );
    }

    [Theory]
    [InlineData(
        "/api/matrix/import",
        "MatrixImportUploaded",
        "MatrixImportBatch"
    )]
    [InlineData(
        "/api/persons/10",
        "HttpReadAction",
        "Identidad"
    )]
    [InlineData(
        "/api/accesschangetasks/10",
        "HttpReadAction",
        "Tarea de cambio de acceso"
    )]
    [InlineData(
        "/other/path",
        "HttpReadAction",
        "Solicitud API"
    )]
    public void ResolveTargetEntityTypePreservesDisplayNames(
        string path,
        string action,
        string expectedTargetEntityType
    )
    {
        var targetEntityType = AuditHttpRequestClassifier.ResolveTargetEntityType(
            path,
            action
        );

        Assert.Equal(
            expectedTargetEntityType,
            targetEntityType
        );
    }
}
