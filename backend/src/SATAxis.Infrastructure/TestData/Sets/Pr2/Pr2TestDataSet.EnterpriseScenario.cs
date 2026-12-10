using SATAxis.Infrastructure.Services;
using SATAxis.Application.TestData.Sets.Pr2;
using SATAxis.Infrastructure.Operations;
using System.Data;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Certification;
using SATAxis.Application.Configuration;
using SATAxis.Application.Operations;
using SATAxis.Application.TestData;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.TestData.Sets.Shared;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.TestData.Sets.Pr2;

public sealed partial class Pr2TestDataSet
{
    private static readonly string[] FirstNames =
    {
        "Sofía", "Martín", "Laura", "Diego", "Ana", "Paula", "Nicolás", "Valentina", "Lucía", "Tomás",
        "Camila", "Julián", "Carolina", "Federico", "Mariana", "Ignacio", "Victoria", "Sebastián", "Julieta", "Gonzalo"
    };

    private static readonly string[] LastNames =
    {
        "Martínez", "López", "García", "Fernández", "Torres", "Díaz", "Romero", "Suárez", "Pereyra", "Sosa",
        "Álvarez", "Méndez", "Silva", "Rojas", "Castro", "Benítez", "Acosta", "Vega", "Navarro", "Herrera"
    };

    private static readonly AppDefinition[] EnterpriseApplications =
    {
        new("CORE", "Banca Operativa", "ActiveDirectory", "Critical",
            new[] { "VIEWER", "OPERATOR", "SUPERVISOR", "ADMIN" },
            new[] { "READ", "OPERATE", "CHANGE", "AUTHORIZE", "EXPORT", "CONFIGURE", "ADMIN", "DELETE" }),
        new("COMM", "Gestión Comercial", "Hybrid", "High",
            new[] { "VIEWER", "SELLER", "MANAGER", "ADMIN" },
            new[] { "READ", "CREATE", "MODIFY", "APPROVE", "EXPORT", "CONFIGURE", "ADMIN", "DELETE" })
    };

    private static readonly BranchDefinition[] BankBranches =
    {
        new(1, "Sucursal 1", "Córdoba", "Córdoba Capital"),
        new(2, "Sucursal 2", "Córdoba", "Córdoba Capital"),
        new(3, "Sucursal 3", "Córdoba", "Córdoba Capital"),
        new(4, "Sucursal 4", "Córdoba", "Carlos Paz"),
        new(5, "Sucursal 5", "Córdoba", "Carlos Paz"),
        new(6, "Sucursal 6", "Córdoba", "Carlos Paz"),
        new(7, "Sucursal 7", "Córdoba", "Villa María"),
        new(8, "Sucursal 8", "Córdoba", "Villa María"),
        new(9, "Sucursal 9", "Córdoba", "Villa María"),
        new(10, "Sucursal 10", "Córdoba", "Río Cuarto"),
        new(11, "Sucursal 11", "Córdoba", "Río Cuarto")
    };

    private static readonly BranchPositionDefinition[] BranchPositionDefinitions =
    {
        new("MGR", "Gerente de Sucursal", "Critical", 1),
        new("SUP", "Supervisor Operativo", "High", 1),
        new("CASHIER", "Cajero", "High", 4),
        new("ACCOUNT", "Ejecutivo de Cuentas", "Medium", 3),
        new("BUSINESS", "Oficial Operativo", "High", 2)
    };

    private async Task RetireCertificationChildrenAsync(
        TestDataManifest manifest,
        CancellationToken cancellationToken
    )
    {
        var campaignIds = manifest.Get<CertificationCampaign>();
        if (campaignIds.Count == 0)
        {
            campaignIds = await _db.CertificationCampaigns.IgnoreQueryFilters()
                .Where(x => x.Code.StartsWith(TestDataPrefix + "CERT-"))
                .Select(x => x.Id)
                .ToListAsync(cancellationToken);
            manifest.AddIds<CertificationCampaign>(campaignIds);
        }

        if (campaignIds.Count == 0)
        {
            return;
        }

        var runIds = await _db.CertificationCampaignRuns.IgnoreQueryFilters()
            .Where(x => campaignIds.Contains(x.CertificationCampaignId))
            .Select(x => x.Id)
            .ToListAsync(cancellationToken);
        var itemIds = await _db.CertificationItems.IgnoreQueryFilters()
            .Where(x => campaignIds.Contains(x.CertificationCampaignId))
            .Select(x => x.Id)
            .ToListAsync(cancellationToken);
        var deviationIds = await _db.AccessDeviations.IgnoreQueryFilters()
            .Where(x => x.CertificationCampaignId.HasValue && campaignIds.Contains(x.CertificationCampaignId.Value))
            .Select(x => x.Id)
            .ToListAsync(cancellationToken);
        var remediationIds = await _db.AccessRemediationTasks.IgnoreQueryFilters()
            .Where(x => x.CertificationCampaignId.HasValue && campaignIds.Contains(x.CertificationCampaignId.Value))
            .Select(x => x.Id)
            .ToListAsync(cancellationToken);
        var certificationEvidencePackageIds = await _db.CertificationEvidencePackages.IgnoreQueryFilters()
            .Where(x => runIds.Contains(x.CertificationCampaignRunId))
            .Select(x => x.Id)
            .ToListAsync(cancellationToken);

        manifest.AddIds<CertificationCampaignRun>(runIds);
        manifest.AddIds<CertificationItem>(itemIds);
        manifest.AddIds<CertificationCampaignEvent>(await _db.CertificationCampaignEvents.IgnoreQueryFilters().Where(x => campaignIds.Contains(x.CertificationCampaignId)).Select(x => x.Id).ToListAsync(cancellationToken));
        manifest.AddIds<AccessPolicyException>(await _db.AccessPolicyExceptions.IgnoreQueryFilters().Where(x => x.CertificationCampaignId.HasValue && campaignIds.Contains(x.CertificationCampaignId.Value)).Select(x => x.Id).ToListAsync(cancellationToken));
        manifest.AddIds<AccessDeviation>(deviationIds);
        manifest.AddIds<AccessRemediationTask>(remediationIds);
        manifest.AddIds<AccessRemediationEvidence>(await _db.AccessRemediationEvidences.IgnoreQueryFilters().Where(x => remediationIds.Contains(x.AccessRemediationTaskId)).Select(x => x.Id).ToListAsync(cancellationToken));
        manifest.AddIds<CertificationEvidencePackage>(certificationEvidencePackageIds);
        manifest.AddIds<CertificationEvidencePackageItem>(await _db.CertificationEvidencePackageItems.IgnoreQueryFilters().Where(x => certificationEvidencePackageIds.Contains(x.CertificationEvidencePackageId)).Select(x => x.Id).ToListAsync(cancellationToken));

        var queueItems = await _db.ExecutionQueueItems.IgnoreQueryFilters()
            .Where(x => x.JobType == CertificationCampaignQueueJobTypes.Execute
                        && x.EntityType == nameof(CertificationCampaign)
                        && x.EntityId.HasValue
                        && campaignIds.Contains(x.EntityId.Value))
            .Select(x => x.Id)
            .ToListAsync(cancellationToken);
        manifest.AddIds<ExecutionQueueItem>(queueItems);
        manifest.AddIds<ExecutionQueueItemLog>(await _db.ExecutionQueueItemLogs.IgnoreQueryFilters().Where(x => queueItems.Contains(x.ExecutionQueueItemId)).Select(x => x.Id).ToListAsync(cancellationToken));
    }

