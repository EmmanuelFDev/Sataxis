using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.TestData.Sets.Demo;
using SATAxis.Domain.Entities;
using SATAxis.Application.Operations;

namespace SATAxis.Infrastructure.TestData.Sets.Demo;

public sealed partial class DemoTestDataSet
{
    private const string SapConnectionCode = "SAP";
    private const string SapServiceAccountName = "SVC_SATAXIS";
    private static readonly Guid SapPlatformPublicId = DemoTestDataPublicIds.For<TechnicalPlatform>("PLAT_SAP");
    private static readonly Guid SapConnectionPublicId = DemoTestDataPublicIds.For<TechnicalConnection>("SAP");
    private static readonly Guid SapConnectorPublicId = DemoTestDataPublicIds.For<Connector>("SAP");
    private async Task SeedSapRolesAsync(TestDataManifest manifest, CancellationToken cancellationToken)
    {
        var platform = new TechnicalPlatform
        {
            PublicId = SapPlatformPublicId, Code = "PLAT_SAP", Name = "SAP", Type = "Directory",
            Criticality = "Medium", Environment = "Production", Status = "Active",
            Description = "SAP IDES para pruebas de roles ABAP mediante RFC."
        };
        await AddAndTrackAsync(manifest, platform, cancellationToken);
        var connection = new TechnicalConnection
        {
            PublicId = SapConnectionPublicId, Code = SapConnectionCode, Name = "SAP",
            Type = TechnicalConnectionTypes.SapRoles, TechnicalPlatformId = platform.Id, Status = "Active",
            ConfigurationJson = JsonSerializer.Serialize(new
            {
                sapConnectionMode = "Direct", host = "128.128.10.69", systemNumber = "00",
                client = "000", language = "ES", username = $"{SapServiceAccountName}_ejemplo", credentialSource = "Manual"
            })
        };
        await AddAndTrackAsync(manifest, connection, cancellationToken);
        await ApplySavedTestTechnicalConnectionAsync(manifest, connection, SapConnectionProfile, cancellationToken);
        var configuration = JsonSerializer.SerializeToNode(new PutConnectorConfigurationRequest
        {
            AccountSource = "Native",
            AccountNamePolicyMode = "Custom", AccountNamePolicyExpression = "{{Upper(MainAccountName)}}",
            AccountNamePolicyCaseSensitive = false,
            Mechanisms = [new ConnectorAccessMechanismConfiguration
            {
                Id = DemoTestDataPublicIds.For<Connector>("SAP", "Mechanism"), Name = "Roles ABAP",
                Kind = "SapRoleProfile", Enabled = true
            }]
        }, JsonOptions)!.AsObject();
        configuration["accountNamePolicyRevision"] = DemoTestDataPublicIds.For<Connector>("SAP", "AccountNamePolicy").ToString("N");
        var connector = new Connector
        {
            PublicId = SapConnectorPublicId, Code = SapConnectionCode, Name = "SAP",
            TechnicalConnectionId = connection.Id, Status = "Active",
            ReadOnlyMode = false, SupportsRemediation = true,
            Description = "Consulta y administración gobernada de asignaciones directas de roles ABAP.",
            OperationalConfigurationJson = configuration.ToJsonString()
        };
        await AddAndTrackAsync(manifest, connector, cancellationToken);
        await SeedSapZonalAccessAsync(manifest, platform, connection, connector, cancellationToken);
    }

    private async Task TrackExistingSapDefinitionAsync(TestDataManifest manifest, CancellationToken cancellationToken)
    {
        // Sólo la definición expresamente incorporada al set. No adoptar por nombre
        // otras conexiones SAP ni ampliar el alcance a sus cuentas o accesos.
        // La definición creada manualmente por Mauro también puede estar en Demo.
        var declaredLocalConnection = new Guid("265f913d-626e-45af-bb2e-cc84966e38d2");
        var connection = await _db.TechnicalConnections.SingleOrDefaultAsync(
            row => (row.PublicId == SapConnectionPublicId || row.PublicId == declaredLocalConnection) && row.Code == SapConnectionCode
                && row.Type == TechnicalConnectionTypes.SapRoles, cancellationToken);
        if (connection is null) return;
        var platformPublicId = connection.PublicId == declaredLocalConnection
            ? new Guid("65610b3c-8ba5-4d6f-81c5-d88e8ce7c3cc") : SapPlatformPublicId;
        var connectorPublicId = connection.PublicId == declaredLocalConnection
            ? new Guid("a931f816-7e4a-44f9-ae08-ef85f6641004") : SapConnectorPublicId;
        var platform = await _db.TechnicalPlatforms.SingleOrDefaultAsync(
            row => row.Id == connection.TechnicalPlatformId && row.PublicId == platformPublicId
                && row.Code == "PLAT_SAP", cancellationToken);
        var connector = await _db.Connectors.SingleOrDefaultAsync(
            row => row.PublicId == connectorPublicId && row.Code == SapConnectionCode
                && row.TechnicalConnectionId == connection.Id, cancellationToken);
        if (platform is null || connector is null) return;
        manifest.Add(platform);
        manifest.Add(connection);
        manifest.Add(connector);
        manifest.AddIds<ConnectorOperationConfiguration>(await _db.ConnectorOperationConfigurations
            .Where(row => row.ConnectorId == connector.Id).Select(row => row.Id).ToArrayAsync(cancellationToken));
        manifest.AddIds<TechnicalConnectionParameter>(await _db.TechnicalConnectionParameters
            .Where(row => row.TechnicalConnectionId == connection.Id).Select(row => row.Id).ToArrayAsync(cancellationToken));
    }
}
