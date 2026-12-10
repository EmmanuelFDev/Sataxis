using SATAxis.Infrastructure.Services;
using SATAxis.Application.TestData.Sets.Demo;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Application.TestData;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Infrastructure.TestData.Sets.Demo;

public sealed partial class DemoTestDataSet
{
    private async Task SeedSatControlStageAsync(TestDataManifest manifest, CancellationToken cancellationToken)
    {
        // Catálogo y acceso esperado. La carga no consulta ni modifica la base externa.
        // El núcleo del escenario ya creó y registró el contenedor SQL compartido.
        var platformPublicId = DemoTestDataPublicIds.For<TechnicalPlatform>("PLAT_SQL_SERVER");
        var platform = await _db.TechnicalPlatforms.SingleAsync(
            x => x.PublicId == platformPublicId, cancellationToken);

        var application = new BusinessApplication
        {
            PublicId = DemoTestDataPublicIds.For<BusinessApplication>("SAT_CONTROL_STAGE"),
            Code = "SAT_CONTROL_STAGE",
            Name = "SAT Control Stage",
            Description = "Cada usuario de dbo.SatUsr posee un único perfil en SeguridadRol_ID. La existencia de la fila determina la existencia del usuario.",
            Criticality = "High",
            Status = "Active",
            CertificationFrequency = "OnDemand"
        };
        await AddAndTrackAsync(manifest, application, cancellationToken);

        var connection = new TechnicalConnection
        {
            PublicId = DemoTestDataPublicIds.For<TechnicalConnection>(SatControlStageConnectionProfile.ConnectionCode),
            Code = SatControlStageConnectionProfile.ConnectionCode,
            Name = "SQL Server - BD SATCS",
            Type = TechnicalConnectionTypes.SqlServer,
            TechnicalPlatformId = platform.Id,
            Status = "Active",
            Description = "Conexión SQL a 128.128.10.63, base SATCS, para SAT Control Stage. Autenticación SQL y cifrado no requerido.",
            ConfigurationJson = JsonSerializer.Serialize(new
            {
                sqlServer = "128.128.10.63",
                sqlDatabase = "SATCS",
                sqlIntegratedSecurity = false,
                sqlEncrypt = false,
                sqlTrustServerCertificate = true,
                username = "sa_ejemplo",
                sqlConnectTimeoutSeconds = 15
            })
        };
        await AddAndTrackAsync(manifest, connection, cancellationToken);
        await ApplySavedTestTechnicalConnectionAsync(manifest, connection, SatControlStageConnectionProfile, cancellationToken);

        var mechanism = SatControlStageAccessMechanism();
        var connector = new Connector
        {
            PublicId = DemoTestDataPublicIds.For<Connector>("SQL_SAT_CONTROL_STAGE"),
            Code = "SQL_SAT_CONTROL_STAGE",
            Name = "SQL Server · SAT Control Stage",
            TechnicalConnectionId = connection.Id,
            Status = "Active",
            ReadOnlyMode = false,
            SupportsRemediation = true,
            Description = "Perfil único en SeguridadRol_ID. Retirar los perfiles 1 a 4 vuelve a Usuario Normal (5). La revocación de Usuario Normal se ejecuta automáticamente; no hay reversión automática al perfil anterior.",
            OperationalConfigurationJson = JsonSerializer.Serialize(new PutConnectorConfigurationRequest
            {
                Mode = "Production",
                ApplicationCode = application.Code,
                AccountSource = "SqlTable",
                AccountNamePolicyMode = "Custom",
                AccountNamePolicyExpression = @"nova\{{MainAccountName}}",
                AccountNamePolicyCaseSensitive = false,
                AccountTableSchema = "dbo",
                AccountTable = "SatUsr",
                AccountIdColumn = "SatUsr_ID",
                AccountNameColumn = "SatUsr_LogNT",
                Mechanisms = [mechanism]
            }, JsonOptions)
        };
        await AddAndTrackAsync(manifest, connector, cancellationToken);
        await UpsertBusinessApplicationConnectorAndTrackAsync(manifest, new BusinessApplicationConnector
        {
            BusinessApplicationId = application.Id,
            ConnectorId = connector.Id
        }, cancellationToken);

        var profiles = new[]
        {
            (Value: "1", Code: "SATCS_SOPORTE_TECNICO", Name: "SATCS - Soporte Técnico", Criticality: "Medium"),
            (Value: "2", Code: "SATCS_AUDITOR", Name: "SATCS - Auditor", Criticality: "Medium"),
            (Value: "3", Code: "SATCS_ADMINISTRADOR", Name: "SATCS - Administrador", Criticality: "Critical"),
            (Value: "4", Code: "SATCS_SUBADMINISTRADOR", Name: "SATCS - Subadministrador", Criticality: "High"),
            (Value: "5", Code: "SATCS_USUARIO_NORMAL", Name: "SATCS - Usuario Normal", Criticality: "Low")
        };
        var permissionsByProfile = new Dictionary<string, TechnicalPermission>();
        foreach (var profile in profiles)
        {
            var resource = new TechnicalAccessResource
            {
                PublicId = DemoTestDataPublicIds.For<TechnicalAccessResource>(connection.Code, "RES_" + profile.Code),
                Code = "RES_" + profile.Code,
                TechnicalConnectionId = connection.Id,
                BusinessApplicationId = null,
                ResourceType = "Object",
                ExternalReference = profile.Value,
                ExternalReferenceType = "SqlEntitlementTable",
                ExternalScope = string.Empty,
            };
            await AddAndTrackAsync(manifest, resource, cancellationToken);
            var permission = new TechnicalPermission
            {
                PublicId = DemoTestDataPublicIds.For<TechnicalPermission>(application.Code, profile.Code),
                Code = profile.Code,
                Name = profile.Name,
                BusinessApplicationId = application.Id,
                ConnectorId = connector.Id,
                TechnicalAccessResourceId = resource.Id,
                AccessMechanismId = mechanism.Id,
                Action = "SqlEntitlementTable",
                AccessRight = "",
                Description = $"Perfil único {profile.Name} (SeguridadRol_ID={profile.Value}). Asignarlo reemplaza el perfil actual.",
                Criticality = profile.Criticality,
                Status = "Active"
            };
            await AddAndTrackAsync(manifest, permission, cancellationToken);
            permissionsByProfile.Add(profile.Value, permission);
            await AddAndTrackAsync(manifest, mechanism.Operations.Select(operation => new TechnicalPermissionOperation
            {
                TechnicalPermissionId = permission.Id,
                OperationType = operation.OperationType,
                ExecutionMode = profile.Value == "5" && operation.OperationType == TechnicalPermissionOperationTypes.Revoke
                    ? TechnicalPermissionExecutionModes.Automatic
                    : TechnicalPermissionExecutionModes.InheritConnector,
                Status = "Active"
            }), cancellationToken);
        }
        await SeedSatControlStageAccountsAsync(manifest, platform, application, connector,
            permissionsByProfile, cancellationToken);
    }

