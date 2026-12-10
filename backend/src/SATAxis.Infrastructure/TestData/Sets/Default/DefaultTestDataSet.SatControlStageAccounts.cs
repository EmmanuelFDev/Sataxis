using SATAxis.Infrastructure.Services;
using SATAxis.Application.TestData.Sets.Default;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.TestData;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.TestData.Sets.Default;

public sealed partial class DefaultTestDataSet
{
    private const string SatControlStageAccountDomain = "nova";

    // Puestos y perfiles acordados para las once personas de SAT. SOBRE-SAT
    // acredita funciones por sobre; los perfiles globales son la inferencia aprobada.
    private static readonly (string Unit, string Position, string Name, string Criticality, string Profile)[] SatControlStagePositions =
    [
        ("GER-SEC", "MGR-SEC", "Gerente Seguridad y Compliance", "High", "3"),
        ("DEPT-SEC", "LEAD-CYBER", "Líder Ciberseguridad", "High", "3"),
        ("DEPT-IAM", "SPEC-IAM", "Especialista Identidades y Accesos Privilegiados", "High", "3"),
        ("DEPT-IAM", "ANL-IAM", "Analista Identidades y Accesos Privilegiados", "Medium", "4"),
        ("AREA-FRAUD", "LEAD-FRAUD", "Líder Prevención de Fraudes", "High", "4"),
        ("AREA-FRAUD", "SPEC-FRAUD", "Especialista Prevención de Fraudes", "High", "4"),
        ("GER-ADMIN-COST", "MGR-ADMIN-COST", "Gerente Administración y Costos", "High", "4"),
        ("SECT-NET", "TECH-ANL-NET", "Analista Técnico Redes", "Medium", "1"),
        ("DEPT-DEV", "MGR-APP", "Gerente Aplicaciones", "High", "1"),
        ("AREA-APP-GENERAL", "LEAD-APP-GENERAL", "Líder Aplicaciones Generales", "High", "1"),
        ("SECT-AUD-SYS", "SPEC-AUD-SYS", "Especialista Auditoría de Sistemas", "High", "2")
    ];

    private async Task SeedSatControlStageAccountsAsync(
        TestDataManifest manifest, TechnicalPlatform platform, BusinessApplication application,
        Connector connector, IReadOnlyDictionary<string, TechnicalPermission> permissions,
        CancellationToken cancellationToken)
    {
        var commonRoleId = await _db.LaborRoles.Where(x => x.Code == "RLAB_GENERICO")
            .Select(x => x.Id).SingleAsync(cancellationToken);
        var auditRoleId = await _db.LaborRoles.Where(x => x.Code == TestDataPrefix + "LR-AUDITOR")
            .Select(x => x.Id).SingleAsync(cancellationToken);
        var route = await _db.BusinessApplicationConnectors.SingleAsync(x =>
            x.BusinessApplicationId == application.Id && x.ConnectorId == connector.Id, cancellationToken);
        var usernames = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var definition in SatControlStagePositions.OrderBy(x => x.Unit).ThenBy(x => x.Position))
        {
            var unitCode = TestDataPrefix + definition.Unit;
            var positionCode = TestDataPrefix + "POS-" + definition.Position;
            var pair = await _db.OrganizationUnitPositions.SingleAsync(x =>
                x.OrganizationUnit!.Code == unitCode && x.Position!.Code == positionCode, cancellationToken);
            var assignment = await _db.PersonOrganizationalAssignments.Include(x => x.Person)
                .SingleAsync(x => x.OrganizationUnitPositionId == pair.Id && x.IsPrimary && x.ValidTo == null,
                    cancellationToken);
            var person = assignment.Person!;
            var roleCode = TestDataPrefix + "LR-" + definition.Position;
            var role = await _db.LaborRoles.SingleAsync(x => x.Code == roleCode, cancellationToken);
            // Los roles propios de SAT conservan sus dos permisos comunes; no heredan
            // futuras ampliaciones del Rol Genérico de las demás Posiciones.
            var sourceRoleIds = definition.Profile == "2" ? new[] { auditRoleId } : Array.Empty<long>();
            var technicalRoleIds = await _db.LaborRoleTechnicalRoleRequirements
                .Where(x => sourceRoleIds.Contains(x.LaborRoleId)).Select(x => x.TechnicalRoleId)
                .Distinct().ToArrayAsync(cancellationToken);
            var permissionIds = await _db.LaborRoleTechnicalPermissionRequirements
                .Where(x => sourceRoleIds.Contains(x.LaborRoleId)).Select(x => x.TechnicalPermissionId)
                .ToListAsync(cancellationToken);
            permissionIds.AddRange(await _db.TechnicalPermissions
                .Where(x => x.Code == "AD - GrupoGenerico1" || x.Code == "AD - GrupoGenerico2")
                .Select(x => x.Id).ToArrayAsync(cancellationToken));
            permissionIds.Add(permissions[definition.Profile].Id);
            await AddAndTrackAsync(manifest, technicalRoleIds.Select(id => new LaborRoleTechnicalRoleRequirement
            {
                LaborRoleId = role.Id, TechnicalRoleId = id
            }), cancellationToken);
            await AddAndTrackAsync(manifest, permissionIds.Distinct().Select(id => new LaborRoleTechnicalPermissionRequirement
            {
                LaborRoleId = role.Id, TechnicalPermissionId = id
            }), cancellationToken);

            var stem = TestDataScenarioPolicy.UsernameStem(person.FirstName, person.LastName);
            usernames.TryGetValue(stem, out var previousOccurrence);
            usernames[stem] = previousOccurrence + 1;
            var username = SatControlStageAccountDomain + "\\" + TestDataScenarioPolicy.UniqueDirectoryUsername(
                person.FirstName, person.LastName, previousOccurrence + 1);
            var account = new Account
            {
                PublicId = TestDataPublicIds.For<Account>(platform.Code, username),
                PersonId = person.Id,
                TechnicalPlatformId = platform.Id,
                Username = username + TestDataScenarioPolicy.AccountUsernameSuffix,
                Domain = SatControlStageAccountDomain,
                AccountType = "Named",
                Status = "Active",
                IsPrivileged = definition.Profile is "3" or "4",
                Source = "TestData",
                Notes = "Cuenta receptora del escenario. Su existencia y perfil en SATCS requieren una lectura del conector."
            };
            await AddAndTrackAsync(manifest, account, cancellationToken);
            var relation = new AccountTechnicalConnection
            {
                AccountId = account.Id,
                TechnicalConnectionId = connector.TechnicalConnectionId,
                ConnectorId = connector.Id,
                ResolutionStatus = "PendingResolution",
                ObservedStatus = null,
                Source = "TestData"
            };
            await AddAndTrackAsync(manifest, relation, cancellationToken);
            await AddAndTrackAsync(manifest, new ApplicationConnectorAccountRecipient
            {
                PersonId = person.Id,
                BusinessApplicationConnectorId = route.Id,
                AccountTechnicalConnectionId = relation.Id,
                SelectionSource = "Manual",
                Status = "Active"
            }, cancellationToken);
        }
    }
}
