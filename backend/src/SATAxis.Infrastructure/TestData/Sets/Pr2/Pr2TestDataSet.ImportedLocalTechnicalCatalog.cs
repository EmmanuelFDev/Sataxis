using SATAxis.Infrastructure.Services;
using SATAxis.Application.TestData.Sets.Pr2;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Application.TestData;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.TestData.Sets.Shared;

namespace SATAxis.Infrastructure.TestData.Sets.Pr2;

public sealed partial class Pr2TestDataSet
{
    private async Task SeedImportedLocalTechnicalCatalogAsync(TestDataManifest manifest, CancellationToken cancellationToken)
    {
        // Definiciones relevadas y aprobadas. No se importan observaciones, secretos,
        // Cuentas, objetos de pruebas temporales ni entidades eliminadas.
        var ad = await _db.Connectors.SingleAsync(x => x.Code == "AD_NOVA", cancellationToken);
        var sql = await _db.Connectors.SingleAsync(x => x.Code == SoftwareSecurityCode, cancellationToken);
        var mechanism = ConnectorAccessMechanisms.Read(sql).Single(x => x.Kind == "SqlEntitlementTable");
        var consolidated = new BusinessApplication
        {
            PublicId = Pr2TestDataPublicIds.FromDefaultId(new Guid("89355f8b-fd0d-49e4-aae2-b4ff4a673850")),
            Code = "715-PosicionConsolidada", Name = "715-PosicionConsolidada", CertificationFrequency = "OnDemand"
        };
        var employee = new BusinessApplication
        {
            PublicId = Pr2TestDataPublicIds.FromDefaultId(new Guid("f5e7c95f-c6ab-41e8-a095-9092e44f2810")),
            Code = "802-Empleado Digital Bancor", Name = "802-Empleado Digital Bancor", CertificationFrequency = "OnDemand"
        };
        await AddAndTrackAsync(manifest, new[] { consolidated, employee }, cancellationToken);
        await UpsertBusinessApplicationConnectorAndTrackAsync(manifest, new BusinessApplicationConnector
        {
            BusinessApplicationId = consolidated.Id, ConnectorId = ad.Id
        }, cancellationToken);
        await UpsertBusinessApplicationConnectorAndTrackAsync(manifest, new BusinessApplicationConnector
        {
            BusinessApplicationId = employee.Id, ConnectorId = sql.Id, ExternalApplicationIdentifier = "802"
        }, cancellationToken);
        var enterprise = await _db.BusinessApplications.SingleAsync(x => x.Code == "AD_EMPRESARIAL", cancellationToken);
        LocalCatalogPermissionDefinition[] definitions =
        [
            new(Pr2TestDataPublicIds.For<TechnicalPermission>(enterprise.Code, $"PR2_{AccessAdministrationTestData.CriticalGroup}"),
                AccessAdministrationTestData.CriticalGroupPermissionCode, enterprise.Id,
                Pr2TestDataPublicIds.For<TechnicalAccessResource>(enterprise.Code, $"RES-PR2_{AccessAdministrationTestData.CriticalGroup}"),
                AccessAdministrationTestData.CriticalGroupResourceCode, $"{AccessAdministrationTestData.CriticalGroup}_PR2", false,
                Criticality: "Critical"),
            new(Pr2TestDataPublicIds.FromDefaultId(new Guid("23d3b22d-7bb6-450a-9e3a-9348b585d16a")), "AD - 715_PosicionConsolidada", consolidated.Id,
                Pr2TestDataPublicIds.FromDefaultId(new Guid("5fc93291-9d67-4e66-acc9-8477ae204b1c")), "RES-6e5e9bb5d6a244dbb2b760051927dd9c", "715_PosicionConsolidada_PR2", false),
            new(Pr2TestDataPublicIds.FromDefaultId(new Guid("ab9925d8-b673-42d1-9ea1-36cb3aeac7ee")), "AD - GPR_UsuariosSucursales", enterprise.Id,
                Pr2TestDataPublicIds.FromDefaultId(new Guid("d2c151f9-97b8-4b77-ac27-a459dea4e27c")), "RES-8ef6f2095e6e410bacfbe5b32770b7a9", "GPR_UsuariosSucursales_PR2", false),
            new(Pr2TestDataPublicIds.FromDefaultId(new Guid("fef46398-68ce-4249-a248-ae5ae8763027")), "SS - Empleado Digital Bancor - Usuario General", employee.Id,
                Pr2TestDataPublicIds.FromDefaultId(new Guid("2d0978b9-1ccd-49db-8419-c09410a10ab3")), "RES-b0404a579a5a4e4c84bb0798fd853fc1", "1", true),
            new(Pr2TestDataPublicIds.FromDefaultId(new Guid("bcc197b6-6522-4b89-9878-20b15818b7c9")), "SS - Empleado Digital Bancor - Recursos Humanos", employee.Id,
                Pr2TestDataPublicIds.FromDefaultId(new Guid("73104777-f7e2-40ed-b613-4aa784d5695d")), "RES-8abbe5d2a1d1471fa014c94bd33f4447", "2", true),
            new(Pr2TestDataPublicIds.FromDefaultId(new Guid("bd938945-a340-41a2-a062-94369e4a1f3f")), "SS - Empleado Digital Bancor - RSE", employee.Id,
                Pr2TestDataPublicIds.FromDefaultId(new Guid("0ea7a790-debd-4cc3-a2a0-902300c1c216")), "RES-ab7976e1ab12464c89298c6469f48c5a", "3", true),
            new(Pr2TestDataPublicIds.FromDefaultId(new Guid("6e2559c7-cf98-465b-b066-b10128919b4d")), "SS - Empleado Digital Bancor - Servicios al Personal", employee.Id,
                Pr2TestDataPublicIds.FromDefaultId(new Guid("5f132bb3-5c90-4cd0-ba88-bc014534eec1")), "RES-f2b678b115fd470eae77a75fc828414d", "4", true),
            new(Pr2TestDataPublicIds.FromDefaultId(new Guid("e2813a0e-bf49-44f6-b2bd-b14a4712c0b1")), "SS - Empleado Digital Bancor - Plan de Carrera y Desarrollo", employee.Id,
                Pr2TestDataPublicIds.FromDefaultId(new Guid("18916bdc-3d4a-4246-beb7-d1900a24af58")), "RES-e332c0a102a541f2a609dd015c541b28", "5", true),
            new(Pr2TestDataPublicIds.FromDefaultId(new Guid("ad2dc81e-d559-46f5-b816-a13d10423b27")), "SS - Empleado Digital Bancor - Admin Datos Oficina Sueldos", employee.Id,
                Pr2TestDataPublicIds.FromDefaultId(new Guid("9da5616f-5f6e-4e74-88ce-4a6db0c04d6a")), "RES-eabe59aacdd842e68161c8cacb164080", "6", true)
        ];
        foreach (var definition in definitions)
        {
            var connector = definition.IsSql ? sql : ad;
            var resource = new TechnicalAccessResource
            {
                PublicId = definition.ResourcePublicId, Code = definition.ResourceCode,
                TechnicalConnectionId = connector.TechnicalConnectionId,
                ResourceType = definition.IsSql ? TechnicalAccessResourceTypes.Object : TechnicalAccessResourceTypes.ActiveDirectoryGroup,
                ExternalReference = definition.ExternalReference,
                ExternalReferenceType = definition.IsSql ? "SqlEntitlementTable" : "SamAccountName",
                ExternalScope = definition.IsSql ? SqlTableApplicationIdentifier.Scope(mechanism, "802") : null
            };
            await AddAndTrackAsync(manifest, resource, cancellationToken);
            var permission = new TechnicalPermission
            {
                PublicId = definition.PublicId, Code = definition.Code, Name = definition.Code,
                BusinessApplicationId = definition.ApplicationId, ConnectorId = connector.Id,
                TechnicalAccessResourceId = resource.Id, AccessMechanismId = definition.IsSql ? mechanism.Id : null,
                Action = definition.IsSql ? "SqlEntitlementTable" : "AdGroupMembership",
                Criticality = definition.Criticality
            };
            await AddAndTrackAsync(manifest, permission, cancellationToken);
            await AddAndTrackAsync(manifest, new[] { "Query", "Grant", "Revoke", "Verify", "Rollback" }
                .Select(operation => new TechnicalPermissionOperation
                {
                    TechnicalPermissionId = permission.Id, OperationType = operation,
                    ExecutionMode = TechnicalPermissionExecutionModes.InheritConnector
                }), cancellationToken);
        }
        var criticalPermission = await _db.TechnicalPermissions.SingleAsync(x =>
            x.Code == AccessAdministrationTestData.CriticalGroupPermissionCode && x.BusinessApplicationId == enterprise.Id, cancellationToken);
        var criticalRole = AccessAdministrationTestData.CreateCriticalTestRole(
            Pr2TestDataPublicIds.For<LaborRole>(AccessAdministrationTestData.CriticalTestRoleCode));
        await AddAndTrackAsync(manifest, criticalRole, cancellationToken);
        await AddAndTrackAsync(manifest, new LaborRoleTechnicalPermissionRequirement
        {
            LaborRoleId = criticalRole.Id, TechnicalPermissionId = criticalPermission.Id
        }, cancellationToken);

        var adContainer = new TechnicalRole
        {
            PublicId = Pr2TestDataPublicIds.FromDefaultId(new Guid("58519486-358b-47e2-a55c-8c4b932fb9db")), Code = "ROL_AD_TODOS", Name = "AD - Todos",
            MaterializationMode = TechnicalRoleMaterializationModes.LogicalContainer,
            DefaultTargetScope = TechnicalRoleOperationTargetScopes.ContentsOnly
        };
        var sqlContainer = new TechnicalRole
        {
            PublicId = Pr2TestDataPublicIds.FromDefaultId(new Guid("4795896a-7683-4916-8660-9ee04c4129a8")), Code = "ROL_SS_TODOS", Name = "SS - Todos",
            MaterializationMode = TechnicalRoleMaterializationModes.LogicalContainer,
            DefaultTargetScope = TechnicalRoleOperationTargetScopes.ContentsOnly
        };
        await AddAndTrackAsync(manifest, new[] { adContainer, sqlContainer }, cancellationToken);
        var adCodes = new[] { "AD - GrupoGenerico1", "AD - GrupoGenerico2", "AD - 811_Workplace_ADSync", "AD - 715_PosicionConsolidada" };
        var contents = await _db.TechnicalPermissions.Where(x => adCodes.Contains(x.Code))
            .Select(x => new TechnicalRolePermission { TechnicalRoleId = adContainer.Id, TechnicalPermissionId = x.Id })
            .ToListAsync(cancellationToken);
        var general = await _db.TechnicalPermissions.SingleAsync(x => x.Code == "SS - Empleado Digital Bancor - Usuario General", cancellationToken);
        contents.Add(new TechnicalRolePermission { TechnicalRoleId = sqlContainer.Id, TechnicalPermissionId = general.Id });
        await AddAndTrackTechnicalRolePermissionsAsync(manifest, contents, cancellationToken);
        var genericId = await _db.LaborRoles.Where(x => x.Code == "RLAB_GENERICO").Select(x => x.Id).SingleAsync(cancellationToken);
        await AddAndTrackAsync(manifest, new[] { adContainer, sqlContainer }.Select(role => new LaborRoleTechnicalRoleRequirement
        {
            LaborRoleId = genericId, TechnicalRoleId = role.Id
        }), cancellationToken);
    }

    private sealed record LocalCatalogPermissionDefinition(Guid PublicId, string Code, long ApplicationId,
        Guid ResourcePublicId, string ResourceCode, string ExternalReference, bool IsSql,
        string Criticality = "Medium");
}