    private async Task SeedEnterpriseScenarioAsync(
        TestDataManifest manifest,
        DateTimeOffset loadedAt,
        ITestDataProgressReporter progress,
        CancellationToken cancellationToken
    )
    {
        await progress.ReportAsync(new TestDataProgressUpdate(12, 12, 100, "Creando casa central y 11 sucursales"), cancellationToken);
        await progress.CheckpointAsync(cancellationToken);
        var company = await _db.Companies.IgnoreQueryFilters()
            .SingleOrDefaultAsync(x => x.PublicId == DefaultCompanyDefinition.PublicId && !x.IsDeleted, cancellationToken);
        if (company is null)
        {
            throw new InvalidOperationException(
                "No existe la Empresa predeterminada de la instalación. Los datos de prueba no pueden crearla ni reemplazarla.");
        }

        var managementType = OrganizationUnitType(company, "MANAGEMENT", "Gerencia");
        var submanagementType = OrganizationUnitType(company, "SUBMANAGEMENT", "Subgerencia");
        var directionType = OrganizationUnitType(company, "DIRECTION", "Dirección");
        var areaType = OrganizationUnitType(company, "AREA", "Área");
        var sectionType = OrganizationUnitType(company, "SECTION", "Sección");
        var branchType = OrganizationUnitType(company, "BRANCH", "Sucursal");
        var departmentType = OrganizationUnitType(company, "DEPARTMENT", "Departamento");
        var unitType = OrganizationUnitType(company, "UNIT", "Unidad");
        var divisionType = OrganizationUnitType(company, "DIVISION", "División");
        var sectorType = OrganizationUnitType(company, "SECTOR", "Sector");
        var regionType = OrganizationUnitType(company, "ZONE", "Zona");
        await AddAndTrackAsync(manifest, new[]
        {
            managementType, submanagementType, directionType, areaType, sectionType, branchType,
            departmentType, unitType, divisionType, sectorType, regionType
        }, cancellationToken);

        var headOfficeUnits = new[]
        {
            OrganizationUnit(company, directionType.Id, TestDataPrefix + "OU-TECH", "Dirección de Tecnología", null, "Tecnología, infraestructura y aplicaciones."),
            OrganizationUnit(company, directionType.Id, TestDataPrefix + "OU-FIN", "Dirección de Finanzas", null, "Contabilidad, tesorería y compras."),
            OrganizationUnit(company, directionType.Id, TestDataPrefix + "OU-OPS", "Dirección de Operaciones", null, "Operaciones bancarias, sucursales y servicios."),
            OrganizationUnit(company, directionType.Id, TestDataPrefix + "OU-COM", "Dirección Comercial", null, "Clientes, ventas y canales."),
            OrganizationUnit(company, directionType.Id, TestDataPrefix + "OU-RISK", "Dirección de Riesgos", null, "Seguridad, prevención de fraudes y auditoría.")
        };
        await AddAndTrackAsync(manifest, headOfficeUnits, cancellationToken);

        var branchNetwork = new OrganizationUnit
        {
            PublicId = Pr2TestDataPublicIds.For<OrganizationUnit>(company.Code, "AREA_SUCURSALES"),
            Code = "AREA_SUCURSALES",
            Name = "Gerencia de Sucursales",
            OrganizationUnitTypeId = managementType.Id,
            CompanyId = company.Id,
            Description = "Estructura territorial y operativa del banco."
        };
        await AddAndTrackAsync(manifest, branchNetwork, cancellationToken);

        var branchRegions = new Dictionary<string, OrganizationUnit>(StringComparer.OrdinalIgnoreCase)
        {
            ["Córdoba Capital"] = OrganizationUnit(company, regionType.Id, "ZONA_CORDOBA_CAPITAL", "Zona - Córdoba Capital", branchNetwork.Id),
            ["Carlos Paz"] = OrganizationUnit(company, regionType.Id, "ZONA_CARLOS_PAZ", "Zona - Carlos Paz", branchNetwork.Id),
            ["Villa María"] = OrganizationUnit(company, regionType.Id, "ZONA_VILLA_MARIA", "Zona - Villa María", branchNetwork.Id),
            ["Río Cuarto"] = OrganizationUnit(company, regionType.Id, "ZONA_RIO_CUARTO", "Zona - Río Cuarto", branchNetwork.Id)
        };
        await AddAndTrackAsync(manifest, branchRegions.Values, cancellationToken);

        var branchUnits = BankBranches.Select(branch => new OrganizationUnit
        {
            PublicId = Pr2TestDataPublicIds.For<OrganizationUnit>(company.Code, $"SUCURSAL_PR2_SUCURSAL{branch.Number}"),
            Code = $"SUCURSAL_PR2_SUCURSAL{branch.Number}",
            Name = branch.Name,
            OrganizationUnitTypeId = branchType.Id,
            ParentOrganizationUnitId = branchRegions[branch.Region].Id,
            CompanyId = company.Id,
            Description = $"Sucursal bancaria de {branch.City}; región {branch.Region}."
        }).ToList();
        await AddAndTrackAsync(manifest, branchUnits, cancellationToken);
        var headOfficeAreas = new[]
        {
            OrganizationUnit(company, managementType.Id, TestDataPrefix + "GER-SEC", "Gerencia de Seguridad y Compliance", headOfficeUnits[4].Id),
            OrganizationUnit(company, managementType.Id, TestDataPrefix + "AREA-ENG", "Gerencia de Tecnología", headOfficeUnits[0].Id),
            OrganizationUnit(company, areaType.Id, TestDataPrefix + "AREA-ACC", "Contabilidad", headOfficeUnits[1].Id),
            OrganizationUnit(company, areaType.Id, TestDataPrefix + "AREA-TRE", "Tesorería", headOfficeUnits[1].Id),
            OrganizationUnit(company, areaType.Id, TestDataPrefix + "AREA-BANK", "Operaciones Bancarias", headOfficeUnits[2].Id),
            OrganizationUnit(company, areaType.Id, TestDataPrefix + "AREA-SVC", "Servicios Operativos", headOfficeUnits[2].Id),
            OrganizationUnit(company, areaType.Id, TestDataPrefix + "AREA-CRM", "Clientes y Canales", headOfficeUnits[3].Id)
        };
        await AddAndTrackAsync(manifest, headOfficeAreas, cancellationToken);

        var headOfficeDepartments = new[]
        {
            OrganizationUnit(company, departmentType.Id, TestDataPrefix + "DEPT-IAM", "Identidades y Accesos Privilegiados", headOfficeAreas[0].Id),
            OrganizationUnit(company, areaType.Id, TestDataPrefix + "DEPT-SEC", "Ciberseguridad", headOfficeAreas[0].Id),
            OrganizationUnit(company, managementType.Id, TestDataPrefix + "DEPT-DEV", "Gerencia de Aplicaciones", headOfficeUnits[0].Id),
            OrganizationUnit(company, departmentType.Id, TestDataPrefix + "DEPT-DATA", "Datos y Analítica", headOfficeAreas[1].Id),
            OrganizationUnit(company, departmentType.Id, TestDataPrefix + "DEPT-ACC", "Administración Contable", headOfficeAreas[2].Id),
            OrganizationUnit(company, departmentType.Id, TestDataPrefix + "DEPT-TRE", "Pagos y Tesorería", headOfficeAreas[3].Id),
            OrganizationUnit(company, departmentType.Id, TestDataPrefix + "DEPT-CORE", "Core Bancario", headOfficeAreas[4].Id),
            OrganizationUnit(company, departmentType.Id, TestDataPrefix + "DEPT-OPS", "Operaciones Centrales", headOfficeAreas[5].Id),
            OrganizationUnit(company, departmentType.Id, TestDataPrefix + "DEPT-CRM", "Gestión de Clientes", headOfficeAreas[6].Id),
            OrganizationUnit(company, departmentType.Id, TestDataPrefix + "DEPT-SALES", "Ventas y Canales", headOfficeAreas[6].Id),
            OrganizationUnit(company, departmentType.Id, TestDataPrefix + "DEPT-AUD", "Auditoría Interna", headOfficeUnits[4].Id)
        };
        await AddAndTrackAsync(manifest, headOfficeDepartments, cancellationToken);
        headOfficeDepartments[0].ParentOrganizationUnitId = headOfficeDepartments[1].Id;
        await _db.SaveChangesAsync(cancellationToken);
        var formalUnitsByCode = headOfficeUnits.Concat(headOfficeAreas).Concat(headOfficeDepartments)
            .ToDictionary(x => x.Code, StringComparer.OrdinalIgnoreCase);
        await SeedFormalOrganizationUnitsAsync(manifest, company, formalUnitsByCode,
            directionType.Id, managementType.Id, areaType.Id, departmentType.Id, sectorType.Id, cancellationToken);

        var headOfficeCostCenters = Enumerable.Range(1, 8).Select(index => new CostCenter
        {
            PublicId = Pr2TestDataPublicIds.For<CostCenter>(company.Code, $"{TestDataPrefix}CC-HQ-{index:00}"),
            Code = $"{TestDataPrefix}CC-HQ-{index:00}",
            Name = $"Casa Central · Centro de costo {index:00}",
            CompanyId = company.Id
        }).ToList();
        await AddAndTrackAsync(manifest, headOfficeCostCenters, cancellationToken);
        var branchCostCenters = BankBranches.Select(branch => new CostCenter
        {
            PublicId = Pr2TestDataPublicIds.For<CostCenter>(company.Code, $"{TestDataPrefix}CC-BR-{branch.Number:00}"),
            Code = $"{TestDataPrefix}CC-BR-{branch.Number:00}",
            Name = $"Sucursal {branch.Number:00} · {branch.Name}",
            CompanyId = company.Id
        }).ToList();
        await AddAndTrackAsync(manifest, branchCostCenters, cancellationToken);
        var costCenters = headOfficeCostCenters.Concat(branchCostCenters).ToList();

        var headOfficePositions = new[]
        {
            Position(TestDataPrefix + "POS-DIRECTOR", "Director", "Critical"),
            Position(TestDataPrefix + "POS-RESPONSABLE", "Responsable", "High"),
            Position(TestDataPrefix + "POS-ANALISTA", "Analista", "Medium"),
            Position(TestDataPrefix + "POS-FIN-MGR", "Gerente de Finanzas", "High"),
            Position(TestDataPrefix + "POS-TRE-ANL", "Analista de Tesorería", "High"),
            Position(TestDataPrefix + "POS-OPS-MGR", "Gerente de Operaciones", "High"),
            Position(TestDataPrefix + "POS-OPS-ANL", "Operador Bancario", "High"),
            Position(TestDataPrefix + "POS-CRM-MGR", "Gerente de Clientes", "High"),
            Position(TestDataPrefix + "POS-CRM-ANL", "Analista Comercial", "Medium"),
            Position(TestDataPrefix + "POS-DATA-MGR", "Gerente de Datos", "High"),
            Position(TestDataPrefix + "POS-DATA-ANL", "Analista de Datos", "Medium"),
            Position(TestDataPrefix + "POS-AUD", "Auditor de Accesos", "High")
        };
        await AddAndTrackAsync(manifest, headOfficePositions, cancellationToken);
        var additionalFormalPositions = new[]
        {
            Position(TestDataPrefix + "POS-GERENTE", "Gerente", "High"),
            Position(TestDataPrefix + "POS-LIDER", "Líder", "High")
        }.Concat(SatControlStagePositions.Select(definition =>
            Position(TestDataPrefix + "POS-" + definition.Position, definition.Name, definition.Criticality))).ToArray();
        await AddAndTrackAsync(manifest, additionalFormalPositions, cancellationToken);
        var formalPositionsByCode = headOfficePositions.Concat(additionalFormalPositions)
            .ToDictionary(x => x.Code, StringComparer.OrdinalIgnoreCase);

        var genericBranchPositions = BranchPositionDefinitions.Select(definition =>
            Position(
                definition.Code switch
                {
                    "MGR" => "POS_GERENTE_SUCURSAL",
                    "SUP" => "POS_SUPERVISOR_OPERATIVO",
                    "CASHIER" => "POS_CAJERO",
                    "BUSINESS" => "POS_OFICIAL_OPERATIVO",
                    _ => $"{TestDataPrefix}POS-BR-{definition.Code}"
                },
                definition.Name,
                definition.Criticality)).ToList();
        await AddAndTrackAsync(manifest, genericBranchPositions, cancellationToken);

        var branchPositionsByCode = BranchPositionDefinitions
            .Select((definition, index) => (definition.Code, Position: genericBranchPositions[index]))
            .ToDictionary(
            item => item.Code,
            item => item.Position,
            StringComparer.OrdinalIgnoreCase);
        var documentedPositions = new[]
        {
            Position("POS_ASISTENTE_OPERATIVO", "Asistente Operativo", "Medium"),
            Position("POS_GERENTE_ZONAL", "Gerente Zonal", "High"),
            Position("POS_LIDER_SUCURSALES", "Líder de Sucursales", "High")
        };
        await AddAndTrackAsync(manifest, documentedPositions, cancellationToken);
        var positions = headOfficePositions.Concat(additionalFormalPositions).Concat(genericBranchPositions).Concat(documentedPositions).ToList();

        var headOfficeLaborRoles = new[]
        {
            LaborRole(TestDataPrefix + "LR-CERTIFIER", "Certificador de accesos", "High"),
            LaborRole(TestDataPrefix + "LR-SAP-OP", "Operador financiero SAP", "High"),
            LaborRole(TestDataPrefix + "LR-SAP-APP", "Aprobador financiero SAP", "Critical"),
            LaborRole(TestDataPrefix + "LR-CORE-OP", "Operador de Core Bancario", "High"),
            LaborRole(TestDataPrefix + "LR-CRM-AGENT", "Agente de clientes", "Medium"),
            LaborRole(TestDataPrefix + "LR-DATA-ANL", "Analista de información", "Medium"),
            LaborRole(TestDataPrefix + "LR-APP-OWNER", "Responsable funcional de aplicación", "High"),
            LaborRole(TestDataPrefix + "LR-AUDITOR", "Auditor independiente", "High")
        };
        await AddAndTrackAsync(manifest, headOfficeLaborRoles, cancellationToken);
        var branchLaborRoles = BranchPositionDefinitions.ToDictionary(
            definition => definition.Code,
            definition => LaborRole(
                definition.Code switch
                {
                    "MGR" => "RLAB_GERENTE_SUCURSAL",
                    "SUP" => "RLAB_SUPERVISOR_OPERATIVO",
                    "CASHIER" => "RLAB_CAJERO",
                    "BUSINESS" => "RLAB_OFICIAL_OPERATIVO",
                    _ => $"{TestDataPrefix}LR-BR-{definition.Code}"
                },
                definition.Name,
                definition.Criticality),
            StringComparer.OrdinalIgnoreCase);
        await AddAndTrackAsync(manifest, branchLaborRoles.Values, cancellationToken);
        var branchContextLaborRoles = BankBranches.ToDictionary(
            branch => branch.Number,
            branch => LaborRole($"RLAB_SUC_{branch.Number}", $"Sucursal {branch.Number}", "High"));
        await AddAndTrackAsync(manifest, branchContextLaborRoles.Values, cancellationToken);
        var documentedLaborRoles = new[]
        {
            LaborRole("RLAB_ASISTENTE_OPERATIVO", "Asistente Operativo", "Medium"),
            LaborRole("RLAB_GERENTE_ZONAL", "Gerente Zonal", "High"),
            LaborRole("RLAB_LIDER_SUCURSALES", "Líder de Sucursales", "Critical")
        };
        var genericLaborRole = LaborRole("RLAB_GENERICO", "Rol Genérico", "Medium");
        var zoneContextLaborRoles = new Dictionary<string, LaborRole>(StringComparer.OrdinalIgnoreCase)
        {
            ["Córdoba Capital"] = LaborRole("RLAB_ZONA_CORDOBA_CAPITAL", "Zona Córdoba Capital", "Medium"),
            ["Carlos Paz"] = LaborRole("RLAB_ZONA_CARLOS_PAZ", "Zona Carlos Paz", "Medium"),
            ["Villa María"] = LaborRole("RLAB_ZONA_VILLA_MARIA", "Zona Villa María", "Medium"),
            ["Río Cuarto"] = LaborRole("RLAB_ZONA_RIO_CUARTO", "Zona Río Cuarto", "Medium")
        };
        await AddAndTrackAsync(manifest, documentedLaborRoles, cancellationToken);
        await AddAndTrackAsync(manifest, genericLaborRole, cancellationToken);
        await AddAndTrackAsync(manifest, zoneContextLaborRoles.Values, cancellationToken);
        var laborRoles = headOfficeLaborRoles
            .Concat(branchLaborRoles.Values)
            .Concat(branchContextLaborRoles.Values)
            .Concat(documentedLaborRoles)
            .Append(genericLaborRole)
            .Concat(zoneContextLaborRoles.Values)
            .ToList();
        var satControlStageLaborRoles = SatControlStagePositions.ToDictionary(definition => definition.Position,
            definition => LaborRole(TestDataPrefix + "LR-" + definition.Position, definition.Name,
                definition.Profile == "3" ? "Critical" : definition.Profile == "4" ? "High" : definition.Criticality));
        foreach (var role in satControlStageLaborRoles.Values)
            role.Description = $"Accesos requeridos por la posición laboral {role.Name}.";
        await AddAndTrackAsync(manifest, satControlStageLaborRoles.Values, cancellationToken);

        await progress.ReportAsync(new TestDataProgressUpdate(22, 22, 100,
            $"Generando {TestDataScenarioPolicy.GeneratedPersonCount} identidades y sus relaciones laborales"), cancellationToken);
        await progress.CheckpointAsync(cancellationToken);
        var branchStaffPattern = BranchPositionDefinitions
            .SelectMany(definition => Enumerable.Repeat(definition, definition.StaffPerBranch))
            .ToArray();
        if (branchStaffPattern.Length != TestDataScenarioPolicy.BranchStaffPerBranch)
        {
            throw new InvalidOperationException($"La dotación modelo de sucursal debe contener exactamente {TestDataScenarioPolicy.BranchStaffPerBranch} posiciones.");
        }

        var usernameOccurrences = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var directoryUsernamesBySequence = new Dictionary<int, string>();
        var people = new List<Person>(TestDataScenarioPolicy.GeneratedPersonCount);
        var peopleBySequence = new Dictionary<int, Person>();
        var assignedPositions = new List<Position>(TestDataScenarioPolicy.GeneratedPersonCount);
        var assignedUnits = new List<OrganizationUnit>(TestDataScenarioPolicy.GeneratedPersonCount);
        for (var sequence = 1; sequence <= TestDataScenarioPolicy.LastPersonSequence; sequence++)
        {
            // Las primeras identidades sirven como ejemplos claros durante la
            // presentación: macosta y jgarcia. El resto conserva el patrón
            // determinístico y los duplicados reciben un sufijo de ocurrencia.
            var documentedName = sequence switch
            {
                1 => ("María", "Acosta"),
                2 => ("Juan", "García"),
                3 => ("Laura", "Sosa"),
                4 => ("Diego", "Silva"),
                5 => ("Ana", "Benítez"),
                6 => ("Paula", "Navarro"),
                7 => ("Nicolás", "López"),
                8 => ("Valentina", "Torres"),
                9 => ("Lucía", "Suárez"),
                10 => ("Tomás", "Álvarez"),
                11 => ("Camila", "Rojas"),
                12 => ("Julián", "Acosta"),
                13 => ("Carolina", "Herrera"),
                _ => (FirstNames[(sequence - 1) % FirstNames.Length], LastNames[((sequence - 1) / FirstNames.Length + sequence * 3) % LastNames.Length])
            };
            var firstName = documentedName.Item1;
            var lastName = documentedName.Item2;
            var usernameStem = TestDataScenarioPolicy.UsernameStem(firstName, lastName);
            usernameOccurrences.TryGetValue(usernameStem, out var previousOccurrence);
            var occurrence = previousOccurrence + 1;
            usernameOccurrences[usernameStem] = occurrence;
            // Las cuentas SAT de Julián Vega y Valentina Rojas conservan el nombre
            // corto. Sus homónimos del escenario AD usan el sufijo 2.
            var directoryUsername = sequence switch
            {
                19 => "jvega2",
                32 => "jvega",
                57 => "vrojas2",
                188 => "vrojas",
                _ => TestDataScenarioPolicy.UniqueDirectoryUsername(firstName, lastName, occurrence)
            };
            directoryUsernamesBySequence[sequence] = directoryUsername;

            // Contar también los nombres retirados conserva los sufijos de las demás Cuentas.
            if (!TestDataScenarioPolicy.IsIncludedPersonSequence(sequence))
            {
                continue;
            }

            var isBranchEmployee = sequence >= 41 && sequence < 41 + TestDataScenarioPolicy.BranchPersonSequenceCount;
            Position position;
            OrganizationUnit assignedUnit;
            CostCenter costCenter;
            string notes;

            if (isBranchEmployee)
            {
                var branchEmployeeIndex = sequence - 41;
                var branchIndex = branchEmployeeIndex / TestDataScenarioPolicy.BranchSequenceSlotCount;
                var slot = branchEmployeeIndex % TestDataScenarioPolicy.BranchSequenceSlotCount;
                var branch = BankBranches[branchIndex];
                // El último lugar conservado de las sucursales 6 a 11 corresponde a Asistente Operativo.
                position = slot == TestDataScenarioPolicy.BranchStaffPerBranch
                    ? documentedPositions[0]
                    : branchPositionsByCode[branchStaffPattern[slot].Code];
                assignedUnit = branchUnits[branchIndex];
                costCenter = branchCostCenters[branchIndex];
                notes = $"Colaborador de la Sucursal {branch.Number:00} · {branch.Name}.";
            }
            else
            {
                var headOfficeIndex = sequence <= 40 ? sequence - 1 : sequence - 1 - TestDataScenarioPolicy.BranchPersonSequenceCount;
                var positionIndex = headOfficeIndex % headOfficePositions.Length;
                var departmentIndex = positionIndex switch
                {
                    0 or 1 or 2 => sequence % 2,
                    3 or 4 => 4 + sequence % 2,
                    5 or 6 => 6 + sequence % 2,
                    7 or 8 => 8 + sequence % 2,
                    9 or 10 => 3,
                    _ => 10
                };
                position = headOfficePositions[positionIndex];
                assignedUnit = headOfficeDepartments[departmentIndex];
                costCenter = headOfficeCostCenters[departmentIndex % headOfficeCostCenters.Count];
                notes = "Colaborador de Casa Central.";
            }

            (OrganizationUnit Unit, Position Position)? documentedAssignment = sequence switch
            {
                1 => (branchNetwork, documentedPositions[2]),
                2 => (branchRegions["Córdoba Capital"], documentedPositions[1]),
                3 => (branchRegions["Carlos Paz"], documentedPositions[1]),
                4 => (branchUnits[0], documentedPositions[0]),
                5 => (branchUnits[1], documentedPositions[0]),
                6 => (branchUnits[2], documentedPositions[0]),
                7 => (branchUnits[3], documentedPositions[0]),
                8 => (branchUnits[4], documentedPositions[0]),
                9 => (branchUnits[0], branchPositionsByCode["CASHIER"]),
                10 => (branchUnits[1], branchPositionsByCode["CASHIER"]),
                11 => (branchUnits[2], branchPositionsByCode["CASHIER"]),
                12 => (branchUnits[3], branchPositionsByCode["CASHIER"]),
                13 => (branchUnits[4], branchPositionsByCode["CASHIER"]),
                103 => (branchUnits[5], branchPositionsByCode["CASHIER"]),
                112 => (branchUnits[5], documentedPositions[0]),
                115 => (branchUnits[6], branchPositionsByCode["CASHIER"]),
                124 => (branchUnits[6], documentedPositions[0]),
                127 => (branchUnits[7], branchPositionsByCode["CASHIER"]),
                136 => (branchUnits[7], documentedPositions[0]),
                139 => (branchUnits[8], branchPositionsByCode["CASHIER"]),
                148 => (branchUnits[8], documentedPositions[0]),
                151 => (branchUnits[9], branchPositionsByCode["CASHIER"]),
                160 => (branchUnits[9], documentedPositions[0]),
                163 => (branchUnits[10], branchPositionsByCode["CASHIER"]),
                172 => (branchUnits[10], documentedPositions[0]),
                173 => (branchRegions["Villa María"], documentedPositions[1]),
                174 => (branchRegions["Río Cuarto"], documentedPositions[1]),
                175 => (branchUnits[0], branchPositionsByCode["CASHIER"]),
                176 => (branchUnits[1], branchPositionsByCode["CASHIER"]),
                177 => (branchUnits[2], branchPositionsByCode["CASHIER"]),
                178 => (branchUnits[3], branchPositionsByCode["CASHIER"]),
                179 => (branchUnits[4], branchPositionsByCode["ACCOUNT"]),
                180 => (branchUnits[5], branchPositionsByCode["ACCOUNT"]),
                181 => (branchUnits[6], branchPositionsByCode["ACCOUNT"]),
                182 => (branchUnits[7], branchPositionsByCode["BUSINESS"]),
                183 => (branchUnits[9], branchPositionsByCode["BUSINESS"]),
                _ => null
            };
            if (documentedAssignment.HasValue)
            {
                assignedUnit = documentedAssignment.Value.Unit;
                position = documentedAssignment.Value.Position;
                var documentedBranchIndex = branchUnits.FindIndex(x => x.Id == assignedUnit.Id);
                if (documentedBranchIndex >= 0)
                {
                    costCenter = branchCostCenters[documentedBranchIndex];
                }
                notes = "Asignación consolidada del escenario de referencia.";
            }

            var formalAssignment = FormalOrganizationAssignments.SingleOrDefault(x =>
                TestDataScenarioPolicy.EmployeeNumber(x.Sequence) == TestDataScenarioPolicy.EmployeeNumber(sequence));
            if (formalAssignment != default)
            {
                assignedUnit = formalUnitsByCode[TestDataPrefix + formalAssignment.Unit];
                position = formalPositionsByCode[TestDataPrefix + "POS-" + formalAssignment.Position];
                notes = "Asignación formal del escenario de ciberseguridad, tecnología y administración.";
            }

            var terminated = TestDataScenarioPolicy.IsTerminated(sequence);
            var person = new Person
            {
                PublicId = Pr2TestDataPublicIds.For<Person>(TestDataScenarioPolicy.EmployeeNumber(sequence)),
                EmployeeNumber = TestDataScenarioPolicy.EmployeeNumber(sequence),
                FirstName = firstName,
                LastName = lastName,
                Email = directoryUsername switch
                {
                    "aacosta" => "mdimare@novasys.com.ar",
                    "jgarcia" => "mauro.dimare@gmail.com",
                    "macosta" => "m_dimare@yahoo.com.ar",
                    _ => $"{directoryUsername}@bancofederal.local"
                },
                DocumentNumber = $"T{27_900_000 + sequence}",
                EmploymentType = sequence % 17 == 0 ? "Contractor" : "Employee",
                EmploymentStatus = terminated ? "Terminated" : "Active",
                HireDate = loadedAt.AddYears(-1 - sequence % 9).AddDays(-(sequence % 150)),
                TerminationDate = terminated ? loadedAt.AddDays(-(sequence - (TestDataScenarioPolicy.LastPersonSequence - TestDataScenarioPolicy.TerminatedPersonCount) + 1)) : null,
                CompanyId = company.Id,
                CostCenterId = costCenter.Id,
                Notes = notes
            };
            people.Add(person);
            peopleBySequence.Add(sequence, person);
            assignedPositions.Add(position);
            assignedUnits.Add(assignedUnit);
        }
        await AddAndTrackAsync(manifest, people, cancellationToken);

        for (var branchIndex = 0; branchIndex < BankBranches.Length; branchIndex++)
        {
            var managerSequence = 41 + branchIndex * TestDataScenarioPolicy.BranchSequenceSlotCount;
            branchUnits[branchIndex].ResponsiblePersonId = peopleBySequence[managerSequence].Id;
        }
        for (var index = 0; index < headOfficeUnits.Length; index++)
        {
            headOfficeUnits[index].ResponsiblePersonId = people[index].Id;
        }
        branchNetwork.ResponsiblePersonId = people[0].Id;
        branchRegions["Córdoba Capital"].ResponsiblePersonId = people[1].Id;
        branchRegions["Carlos Paz"].ResponsiblePersonId = people[2].Id;
        branchRegions["Villa María"].ResponsiblePersonId = peopleBySequence[173].Id;
        branchRegions["Río Cuarto"].ResponsiblePersonId = peopleBySequence[174].Id;
        for (var index = 0; index < headOfficeAreas.Length; index++)
        {
            headOfficeAreas[index].ResponsiblePersonId = people[index + 1].Id;
        }
        for (var index = 0; index < headOfficeDepartments.Length; index++)
        {
            // Dotación de Casa Central distinta de las autoridades de áreas y direcciones.
            // El escenario inicial debe cumplir la exclusividad sin cambiar el flag global.
            headOfficeDepartments[index].ResponsiblePersonId = people[index + 20].Id;
        }
        // Las Posiciones son globales. La autoridad de cada Unidad se conserva aparte.
        branchPositionsByCode["CASHIER"].ResponsiblePersonId = peopleBySequence[25].Id;
        branchPositionsByCode["ACCOUNT"].ResponsiblePersonId = peopleBySequence[2].Id;
        documentedPositions[1].ResponsiblePersonId = peopleBySequence[1].Id;
        ApplyFormalOrganizationLeadership(people, formalUnitsByCode);
        await _db.SaveChangesAsync(cancellationToken);

        await SeedCampaignAuthorizationUsersAsync(
            manifest,
            people[0],
            people[1],
            people[24],
            cancellationToken);

        var organizationUnitPositions = people.Select((person, index) => new
            {
                Unit = assignedUnits[index],
                Position = assignedPositions[index]
            })
            .GroupBy(x => new { UnitId = x.Unit.Id, PositionId = x.Position.Id })
            .Select(x => new OrganizationUnitPosition
            {
                PublicId = Pr2TestDataPublicIds.For<OrganizationUnitPosition>(x.First().Unit.Code, x.First().Position.Code),
                OrganizationUnitId = x.Key.UnitId,
                PositionId = x.Key.PositionId
            })
            .ToList();
        await AddAndTrackAsync(manifest, organizationUnitPositions, cancellationToken);
        var organizationUnitPositionByKey = organizationUnitPositions.ToDictionary(
            x => (x.OrganizationUnitId, x.PositionId));

        var branchNumberByUnitId = BankBranches.Select((branch, index) => new { branch.Number, UnitId = branchUnits[index].Id })
            .ToDictionary(x => x.UnitId, x => x.Number);
        var contextualLaborRoleLinks = organizationUnitPositions
            .Where(x => branchNumberByUnitId.ContainsKey(x.OrganizationUnitId))
            .Select(x => new OrganizationUnitPositionLaborRole
            {
                OrganizationUnitPositionId = x.Id,
                LaborRoleId = branchContextLaborRoles[branchNumberByUnitId[x.OrganizationUnitId]].Id,
                ValidFrom = loadedAt.AddYears(-10),
                Status = "Active"
            })
            .ToList();
        var zoneNameByUnitId = branchRegions.ToDictionary(x => x.Value.Id, x => x.Key);
        contextualLaborRoleLinks.AddRange(organizationUnitPositions
            .Where(x => zoneNameByUnitId.ContainsKey(x.OrganizationUnitId))
            .Select(x => new OrganizationUnitPositionLaborRole
            {
                OrganizationUnitPositionId = x.Id,
                LaborRoleId = zoneContextLaborRoles[zoneNameByUnitId[x.OrganizationUnitId]].Id,
                ValidFrom = loadedAt.AddYears(-10),
                Status = "Active"
            }));
        await AddAndTrackAsync(manifest, contextualLaborRoleLinks, cancellationToken);

        var organizationalAssignments = people.Select((person, index) => new PersonOrganizationalAssignment
        {
            PublicId = Pr2TestDataPublicIds.For<PersonOrganizationalAssignment>(
                person.EmployeeNumber,
                assignedUnits[index].Code,
                assignedPositions[index].Code),
            PersonId = person.Id,
            OrganizationUnitPositionId = organizationUnitPositionByKey[(assignedUnits[index].Id, assignedPositions[index].Id)].Id,
            IsPrimary = true,
            ValidFrom = person.HireDate ?? loadedAt,
            ValidTo = person.TerminationDate,
            AssignmentSource = "TestData"
        }).ToList();
        await AddAndTrackAsync(manifest, organizationalAssignments, cancellationToken);

        await progress.ReportAsync(new TestDataProgressUpdate(36, 36, 100, "Creando las dos aplicaciones y sus conectores AD / SQL"), cancellationToken);
        await progress.CheckpointAsync(cancellationToken);
        var appModels = new List<AppModel>(EnterpriseApplications.Length);
        var realConnectorMode = _db.Database.ProviderName?.Contains("SqlServer", StringComparison.OrdinalIgnoreCase) == true;
        var technicalPlatform = new TechnicalPlatform
        {
            PublicId = Pr2TestDataPublicIds.For<TechnicalPlatform>("PLAT_WINDOWS_AD"),
            Code = "PLAT_WINDOWS_AD",
            Name = "Windows AD",
            Type = "Directory",
            Description = "Plataforma Active Directory compartida por las aplicaciones del escenario.",
            Criticality = "High",
            TechnicalOwnerPersonId = people[9].Id,
            FunctionalOwnerPersonId = people[3].Id,
            SecurityOwnerPersonId = people[0].Id,
            Environment = realConnectorMode ? "Production" : "TestData"
        };
        await AddAndTrackAsync(manifest, technicalPlatform, cancellationToken);

        var sqlTechnicalPlatform = new TechnicalPlatform
        {
            PublicId = Pr2TestDataPublicIds.For<TechnicalPlatform>("PLAT_SQL_SERVER"),
            Code = "PLAT_SQL_SERVER",
            Name = "SQL Server",
            Type = "Database",
            Description = "Plataforma SQL Server para conexiones a bases de datos.",
            Criticality = "High",
            Environment = "Validacion",
            Status = "Active"
        };
        await AddAndTrackAsync(manifest, sqlTechnicalPlatform, cancellationToken);

        var technicalConnection = new TechnicalConnection
        {
            PublicId = Pr2TestDataPublicIds.For<TechnicalConnection>("AD_NOVA_CONNECTION"),
            Code = "AD_NOVA_CONNECTION",
            Name = "Windows AD Nova.com.ar",
            Type = realConnectorMode ? TechnicalConnectionTypes.ActiveDirectoryLdap : TechnicalConnectionTypes.TestData,
            TechnicalPlatformId = technicalPlatform.Id,
            Status = "Active",
            Description = realConnectorMode
                ? "Conexión técnica compartida contra Active Directory NOVA."
                : "Conexión técnica controlada para validación del escenario de referencia.",
            ConfigurationJson = realConnectorMode
                ? JsonSerializer.Serialize(new
                {
                    server = "nova.com.ar",
                    host = "nova.com.ar",
                    ldapServer = "nova.com.ar",
                    port = 389,
                    useSsl = false,
                    domain = "nova",
                    domainDns = "nova.com.ar",
                    domainNetbios = "nova",
                    username = "administrador_ejemplo",
                    baseDn = "OU=SATAxis_PR2,DC=nova,DC=com,DC=ar",
                    userFilter = "(&(objectCategory=person)(objectClass=user))",
                    employeeNumberAttribute = "employeeID",
                    accountAttribute = "sAMAccountName",
                    groupAttribute = "memberOf",
                    sourceLabel = "Active Directory NOVA"
                })
                : JsonSerializer.Serialize(new
                {
                    mode = "TestData",
                    allowEmpty = false,
                    host = "nova.com.ar",
                    ldapServer = "nova.com.ar",
                    domain = "nova",
                    domainDns = "nova.com.ar",
                    domainNetbios = "nova",
                    username = "administrador_ejemplo",
                    sourceLabel = "Escenario empresarial SATAxis"
                })
        };
        await AddAndTrackAsync(manifest, technicalConnection, cancellationToken);
        await ApplySavedTestDirectoryConnectionAsync(manifest, technicalConnection, cancellationToken);
        var connector = new Connector
        {
            PublicId = Pr2TestDataPublicIds.For<Connector>("AD_NOVA"),
            Code = "AD_NOVA",
            Name = "Windows AD Nova.com.ar",
            OperationalConfigurationJson = JsonSerializer.Serialize(new
            {
                baseDn = "OU=SATAxis_PR2,DC=nova,DC=com,DC=ar",
                accountNamePolicyMode = "Custom",
                accountNamePolicyExpression = "{{MainAccountName}}",
                accountNamePolicyCaseSensitive = false
            }),
            TechnicalConnectionId = technicalConnection.Id,
            Status = "Active",
            ReadOnlyMode = !realConnectorMode,
            SupportsRemediation = realConnectorMode,
            Description = realConnectorMode
                ? "Conector operativo contra Active Directory NOVA. Consulta membresías y ejecuta altas o bajas de grupos únicamente mediante tareas aprobadas del Worker."
                : "Conector compartido y controlado para validación del escenario de referencia."
        };
        await AddAndTrackAsync(manifest, connector, cancellationToken);
        var connectorExecutionMode = realConnectorMode
            ? TechnicalPermissionExecutionModes.Automatic
            : TechnicalPermissionExecutionModes.Unavailable;
        await AddAndTrackAsync(manifest, new[]
        {
            new ConnectorOperationConfiguration { ConnectorId = connector.Id, OperationType = TechnicalPermissionOperationTypes.Query, ExecutionMode = connectorExecutionMode, TimeoutSeconds = 90, MaxRetries = 1, IdempotencyMode = "Executor", Status = "Active" },
            new ConnectorOperationConfiguration { ConnectorId = connector.Id, OperationType = TechnicalPermissionOperationTypes.Grant, ExecutionMode = connectorExecutionMode, TimeoutSeconds = 90, MaxRetries = 1, IdempotencyMode = "Executor", Status = "Active" },
            new ConnectorOperationConfiguration { ConnectorId = connector.Id, OperationType = TechnicalPermissionOperationTypes.Revoke, ExecutionMode = connectorExecutionMode, TimeoutSeconds = 90, MaxRetries = 1, IdempotencyMode = "Executor", Status = "Active" },
            new ConnectorOperationConfiguration { ConnectorId = connector.Id, OperationType = TechnicalPermissionOperationTypes.Verify, ExecutionMode = connectorExecutionMode, TimeoutSeconds = 90, MaxRetries = 1, IdempotencyMode = "Executor", Status = "Active" },
            new ConnectorOperationConfiguration { ConnectorId = connector.Id, OperationType = TechnicalPermissionOperationTypes.Rollback, ExecutionMode = connectorExecutionMode, TimeoutSeconds = 90, MaxRetries = 1, IdempotencyMode = "Executor", Status = "Active" }
        }, cancellationToken);

        for (var appIndex = 0; appIndex < EnterpriseApplications.Length; appIndex++)
        {
            var definition = EnterpriseApplications[appIndex];
            var application = new BusinessApplication
            {
                PublicId = Pr2TestDataPublicIds.For<BusinessApplication>($"{TestDataPrefix}APP-{definition.Code}"),
                Code = $"{TestDataPrefix}APP-{definition.Code}",
                Name = definition.Name,
                Description = definition.Name == "Banca Operativa"
                    ? "Aplicación bancaria con acceso administrado mediante Active Directory."
                    : "Aplicación comercial con identidad en Active Directory y permisos en SQL Server.",
                Criticality = definition.Criticality,
                FunctionalOwnerPersonId = people[3 + appIndex].Id,
                TechnicalOwnerPersonId = people[9 + appIndex].Id,
                CertificationFrequency = appIndex == 1 ? "Monthly" : "Quarterly"
            };
            await AddAndTrackAsync(manifest, application, cancellationToken);

            var roleCodes = definition.RoleCodes.Select(code => $"{TestDataPrefix}{definition.Code}-ROLE-{code}").ToArray();
            var applicationConnector = new BusinessApplicationConnector
            {
                BusinessApplicationId = application.Id,
                ConnectorId = connector.Id,
            };
            await UpsertBusinessApplicationConnectorAndTrackAsync(manifest, applicationConnector, cancellationToken);

            Connector? sqlConnector = null;
            if (definition.Code == "COMM")
            {
                var sqlTechnicalConnection = new TechnicalConnection
                {
                    PublicId = Pr2TestDataPublicIds.For<TechnicalConnection>($"{TestDataPrefix}CONN-COMM-SQL-CONNECTION"),
                    Code = $"{TestDataPrefix}CONN-COMM-SQL-CONNECTION",
                    Name = "SQL Server · Gestión Comercial",
                    Type = realConnectorMode ? TechnicalConnectionTypes.SqlServer : TechnicalConnectionTypes.TestData,
                    TechnicalPlatformId = sqlTechnicalPlatform.Id,
                    Status = "Active",
                    Description = "Conexión SQL a 128.128.10.63, base BancoFederalGestionComercial_PR2, para Gestión Comercial.",
                    ConfigurationJson = JsonSerializer.Serialize(new
                    {
                        mode = realConnectorMode ? "SqlServer" : "TestData",
                        sqlServer = "128.128.10.63",
                        sqlDatabase = "BancoFederalGestionComercial_PR2",
                        sqlIntegratedSecurity = false,
                        username = "sa_ejemplo",
                        credentialSource = "Manual",
                        sqlSchema = "seguridad",
                        sqlTable = "ApplicationUsers",
                        sqlRoleTable = "AccesosUsuarios",
                        sqlUserColumn = "UserName",
                        sqlRoleColumn = "PermissionCode",
                        sqlApplicationColumn = "ApplicationCode",
                        sqlStatusColumn = "Status",
                        sqlCapturePreviousState = true,
                        applicationCode = application.Code,
                        sqlEncrypt = false,
                        sqlTrustServerCertificate = true,
                    })
                };
                await AddAndTrackAsync(manifest, sqlTechnicalConnection, cancellationToken);
                await ApplySavedTestSqlConnectionAsync(manifest, sqlTechnicalConnection, cancellationToken);
                sqlConnector = new Connector
                {
                    PublicId = Pr2TestDataPublicIds.For<Connector>($"{TestDataPrefix}CONN-COMM-SQL"),
                    Code = $"{TestDataPrefix}CONN-COMM-SQL",
                    Name = "SQL Server · Gestión Comercial",
                    TechnicalConnectionId = sqlTechnicalConnection.Id,
                    Status = "Active",
                    ReadOnlyMode = !realConnectorMode,
                    SupportsRemediation = realConnectorMode,
                    Description = "Conector operativo de la aplicación externa Gestión Comercial. Lee y modifica autorizaciones exclusivamente en BancoFederalGestionComercial_PR2.seguridad.AccesosUsuarios.",
                    OperationalConfigurationJson = JsonSerializer.Serialize(new
                    {
                        accountSource = "Custom",
                        accountNamePolicyMode = "Custom",
                        accountNamePolicyExpression = "{{Left(FirstName, 1)}}{{LastName}}sql_pr2",
                        accountNamePolicyCaseSensitive = false,
                        accountEnumerationQuery = "SELECT DISTINCT UserName AS ExternalAccountId, UserName AS AccountName FROM seguridad.AccesosUsuarios;",
                        lookupByExternalIdCommandTemplate = "SELECT TOP (2) UserName AS ExternalAccountId, UserName AS ResolvedAccountName FROM seguridad.AccesosUsuarios WHERE UserName = @ExternalAccountId GROUP BY UserName;",
                        lookupByNameCommandTemplate = "SELECT TOP (2) UserName AS ExternalAccountId, UserName AS ResolvedAccountName FROM seguridad.AccesosUsuarios WHERE UserName = @UserName GROUP BY UserName;",
                        mechanisms = new[] { EnterpriseSqlAccessMechanism(connectorExecutionMode) }
                    }, new JsonSerializerOptions(JsonSerializerDefaults.Web))
                };
                await AddAndTrackAsync(manifest, sqlConnector, cancellationToken);
                await AddAndTrackAsync(manifest, new[] { "Query", "Grant", "Revoke", "Verify", "Rollback" }
                    .Select(operation => new ConnectorOperationConfiguration { ConnectorId = sqlConnector.Id,
                        OperationType = operation, ExecutionMode = operation == "Rollback" ? "Unavailable" : connectorExecutionMode,
                        TimeoutSeconds = 90, MaxRetries = 0, IdempotencyMode = "None", Status = "Active" }).ToArray(), cancellationToken);
                await UpsertBusinessApplicationConnectorAndTrackAsync(manifest, new BusinessApplicationConnector
                {
                    BusinessApplicationId = application.Id,
                    ConnectorId = sqlConnector.Id,
                    ExternalApplicationIdentifier = application.Code,
                }, cancellationToken);
            }
            var permissionConnector = sqlConnector ?? connector;
            var permissionTechnicalPlatform = sqlConnector is null ? technicalPlatform : sqlTechnicalPlatform;
            var permissionPrefix = permissionTechnicalPlatform.Code == "PLAT_WINDOWS_AD"
                ? TestDataScenarioPolicy.ActiveDirectoryPermissionPrefix
                : string.Empty;
            var permissionImplementations = definition.PermissionCodes
                .Select(code => BuildPermissionImplementation(definition, code))
                .ToList();
            var technicalAccessResources = definition.PermissionCodes.Select((code, index) =>
            {
                var implementation = permissionImplementations[index];
                return new TechnicalAccessResource
                {
                    PublicId = Pr2TestDataPublicIds.For<TechnicalAccessResource>(
                        application.Code,
                        $"{TestDataPrefix}{definition.Code}-RES-{code}"),
                    Code = $"{TestDataPrefix}{definition.Code}-RES-{code}",
                    TechnicalConnectionId = permissionConnector.TechnicalConnectionId,
                    BusinessApplicationId = null,
                    ResourceType = TechnicalAccessResourceTypes.DefaultForAction(implementation.ActionType),
                    ExternalReference = implementation.ExternalReference,
                    ExternalReferenceType = implementation.ExternalReferenceType,
                    ResourcePath = implementation.TargetObject,
                    ExternalScope = sqlConnector is null ? string.Empty
                        : SqlTableApplicationIdentifier.Scope(EnterpriseSqlAccessMechanism(connectorExecutionMode), application.Code),
                };
            }).ToList();
            await AddAndTrackAsync(manifest, technicalAccessResources, cancellationToken);

            var roles = definition.RoleCodes.Select((code, index) => new TechnicalRole
            {
                PublicId = Pr2TestDataPublicIds.For<TechnicalRole>(application.Code, roleCodes[index]),
                Code = roleCodes[index],
                Name = $"{definition.Name} · {Humanize(code)}",
                Description = $"Perfil técnico {Humanize(code)} para {definition.Name}.",
                Criticality = index >= 2 ? "High" : "Medium"
            }).ToList();
            await AddAndTrackAsync(manifest, roles, cancellationToken);

            var permissions = definition.PermissionCodes.Select((code, index) =>
            {
                var implementation = permissionImplementations[index];
                return new TechnicalPermission
                {
                    PublicId = Pr2TestDataPublicIds.For<TechnicalPermission>(
                        application.Code,
                        $"{TestDataPrefix}{definition.Code}-PERM-{code}"),
                    Code = $"{permissionPrefix}{TestDataPrefix}{definition.Code}-PERM-{code}",
                    Name = $"{permissionPrefix}{definition.Name} · {Humanize(code)}",
                    BusinessApplicationId = application.Id,
                    ConnectorId = permissionConnector.Id,
                    TechnicalAccessResourceId = technicalAccessResources[index].Id,
                    Action = implementation.ActionType,
                    AccessMechanismId = sqlConnector is null ? null : EnterpriseSqlAccessMechanism(connectorExecutionMode).Id,
                    Description = implementation.Description,
                    Criticality = index >= 5 ? "Critical" : index >= 3 ? "High" : "Medium"
                };
            }).ToList();
            await AddAndTrackAsync(manifest, permissions, cancellationToken);
            var permissionOperations = permissions.SelectMany((permission, index) =>
            {
                return new[]
                {
                    new TechnicalPermissionOperation { TechnicalPermissionId = permission.Id, OperationType = TechnicalPermissionOperationTypes.Query, ExecutionMode = TechnicalPermissionExecutionModes.InheritConnector, Status = "Active" },
                    new TechnicalPermissionOperation { TechnicalPermissionId = permission.Id, OperationType = TechnicalPermissionOperationTypes.Grant, ExecutionMode = TechnicalPermissionExecutionModes.InheritConnector, Status = "Active" },
                    new TechnicalPermissionOperation { TechnicalPermissionId = permission.Id, OperationType = TechnicalPermissionOperationTypes.Revoke, ExecutionMode = TechnicalPermissionExecutionModes.InheritConnector, Status = "Active" },
                    new TechnicalPermissionOperation { TechnicalPermissionId = permission.Id, OperationType = TechnicalPermissionOperationTypes.Verify, ExecutionMode = TechnicalPermissionExecutionModes.InheritConnector, Status = "Active" },
                    new TechnicalPermissionOperation { TechnicalPermissionId = permission.Id, OperationType = TechnicalPermissionOperationTypes.Rollback, ExecutionMode = TechnicalPermissionExecutionModes.InheritConnector, Status = "Active" }
                };
            }).ToList();
            await AddAndTrackAsync(manifest, permissionOperations, cancellationToken);

            var technicalRolePermissions = new List<TechnicalRolePermission>();
            for (var roleIndex = 0; roleIndex < roles.Count; roleIndex++)
            {
                var permissionIndexes = roleIndex switch
                {
                    0 => new[] { 0 },
                    1 => new[] { 0, 1, 2 },
                    2 => new[] { 0, 3, 4 },
                    _ => Enumerable.Range(0, permissions.Count).ToArray()
                };
                technicalRolePermissions.AddRange(permissionIndexes.Select(permissionIndex => new TechnicalRolePermission
                {
                    TechnicalRoleId = roles[roleIndex].Id,
                    TechnicalPermissionId = permissions[permissionIndex].Id
                }));
            }
            await AddAndTrackTechnicalRolePermissionsAsync(manifest, technicalRolePermissions, cancellationToken);

            appModels.Add(new AppModel(definition, permissionTechnicalPlatform, application, permissionConnector, roles, permissions));
        }

        // Modelo organizacional Stage322: la posición no duplica accesos técnicos.
        // Cada posición se compone de uno o más roles laborales y son esos roles
        // los que concentran roles técnicos y permisos técnicos.
        await progress.ReportAsync(new TestDataProgressUpdate(48, 48, 100, "Relacionando posiciones con roles laborales y componiendo accesos técnicos"), cancellationToken);
        await progress.CheckpointAsync(cancellationToken);
        var positionLaborRoles = new List<PositionLaborRole>();
        for (var positionIndex = 3; positionIndex < headOfficePositions.Length; positionIndex++)
        {
            var laborRoleIndex = positionIndex switch
            {
                3 => 2,
                4 => 1,
                5 or 6 => 3,
                7 or 8 => 4,
                9 or 10 => 5,
                _ => 7
            };
            positionLaborRoles.Add(PositionLaborRoleLink(headOfficePositions[positionIndex], headOfficeLaborRoles[laborRoleIndex]));
        }
        foreach (var definition in BranchPositionDefinitions)
        {
            positionLaborRoles.Add(PositionLaborRoleLink(branchPositionsByCode[definition.Code], branchLaborRoles[definition.Code]));
        }
        positionLaborRoles.Add(PositionLaborRoleLink(documentedPositions[0], documentedLaborRoles[0]));
        positionLaborRoles.Add(PositionLaborRoleLink(documentedPositions[1], documentedLaborRoles[1]));
        positionLaborRoles.Add(PositionLaborRoleLink(documentedPositions[2], documentedLaborRoles[2]));
        var satControlStagePositionIds = SatControlStagePositions.Select(definition =>
            formalPositionsByCode[TestDataPrefix + "POS-" + definition.Position].Id).ToHashSet();
        positionLaborRoles.AddRange(positions.Where(position => !satControlStagePositionIds.Contains(position.Id))
            .Select(position => PositionLaborRoleLink(position, genericLaborRole)));
        positionLaborRoles.AddRange(SatControlStagePositions.Select(definition => PositionLaborRoleLink(
            formalPositionsByCode[TestDataPrefix + "POS-" + definition.Position], satControlStageLaborRoles[definition.Position])));
        await AddAndTrackAsync(manifest, positionLaborRoles, cancellationToken);

        var laborRoleRequirements = new List<LaborRoleTechnicalRoleRequirement>
        {
            ExpectedLaborRole(laborRoles[0], appModels[0].Roles[2], appModels[0]),
            ExpectedLaborRole(laborRoles[1], appModels[0].Roles[1], appModels[0]),
            ExpectedLaborRole(laborRoles[2], appModels[0].Roles[2], appModels[0]),
            ExpectedLaborRole(laborRoles[3], appModels[1].Roles[1], appModels[1]),
            ExpectedLaborRole(laborRoles[4], appModels[1].Roles[2], appModels[1]),
            ExpectedLaborRole(laborRoles[5], appModels[1].Roles[1], appModels[1]),
            ExpectedLaborRole(laborRoles[6], appModels[0].Roles[2], appModels[0]),
            ExpectedLaborRole(laborRoles[6], appModels[1].Roles[2], appModels[1]),
            ExpectedLaborRole(laborRoles[7], appModels[0].Roles[0], appModels[0]),
            ExpectedLaborRole(laborRoles[7], appModels[1].Roles[0], appModels[1]),
            ExpectedLaborRole(branchLaborRoles["ACCOUNT"], appModels[1].Roles[1], appModels[1]),
            ExpectedLaborRole(branchLaborRoles["BUSINESS"], appModels[1].Roles[2], appModels[1])
        };
        await AddAndTrackAsync(manifest, laborRoleRequirements, cancellationToken);

        // Los Roles Técnicos también pueden definir Permisos Técnicos directos, no sólo
        // roles técnicos. Esto permite certificar por separado las tres fuentes
        // del modelo esperado: posición laboral, Rol Técnico y asignación directa.
        var laborPermissionRequirements = new List<LaborRoleTechnicalPermissionRequirement>
        {
            ExpectedLaborPermission(laborRoles[0], appModels[0].Permissions[4], appModels[0]),
            ExpectedLaborPermission(laborRoles[1], appModels[0].Permissions[1], appModels[0]),
            ExpectedLaborPermission(laborRoles[2], appModels[0].Permissions[2], appModels[0]),
            ExpectedLaborPermission(laborRoles[3], appModels[1].Permissions[1], appModels[1]),
            ExpectedLaborPermission(laborRoles[4], appModels[1].Permissions[2], appModels[1]),
            ExpectedLaborPermission(laborRoles[5], appModels[1].Permissions[3], appModels[1]),
            ExpectedLaborPermission(laborRoles[6], appModels[1].Permissions[3], appModels[1]),
            ExpectedLaborPermission(laborRoles[7], appModels[0].Permissions[0], appModels[0]),
            ExpectedLaborPermission(branchLaborRoles["ACCOUNT"], appModels[1].Permissions[1], appModels[1]),
            ExpectedLaborPermission(branchLaborRoles["BUSINESS"], appModels[1].Permissions[3], appModels[1])
        };
        await AddAndTrackAsync(manifest, laborPermissionRequirements, cancellationToken);

        await progress.ReportAsync(new TestDataProgressUpdate(61, 61, 100, "Generando identidades y accesos esperados sin atribuir observaciones a las plataformas"), cancellationToken);
        await progress.CheckpointAsync(cancellationToken);
        var accounts = new List<Account>(people.Count * appModels.Count + appModels.Count);
        var applicationIdByAccount = new Dictionary<Account, long>();
        foreach (var (sequence, person) in peopleBySequence)
        {
            var personApplications = sequence <= TestDataScenarioPolicy.ReusedDocumentedPersonCount
                ? appModels.Take(1)
                : appModels;
            foreach (var app in personApplications)
            {
                if (app.Definition.Code == "COMM" && person.EmploymentStatus == "Terminated")
                {
                    continue;
                }
                var isDocumentedAdAccount = sequence <= TestDataScenarioPolicy.ReusedDocumentedPersonCount;
                var isCommercialAccount = app.Definition.Code == "COMM";
                var account = new Account
                {
                    // El renombre conserva la clave estable de la identidad del escenario.
                    PublicId = Pr2TestDataPublicIds.For<Account>(app.TechnicalPlatform.Code,
                        directoryUsernamesBySequence[sequence] + (isCommercialAccount ? "sql" : string.Empty)),
                    PersonId = person.Id,
                    TechnicalPlatformId = app.TechnicalPlatform.Id,
                    Username = TestDataScenarioPolicy.PlatformUsername(directoryUsernamesBySequence[sequence], app.Definition.Code),
                    Domain = isDocumentedAdAccount ? string.Empty : "BANCOFEDERAL",
                    AccountType = "Named",
                    Status = "Active",
                    CreatedOnPlatformAt = null,
                    LastLoginAt = null,
                    IsPrivileged = false,
                    IsMainAccount = !isCommercialAccount,
                    Source = isDocumentedAdAccount ? "Active Directory" : "TestData",
                    Notes = isDocumentedAdAccount
                        ? "Identidad AD documentada; las fechas y los accesos observados requieren lectura real del Conector."
                        : isCommercialAccount
                            ? "Cuenta de Gestión Comercial del escenario; sus accesos observados requieren consulta real del Conector."
                            : "Cuenta AD local de prueba; su existencia y sus accesos externos requieren lectura real del Conector."
                };
                accounts.Add(account);
                applicationIdByAccount[account] = app.Application.Id;
            }
        }
        await AddAndTrackAsync(manifest, accounts, cancellationToken);
        var documentedPersonIds = people
            .Take(TestDataScenarioPolicy.ReusedDocumentedPersonCount)
            .Select(x => x.Id)
            .ToHashSet();
        var recipientAccounts = accounts
            .Where(account => account.PersonId.HasValue && !documentedPersonIds.Contains(account.PersonId.Value))
            .ToList();
        var appModelByApplicationId = appModels.ToDictionary(x => x.Application.Id);
        var accountTechnicalConnections = recipientAccounts.Select(account => new AccountTechnicalConnection
        {
            AccountId = account.Id,
            TechnicalConnectionId = appModelByApplicationId[applicationIdByAccount[account]].Connector.TechnicalConnectionId,
            ConnectorId = appModelByApplicationId[applicationIdByAccount[account]].Connector.Id,
            ResolutionStatus = AccountTechnicalConnectionResolutionStatuses.PendingResolution,
            Source = "TestData"
        }).ToList();
        await AddAndTrackAsync(manifest, accountTechnicalConnections, cancellationToken);

        await progress.ReportAsync(new TestDataProgressUpdate(70, 70, 100, "Preparando asignaciones directas sin inventar observaciones físicas"), cancellationToken);
        await progress.CheckpointAsync(cancellationToken);
        var accountTechnicalPermissionAssignments = new List<AccountTechnicalPermissionAssignment>();
        foreach (var (sequence, person) in peopleBySequence)
        {
            if (sequence <= TestDataScenarioPolicy.ReusedDocumentedPersonCount)
            {
                continue;
            }
            foreach (var (app, appIndex) in appModels.Select((value, index) => (value, index)))
            {
                if (app.Definition.Code == "COMM" && person.EmploymentStatus == "Terminated")
                {
                    continue;
                }
                var account = accounts.First(x => x.PersonId == person.Id && applicationIdByAccount[x] == app.Application.Id);
                // Sólo Gestión Comercial tiene permisos directos respaldados por el escenario SQL.
                // El escenario AD no declara permisos directos que ningún flujo otorga.
                if (app.Definition.Code == "COMM" && (sequence + appIndex) % 31 == 0)
                {
                    accountTechnicalPermissionAssignments.Add(new AccountTechnicalPermissionAssignment
                    {
                        AccountId = account.Id,
                        TechnicalPermissionId = app.Permissions[4].Id,
                        SourceSummary = "DemoDirectAssignment",
                        DesiredState = TechnicalAccessAssignmentStates.Present,
                        ObservedState = TechnicalAccessAssignmentStates.Unknown,
                        GrantedAt = null,
                        LastObservedAt = null,
                        LastVerifiedAt = null
                    });
                }
            }
        }
        accountTechnicalPermissionAssignments = accountTechnicalPermissionAssignments
            .GroupBy(x => new { x.AccountId, x.TechnicalPermissionId })
            .Select(group => group.OrderByDescending(x => x.GrantedAt).First())
            .ToList();

        var accountById = accounts.ToDictionary(x => x.Id);
        var platformCodeById = new[] { technicalPlatform, sqlTechnicalPlatform }
            .ToDictionary(x => x.Id, x => x.Code);
        var technicalPermissionById = appModels.SelectMany(x => x.Permissions).ToDictionary(x => x.Id);
        var applicationCodeById = appModels.ToDictionary(x => x.Application.Id, x => x.Application.Code);
        foreach (var assignment in accountTechnicalPermissionAssignments)
        {
            var account = accountById[assignment.AccountId];
            var permission = technicalPermissionById[assignment.TechnicalPermissionId];
            // El prefijo de presentación no cambia la identidad inicial de la asignación.
            var initialPermissionCode = permission.Code.StartsWith(TestDataScenarioPolicy.ActiveDirectoryPermissionPrefix, StringComparison.Ordinal)
                ? permission.Code[TestDataScenarioPolicy.ActiveDirectoryPermissionPrefix.Length..]
                : permission.Code;
            assignment.PublicId = Pr2TestDataPublicIds.For<AccountTechnicalPermissionAssignment>(
                platformCodeById[account.TechnicalPlatformId],
                account.Username,
                applicationCodeById[permission.BusinessApplicationId],
                initialPermissionCode);
        }

        await AddAndTrackAsync(manifest, accountTechnicalPermissionAssignments, cancellationToken);
        var justifiedPermissionSources = accountTechnicalPermissionAssignments
            .Select(assignment => new AccountTechnicalPermissionAssignmentSource
            {
                AccountTechnicalPermissionAssignmentId = assignment.Id,
                SourceCategory = TechnicalAccessAssignmentSourceCategories.Justification,
                SourceType = TechnicalAccessAssignmentSourceTypes.Manual,
                SourceReference = $"DemoDirect:{assignment.PublicId:D}",
                SourceName = "Asignación directa de prueba",
                Reason = "Permiso directo definido dentro del escenario de prueba.",
                ValidFrom = loadedAt.AddDays(-45),
                ValidUntil = loadedAt.AddDays(45),
                Status = TechnicalAccessAssignmentSourceStatuses.Active
            });
        await AddAndTrackAsync(manifest, justifiedPermissionSources.ToArray(), cancellationToken);
        // Los permisos efectivos de la aplicación AD + SQL viven en la base externa
        // BancoFederalGestionComercial_PR2. El operador prepara esa plataforma mediante el script SQL separado;
        // el instalador de SATAxis no la crea ni la modifica y SATAxis no escribe datos de aplicación en su propia base.

        var adPersonAccounts = accounts
            .Where(account => account.PersonId.HasValue && account.TechnicalPlatformId == technicalPlatform.Id)
            .ToArray();
        await SeedDocumentedLocalScenarioAsync(
            manifest,
            connector,
            laborRoles.ToDictionary(x => x.Code, StringComparer.OrdinalIgnoreCase),
            adPersonAccounts,
            loadedAt,
            progress,
            cancellationToken);
        await SeedDeterministicDynamicQueryFixturesAsync(
            manifest,
            people,
            laborRoles,
            appModels,
            loadedAt,
            cancellationToken);
    }

