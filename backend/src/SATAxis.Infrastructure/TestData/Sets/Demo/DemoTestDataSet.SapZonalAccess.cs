using Microsoft.EntityFrameworkCore;
using SATAxis.Application.AccountDiscovery;
using SATAxis.Application.TestData;
using SATAxis.Application.TestData.Sets.Demo;
using SATAxis.Domain.Entities;
using SATAxis.Sap.Contracts;

namespace SATAxis.Infrastructure.TestData.Sets.Demo;

public sealed partial class DemoTestDataSet
{
    private async Task SeedSapZonalAccessAsync(TestDataManifest manifest, TechnicalPlatform platform,
        TechnicalConnection connection, Connector connector, CancellationToken cancellationToken)
    {
        var application = await _db.BusinessApplications.SingleAsync(
            row => row.Code == TestDataPrefix + "APP-COMM", cancellationToken);
        await AddAndTrackAsync(manifest, new BusinessApplicationConnector
        {
            BusinessApplicationId = application.Id, ConnectorId = connector.Id
        }, cancellationToken);

        // Tres permisos esperados y SPOOL_ADMIN sólo para los excesos de prueba.
        // Todos son Permisos Técnicos directos de Gestión Comercial, sin composiciones.
        (string Name, string Description, string Criticality, bool Expected)[] definitions =
        [
            ("SAP_BC_ENDUSER", "Funciones generales del usuario final SAP.", "Medium", true),
            ("SAP_BC_SRV_USER", "Servicios y participación del usuario en workflows SAP.", "Medium", true),
            ("SAP_BC_BATCH_ADMIN", "Administración de trabajos SAP en segundo plano.", "Critical", true),
            ("SAP_BC_SPOOL_ADMIN", "Administración de impresión SAP. Sólo para probar excesos; no es un requisito del Gerente Zonal.", "Critical", false)
        ];
        var mechanismId = DemoTestDataPublicIds.For<Connector>("SAP", "Mechanism");
        var laborRoleId = await _db.LaborRoles.Where(row => row.Code == "RLAB_GERENTE_ZONAL")
            .Select(row => row.Id).SingleAsync(cancellationToken);
        foreach (var definition in definitions)
        {
            var resource = new TechnicalAccessResource
            {
                PublicId = DemoTestDataPublicIds.For<TechnicalAccessResource>("SAP", definition.Name),
                Code = "SAP_RES_" + definition.Name, TechnicalConnectionId = connection.Id,
                BusinessApplicationId = application.Id, ResourceType = TechnicalAccessResourceTypes.PlatformRole,
                ExternalReference = definition.Name, ExternalReferenceType = "SapRole", ExternalScope = "000"
            };
            await AddAndTrackAsync(manifest, resource, cancellationToken);
            var permission = new TechnicalPermission
            {
                PublicId = DemoTestDataPublicIds.For<TechnicalPermission>("SAP", definition.Name),
                Code = definition.Name, Name = definition.Name, Description = definition.Description,
                Criticality = definition.Criticality, Status = "Active",
                BusinessApplicationId = application.Id, ConnectorId = connector.Id,
                TechnicalAccessResourceId = resource.Id, Action = "SapRoleProfile", AccessMechanismId = mechanismId
            };
            await AddAndTrackAsync(manifest, permission, cancellationToken);
            if (definition.Expected)
                await AddAndTrackAsync(manifest, new LaborRoleTechnicalPermissionRequirement
                {
                    LaborRoleId = laborRoleId, TechnicalPermissionId = permission.Id
                }, cancellationToken);
            await AddAndTrackAsync(manifest, new[]
            {
                TechnicalPermissionOperationTypes.Query, TechnicalPermissionOperationTypes.Grant,
                TechnicalPermissionOperationTypes.Revoke, TechnicalPermissionOperationTypes.Verify
            }.Select(operation => new TechnicalPermissionOperation
            {
                TechnicalPermissionId = permission.Id, OperationType = operation,
                ExecutionMode = TechnicalPermissionExecutionModes.InheritConnector, Status = "Active"
            }), cancellationToken);
        }

        var employeeNumbers = new[] { 2, 3, 173, 174 }.Select(TestDataScenarioPolicy.EmployeeNumber).ToArray();
        var managedAccountIds = manifest.Get<Account>().ToArray();
        var mainAccounts = await _db.Accounts.Include(row => row.Person)
            .Where(row => managedAccountIds.Contains(row.Id) && row.IsMainAccount && row.PersonId.HasValue
                && employeeNumbers.Contains(row.Person!.EmployeeNumber))
            .OrderBy(row => row.Person!.EmployeeNumber).ToArrayAsync(cancellationToken);
        if (mainAccounts.Length != 4 || mainAccounts.Select(row => row.PersonId).Distinct().Count() != 4)
            throw new InvalidOperationException("Faltan las Cuentas principales de los cuatro Gerentes Zonales del escenario SAP.");
        var policy = AccountNamePolicyTemplate.Parse(new AccountNamePolicy("{{Upper(MainAccountName)}}"));
        foreach (var main in mainAccounts)
        {
            var pattern = policy.Bind(new Dictionary<string, string?> { ["MainAccountName"] = main.Username });
            var username = string.Concat(pattern.Parts.Select(part => part.Value));
            if (!SapAccountInventoryValidation.IsValidName(username))
                throw new InvalidOperationException("La política de nombres no produjo una Cuenta SAP válida para el Gerente Zonal.");
            var account = new Account
            {
                PublicId = DemoTestDataPublicIds.For<Account>("SAP", main.Person!.EmployeeNumber),
                PersonId = main.PersonId, TechnicalPlatformId = platform.Id, Username = username,
                AccountType = "Named", Status = "Active", Source = "Manual SATAxis",
                Notes = "Cuenta SAP de prueba solicitada para el Gerente Zonal. La identidad y los roles observados requieren consulta real del Conector."
            };
            await AddAndTrackAsync(manifest, account, cancellationToken);
            await AddAndTrackAsync(manifest, new AccountTechnicalConnection
            {
                AccountId = account.Id, TechnicalConnectionId = connection.Id, ConnectorId = connector.Id,
                ResolutionStatus = AccountTechnicalConnectionResolutionStatuses.PendingResolution, Source = "Manual SATAxis"
            }, cancellationToken);
        }
        // El cálculo canónico posterior crea receptores por el acceso esperado del
        // Rol Laboral. No se precargan asignaciones observadas, hallazgos ni ejecuciones.
    }
}