    private static ConnectorAccessMechanismConfiguration SatControlStageAccessMechanism()
    {
        const string query = """
            SELECT CAST(
                CASE WHEN SeguridadRol_ID = @ResourceExternalReference
                     THEN 1 ELSE 0 END
                AS bit
            ) AS PermissionPresent
            FROM dbo.SatUsr
            WHERE SatUsr_ID = @ExternalAccountId;
            """;
        const string grant = """
            UPDATE dbo.SatUsr
            SET SeguridadRol_ID = @ResourceExternalReference
            WHERE SatUsr_ID = @ExternalAccountId;
            """;
        const string revoke = """
            UPDATE dbo.SatUsr
            SET SeguridadRol_ID = 5
            WHERE SatUsr_ID = @ExternalAccountId
              AND SeguridadRol_ID = @ResourceExternalReference;
            """;
        return new ConnectorAccessMechanismConfiguration
        {
            Id = TestDataPublicIds.For("ConnectorAccessMechanism", "SQL_SAT_CONTROL_STAGE", "dbo.SatUsr"),
            Name = "Perfil de usuario en dbo.SatUsr",
            Kind = "SqlEntitlementTable",
            Schema = "dbo",
            Table = "SatUsr",
            AccountColumn = "SatUsr_ID",
            AccessColumn = "SeguridadRol_ID",
            AccountKey = "ExternalId",
            ActiveValue = "",
            RevokedValue = "",
            MinimumAccessReference = "5",
            Operations =
            [
                new() { OperationType = "Query", CommandTemplate = query },
                new() { OperationType = "Grant", CommandTemplate = grant },
                new() { OperationType = "Revoke", CommandTemplate = revoke },
                new() { OperationType = "Verify", CommandTemplate = query },
                new() { OperationType = "Rollback", ExecutionMode = "Unavailable" }
            ]
        };
    }
}