    private async Task SeedDeterministicDynamicQueryFixturesAsync(
        TestDataManifest manifest,
        IReadOnlyList<Person> people,
        IReadOnlyList<LaborRole> laborRoles,
        IReadOnlyList<AppModel> appModels,
        DateTimeOffset loadedAt,
        CancellationToken cancellationToken
    )
    {
        const string accessGovernancePolicyCode = TestDataPrefix + "ACCESS-GOVERNANCE";
        const string actionGovernancePolicyCode = TestDataPrefix + "ACTION-GOVERNANCE";
        const string reportCode = TestDataPrefix + "REPORT";
        const string sodRuleCode = TestDataPrefix + "SOD-RULE";

        var person = people.Single(x => x.EmployeeNumber == TestDataScenarioPolicy.EmployeeNumber(1));
        var laborRole = laborRoles.Single(x => x.Code == "RLAB_CAJERO");
        var coreApplication = appModels.Single(x => x.Definition.Code == "CORE");
        var notificationApprover = await _db.SysUsers.Where(user => user.Username == TestDataScenarioPolicy.CampaignOwnerUsername).Select(user => user.PublicId).SingleAsync(cancellationToken);

        await AddAndTrackAsync(manifest, new AccessGovernancePolicy
        {
            PublicId = Pr2TestDataPublicIds.For<AccessGovernancePolicy>(accessGovernancePolicyCode),
            Code = accessGovernancePolicyCode,
            Name = "Política global de gobierno de accesos de prueba",
            RequiredApprovalCount = 1,
            ApprovalLevels = [new ApprovalLevelDefinition { UserId = notificationApprover }],
            RequiresEvidence = true,
            AppliesToGrant = true,
            AppliesToRevoke = true,
            MinimumCriticality = "Low",
            Status = "Inactive"
        }, cancellationToken);

        await AddAndTrackAsync(manifest, new ActionGovernancePolicy
        {
            PublicId = Pr2TestDataPublicIds.For<ActionGovernancePolicy>(actionGovernancePolicyCode),
            Code = actionGovernancePolicyCode,
            Name = "Política de acciones de prueba",
            EntityType = nameof(Person),
            OperationType = "RemoveAdditionalLaborRole",
            ExecutionMode = "Governed",
            RequiredApprovalCount = 1,
            ApprovalLevels = [new ApprovalLevelDefinition { UserId = notificationApprover }],
            Status = GovernancePolicyStatuses.Inactive
        }, cancellationToken);

        await AddAndTrackAsync(manifest, new PersonAdditionalLaborRoleAssignment
        {
            PublicId = Pr2TestDataPublicIds.For<PersonAdditionalLaborRoleAssignment>(person.EmployeeNumber, laborRole.Code),
            PersonId = person.Id,
            LaborRoleId = laborRole.Id,
            ValidFrom = loadedAt,
            ValidTo = null,
            AssignmentSource = "TestData",
            AssignmentReason = "Asignación controlada para consultas y ejemplos de API.",
            Status = "Inactive",
            Notes = "Fixture determinístico del escenario empresarial."
        }, cancellationToken);

        await AddAndTrackAsync(manifest, new ReportDefinition
        {
            PublicId = Pr2TestDataPublicIds.For<ReportDefinition>(reportCode),
            Code = reportCode,
            Name = "Reporte de prueba",
            Description = "Definición controlada para consultas y ejemplos de API.",
            Category = "TestData",
            DefaultFormat = "JSON",
            QueryType = "DynamicEntity",
            IsActive = false
        }, cancellationToken);

        await AddAndTrackAsync(manifest, new SoDRule
        {
            PublicId = Pr2TestDataPublicIds.For<SoDRule>(sodRuleCode),
            Code = sodRuleCode,
            Name = "Operación y administración de Core incompatibles",
            Description = "Regla controlada para consultas y ejemplos de API.",
            TechnicalPlatformId = coreApplication.TechnicalPlatform.Id,
            BusinessApplicationId = coreApplication.Application.Id,
            FirstTechnicalRoleId = coreApplication.Roles[1].Id,
            SecondTechnicalRoleId = coreApplication.Roles[3].Id,
            IncompatibilityType = "MutuallyExclusiveRoles",
            DefinitionSource = "TestData",
            Severity = "High",
            RequiresAccessException = true,
            ValidFrom = loadedAt,
            Status = "Inactive"
        }, cancellationToken);
    }

