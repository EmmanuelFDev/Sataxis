using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class TestDataScenarioIntegrationTests
{
    private static async Task AssertBranchTechnicalCatalogAsync(TestFixture fixture)
    {
        var db = fixture.Db;
        db.ChangeTracker.Clear();
        // SAP suma el vínculo de Gestión Comercial y tres requisitos directos del Gerente Zonal.
        Assert.Equal(39, await db.BusinessApplicationConnectors.CountAsync());
        Assert.Equal(166, await db.LaborRoleTechnicalPermissionRequirements.CountAsync());
        Assert.Equal(16, await db.LaborRoleTechnicalRoleRequirements.CountAsync());
        var manual = await db.AccountTechnicalPermissionAssignments
            .Include(x => x.TechnicalPermission).Include(x => x.Account)
            .Include(x => x.ApplicationConnectorAccountRecipient).ThenInclude(x => x!.BusinessApplicationConnector)
            .Include(x => x.ApplicationConnectorAccountRecipient).ThenInclude(x => x!.AccountTechnicalConnection)
            .SingleAsync(x => x.PublicId == new Guid("bde5c128-04a6-58db-96bf-b39677f78175"));
        var manualRecipient = manual.ApplicationConnectorAccountRecipient!;
        Assert.NotNull(manualRecipient);
        Assert.Equal("lbenitezsql_pr1", manual.Account!.Username);
        Assert.Equal(manual.AccountId, manualRecipient.AccountTechnicalConnection!.AccountId);
        Assert.Equal(manual.TechnicalPermission!.BusinessApplicationId,
            manualRecipient.BusinessApplicationConnector!.BusinessApplicationId);
        Assert.Equal(manual.TechnicalPermission.ConnectorId, manualRecipient.BusinessApplicationConnector.ConnectorId);
        Assert.Equal(6, await db.AccountTechnicalPermissionAssignmentSources.CountAsync());
        Assert.All(await db.AccountTechnicalPermissionAssignmentSources.ToArrayAsync(), x =>
        {
            Assert.Equal("Justification", x.SourceCategory);
            Assert.Equal("Manual", x.SourceType);
        });
        Assert.False(await db.SystemParameters.AnyAsync(x =>
            x.Key == GovernanceParameterKeys.AllowRequesterSelfApproval && x.Value == "true"));
        (string Code, string PublicId)[] applications =
        [
            ("544-Bancor - On Line Web", "282ec203-b89b-4c32-b24c-155ea9c470f5"),
            ("563-Préstamos Web 40", "8d2eac7e-d1d6-4349-addf-0b1a34b11d64"),
            ("582-Mercado de Cambio Web", "4f5601df-37e6-43ed-928a-10fc0f28f666"),
            ("651-Comercios Web", "570eb06a-1994-4bfd-b523-29165a5173b5"),
            ("652-Edms", "a73f783c-b6d0-4863-8bde-78bc9bd40487"),
            ("707-Caratulas Legajos Web", "8840a466-5777-4280-8024-f969716bd75b"),
            ("733-Sistema Integral de Valores", "47e30e76-95bd-4fc3-b2e4-8930b5090e33"),
            ("781-Tcw Empresas", "e61370ac-25ff-480c-900f-fb13b3e189d5"),
            ("783-Sistema de Transporte", "03f0d25d-2d7e-4d37-b4c8-8678f4bb8904")
        ];
        foreach (var (code, publicId) in applications)
        {
            var application = await db.BusinessApplications.SingleAsync(x => x.Code == code);
            Assert.Equal(new Guid(publicId), application.PublicId);
            Assert.Equal(code, application.Name);
            Assert.Equal("Active", application.Status);
            Assert.Equal("Medium", application.Criticality);
            Assert.Equal("OnDemand", application.CertificationFrequency);
            Assert.Null(application.FunctionalOwnerPersonId);
            Assert.Null(application.TechnicalOwnerPersonId);
        }
        (string Application, string Connector, string ExternalIdentifier)[] bindings =
        [
            ("544-Bancor - On Line Web", "SQL_SW_SECURITY", "544"),
            ("563-Préstamos Web 40", "AD_NOVA", ""),
            ("563-Préstamos Web 40", "SQL_SW_SECURITY", "563"),
            ("582-Mercado de Cambio Web", "AD_NOVA", ""),
            ("582-Mercado de Cambio Web", "SQL_SW_SECURITY", "582"),
            ("629-Tarjetas Web", "SQL_SW_SECURITY", "629"),
            ("639-Mundo Bancor", "SQL_SW_SECURITY", "639"),
            ("651-Comercios Web", "SQL_SW_SECURITY", "651"),
            ("652-Edms", "SQL_SW_SECURITY", "652"),
            ("707-Caratulas Legajos Web", "AD_NOVA", ""),
            ("707-Caratulas Legajos Web", "SQL_SW_SECURITY", "707"),
            ("715-PosicionConsolidada", "SQL_SW_SECURITY", "715"),
            ("733-Sistema Integral de Valores", "AD_NOVA", ""),
            ("733-Sistema Integral de Valores", "SQL_SW_SECURITY", "733"),
            ("760-Débito Directo", "SQL_SW_SECURITY", "760"),
            ("781-Tcw Empresas", "AD_NOVA", ""),
            ("781-Tcw Empresas", "SQL_SW_SECURITY", "781"),
            ("783-Sistema de Transporte", "SQL_SW_SECURITY", "783"),
            ("812-I-Sol", "SQL_SW_SECURITY", "812")
        ];
        foreach (var (application, connector, externalIdentifier) in bindings)
        {
            var binding = await db.BusinessApplicationConnectors.SingleAsync(x =>
                x.BusinessApplication!.Code == application && x.Connector!.Code == connector);
            Assert.Equal(externalIdentifier, binding.ExternalApplicationIdentifier);
        }

        // Contrato independiente del catálogo relevado: identidad, aplicación y
        // destino físico. El mismo RolID SQL en otra Aplicación no es el mismo acceso.
        (string Code, string PublicId, string Application, string ResourcePublicId,
            string ExternalReference, string? ExternalScope, string Criticality)[] permissions =
        [
            ("AD - 563_DesentralizadorPrestamos", "3c7d9f5d-5494-40f2-b13d-4bbee053de97", "563-Préstamos Web 40",
                "462107ff-2e8b-4b35-8d10-d5b5ebc8e9b7", "563_DesentralizadorPrestamos_PR1", null, "Medium"),
            ("AD - 582_MercadoCambio", "e3991821-80fa-4236-bedb-f8a646b98afe", "582-Mercado de Cambio Web",
                "59d1b352-e01b-441b-9d93-014a5fbe21f8", "582_MercadoCambio_PR1", null, "Medium"),
            ("AD - 707_CaratulasLegajosWeb", "884b9251-1844-4e62-87eb-0fe816c41e70", "707-Caratulas Legajos Web",
                "28ce5dc3-a570-4548-a772-2e7813c64c58", "707_CaratulasLegajosWeb_PR1", null, "Medium"),
            ("AD - 733_SIValores", "cb0bd53f-572d-4ad5-bb49-cc26aa2da979", "733-Sistema Integral de Valores",
                "1ed71816-0c69-48b1-881e-eeb0b3128b71", "733_SIValores_PR1", null, "Medium"),
            ("AD - 781_TCW_Empresa", "ddeec5ca-009e-4e23-8800-7b4b4cfdcdc8", "781-Tcw Empresas",
                "2e8f4b46-28f4-4c0d-b353-aed618f7e064", "781_TCW_Empresa_PR1", null, "Medium"),
            ("AD - TRNL_POROPE", "d226aaba-9709-473b-94c8-a2a825404dc0", "570-TM",
                "8c82f10d-51bb-4abf-9a33-77aa72b0bef6", "TRNL_POROPE_PR1", null, "Medium"),
            ("AD - TRNN_POROPE", "eb2cd3ad-0204-4644-bcd4-2f1330da7484", "570-TM",
                "27156eae-5f8c-4496-8bd4-7821ab56e559", "TRNN_POROPE_PR1", null, "Medium"),
            ("SS - Bancor - On Line Web - Comercial Sucursal", "15b5a6d2-c276-440c-9a93-47d8bde80e66", "544-Bancor - On Line Web",
                "c81469a0-4630-4711-9f7e-630a39e1c7d3", "2", "SQLTABLE:30D78FA53691F6F38ACC6CF15062F794ADCB798D4B464EA5902BCA739F5B219C", "Medium"),
            ("SS - Bancor - On Line Web - Operativo Sucursal", "842e5dec-c26d-4627-9393-5f7ef3ab184c", "544-Bancor - On Line Web",
                "2d82d8cf-51c2-49e6-ae06-10e008ccbef9", "3", "SQLTABLE:30D78FA53691F6F38ACC6CF15062F794ADCB798D4B464EA5902BCA739F5B219C", "Medium"),
            ("SS - Caratulas Legajos Web - Operativo Tesorero", "e6125f86-b54f-4ad8-b41c-e084132d8473", "707-Caratulas Legajos Web",
                "3ee9c410-c898-4665-a8bf-a7c081dbad7f", "9", "SQLTABLE:EA732E1ABDD8DEFD5B5EA0AE249ACE1CC62910A4EF40D3526492F141D7816A42", "Medium"),
            ("SS - Carátulas de Legajos Web - Usuario Supervisor Operativo", "8b9caf7f-0f6f-4927-9837-94ed90b2357d", "707-Caratulas Legajos Web",
                "591c964c-bdf0-4df9-a4b6-fc55e483a063", "5", "SQLTABLE:EA732E1ABDD8DEFD5B5EA0AE249ACE1CC62910A4EF40D3526492F141D7816A42", "Medium"),
            ("SS - Cliente Unico - Consulta Sucursales", "c3d62caf-9c2b-4510-b67f-63fe30cc9bec", "715-PosicionConsolidada",
                "2c1f7612-6e54-4a22-b4a4-85c926bd584b", "3", "SQLTABLE:FECC8146B872BF089EE182D170D6798D9968DC194825268E41AFFFFE50699DCA", "Medium"),
            ("SS - Comercios Web - Consulta", "d6959158-8f18-47b9-9592-704ddbb420a0", "651-Comercios Web",
                "726c1a36-0352-410a-af0d-8d013ec1ba85", "2", "SQLTABLE:0BAC9A4898956AE54F4D11EC468824ACB1E7A98AD5A809D333FDAAF7B22B07B3", "Medium"),
            ("SS - Débito Directo - Operador Sucursal", "adf59668-efd9-48fa-856f-a528d19be8a1", "760-Débito Directo",
                "0f4e967c-fcc4-4629-8787-da44129e854c", "1", "SQLTABLE:256C5C5DF94060445C4FD3D62BB10020F28B6B60E25BDEA7445E806060813526", "Medium"),
            ("SS - Edms - Supervisor Matriz/Sucursal", "9d5d21c3-8d34-4a4e-9fcc-307f31626869", "652-Edms",
                "dca5cf28-2f78-40a1-b2e1-cef4ad183b83", "4", "SQLTABLE:1C395B9DC357542C047E2094E8B835A3757E9FEB0A3B44D75C0A950EB0638841", "Medium"),
            ("SS - I-Sol - Ejecutivo de Atención", "ca71fb6c-49fc-42d8-97e1-9cb00f3da506", "812-I-Sol",
                "ef4292f0-3dfe-4600-89a1-be84363f6b28", "4", "SQLTABLE:24CC0300430F50232F993E1D159EF35FF55466114028453720655C0C51153AA9", "Medium"),
            ("SS - I-Sol - Supervisor Sucursal", "e20d940d-40d5-46af-a435-5ae82e67b2b1", "812-I-Sol",
                "9a520bda-c78c-4390-81da-5fdce5de5e45", "6", "SQLTABLE:24CC0300430F50232F993E1D159EF35FF55466114028453720655C0C51153AA9", "Medium"),
            ("SS - Mercado de Cambio Web - Gerente", "33f12fb9-fe6d-4e0d-a8cf-0160979af80f", "582-Mercado de Cambio Web",
                "dbf02329-984d-45cd-8afe-531fe4d9778c", "1", "SQLTABLE:91E3A0D081FDDE619867038F6221BAA5B552DF962ACD21437F25ADC4212D919E", "High"),
            ("SS - Mercado de Cambio Web - Operativo", "e2eed3c0-3bb3-4b3b-a7ba-0bc6b865f066", "582-Mercado de Cambio Web",
                "acc7e4e2-b282-4481-aab1-dd743d9b03b2", "3", "SQLTABLE:91E3A0D081FDDE619867038F6221BAA5B552DF962ACD21437F25ADC4212D919E", "Medium"),
            ("SS - Mercado de Cambio Web - Tesorería", "9fb47d90-633f-488e-a1ff-5f89abbde4c7", "582-Mercado de Cambio Web",
                "2bb04a8c-ab6b-4983-9913-47e773f927c9", "2", "SQLTABLE:91E3A0D081FDDE619867038F6221BAA5B552DF962ACD21437F25ADC4212D919E", "Medium"),
            ("SS - Mundo Bancor - Centralizadora", "958a698c-3ffd-46e0-8282-81b673dd75ee", "639-Mundo Bancor",
                "a406aa88-cf63-4ec2-8dcb-21792c678b7e", "5", "SQLTABLE:6641D614F2EC709FF48FE5740867C46627366A0E444E6E1C0969EC4A63D4D267", "Medium"),
            ("SS - Mundo Bancor - Consulta", "17c96a8f-e25e-4f31-b12a-28a0973d9aec", "639-Mundo Bancor",
                "ea6ab2ed-af29-46b2-8d4e-bee0cabdfff6", "6", "SQLTABLE:6641D614F2EC709FF48FE5740867C46627366A0E444E6E1C0969EC4A63D4D267", "Medium"),
            ("SS - Posición Consolidada - Cliente Único - Supervisor", "307e9d7a-7c87-4d53-b221-d6459319be89", "715-PosicionConsolidada",
                "568249b1-0d74-48db-8416-24c9caf2c182", "5", "SQLTABLE:FECC8146B872BF089EE182D170D6798D9968DC194825268E41AFFFFE50699DCA", "Medium"),
            ("SS - Préstamos Web 40 - Consulta Full", "b8a84a09-002c-4baf-9ed7-63f462aa3706", "563-Préstamos Web 40",
                "3b43a266-1be4-43d2-8d60-e6d04cf52360", "17", "SQLTABLE:AE9F22667EAF353F1287BD06121A18863C1629E62C75DEEACDC578C6F44A84A3", "Medium"),
            ("SS - Sistema Integral de Valores - Sucursal Comercial", "a36bcc57-8a73-4e51-973a-da584d20c2af", "733-Sistema Integral de Valores",
                "88f7255f-3aea-4bbf-811b-eef2347e6b1c", "12", "SQLTABLE:90E4AEB058CDA2AB5649BBAFFF237768DFD70A61E05B087196C4E1054F684CA9", "Medium"),
            ("SS - Sistema Integral de Valores - Sucursal Supervisor", "ea28ab3e-85ca-4766-9ff7-2c991ff6c2cd", "733-Sistema Integral de Valores",
                "41fcb3d1-dcc2-4154-ad78-d34560884788", "4", "SQLTABLE:90E4AEB058CDA2AB5649BBAFFF237768DFD70A61E05B087196C4E1054F684CA9", "Medium"),
            ("SS - Sistema de Transporte - Consulta", "cf5b57c2-2f14-450e-b6ff-a7654aa6fb99", "783-Sistema de Transporte",
                "f53ea7b8-7bbc-4ad6-bc43-bdae044f5a4f", "1", "SQLTABLE:DAF9F3F30F5A060219A079E2A6148E7884E4F57E0EE5085A286B4A238840DB2D", "Medium"),
            ("SS - Tarjetas Web - Asistente de Servicio al Cliente", "ff439c9b-4974-491b-bc5d-f7a6d80828fb", "629-Tarjetas Web",
                "ead06685-5644-421b-a47f-fdc68bb5e622", "24", "SQLTABLE:906BB0FA8B0BCD89031DE61169DDABAD71CF607B34407F00077B0D1F5CB1F12B", "Medium"),
            ("SS - Tarjetas Web - Cajero", "2a154d4b-4962-4ba6-8a1d-f47a6547d0a0", "629-Tarjetas Web",
                "a9b3ff9a-9050-43f2-8ade-379a15663517", "18", "SQLTABLE:906BB0FA8B0BCD89031DE61169DDABAD71CF607B34407F00077B0D1F5CB1F12B", "Medium"),
            ("SS - Tarjetas Web - Ejecutivo Cliente", "1c302254-93a9-4e50-a589-d2291d280996", "629-Tarjetas Web",
                "fc746f12-54e7-47dd-a3b2-0582b87c53ca", "2", "SQLTABLE:906BB0FA8B0BCD89031DE61169DDABAD71CF607B34407F00077B0D1F5CB1F12B", "Medium"),
            ("SS - Tarjetas Web - Sucursal Contador", "7fadbc4e-481a-411e-af30-316f984871af", "629-Tarjetas Web",
                "9bad92de-ecb6-4cd7-9aa6-0ada5a266afd", "11", "SQLTABLE:906BB0FA8B0BCD89031DE61169DDABAD71CF607B34407F00077B0D1F5CB1F12B", "Medium"),
            ("SS - Tcw Empresas - Autorizador", "f560d921-7cba-4169-a4ba-1c49ce907007", "781-Tcw Empresas",
                "1b5b1b53-ee5d-4329-acdd-4953b59b452e", "2", "SQLTABLE:7BFD33B7FCFC26456E88FA0FA6CC8E0BBDA02A5634F87E9208F942FB6255D25D", "Medium")
        ];
        foreach (var expected in permissions)
        {
            var permission = await db.TechnicalPermissions.Include(x => x.BusinessApplication)
                .Include(x => x.Connector).Include(x => x.TechnicalAccessResource)
                .SingleAsync(x => x.Code == expected.Code);
            var resource = permission.TechnicalAccessResource!;
            var isSql = expected.Code.StartsWith("SS - ", StringComparison.Ordinal);
            Assert.Equal(new Guid(expected.PublicId), permission.PublicId);
            Assert.Equal(expected.Code, permission.Name);
            Assert.Equal(expected.Application, permission.BusinessApplication!.Code);
            Assert.Equal(expected.Criticality, permission.Criticality);
            Assert.Equal("Active", permission.Status);
            Assert.Equal(isSql ? "SQL_SW_SECURITY" : "AD_NOVA", permission.Connector!.Code);
            Assert.Equal(isSql ? "SqlEntitlementTable" : "AdGroupMembership", permission.Action);
            Assert.Equal(isSql ? new Guid("6402e717-3bd3-46f1-9123-ecbcd9e09d45") : (Guid?)null,
                permission.AccessMechanismId);
            Assert.Equal(new Guid(expected.ResourcePublicId), resource.PublicId);
            Assert.Equal(expected.ExternalReference, resource.ExternalReference);
            Assert.Equal(expected.ExternalScope, resource.ExternalScope);
            Assert.Equal(isSql ? "SqlEntitlementTable" : "SamAccountName", resource.ExternalReferenceType);
            Assert.Equal(isSql ? "Object" : "ActiveDirectoryGroup", resource.ResourceType);
            Assert.Equal(permission.Connector.TechnicalConnectionId, resource.TechnicalConnectionId);
            Assert.Null(resource.BusinessApplicationId);
            Assert.Null(resource.ParentTechnicalAccessResourceId);
            Assert.Null(resource.ResourcePath);
            Assert.Empty(resource.ResolvedExternalReference);
            Assert.Empty(resource.ResolvedExternalReferenceType);
            Assert.Null(resource.ResolvedResourcePath);
            var operations = await db.TechnicalPermissionOperations
                .Where(x => x.TechnicalPermissionId == permission.Id).ToArrayAsync();
            Assert.Equal(new[] { "Grant", "Query", "Revoke", "Rollback", "Verify" },
                operations.Select(x => x.OperationType).OrderBy(x => x).ToArray());
            Assert.All(operations, x =>
            {
                Assert.Equal("InheritConnector", x.ExecutionMode);
                Assert.Null(x.CommandTemplate);
                Assert.Null(x.TimeoutSeconds);
                Assert.Null(x.MaxRetries);
                Assert.Null(x.IdempotencyMode);
            });
            Assert.False(await db.AccountTechnicalPermissionAssignmentSources.AnyAsync(x =>
                x.AccountTechnicalPermissionAssignment!.TechnicalPermissionId == permission.Id));
        }

        (string LaborRole, string[] Permissions)[] requirements =
        [
            ("RLAB_ASISTENTE_OPERATIVO", [
                "AD - 452_Intranet",
                "AD - 629_TarjetasWeb",
                "AD - 639_MundoBancor",
                "AD - 707_CaratulasLegajosWeb",
                "AD - 715_PosicionConsolidada",
                "AD - 723_TableroDeControl",
                "AD - 754SUC_reportes",
                "AD - 811_Workplace_ADSync",
                "AD - Factoring_Superoper",
                "AD - Navegacion_Estandar",
                "AD - TRNL_POAOSR",
                "AD - TRNN_POAOSR",
                "SS - Bancor - On Line Web - Operativo Sucursal",
                "SS - Carátulas de Legajos Web - Usuario Supervisor Operativo",
                "SS - Comercios Web - Consulta",
                "SS - Débito Directo - Operador Sucursal",
                "SS - Edms - Supervisor Matriz/Sucursal",
                "SS - I-Sol - Ejecutivo de Atención",
                "SS - Mercado de Cambio Web - Operativo",
                "SS - Préstamos Web 40 - Consulta Full",
                "SS - Sistema Integral de Valores - Sucursal Supervisor",
                "SS - Tarjetas Web - Asistente de Servicio al Cliente"
            ]),
            ("RLAB_CAJERO", [
                "AD - 452_Intranet",
                "AD - 629_TarjetasWeb",
                "AD - 707_CaratulasLegajosWeb",
                "AD - 715_PosicionConsolidada",
                "AD - 754SUC_reportes",
                "AD - 760_Debito_Directo",
                "AD - 811_Workplace_ADSync",
                "AD - Navegacion_Estandar",
                "AD - TRNL_PTCAJE",
                "AD - TRNN_PTCAJE",
                "SS - Bancor - On Line Web - Operativo Sucursal",
                "SS - Caratulas Legajos Web - Operativo Tesorero",
                "SS - Cliente Unico - Consulta Sucursales",
                "SS - Mercado de Cambio Web - Tesorería",
                "SS - Tarjetas Web - Cajero"
            ]),
            ("RLAB_GERENTE_SUCURSAL", [
                "AD - 452_Intranet",
                "AD - 629_TarjetasWeb",
                "AD - 639_MundoBancor",
                "AD - 707_CaratulasLegajosWeb",
                "AD - 715_PosicionConsolidada",
                "AD - 723_TableroDeControl",
                "AD - 754SUC_autorizador",
                "AD - 754SUC_reportes",
                "AD - 754SUC_trading",
                "AD - 811_Workplace_ADSync",
                "AD - Factoring_Asistoper",
                "AD - Navegacion_Estandar",
                "AD - TRNL_PCGERE",
                "AD - TRNN_PCGERE",
                "SS - Bancor - On Line Web - Comercial Sucursal",
                "SS - Carátulas de Legajos Web - Usuario Supervisor Operativo",
                "SS - Cliente Unico - Consulta Sucursales",
                "SS - Comercios Web - Consulta",
                "SS - Débito Directo - Operador Sucursal",
                "SS - Edms - Supervisor Matriz/Sucursal",
                "SS - I-Sol - Ejecutivo de Atención",
                "SS - Mercado de Cambio Web - Gerente",
                "SS - Mundo Bancor - Centralizadora",
                "SS - Préstamos Web 40 - Consulta Full",
                "SS - Sistema Integral de Valores - Sucursal Comercial",
                "SS - Sistema de Transporte - Consulta",
                "SS - Tarjetas Web - Ejecutivo Cliente"
            ]),
            ("RLAB_GERENTE_ZONAL", [
                "AD - 452_Intranet",
                "AD - 639_MundoBancor",
                "AD - 707_CaratulasLegajosWeb",
                "AD - 715_PosicionConsolidada",
                "AD - Navegacion_Estandar",
                "AD - Rol_Gerente_Zonal",
                "SAP_BC_ENDUSER",
                "SAP_BC_SRV_USER",
                "SAP_BC_BATCH_ADMIN"
            ]),
            ("RLAB_LIDER_SUCURSALES", [
                "AD - 452_Intranet",
                "AD - 629_TarjetasWeb",
                "AD - 707_CaratulasLegajosWeb",
                "AD - 715_PosicionConsolidada",
                "AD - 812_ISol",
                "AD - Navegacion_Estandar",
                "AD - Rol_Gerente"
            ]),
            ("RLAB_SUPERVISOR_OPERATIVO", [
                "AD - 452_Intranet",
                "AD - 563_DesentralizadorPrestamos",
                "AD - 582_MercadoCambio",
                "AD - 629_TarjetasWeb",
                "AD - 707_CaratulasLegajosWeb",
                "AD - 715_PosicionConsolidada",
                "AD - 723_TableroDeControl",
                "AD - 733_SIValores",
                "AD - 754SUC_reportes",
                "AD - 760_Debito_Directo",
                "AD - 781_TCW_Empresa",
                "AD - 811_Workplace_ADSync",
                "AD - Factoring_Superoper",
                "AD - Navegacion_Estandar",
                "AD - TRNL_POROPE",
                "AD - TRNN_POROPE",
                "SS - Bancor - On Line Web - Operativo Sucursal",
                "SS - Carátulas de Legajos Web - Usuario Supervisor Operativo",
                "SS - Comercios Web - Consulta",
                "SS - Débito Directo - Operador Sucursal",
                "SS - Edms - Supervisor Matriz/Sucursal",
                "SS - I-Sol - Supervisor Sucursal",
                "SS - Mercado de Cambio Web - Operativo",
                "SS - Mundo Bancor - Centralizadora",
                "SS - Posición Consolidada - Cliente Único - Supervisor",
                "SS - Préstamos Web 40 - Consulta Full",
                "SS - Sistema Integral de Valores - Sucursal Supervisor",
                "SS - Sistema de Transporte - Consulta",
                "SS - Tarjetas Web - Sucursal Contador",
                "SS - Tcw Empresas - Autorizador"
            ])
        ];
        foreach (var (laborRoleCode, expectedCodes) in requirements)
        {
            var laborRole = await db.LaborRoles.SingleAsync(x => x.Code == laborRoleCode);
            var actualCodes = await db.LaborRoleTechnicalPermissionRequirements
                .Where(x => x.LaborRoleId == laborRole.Id).Select(x => x.TechnicalPermission!.Code).ToArrayAsync();
            Assert.Equal(expectedCodes.OrderBy(x => x, StringComparer.Ordinal),
                actualCodes.OrderBy(x => x, StringComparer.Ordinal));
            var personId = await (
                from assignment in db.PersonOrganizationalAssignments
                join combination in db.OrganizationUnitPositions on assignment.OrganizationUnitPositionId equals combination.Id
                join positionRole in db.PositionLaborRoles on combination.PositionId equals positionRole.PositionId
                where positionRole.LaborRoleId == laborRole.Id
                select assignment.PersonId).FirstAsync();
            var calculation = (await new EffectiveAccessCalculationService(db)
                .CalculateAsync(personId, DateTimeOffset.UtcNow))!;
            var fromLaborRole = calculation.Permissions
                .Where(x => x.ExpectedOrigins.Any(origin => origin.LaborRoleId == laborRole.Id)).ToArray();
            Assert.All(expectedCodes, code => Assert.Contains(fromLaborRole, x => x.Code == code && x.Expected));
            if (laborRoleCode is "RLAB_SUPERVISOR_OPERATIVO" or "RLAB_GERENTE_SUCURSAL")
                Assert.Equal(expectedCodes.OrderBy(x => x, StringComparer.Ordinal),
                    fromLaborRole.Select(x => x.Code).OrderBy(x => x, StringComparer.Ordinal));
        }
        var supervisor = await db.LaborRoles.SingleAsync(x => x.Code == "RLAB_SUPERVISOR_OPERATIVO");
        Assert.False(await db.LaborRoleTechnicalRoleRequirements.AnyAsync(x =>
            x.LaborRoleId == supervisor.Id && x.TechnicalRole!.Code == "SATAXIS-TEST-CORE-ROLE-SUPERVISOR"));
        Assert.False(await db.LaborRoleTechnicalPermissionRequirements.AnyAsync(x =>
            x.LaborRoleId == supervisor.Id && x.TechnicalPermission!.Code == "AD - SATAXIS-TEST-CORE-PERM-AUTHORIZE"));
        Assert.True(await db.LaborRoleTechnicalRoleRequirements.AnyAsync(x =>
            x.TechnicalRole!.Code == "SATAXIS-TEST-CORE-ROLE-SUPERVISOR"));
        Assert.True(await db.TechnicalRolePermissions.AnyAsync(x =>
            x.TechnicalPermission!.Code == "AD - SATAXIS-TEST-CORE-PERM-AUTHORIZE"));
    }
}
