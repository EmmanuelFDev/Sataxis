using SATAxis.Infrastructure.Services;
using SATAxis.Application.TestData.Sets.Demo;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.TestData.Sets.Demo;

public sealed partial class DemoTestDataSet
{
    private const string SoftwareSecurityCode = "SQL_SW_SECURITY";
    private static readonly Guid SoftwareSecurityConnectionPublicId = DemoTestDataPublicIds.FromDefaultId(new Guid("4e71dbc6-a5ba-48a0-8d71-a52ad8002379"));
    private static readonly Guid SoftwareSecurityConnectorPublicId = DemoTestDataPublicIds.FromDefaultId(new Guid("ee5a5bad-d8fb-47ed-b1a5-f20b4d7094a8"));
    private async Task SeedSoftwareSecurityAsync(TestDataManifest manifest, CancellationToken cancellationToken)
    {
        var platformId = await _db.TechnicalPlatforms.Where(platform => platform.Code == "PLAT_SQL_SERVER")
            .Select(platform => platform.Id).SingleAsync(cancellationToken);
        var connection = new TechnicalConnection
        {
            PublicId = SoftwareSecurityConnectionPublicId,
            Code = SoftwareSecurityCode,
            Name = "SQL Server - SoftwareSecurity",
            Type = TechnicalConnectionTypes.SqlServer,
            TechnicalPlatformId = platformId,
            Status = "Active",
            ConfigurationJson = JsonSerializer.Serialize(new
            {
                username = "sa_ejemplo",
                credentialSource = "Manual",
                sqlTrustServerCertificate = true,
                sqlEncrypt = true,
                sqlIntegratedSecurity = false,
                sqlDatabase = "SoftwareSecurity",
                sqlServer = "128.128.10.63"
            })
        };
        await AddAndTrackAsync(manifest, connection, cancellationToken);
        await ApplySavedTestTechnicalConnectionAsync(manifest, connection, SoftwareSecurityConnectionProfile, cancellationToken);

        var configuration = JsonSerializer.SerializeToNode(new PutConnectorConfigurationRequest
        {
            Mode = "Production",
            ApplicationCode = "",
            AccountSource = "SqlTable",
            AccountTableSchema = "dbo",
            AccountTable = "Usuarios",
            AccountIdColumn = "UserID",
            AccountNameColumn = "UserID",
            AccountNamePolicyMode = "Custom",
            AccountNamePolicyExpression = "{{MainAccountName}}",
            AccountNamePolicyCaseSensitive = false,
            Mechanisms =
            [
                new ConnectorAccessMechanismConfiguration
                {
                    Id = DemoTestDataPublicIds.FromDefaultId(new Guid("6402e717-3bd3-46f1-9123-ecbcd9e09d45")),
                    Name = "Tabla de accesos de una aplicación",
                    Kind = "SqlEntitlementTable",
                    Enabled = true,
                    Schema = "dbo",
                    Table = "RoleUsuarios",
                    AccountColumn = "UserID",
                    AccessColumn = "RolID",
                    AccountKey = "Name",
                    ApplicationColumn = "SisID",
                    StatusColumn = "",
                    ActiveValue = "",
                    RevokedValue = ""
                }
            ]
        }, JsonOptions)!.AsObject();
        configuration["accountNamePolicyRevision"] = "1860b255db1d47faabe91748450e8e15";
        await AddAndTrackAsync(manifest, new Connector
        {
            PublicId = SoftwareSecurityConnectorPublicId,
            Code = SoftwareSecurityCode,
            Name = "SQL Server - SoftwareSecurity",
            TechnicalConnectionId = connection.Id,
            Status = "Active",
            ReadOnlyMode = false,
            SupportsRemediation = true,
            OperationalConfigurationJson = configuration.ToJsonString()
        }, cancellationToken);
    }

    private async Task TrackExistingSoftwareSecurityDefinitionAsync(TestDataManifest manifest, CancellationToken cancellationToken)
    {
        // La definición local ya referencia la plataforma del set. Declararla antes
        // del retiro evita una FK residual y permite conservar su credencial protegida.
        var connection = await _db.TechnicalConnections.SingleOrDefaultAsync(
            connection => connection.Code == SoftwareSecurityCode
                && connection.PublicId == SoftwareSecurityConnectionPublicId, cancellationToken);
        if (connection is null || !manifest.Get<TechnicalPlatform>().Contains(connection.TechnicalPlatformId))
        {
            return;
        }
        manifest.Add(connection);
        var connector = await _db.Connectors.SingleOrDefaultAsync(
            connector => connector.Code == SoftwareSecurityCode
                && connector.PublicId == SoftwareSecurityConnectorPublicId
                && connector.TechnicalConnectionId == connection.Id, cancellationToken);
        if (connector is not null)
        {
            manifest.Add(connector);
            manifest.AddIds<ConnectorOperationConfiguration>(await _db.ConnectorOperationConfigurations
                .Where(operation => operation.ConnectorId == connector.Id)
                .Select(operation => operation.Id).ToListAsync(cancellationToken));
        }
        manifest.AddIds<TechnicalConnectionParameter>(await _db.TechnicalConnectionParameters
            .Where(parameter => parameter.TechnicalConnectionId == connection.Id)
            .Select(parameter => parameter.Id).ToListAsync(cancellationToken));
    }
}