    private async Task SeedEnterpriseAgileScenarioAsync(
        CancellationToken cancellationToken
    )
    {
        await SeedAgileTestDataFromDatabaseAsync(cancellationToken);
    }

    private async Task SeedCampaignAuthorizationUsersAsync(
        TestDataManifest manifest,
        Person campaignOwner,
        Person areaManager,
        Person adminFallbackPerson,
        CancellationToken cancellationToken
    )
    {
        var requiredRoleCodes = AccessAdministrationTestData.BuiltInRoleUsers
            .Select(x => x.RoleCode)
            .Append(SysRoleCodes.Certifier)
            .Append(SysRoleCodes.AreaManager)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        var rolesByCode = await _db.SysRoles
            .Where(x => requiredRoleCodes.Contains(x.Code) && x.IsActive)
            .ToDictionaryAsync(x => x.Code, StringComparer.OrdinalIgnoreCase, cancellationToken);
        var missingRoleCodes = requiredRoleCodes.Where(code => !rolesByCode.ContainsKey(code)).ToArray();
        if (missingRoleCodes.Length > 0)
        {
            throw new InvalidOperationException(
                $"No se pueden crear los usuarios de prueba porque faltan Roles del Sistema activos: {string.Join(", ", missingRoleCodes)}.");
        }

        var changeApprover = AccessAdministrationTestData.CreateChangeApprover(
            Pr2TestDataPublicIds.For<SysRole>(TestDataScenarioPolicy.IndependentAccessApproverRoleCode),
            TestDataScenarioPolicy.IndependentAccessApproverRoleCode);
        await AddAndTrackAsync(manifest, changeApprover, cancellationToken);
        _db.SysRoleResourcePermissions.AddRange(AccessAdministrationTestData.ChangeApproverGrants(changeApprover));
        await _db.SaveChangesAsync(cancellationToken);
        rolesByCode[changeApprover.Code] = changeApprover;

        var ownerUser = await AddCampaignAuthorizationUserAsync(
            manifest,
            TestDataScenarioPolicy.CampaignOwnerUsername,
            campaignOwner.Email,
            campaignOwner.FullName,
            campaignOwner.Id,
            new[] { rolesByCode[SysRoleCodes.Certifier] },
            cancellationToken);
        var areaManagerUser = await AddCampaignAuthorizationUserAsync(
            manifest,
            TestDataScenarioPolicy.AreaManagerUsername,
            areaManager.Email,
            areaManager.FullName,
            areaManager.Id,
            new[] { rolesByCode[SysRoleCodes.AreaManager] },
            cancellationToken);

        foreach (var profile in GetRoleTestUsers())
        {
            await AddCampaignAuthorizationUserAsync(
                manifest,
                profile.Username,
                profile.Email,
                profile.DisplayName,
                personId: null,
                new[] { rolesByCode[profile.RoleCode] },
                cancellationToken);
        }

        var approverGroups = AccessAdministrationTestData.CreateChangeApproverGroups(
            code => Pr2TestDataPublicIds.For<SysGroup>(code));
        await AddAndTrackAsync<SysGroup>(manifest, approverGroups, cancellationToken);
        await AddAndTrackAsync<SysGroupRole>(manifest, approverGroups.Select(group => new SysGroupRole
        {
            SysGroupId = group.Id,
            SysRoleId = changeApprover.Id
        }), cancellationToken);

        var approverUserIds = new[] { ownerUser.Id, areaManagerUser.Id };
        await AddAndTrackAsync<SysUserGroup>(manifest, approverGroups.SelectMany(group => approverUserIds.Select(userId => new SysUserGroup
        {
            SysGroupId = group.Id,
            SysUserId = userId,
            Source = SysGroupSources.Internal
        })), cancellationToken);

        var admin = await _db.SysUsers.IgnoreQueryFilters()
            .FirstOrDefaultAsync(x => x.Username == "admin" && !x.IsDeleted, cancellationToken);
        if (admin is not null)
        {
            admin.PersonId ??= adminFallbackPerson.Id;
            var person = await _db.Persons.SingleAsync(x => x.Id == admin.PersonId, cancellationToken);
            admin.Email = person.Email;
            admin.DisplayName = person.FullName;
            await _db.SaveChangesAsync(cancellationToken);
        }
    }

