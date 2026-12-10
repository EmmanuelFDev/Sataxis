using System.Text.Json;
using SATAxis.Api.OpenApi;
using SATAxis.Application.Certification;
using SATAxis.Domain.Common;
using SATAxis.Domain.Entities;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed class CertificationItemAnnotationContractTests
{
    [Fact]
    public void ListContractExposesOnlyPublicMetadataAndDownloadContractKeepsBinarySeparate()
    {
        Assert.NotNull(typeof(CertificationItemAnnotationView).GetProperty("AnnotationNumber"));
        Assert.Null(typeof(CertificationItemAnnotationView).GetProperty("Id"));
        Assert.Null(typeof(CertificationItemAnnotationView).GetProperty("CertificationItemId"));
        Assert.Null(typeof(CertificationItemAnnotationView).GetProperty("FileContent"));
        Assert.NotNull(typeof(CertificationItemAttachmentContent).GetProperty("Content"));
        Assert.NotNull(typeof(CertificationHierarchyAccessView).GetProperty("CertificationItemId"));
    }

    [Fact]
    public void MultipartAnnotationContractCanBeDescribedByOpenApi()
    {
        var root = FindRepositoryRoot();
        var controller = File.ReadAllText(Path.Combine(
            root,
            "backend",
            "src",
            "SATAxis.Api",
            "Controllers",
            "CertificationCampaignOperationsController.cs"));
        var program = File.ReadAllText(Path.Combine(root, "backend", "src", "SATAxis.Api", "Program.cs"));

        Assert.Contains("[Consumes(\"multipart/form-data\")]", controller, StringComparison.Ordinal);
        Assert.Contains("IFormFile? file", controller, StringComparison.Ordinal);
        Assert.DoesNotContain("[FromForm] IFormFile", controller, StringComparison.Ordinal);
        Assert.Contains("options.CustomSchemaIds(PartialUpdateOpenApiSchemaFilter.SchemaId)", program, StringComparison.Ordinal);
        Assert.Equal(typeof(CertificationItemAnnotationView).FullName,
            PartialUpdateOpenApiSchemaFilter.SchemaId(typeof(CertificationItemAnnotationView)));
    }

    [Fact]
    public void AnnotationModelKeepsHashAndBinaryUnderTheCertificationItem()
    {
        Assert.True(typeof(BaseEntity).IsAssignableFrom(typeof(CertificationItemAnnotation)));
        Assert.False(typeof(PublicEntity).IsAssignableFrom(typeof(CertificationItemAnnotation)));
        Assert.Equal(typeof(long), typeof(CertificationItemAnnotation).GetProperty("CertificationItemId")?.PropertyType);
        Assert.Equal(typeof(int), typeof(CertificationItemAnnotation).GetProperty("AnnotationNumber")?.PropertyType);
        Assert.Equal(typeof(byte[]), typeof(CertificationItemAnnotation).GetProperty("FileContent")?.PropertyType);
        Assert.Equal(typeof(string), typeof(CertificationItemAnnotation).GetProperty("ContentHash")?.PropertyType);
    }

    [Fact]
    public void InitialSchemaPersistsAnnotationsWithoutAnIncrementalMigration()
    {
        var root = FindRepositoryRoot();
        var migrationsDirectory = Path.Combine(root, "backend", "src", "SATAxis.Infrastructure", "Migrations");
        var initialSchema = File.ReadAllText(Path.Combine(migrationsDirectory, "20260731003703_SchemaChange001.cs"));
        var initialModel = File.ReadAllText(Path.Combine(migrationsDirectory, "20260731003703_SchemaChange001.Designer.cs"));
        var snapshot = File.ReadAllText(Path.Combine(migrationsDirectory, "SataxisDbContextModelSnapshot.cs"));

        Assert.Contains("name: \"CertificationItemAnnotation\"", initialSchema, StringComparison.Ordinal);
        Assert.Contains("IX_CertificationItemAnnotation_CertificationItemId_CreatedAt", initialSchema, StringComparison.Ordinal);
        Assert.Contains("FK_CertificationItemAnnotation_CertificationItem", initialSchema, StringComparison.Ordinal);
        Assert.Contains("SATAxis.Domain.Entities.CertificationItemAnnotation", initialModel, StringComparison.Ordinal);
        Assert.Contains("SATAxis.Domain.Entities.CertificationItemAnnotation", snapshot, StringComparison.Ordinal);
    }

    [Fact]
    public void DefaultAttachmentLimitIsFiftyMegabytesAndCanBeConfigured()
    {
        var root = FindRepositoryRoot();
        var appSettingsPath = Path.Combine(root, "backend", "src", "SATAxis.Api", "appsettings.json");
        using var appSettings = JsonDocument.Parse(File.ReadAllText(appSettingsPath));
        var configured = appSettings.RootElement
            .GetProperty("SATAxis")
            .GetProperty("Certification")
            .GetProperty("EvidenceAttachments")
            .GetProperty("MaxFileSizeMb")
            .GetInt32();
        Assert.Equal(50, configured);

        var service = File.ReadAllText(Path.Combine(
            root,
            "backend",
            "src",
            "SATAxis.Infrastructure",
            "Services",
            "CertificationCampaignApplicationService.cs"));
        Assert.Contains("SATAxis:Certification:EvidenceAttachments:MaxFileSizeMb", service, StringComparison.Ordinal);
        Assert.Contains("Math.Clamp(configuredMegabytes, 1, 500)", service, StringComparison.Ordinal);

        var installerConfiguration = File.ReadAllText(Path.Combine(
            root,
            "installer",
            "internal",
            "SATAxisInstallerConfiguration.ps1"));
        Assert.Contains("CertificationEvidenceMaxFileSizeMb = 50", installerConfiguration, StringComparison.Ordinal);
        Assert.Contains("$certificationEvidenceMaxFileSizeMb -gt 500", installerConfiguration, StringComparison.Ordinal);

        var installer = File.ReadAllText(Path.Combine(
            root,
            "installer",
            "internal",
            "Invoke-SATAxisEnterpriseInstall.ps1"));
        Assert.Contains("MaxFileSizeMb=[int]$cfg.CertificationEvidenceMaxFileSizeMb", installer, StringComparison.Ordinal);
        Assert.Contains("([int]$cfg.CertificationEvidenceMaxFileSizeMb + 1)", installer, StringComparison.Ordinal);
        Assert.Contains("-MaxRequestBytes ([int]$certificationEvidenceRequestBytes)", installer, StringComparison.Ordinal);
    }

    private static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (Directory.Exists(Path.Combine(directory.FullName, "backend"))
                && Directory.Exists(Path.Combine(directory.FullName, "frontend")))
                return directory.FullName;
            directory = directory.Parent;
        }
        throw new DirectoryNotFoundException("No se encontró la raíz del repositorio SATAxis.");
    }
}
