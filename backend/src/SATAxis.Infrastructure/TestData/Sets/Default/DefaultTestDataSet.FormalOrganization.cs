using SATAxis.Infrastructure.Services;
using SATAxis.Application.TestData.Sets.Default;
using SATAxis.Application.TestData;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.TestData.Sets.Default;

public sealed partial class DefaultTestDataSet
{
    // Sequence identifica el legajo determinístico del escenario, nunca una clave de base de datos.
    // Las titularidades se declaran una vez; no se repiten mediante un ciclo de puestos.
    private static readonly (int Sequence, string Unit, string Position)[] FormalOrganizationAssignments =
    [
        (25, "OU-RISK", "DIRECTOR"),
        (37, "GER-SEC", "MGR-SEC"),
        (193, "DEPT-SEC", "LEAD-CYBER"),
        (14, "DEPT-IAM", "RESPONSABLE"),
        (27, "DEPT-IAM", "SPEC-IAM"),
        (15, "DEPT-IAM", "ANL-IAM"),
        (26, "DEPT-SEC-ARCH", "RESPONSABLE"),
        (39, "DEPT-SEC-ARCH", "ANALISTA"),
        (38, "DEPT-THREAT", "RESPONSABLE"),
        (195, "DEPT-THREAT", "ANALISTA"),
        (194, "DEPT-INCIDENT", "RESPONSABLE"),
        (33, "DEPT-INCIDENT", "ANALISTA"),
        (188, "AREA-FRAUD", "LEAD-FRAUD"),
        (32, "AREA-FRAUD", "SPEC-FRAUD"),
        (34, "OU-TECH", "DIRECTOR"),
        (190, "AREA-ENG", "GERENTE"),
        (30, "DEPT-INFRA", "LIDER"),
        (23, "SECT-NET", "TECH-ANL-NET"),
        (186, "DEPT-DEV", "MGR-APP"),
        (35, "AREA-APP-GENERAL", "LEAD-APP-GENERAL"),
        (28, "OU-ADMIN", "DIRECTOR"),
        (40, "GER-ADMIN-COST", "MGR-ADMIN-COST"),
        (24, "SECT-AUD-SYS", "SPEC-AUD-SYS")
    ];

    private async Task SeedFormalOrganizationUnitsAsync(
        TestDataManifest manifest, Company company, IDictionary<string, OrganizationUnit> units,
        long directionTypeId, long managementTypeId, long areaTypeId, long departmentTypeId,
        long sectorTypeId, CancellationToken cancellationToken)
    {
        (string Code, string Name, long Type, string? Parent)[] definitions =
        [
            ("AREA-FRAUD", "Prevención de Fraudes", areaTypeId, "GER-SEC"),
            ("DEPT-SEC-ARCH", "Arquitectura de Seguridad", departmentTypeId, "DEPT-SEC"),
            ("DEPT-THREAT", "Amenazas y Vulnerabilidades", departmentTypeId, "DEPT-SEC"),
            ("DEPT-INCIDENT", "Monitoreo y Respuesta a Incidentes", departmentTypeId, "DEPT-SEC"),
            ("SECT-AUD-SYS", "Auditoría de Sistemas", sectorTypeId, "DEPT-AUD"),
            ("DEPT-INFRA", "Infraestructura", departmentTypeId, "AREA-ENG"),
            ("SECT-NET", "Redes", sectorTypeId, "DEPT-INFRA"),
            ("AREA-APP-GENERAL", "Aplicaciones Generales", areaTypeId, "DEPT-DEV"),
            ("OU-ADMIN", "Dirección de Administración", directionTypeId, null),
            ("GER-ADMIN-COST", "Gerencia de Administración y Costos", managementTypeId, "OU-ADMIN")
        ];
        foreach (var definition in definitions)
        {
            var unit = OrganizationUnit(company, definition.Type, TestDataPrefix + definition.Code,
                definition.Name, definition.Parent is null ? null : units[TestDataPrefix + definition.Parent].Id);
            await AddAndTrackAsync(manifest, unit, cancellationToken);
            units.Add(unit.Code, unit);
        }
    }

    private static void ApplyFormalOrganizationLeadership(
        IReadOnlyList<Person> people, IReadOnlyDictionary<string, OrganizationUnit> units)
    {
        var byEmployeeNumber = people.ToDictionary(x => x.EmployeeNumber);
        Person PersonFor(int sequence) => byEmployeeNumber[TestDataScenarioPolicy.EmployeeNumber(sequence)];
        (string Unit, int Sequence)[] owners =
        [
            ("OU-RISK", 25), ("GER-SEC", 37), ("DEPT-SEC", 193), ("DEPT-IAM", 14),
            ("DEPT-SEC-ARCH", 26), ("DEPT-THREAT", 38), ("DEPT-INCIDENT", 194),
            ("AREA-FRAUD", 188), ("OU-TECH", 34), ("AREA-ENG", 190), ("DEPT-INFRA", 30),
            ("SECT-NET", 23), ("DEPT-DEV", 186), ("AREA-APP-GENERAL", 35), ("OU-ADMIN", 28),
            ("GER-ADMIN-COST", 40), ("SECT-AUD-SYS", 24), ("DEPT-AUD", 36),
            ("DEPT-DATA", 22), ("DEPT-ACC", 16), ("DEPT-TRE", 17), ("DEPT-CORE", 18),
            ("DEPT-OPS", 19), ("DEPT-CRM", 20), ("DEPT-SALES", 21)
        ];
        foreach (var (unit, sequence) in owners)
            units[TestDataPrefix + unit].ResponsiblePersonId = PersonFor(sequence).Id;
    }
}