    private async Task RestoreCampaignAuthorizationCredentialsAsync(CancellationToken cancellationToken)
    {
        var manifest = await LoadManifestAsync(cancellationToken);
        var roleTestUsers = GetRoleTestUsers();
        var requiredRoleCodes = roleTestUsers.Select(x => x.RoleCode).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        var rolesByCode = await _db.SysRoles
            .Where(x => requiredRoleCodes.Contains(x.Code) && x.IsActive)
            .ToDictionaryAsync(x => x.Code, StringComparer.OrdinalIgnoreCase, cancellationToken);
        var missingRoleCodes = requiredRoleCodes.Where(code => !rolesByCode.ContainsKey(code)).ToArray();
        if (missingRoleCodes.Length > 0)
        {
            throw new InvalidOperationException(
                $"No se pueden restaurar los usuarios de prueba porque faltan Roles del Sistema activos: {string.Join(", ", missingRoleCodes)}.");
        }
        if (AccessAdministrationTestData.SynchronizeChangeApprover(
                rolesByCode[TestDataScenarioPolicy.IndependentAccessApproverRoleCode]))
            await _db.SaveChangesAsync(cancellationToken);

        foreach (var profile in roleTestUsers)
        {
            var publicId = Pr2TestDataPublicIds.For<SysUser>(profile.Username);
            var existing = await _db.SysUsers.IgnoreQueryFilters()
                .SingleOrDefaultAsync(x => x.PublicId == publicId, cancellationToken);
            if (existing is not null)
            {
                if (!manifest.Get<SysUser>().Contains(existing.Id))
                    throw new InvalidOperationException($"El Usuario del Sistema {profile.Username} ya existe fuera del set de prueba.");
                continue;
            }

            await AddCampaignAuthorizationUserAsync(
                manifest,
                profile.Username,
                profile.Email,
                profile.DisplayName,
                personId: null,
                new[] { rolesByCode[profile.RoleCode] },
                cancellationToken);
        }

        var userIds = manifest.Get<SysUser>();
        var identities = new[]
            {
                TestDataScenarioPolicy.CampaignOwnerUsername,
                TestDataScenarioPolicy.AreaManagerUsername
            }
            .Concat(roleTestUsers.Select(x => x.Username))
            .Select(username => (PublicId: Pr2TestDataPublicIds.For<SysUser>(username), Username: username))
            .ToArray();

        for (var attempt = 0; ; attempt++)
        {
            // La carga puede compartir filas con inicios de sesión o ediciones.
            // Releer con seguimiento limpio y conservar RowVersion en cada intento.
            _db.ChangeTracker.Clear();
            var changed = false;
            foreach (var identity in identities)
            {
                var user = await _db.SysUsers.SingleOrDefaultAsync(
                    x => userIds.Contains(x.Id) && x.PublicId == identity.PublicId, cancellationToken)
                    ?? throw new InvalidOperationException(
                        $"No se encontró el Usuario del Sistema administrado por el set para {identity.Username}.");
                if (user.Username == identity.Username && !user.MustChangePassword
                    && _passwordHasher.VerifyPassword(TestDataScenarioPolicy.AuthorizationUserPassword, user.PasswordHash))
                    continue;

                user.Username = identity.Username;
                user.PasswordHash = _passwordHasher.HashPassword(TestDataScenarioPolicy.AuthorizationUserPassword);
                user.PasswordMetadata = "PBKDF2-SHA256";
                user.MustChangePassword = false;
                changed = true;
            }

            try
            {
                await _db.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateConcurrencyException) when (attempt < 2)
            {
                // Sólo se repite esta escritura local, sin ejecutar Conectores.
                continue;
            }

            if (changed)
                await WriteAuditAsync("TestDataCredentialsRestored", manifest, cancellationToken,
                    "Se restablecieron los usuarios y las credenciales locales del escenario de prueba.");
            return;
        }
    }

