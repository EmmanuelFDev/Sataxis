using SATAxis.Infrastructure.Services;
using SATAxis.Application.TestData.Sets.Demo;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Infrastructure.TestData.Sets.Demo;

public sealed partial class DemoTestDataSet
{
    private async Task SeedBranchTechnicalCatalogAsync(TestDataManifest manifest, CancellationToken cancellationToken)
    {
        // Catálogo y composición relevados el 13/10/2026. Sólo definiciones:
        // las identidades resueltas y los accesos observados se obtienen del Conector.
        var ad = await _db.Connectors.SingleAsync(x => x.Code == "AD_NOVA", cancellationToken);
        var sql = await _db.Connectors.SingleAsync(x => x.Code == SoftwareSecurityCode, cancellationToken);
        var mechanism = ConnectorAccessMechanisms.Read(sql).Single(x => x.Kind == "SqlEntitlementTable");
        await AddAndTrackAsync(manifest, new[]
        {
            new BusinessApplication { PublicId = DemoTestDataPublicIds.FromDefaultId(new Guid("282ec203-b89b-4c32-b24c-155ea9c470f5")), Code = "544-Bancor - On Line Web", Name = "544-Bancor - On Line Web", CertificationFrequency = "OnDemand" },
            new BusinessApplication { PublicId = DemoTestDataPublicIds.FromDefaultId(new Guid("8d2eac7e-d1d6-4349-addf-0b1a34b11d64")), Code = "563-Préstamos Web 40", Name = "563-Préstamos Web 40", CertificationFrequency = "OnDemand" },
            new BusinessApplication { PublicId = DemoTestDataPublicIds.FromDefaultId(new Guid("4f5601df-37e6-43ed-928a-10fc0f28f666")), Code = "582-Mercado de Cambio Web", Name = "582-Mercado de Cambio Web", CertificationFrequency = "OnDemand" },
            new BusinessApplication { PublicId = DemoTestDataPublicIds.FromDefaultId(new Guid("570eb06a-1994-4bfd-b523-29165a5173b5")), Code = "651-Comercios Web", Name = "651-Comercios Web", CertificationFrequency = "OnDemand" },
            new BusinessApplication { PublicId = DemoTestDataPublicIds.FromDefaultId(new Guid("a73f783c-b6d0-4863-8bde-78bc9bd40487")), Code = "652-Edms", Name = "652-Edms", CertificationFrequency = "OnDemand" },
            new BusinessApplication { PublicId = DemoTestDataPublicIds.FromDefaultId(new Guid("8840a466-5777-4280-8024-f969716bd75b")), Code = "707-Caratulas Legajos Web", Name = "707-Caratulas Legajos Web", CertificationFrequency = "OnDemand" },
            new BusinessApplication { PublicId = DemoTestDataPublicIds.FromDefaultId(new Guid("47e30e76-95bd-4fc3-b2e4-8930b5090e33")), Code = "733-Sistema Integral de Valores", Name = "733-Sistema Integral de Valores", CertificationFrequency = "OnDemand" },
            new BusinessApplication { PublicId = DemoTestDataPublicIds.FromDefaultId(new Guid("e61370ac-25ff-480c-900f-fb13b3e189d5")), Code = "781-Tcw Empresas", Name = "781-Tcw Empresas", CertificationFrequency = "OnDemand" },
            new BusinessApplication { PublicId = DemoTestDataPublicIds.FromDefaultId(new Guid("03f0d25d-2d7e-4d37-b4c8-8678f4bb8904")), Code = "783-Sistema de Transporte", Name = "783-Sistema de Transporte", CertificationFrequency = "OnDemand" }
        }, cancellationToken);
        var applications = await _db.BusinessApplications.ToDictionaryAsync(x => x.Code, cancellationToken);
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
        foreach (var (application, connectorCode, externalIdentifier) in bindings)
        {
            await UpsertBusinessApplicationConnectorAndTrackAsync(manifest, new BusinessApplicationConnector
            {
                BusinessApplicationId = applications[application].Id,
                ConnectorId = connectorCode == SoftwareSecurityCode ? sql.Id : ad.Id,
                ExternalApplicationIdentifier = externalIdentifier
            }, cancellationToken);
        }

        BranchCatalogPermissionDefinition[] definitions =
        [
            new(DemoTestDataPublicIds.FromDefaultId(new Guid("3c7d9f5d-5494-40f2-b13d-4bbee053de97")), "AD - 563_DesentralizadorPrestamos", "563-Préstamos Web 40",
                DemoTestDataPublicIds.FromDefaultId(new Guid("462107ff-2e8b-4b35-8d10-d5b5ebc8e9b7")), "RES-bb4440349990425da0c56bb5a8b389ec", "563_DesentralizadorPrestamos", false, "Medium"),
            new(DemoTestDataPublicIds.FromDefaultId(new Guid("e3991821-80fa-4236-bedb-f8a646b98afe")), "AD - 582_MercadoCambio", "582-Mercado de Cambio Web",
                DemoTestDataPublicIds.FromDefaultId(new Guid("59d1b352-e01b-441b-9d93-014a5fbe21f8")), "RES-14ff8ee7b2d949b5969fe15fe4f738da", "582_MercadoCambio", false, "Medium"),
            new(DemoTestDataPublicIds.FromDefaultId(new Guid("884b9251-1844-4e62-87eb-0fe816c41e70")), "AD - 707_CaratulasLegajosWeb", "707-Caratulas Legajos Web",
                DemoTestDataPublicIds.FromDefaultId(new Guid("28ce5dc3-a570-4548-a772-2e7813c64c58")), "RES-e7f620e1c4de49809b9757b33f37c068", "707_CaratulasLegajosWeb", false, "Medium"),
            new(DemoTestDataPublicIds.FromDefaultId(new Guid("cb0bd53f-572d-4ad5-bb49-cc26aa2da979")), "AD - 733_SIValores", "733-Sistema Integral de Valores",
                DemoTestDataPublicIds.FromDefaultId(new Guid("1ed71816-0c69-48b1-881e-eeb0b3128b71")), "RES-5772af2fc7e64d25a4e53ea6ec196e2b", "733_SIValores", false, "Medium"),
            new(DemoTestDataPublicIds.FromDefaultId(new Guid("ddeec5ca-009e-4e23-8800-7b4b4cfdcdc8")), "AD - 781_TCW_Empresa", "781-Tcw Empresas",
                DemoTestDataPublicIds.FromDefaultId(new Guid("2e8f4b46-28f4-4c0d-b353-aed618f7e064")), "RES-9fdf39756343426db4e06ccfde6cca66", "781_TCW_Empresa", false, "Medium"),
            new(DemoTestDataPublicIds.FromDefaultId(new Guid("d226aaba-9709-473b-94c8-a2a825404dc0")), "AD - TRNL_POROPE", "570-TM",
                DemoTestDataPublicIds.FromDefaultId(new Guid("8c82f10d-51bb-4abf-9a33-77aa72b0bef6")), "RES-278fb1cc801f460ab4a28be1ee95076d", "TRNL_POROPE", false, "Medium"),
            new(DemoTestDataPublicIds.FromDefaultId(new Guid("eb2cd3ad-0204-4644-bcd4-2f1330da7484")), "AD - TRNN_POROPE", "570-TM",
                DemoTestDataPublicIds.FromDefaultId(new Guid("27156eae-5f8c-4496-8bd4-7821ab56e559")), "RES-687fca9024834b5db1ed872abeabd223", "TRNN_POROPE", false, "Medium"),
            new(DemoTestDataPublicIds.FromDefaultId(new Guid("15b5a6d2-c276-440c-9a93-47d8bde80e66")), "SS - Bancor - On Line Web - Comercial Sucursal", "544-Bancor - On Line Web",
                DemoTestDataPublicIds.FromDefaultId(new Guid("c81469a0-4630-4711-9f7e-630a39e1c7d3")), "RES-53a5113e4b284ff596241e5078d128fc", "2", true, "Medium"),
            new(DemoTestDataPublicIds.FromDefaultId(new Guid("842e5dec-c26d-4627-9393-5f7ef3ab184c")), "SS - Bancor - On Line Web - Operativo Sucursal", "544-Bancor - On Line Web",
                DemoTestDataPublicIds.FromDefaultId(new Guid("2d82d8cf-51c2-49e6-ae06-10e008ccbef9")), "RES-035097b152bd43c395e389ee150716b8", "3", true, "Medium"),
            new(DemoTestDataPublicIds.FromDefaultId(new Guid("e6125f86-b54f-4ad8-b41c-e084132d8473")), "SS - Caratulas Legajos Web - Operativo Tesorero", "707-Caratulas Legajos Web",
                DemoTestDataPublicIds.FromDefaultId(new Guid("3ee9c410-c898-4665-a8bf-a7c081dbad7f")), "RES-ef4b5b6cb14d492baaaa6d0bc6708444", "9", true, "Medium"),
            new(DemoTestDataPublicIds.FromDefaultId(new Guid("8b9caf7f-0f6f-4927-9837-94ed90b2357d")), "SS - Carátulas de Legajos Web - Usuario Supervisor Operativo", "707-Caratulas Legajos Web",
                DemoTestDataPublicIds.FromDefaultId(new Guid("591c964c-bdf0-4df9-a4b6-fc55e483a063")), "RES-084ff4b2806d4a43b8f572be52ee19c9", "5", true, "Medium"),
            new(DemoTestDataPublicIds.FromDefaultId(new Guid("c3d62caf-9c2b-4510-b67f-63fe30cc9bec")), "SS - Cliente Unico - Consulta Sucursales", "715-PosicionConsolidada",
                DemoTestDataPublicIds.FromDefaultId(new Guid("2c1f7612-6e54-4a22-b4a4-85c926bd584b")), "RES-bc121fd59207429a8396b0cc7998df35", "3", true, "Medium"),
            new(DemoTestDataPublicIds.FromDefaultId(new Guid("d6959158-8f18-47b9-9592-704ddbb420a0")), "SS - Comercios Web - Consulta", "651-Comercios Web",
                DemoTestDataPublicIds.FromDefaultId(new Guid("726c1a36-0352-410a-af0d-8d013ec1ba85")), "RES-ee093ccf3a05447dabe4f4539ceda0ae", "2", true, "Medium"),
            new(DemoTestDataPublicIds.FromDefaultId(new Guid("adf59668-efd9-48fa-856f-a528d19be8a1")), "SS - Débito Directo - Operador Sucursal", "760-Débito Directo",
                DemoTestDataPublicIds.FromDefaultId(new Guid("0f4e967c-fcc4-4629-8787-da44129e854c")), "RES-5c987132ae074557b29cf7ac3b1c06da", "1", true, "Medium"),
            new(DemoTestDataPublicIds.FromDefaultId(new Guid("9d5d21c3-8d34-4a4e-9fcc-307f31626869")), "SS - Edms - Supervisor Matriz/Sucursal", "652-Edms",
                DemoTestDataPublicIds.FromDefaultId(new Guid("dca5cf28-2f78-40a1-b2e1-cef4ad183b83")), "RES-79dbcf4c3c7348b5898eb75515002e4c", "4", true, "Medium"),
            new(DemoTestDataPublicIds.FromDefaultId(new Guid("ca71fb6c-49fc-42d8-97e1-9cb00f3da506")), "SS - I-Sol - Ejecutivo de Atención", "812-I-Sol",
                DemoTestDataPublicIds.FromDefaultId(new Guid("ef4292f0-3dfe-4600-89a1-be84363f6b28")), "RES-529aab71084d47e096ccd6520e9f5a4e", "4", true, "Medium"),
            new(DemoTestDataPublicIds.FromDefaultId(new Guid("e20d940d-40d5-46af-a435-5ae82e67b2b1")), "SS - I-Sol - Supervisor Sucursal", "812-I-Sol",
                DemoTestDataPublicIds.FromDefaultId(new Guid("9a520bda-c78c-4390-81da-5fdce5de5e45")), "RES-d79b5a8182ab48ba8a2d95a35ec9ab6d", "6", true, "Medium"),
            new(DemoTestDataPublicIds.FromDefaultId(new Guid("33f12fb9-fe6d-4e0d-a8cf-0160979af80f")), "SS - Mercado de Cambio Web - Gerente", "582-Mercado de Cambio Web",
                DemoTestDataPublicIds.FromDefaultId(new Guid("dbf02329-984d-45cd-8afe-531fe4d9778c")), "RES-45d70722364d496fab6ffb6253718ab6", "1", true, "High"),
            new(DemoTestDataPublicIds.FromDefaultId(new Guid("e2eed3c0-3bb3-4b3b-a7ba-0bc6b865f066")), "SS - Mercado de Cambio Web - Operativo", "582-Mercado de Cambio Web",
                DemoTestDataPublicIds.FromDefaultId(new Guid("acc7e4e2-b282-4481-aab1-dd743d9b03b2")), "RES-98b25e3915ea484193cdc9733d2959fa", "3", true, "Medium"),
            new(DemoTestDataPublicIds.FromDefaultId(new Guid("9fb47d90-633f-488e-a1ff-5f89abbde4c7")), "SS - Mercado de Cambio Web - Tesorería", "582-Mercado de Cambio Web",
                DemoTestDataPublicIds.FromDefaultId(new Guid("2bb04a8c-ab6b-4983-9913-47e773f927c9")), "RES-8c2a864b91924ea7beb453d5a8e5cac3", "2", true, "Medium"),
            new(DemoTestDataPublicIds.FromDefaultId(new Guid("958a698c-3ffd-46e0-8282-81b673dd75ee")), "SS - Mundo Bancor - Centralizadora", "639-Mundo Bancor",
                DemoTestDataPublicIds.FromDefaultId(new Guid("a406aa88-cf63-4ec2-8dcb-21792c678b7e")), "RES-e05e177589434a69a9f0f8e843f228bb", "5", true, "Medium"),
            new(DemoTestDataPublicIds.FromDefaultId(new Guid("17c96a8f-e25e-4f31-b12a-28a0973d9aec")), "SS - Mundo Bancor - Consulta", "639-Mundo Bancor",
                DemoTestDataPublicIds.FromDefaultId(new Guid("ea6ab2ed-af29-46b2-8d4e-bee0cabdfff6")), "RES-ee43d8e2efef4373b3b062d937ea18e3", "6", true, "Medium"),
            new(DemoTestDataPublicIds.FromDefaultId(new Guid("307e9d7a-7c87-4d53-b221-d6459319be89")), "SS - Posición Consolidada - Cliente Único - Supervisor", "715-PosicionConsolidada",
                DemoTestDataPublicIds.FromDefaultId(new Guid("568249b1-0d74-48db-8416-24c9caf2c182")), "RES-654c9583881f40cca3f421b73389097d", "5", true, "Medium"),
            new(DemoTestDataPublicIds.FromDefaultId(new Guid("b8a84a09-002c-4baf-9ed7-63f462aa3706")), "SS - Préstamos Web 40 - Consulta Full", "563-Préstamos Web 40",
                DemoTestDataPublicIds.FromDefaultId(new Guid("3b43a266-1be4-43d2-8d60-e6d04cf52360")), "RES-b829d596b270477aba18f6cd1a42abab", "17", true, "Medium"),
            new(DemoTestDataPublicIds.FromDefaultId(new Guid("a36bcc57-8a73-4e51-973a-da584d20c2af")), "SS - Sistema Integral de Valores - Sucursal Comercial", "733-Sistema Integral de Valores",
                DemoTestDataPublicIds.FromDefaultId(new Guid("88f7255f-3aea-4bbf-811b-eef2347e6b1c")), "RES-fce45970f62747e59d4953a0927dda07", "12", true, "Medium"),
            new(DemoTestDataPublicIds.FromDefaultId(new Guid("ea28ab3e-85ca-4766-9ff7-2c991ff6c2cd")), "SS - Sistema Integral de Valores - Sucursal Supervisor", "733-Sistema Integral de Valores",
                DemoTestDataPublicIds.FromDefaultId(new Guid("41fcb3d1-dcc2-4154-ad78-d34560884788")), "RES-b6101631e48a4e4894d1c43ee43db857", "4", true, "Medium"),
            new(DemoTestDataPublicIds.FromDefaultId(new Guid("cf5b57c2-2f14-450e-b6ff-a7654aa6fb99")), "SS - Sistema de Transporte - Consulta", "783-Sistema de Transporte",
                DemoTestDataPublicIds.FromDefaultId(new Guid("f53ea7b8-7bbc-4ad6-bc43-bdae044f5a4f")), "RES-650fdee218a14cf5896df5498ef93cf1", "1", true, "Medium"),
            new(DemoTestDataPublicIds.FromDefaultId(new Guid("ff439c9b-4974-491b-bc5d-f7a6d80828fb")), "SS - Tarjetas Web - Asistente de Servicio al Cliente", "629-Tarjetas Web",
                DemoTestDataPublicIds.FromDefaultId(new Guid("ead06685-5644-421b-a47f-fdc68bb5e622")), "RES-e53951c4df9545a2ba057ae387d3c4ae", "24", true, "Medium"),
            new(DemoTestDataPublicIds.FromDefaultId(new Guid("2a154d4b-4962-4ba6-8a1d-f47a6547d0a0")), "SS - Tarjetas Web - Cajero", "629-Tarjetas Web",
                DemoTestDataPublicIds.FromDefaultId(new Guid("a9b3ff9a-9050-43f2-8ade-379a15663517")), "RES-a0b5e21224794be98d0a1612517263bb", "18", true, "Medium"),
            new(DemoTestDataPublicIds.FromDefaultId(new Guid("1c302254-93a9-4e50-a589-d2291d280996")), "SS - Tarjetas Web - Ejecutivo Cliente", "629-Tarjetas Web",
                DemoTestDataPublicIds.FromDefaultId(new Guid("fc746f12-54e7-47dd-a3b2-0582b87c53ca")), "RES-5f7ba5b731204c8ba2ef60213e7f4816", "2", true, "Medium"),
            new(DemoTestDataPublicIds.FromDefaultId(new Guid("7fadbc4e-481a-411e-af30-316f984871af")), "SS - Tarjetas Web - Sucursal Contador", "629-Tarjetas Web",
                DemoTestDataPublicIds.FromDefaultId(new Guid("9bad92de-ecb6-4cd7-9aa6-0ada5a266afd")), "RES-eb9025a73ff641da82c4c9becb19d57f", "11", true, "Medium"),
            new(DemoTestDataPublicIds.FromDefaultId(new Guid("f560d921-7cba-4169-a4ba-1c49ce907007")), "SS - Tcw Empresas - Autorizador", "781-Tcw Empresas",
                DemoTestDataPublicIds.FromDefaultId(new Guid("1b5b1b53-ee5d-4329-acdd-4953b59b452e")), "RES-2eed6f76313341b3b94f178f4d08019f", "2", true, "Medium")
        ];
        foreach (var definition in definitions)
        {
            var connector = definition.IsSql ? sql : ad;
            var application = applications[definition.ApplicationCode];
            var externalIdentifier = definition.IsSql
                ? bindings.Single(x => x.Application == definition.ApplicationCode && x.Connector == SoftwareSecurityCode).ExternalIdentifier
                : null;
            var resource = new TechnicalAccessResource
            {
                PublicId = definition.ResourcePublicId, Code = definition.ResourceCode,
                TechnicalConnectionId = connector.TechnicalConnectionId,
                ResourceType = definition.IsSql ? TechnicalAccessResourceTypes.Object : TechnicalAccessResourceTypes.ActiveDirectoryGroup,
                ExternalReference = definition.ExternalReference,
                ExternalReferenceType = definition.IsSql ? "SqlEntitlementTable" : "SamAccountName",
                ExternalScope = definition.IsSql ? SqlTableApplicationIdentifier.Scope(mechanism, externalIdentifier!) : null
            };
            await AddAndTrackAsync(manifest, resource, cancellationToken);
            var permission = new TechnicalPermission
            {
                PublicId = definition.PublicId, Code = definition.Code, Name = definition.Code,
                BusinessApplicationId = application.Id, ConnectorId = connector.Id,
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

        var laborRoles = await _db.LaborRoles.ToDictionaryAsync(x => x.Code, cancellationToken);
        var permissions = await _db.TechnicalPermissions.ToDictionaryAsync(x => x.Code, cancellationToken);
        (string LaborRole, string[] Permissions)[] requirements =
        [
            ("RLAB_ASISTENTE_OPERATIVO", [
                "AD - 639_MundoBancor",
                "AD - 707_CaratulasLegajosWeb",
                "AD - 715_PosicionConsolidada",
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
                "AD - 707_CaratulasLegajosWeb",
                "AD - 715_PosicionConsolidada",
                "SS - Bancor - On Line Web - Operativo Sucursal",
                "SS - Caratulas Legajos Web - Operativo Tesorero",
                "SS - Cliente Unico - Consulta Sucursales",
                "SS - Mercado de Cambio Web - Tesorería",
                "SS - Tarjetas Web - Cajero"
            ]),
            ("RLAB_GERENTE_SUCURSAL", [
                "AD - 707_CaratulasLegajosWeb",
                "AD - 715_PosicionConsolidada",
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
                "AD - 707_CaratulasLegajosWeb",
                "AD - 715_PosicionConsolidada"
            ]),
            ("RLAB_LIDER_SUCURSALES", [
                "AD - 707_CaratulasLegajosWeb",
                "AD - 715_PosicionConsolidada"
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
        await AddAndTrackAsync(manifest, requirements.SelectMany(requirement =>
            requirement.Permissions.Select(code => new LaborRoleTechnicalPermissionRequirement
            {
                LaborRoleId = laborRoles[requirement.LaborRole].Id,
                TechnicalPermissionId = permissions[code].Id
            })), cancellationToken);
    }

    private sealed record BranchCatalogPermissionDefinition(Guid PublicId, string Code, string ApplicationCode,
        Guid ResourcePublicId, string ResourceCode, string ExternalReference, bool IsSql, string Criticality);
}