    private async Task<SysUser> AddCampaignAuthorizationUserAsync(
        TestDataManifest manifest,
        string username,
        string email,
        string displayName,
        long? personId,
        IReadOnlyList<SysRole> roles,
        CancellationToken cancellationToken
    )
    {
        var user = new SysUser
        {
            PublicId = Pr2TestDataPublicIds.For<SysUser>(username),
            Username = username,
            Email = email,
            DisplayName = displayName,
            PasswordHash = _passwordHasher.HashPassword(TestDataScenarioPolicy.AuthorizationUserPassword),
            PasswordMetadata = "PBKDF2-SHA256",
            UserType = SysUserTypes.Internal,
            AuthenticationSource = SysAuthenticationSources.Internal,
            IsActive = true,
            MustChangePassword = false,
            PersonId = personId
        };
        var retained = await _db.SysUsers.IgnoreQueryFilters().SingleOrDefaultAsync(x => x.PublicId == user.PublicId, cancellationToken);
        if (retained is null) await AddAndTrackAsync(manifest, user, cancellationToken);
        else
        {
            if (!retained.IsDeleted || retained.IsActive || retained.PersonId.HasValue || retained.Username != username)
                throw new InvalidOperationException("El Usuario del escenario ya existe y no corresponde a un destinatario histórico retirado.");
            try
            {
                await SataxisEfTransaction.ExecuteAsync(_db, async ct =>
                {
                    _db.Entry(retained).CurrentValues.SetValues(new { user.Email, user.DisplayName, user.PasswordHash, user.PasswordMetadata,
                        user.UserType, user.AuthenticationSource, user.IsActive, user.MustChangePassword, user.PersonId, IsDeleted = false });
                    await _db.SaveChangesAsync(ct);
                    manifest.Add(retained);
                    await PersistManifestOnlyAsync(manifest, ct);
                }, cancellationToken, retryOperation: false);
            }
            catch
            {
                manifest.Remove<SysUser>(retained.Id);
                _db.Entry(retained).State = EntityState.Detached;
                DetachPendingManifestParameter();
                throw;
            }
            user = retained;
        }
        foreach (var role in roles)
        {
            await AddAndTrackAsync(manifest, new SysUserRole
            {
                SysUserId = user.Id,
                SysRoleId = role.Id
            }, cancellationToken);
        }

        return user;
    }

    private static SystemRoleTestUser[] GetRoleTestUsers() =>
    [
        .. AccessAdministrationTestData.BuiltInRoleUsers,
        AccessAdministrationTestData.CreateChangeApproverUser(TestDataScenarioPolicy.IndependentAccessApproverRoleCode)
    ];

    private static PermissionImplementation BuildPermissionImplementation(
        AppDefinition definition,
        string permissionCode
    )
    {
        var normalized = permissionCode.ToUpperInvariant();
        return definition.Code switch
        {
            "CORE" => new PermissionImplementation(
                "Active Directory group membership",
                "ActiveDirectory",
                "AdGroupMembership",
                "ActiveDirectoryConnector",
                null,
                $"GG_SATAXIS_CORE_{normalized}_PR2",
                "SamAccountName",
                $"AD:GROUPS:GG_SATAXIS_CORE_{normalized}_PR2",
                "Agregar a la cuenta al grupo de Active Directory que habilita el permiso del Core Bancario.",
                "Add-ADGroupMember -Identity '{{permissionExternalReference}}' -Members '{{samAccountName}}'",
                "Remove-ADGroupMember -Identity '{{permissionExternalReference}}' -Members '{{samAccountName}}' -Confirm:$false",
                "Get-ADGroupMember -Identity '{{permissionExternalReference}}' | Where-Object SamAccountName -eq '{{samAccountName}}'",
                "if ('{{operation}}' -eq 'Grant') { Remove-ADGroupMember -Identity '{{permissionExternalReference}}' -Members '{{samAccountName}}' -Confirm:$false } else { Add-ADGroupMember -Identity '{{permissionExternalReference}}' -Members '{{samAccountName}}' }"),
            "COMM" => BuildSqlPermissionImplementation(normalized),
            "SAPFI" => new PermissionImplementation(
                "SAP PFCG role/profile assignment",
                "SapAbap",
                "SapRoleProfile",
                "SapConnector",
                $"PFCG:Z_BFD_FI_{normalized}",
                $"Z_BFD_FI_{normalized}",
                "SapElementName",
                $"SAP:Z_BFD_FI_{normalized}",
                "Asignar el rol PFCG correspondiente mediante el conector SAP autorizado.",
                "BAPI_USER_ACTGROUPS_ASSIGN USERNAME='{{username}}' ACTIVITYGROUPS='{{permissionExternalReference}}'",
                "BAPI_USER_ACTGROUPS_DELETE USERNAME='{{username}}' ACTIVITYGROUPS='{{permissionExternalReference}}'",
                "BAPI_USER_ACTGROUPS_GET_DETAIL USERNAME='{{username}}' EXPECTED='{{permissionExternalReference}}'",
                "ROLLBACK_FROM_EVIDENCE USERNAME='{{username}}' ROLE='{{permissionExternalReference}}' OPERATION='{{operation}}'"),
            _ => new PermissionImplementation(
                "REST API permission-set assignment",
                "GenericRestApi",
                "PermissionSetAssignment",
                "RestApiConnector",
                $"/api/v1/users/{{{{username}}}}/permissionsets/BFD_CRM_{normalized}",
                $"BFD_CRM_{normalized}",
                "PermissionSetCode",
                $"REST:BFD_CRM_{normalized}",
                "Asignar el permission set del CRM mediante la API de gobierno de la aplicación.",
                $"POST /api/v1/users/{{{{username}}}}/permissionsets/BFD_CRM_{normalized}",
                $"DELETE /api/v1/users/{{{{username}}}}/permissionsets/BFD_CRM_{normalized}",
                $"GET /api/v1/users/{{{{username}}}}/permissionsets/BFD_CRM_{normalized}",
                $"POST /api/v1/rollback/users/{{{{username}}}}/permissionsets/BFD_CRM_{normalized}?operation={{{{operation}}}}")
        };
    }

    private static PermissionImplementation BuildSqlPermissionImplementation(
        string permissionCode
    )
    {
        var roleCode = $"SATAXIS_COMM_{permissionCode}_PR2";
        return BuildSqlEntitlementTablePermission(
            roleCode,
            $"Administra el permiso {permissionCode} en la aplicación externa Gestión Comercial mediante consultas y sentencias SQL directas. " +
            "La consulta, el alta, la baja y la validación se ejecutan en BancoFederalGestionComercial_PR2.seguridad.AccesosUsuarios.");
    }

    private static PermissionImplementation BuildSqlEntitlementTablePermission(
        string roleCode,
        string description
    )
    {
        var mechanism = EnterpriseSqlAccessMechanism("Automatic");
        string Command(string operation) => mechanism.Operations.Single(x => x.OperationType == operation).CommandTemplate ?? string.Empty;
        return new PermissionImplementation(
            "Tabla de autorizaciones de aplicación externa", "SqlServer", "SqlEntitlementTable", "SqlConnector",
            string.Empty, roleCode, "SqlEntitlementTable", $"SQLTABLE:seguridad.AccesosUsuarios:{roleCode}", description,
            Command("Grant"), Command("Revoke"), Command("Verify"), string.Empty);
    }

    private static ConnectorAccessMechanismConfiguration EnterpriseSqlAccessMechanism(string mode) => new()
    {
        Id = Guid.Parse("6f50b563-1c10-4c69-8cb5-a6c4f9ef98a4"), Name = "Autorizaciones de Gestión Comercial",
        Kind = "SqlEntitlementTable", Schema = "seguridad", Table = "AccesosUsuarios", AccountColumn = "UserName",
        AccessColumn = "PermissionCode", ApplicationColumn = "ApplicationCode",
        ActiveValue = "", RevokedValue = "",
        AccessQuery = EnterpriseSqlInventoryQuery(false), ScopedAccessQuery = EnterpriseSqlInventoryQuery(true),
        Operations = new[] { "Query", "Grant", "Revoke", "Verify", "Rollback" }.Select(operation => new ConnectorAccessMechanismOperation
        {
            OperationType = operation, ExecutionMode = operation == "Rollback" ? "Unavailable" : mode,
            TimeoutSeconds = 90, MaxRetries = 0,
            CommandTemplate = operation switch
            {
                "Query" or "Verify" => "SELECT CAST(CASE WHEN EXISTS (SELECT 1 FROM seguridad.AccesosUsuarios WHERE UserName=@ResolvedAccountName AND ApplicationCode=@ExternalApplicationIdentifier AND PermissionCode=@ResourceExternalReference AND Status IN (N'Active',N'Activo',N'Enabled')) THEN 1 ELSE 0 END AS bit);",
                "Grant" => """
                    DECLARE @AccountName nvarchar(256) = LTRIM(RTRIM(@ResolvedAccountName));
                    DECLARE @AccessApplication nvarchar(128) = LTRIM(RTRIM(@ExternalApplicationIdentifier));
                    DECLARE @AccessPermission nvarchar(512) = LTRIM(RTRIM(@ResourceExternalReference));
                    IF NULLIF(@AccountName, N'') IS NULL OR NULLIF(@AccessApplication, N'') IS NULL OR NULLIF(@AccessPermission, N'') IS NULL
                        THROW 51001, N'Usuario, aplicación y permiso son obligatorios.', 1;

                    MERGE seguridad.AccesosUsuarios WITH (HOLDLOCK) AS target
                    USING (SELECT @AccountName AS UserName, @AccessApplication AS ApplicationCode, @AccessPermission AS PermissionCode) AS source
                       ON target.UserName = source.UserName
                      AND target.ApplicationCode = source.ApplicationCode
                      AND target.PermissionCode = source.PermissionCode
                    WHEN MATCHED THEN
                        UPDATE SET Status = N'Active',
                                   ValidFrom = CASE WHEN target.Status = N'Active' THEN target.ValidFrom ELSE SYSUTCDATETIME() END,
                                   ValidTo = NULL,
                                   UpdatedAt = SYSUTCDATETIME(),
                                   UpdatedBy = COALESCE(NULLIF(LTRIM(RTRIM(@UpdatedBy)), N''), N'SATAxis'),
                                   CorrelationId = @CorrelationId,
                                   EvidenceJson = CONCAT(N'{"operation":"Grant","source":"SATAxis","at":"', CONVERT(nvarchar(33), SYSUTCDATETIME(), 127), N'"}')
                    WHEN NOT MATCHED THEN
                        INSERT (UserName, ApplicationCode, PermissionCode, Status, ValidFrom, ValidTo, UpdatedAt, UpdatedBy, CorrelationId, EvidenceJson)
                        VALUES (source.UserName, source.ApplicationCode, source.PermissionCode, N'Active', SYSUTCDATETIME(), NULL, SYSUTCDATETIME(),
                                COALESCE(NULLIF(LTRIM(RTRIM(@UpdatedBy)), N''), N'SATAxis'), @CorrelationId,
                                CONCAT(N'{"operation":"Grant","source":"SATAxis","at":"', CONVERT(nvarchar(33), SYSUTCDATETIME(), 127), N'"}'));
                    """,
                "Revoke" => """
                    DECLARE @AccountName nvarchar(256) = LTRIM(RTRIM(@ResolvedAccountName));
                    DECLARE @AccessApplication nvarchar(128) = LTRIM(RTRIM(@ExternalApplicationIdentifier));
                    DECLARE @AccessPermission nvarchar(512) = LTRIM(RTRIM(@ResourceExternalReference));
                    IF NULLIF(@AccountName, N'') IS NULL OR NULLIF(@AccessApplication, N'') IS NULL OR NULLIF(@AccessPermission, N'') IS NULL
                        THROW 51001, N'Usuario, aplicación y permiso son obligatorios.', 1;

                    UPDATE seguridad.AccesosUsuarios
                       SET Status = N'Revoked',
                           ValidTo = SYSUTCDATETIME(),
                           UpdatedAt = SYSUTCDATETIME(),
                           UpdatedBy = COALESCE(NULLIF(LTRIM(RTRIM(@UpdatedBy)), N''), N'SATAxis'),
                           CorrelationId = @CorrelationId,
                           EvidenceJson = CONCAT(N'{"operation":"Revoke","source":"SATAxis","at":"', CONVERT(nvarchar(33), SYSUTCDATETIME(), 127), N'"}')
                     WHERE UserName = @AccountName
                       AND ApplicationCode = @AccessApplication
                       AND PermissionCode = @AccessPermission;
                    """,
                _ => null
            }
        }).ToArray()
    };

    private static string EnterpriseSqlInventoryQuery(bool scoped)
    {
        var filter = scoped ? " AND UserName IN ({{SATAxisExternalAccountIdParameters}})" : string.Empty;
        return $"SELECT UserName, UserName AS ExternalAccountId, ApplicationCode, PermissionCode AS AccessCode FROM seguridad.AccesosUsuarios WHERE Status IN (N'Active',N'Activo',N'Enabled'){filter} ORDER BY UserName, PermissionCode";
    }

    private static OrganizationUnitType OrganizationUnitType(
        Company company,
        string code,
        string name
    )
    {
        return new()
        {
            PublicId = Pr2TestDataPublicIds.For<OrganizationUnitType>(company.Code, code),
            CompanyId = company.Id,
            Code = code,
            Name = name,
            Status = "Active"
        };
    }

    private static OrganizationUnit OrganizationUnit(
        Company company,
        long organizationUnitTypeId,
        string code,
        string name,
        long? parentOrganizationUnitId = null,
        string? description = null
    )
    {
        return new()
        {
            PublicId = Pr2TestDataPublicIds.For<OrganizationUnit>(company.Code, code),
            CompanyId = company.Id,
            OrganizationUnitTypeId = organizationUnitTypeId,
            Code = code,
            Name = name,
            ParentOrganizationUnitId = parentOrganizationUnitId,
            Description = description ?? string.Empty,
            Status = "Active"
        };
    }

    private static Position Position(
        string code,
        string name,
        string criticality
    )
    {
        return new()
        {
            PublicId = Pr2TestDataPublicIds.For<Position>(code),
            Code = code,
            Name = name,
            Description = $"Posición laboral {name}.",
            Criticality = criticality
        };
    }

    private static LaborRole LaborRole(
        string code,
        string name,
        string criticality
    )
    {
        return new()
        {
            PublicId = Pr2TestDataPublicIds.For<LaborRole>(code),
            Code = code,
            Name = name,
            Description = $"Función laboral {name}.",
            Criticality = criticality
        };
    }

    private static PositionLaborRole PositionLaborRoleLink(
        Position position,
        LaborRole laborRole
    )
    {
        return new()
    {
        PublicId = Pr2TestDataPublicIds.For<PositionLaborRole>(position.Code, laborRole.Code),
        PositionId = position.Id,
        LaborRoleId = laborRole.Id,
        Status = "Active"
    };
    }

    private static LaborRoleTechnicalRoleRequirement ExpectedLaborRole(
        LaborRole laborRole,
        TechnicalRole role,
        AppModel _
    )
    {
        return new()
        {
            LaborRoleId = laborRole.Id,
            TechnicalRoleId = role.Id
        };
    }

    private static LaborRoleTechnicalPermissionRequirement ExpectedLaborPermission(
        LaborRole laborRole,
        TechnicalPermission permission,
        AppModel _
    )
    {
        return new()
        {
            LaborRoleId = laborRole.Id,
            TechnicalPermissionId = permission.Id
        };
    }
    private sealed record PermissionImplementation(
        string MechanismLabel,
        string PlatformType,
        string ActionType,
        string ExecutorType,
        string? TargetObject,
        string ExternalReference,
        string ExternalReferenceType,
        string RemediationKey,
        string Description,
        string GrantCommandTemplate,
        string RevokeCommandTemplate,
        string VerificationCommandTemplate,
        string RollbackCommandTemplate
    );
    private sealed record BranchDefinition(
        int Number,
        string Name,
        string City,
        string Region
    );
    private sealed record BranchPositionDefinition(
        string Code,
        string Name,
        string Criticality,
        int StaffPerBranch
    );

}
