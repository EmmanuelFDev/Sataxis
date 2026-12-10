using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Domain.Common;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Batch;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class AssignedDeletionGuardsEvents194SqlTests
{
    public static IEnumerable<object[]> Variants194()
    {
        foreach (var kind in new[] { "Person", "OrganizationUnitType", "OrganizationUnit", "Position", "LaborRole",
                     "BusinessApplication", "TechnicalPlatform", "TechnicalConnection", "Connector", "Account", "TechnicalRole", "TechnicalPermission" })
            foreach (var governed in new[] { false, true }) yield return [kind, governed];
    }

    [LiveSqlServerTheory, MemberData(nameof(Variants194)), Trait("Category", "LiveConnector")]
    public async Task AssignedDeletionGuardEvent194RejectsLiveDependenciesWithoutInventingAnAppliedFactOrWork(string kind, bool governed)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var setup = fixture.CreateContext();
        var requester = new SysUser { Username = "baja194", Email = "baja194@example.invalid", IsActive = true };
        var systemRole = new SysRole { Code = SysRoleCodes.SuperAdministrator, Name = "Administrador", IsActive = true };
        var focus = new Person { EmployeeNumber = "VIGENTE194", FirstName = "Persona", LastName = "Asignada" };
        var other = new Person { EmployeeNumber = "AJENA-GUARDA194", FirstName = "Persona", LastName = "Ajena" };
        var unitType = new OrganizationUnitType { Code = "TIPO-GUARDA194", Name = "Tipo con Unidad" };
        var position = new Position { Code = "POS-GUARDA194", Name = "Posición asignada" };
        setup.AddRange(requester, systemRole, focus, other, unitType, position); await setup.SaveChangesAsync();
        setup.Add(new SysUserRole { SysUserId = requester.Id, SysRoleId = systemRole.Id });
        await AssignedCatalogEvent194Sql.SeedAccessAsync(setup, focus, other);
        if (kind == "TechnicalRole")
        {
            var technicalRole = new TechnicalRole { Code = "ROL-GUARDA194", Name = "Rol requerido por una asignación",
                BusinessApplicationId = await setup.BusinessApplications.Select(x => x.Id).SingleAsync(),
                ConnectorId = await setup.Connectors.Select(x => x.Id).SingleAsync(),
                TechnicalAccessResourceId = await setup.TechnicalPermissions.Where(x => x.Code == "COMPARTIDO194").Select(x => x.TechnicalAccessResourceId).SingleAsync(),
                MaterializationMode = TechnicalRoleMaterializationModes.PlatformEntitlement, DefaultTargetScope = TechnicalRoleOperationTargetScopes.RoleOnly };
            setup.Add(technicalRole); await setup.SaveChangesAsync();
            setup.Add(new LaborRoleTechnicalRoleRequirement { LaborRoleId = await setup.LaborRoles.Where(x => x.Code == "OTRA-FUENTE194").Select(x => x.Id).SingleAsync(),
                TechnicalRoleId = technicalRole.Id });
            await setup.SaveChangesAsync();
        }
        var unit = new OrganizationUnit { Code = "UNIDAD-GUARDA194", Name = "Unidad asignada", OrganizationUnitTypeId = unitType.Id };
        setup.Add(unit); await setup.SaveChangesAsync();
        var pair = new OrganizationUnitPosition { OrganizationUnitId = unit.Id, PositionId = position.Id };
        setup.Add(pair); await setup.SaveChangesAsync();
        setup.Add(new PersonOrganizationalAssignment { PersonId = focus.Id, OrganizationUnitPositionId = pair.Id,
            IsPrimary = true, ValidFrom = DateTimeOffset.UtcNow.AddDays(-1) });
        await setup.SaveChangesAsync(); await AssignedCatalogEvent194Sql.PoliciesAsync(setup, kind, governed);
        var actor = new Actor(requester); await using var db = new SataxisDbContext(fixture.Options, actor);
        var actions = new AccessChangeTaskApplicationService(db, actor, audit: PartialUpdateSqlFixture.Audit(db));
        var formal = new FormalOrganizationLifecycleService(db, PartialUpdateSqlFixture.Audit(db), null!, actions);
        var accounts = new ApplicationConnectorAccountRecipientAccessService(db, new EffectiveAccessCalculationService(db),
            new AccessGovernancePolicyService(db), PartialUpdateSqlFixture.Audit(db), modelTasks: actions);
        var technical = new TechnicalCatalogLifecycleService(db, PartialUpdateSqlFixture.Audit(db), actions,
            new AccessImpactPopulationQuery(db), accounts);
        PublicEntity target = kind switch
        {
            "Person" => await db.Persons.SingleAsync(x => x.Id == focus.Id),
            "OrganizationUnitType" => await db.OrganizationUnitTypes.SingleAsync(),
            "OrganizationUnit" => await db.OrganizationUnits.SingleAsync(),
            "Position" => await db.Positions.SingleAsync(),
            "LaborRole" => await db.LaborRoles.SingleAsync(x => x.Code == "OTRA-FUENTE194"),
            "BusinessApplication" => await db.BusinessApplications.SingleAsync(),
            "TechnicalPlatform" => await db.TechnicalPlatforms.SingleAsync(),
            "TechnicalConnection" => await db.TechnicalConnections.SingleAsync(),
            "Connector" => await db.Connectors.SingleAsync(),
            "TechnicalRole" => await db.TechnicalRoles.SingleAsync(),
            "TechnicalPermission" => await db.TechnicalPermissions.SingleAsync(x => x.Code == "COMPARTIDO194"),
            _ => await db.Accounts.SingleAsync(x => x.PersonId == focus.Id)
        };
        var entry = db.Entry(target); var version = entry.Property<byte[]>(nameof(Person.RowVersion)).CurrentValue.ToArray();
        var id = entry.Property<Guid>(nameof(Person.PublicId)).CurrentValue;
        Assert.Empty(await db.NotificationOccurrences.ToArrayAsync()); Assert.Empty(await db.ExecutionQueueItems.ToArrayAsync());
        var response = kind switch
        {
            "Person" => await formal.DeletePersonAsync(id, operationReason: "Baja con relaciones vigentes",
                linkedUserAction: ExecutionOperationTypes.Deactivate, canManageLinkedUser: true, actor: requester.PublicId),
            "OrganizationUnitType" => await formal.DeleteOrganizationUnitTypeAsync(id, operationReason: "Baja con Unidad vigente"),
            "OrganizationUnit" => await formal.DeleteOrganizationUnitAsync(id, operationReason: "Baja con asignación vigente"),
            "Position" => await formal.DeletePositionAsync(id, operationReason: "Baja con asignación vigente"),
            "LaborRole" => await formal.DeleteLaborRoleAsync(id, operationReason: "Baja con asignación vigente"),
            "BusinessApplication" => await technical.DeleteBusinessApplicationAsync(id, operationReason: "Baja con destinos vigentes"),
            "TechnicalPlatform" => await technical.DeleteTechnicalPlatformAsync(id, operationReason: "Baja con Conexión vigente"),
            "TechnicalConnection" => await technical.DeleteTechnicalConnectionAsync(id, operationReason: "Baja con Conector vigente"),
            "Connector" => await technical.DeleteConnectorAsync(id, operationReason: "Baja con receptores vigentes"),
            "TechnicalRole" => await technical.DeleteTechnicalRoleAsync(id, operationReason: "Baja de Rol requerido por Personas"),
            "TechnicalPermission" => await technical.DeleteTechnicalPermissionAsync(id, operationReason: "Baja de Permiso requerido por Personas"),
            _ => await accounts.DeleteAccountAsync(focus.PublicId, id, new("Baja de Cuenta receptora activa"))
        };
        Assert.True(response.Status == UseCaseHttpStatus.Conflict, JsonSerializer.Serialize(new { kind, response }));
        await entry.ReloadAsync();
        Assert.Equal(version, entry.Property<byte[]>(nameof(Person.RowVersion)).CurrentValue);
        Assert.False(entry.Property<bool>(nameof(Person.IsDeleted)).CurrentValue);
        Assert.Empty(await db.ExecutionQueueItems.ToArrayAsync()); Assert.Empty(await db.AccessChangeEntitySnapshots.ToArrayAsync());
        Assert.Empty(await db.AccessRemediationTasks.ToArrayAsync()); Assert.Empty(await db.NotificationOccurrences.ToArrayAsync());
        Assert.Empty(await db.UserNotifications.ToArrayAsync());
        Assert.True(await db.PersonOrganizationalAssignments.AnyAsync(x => x.PersonId == focus.Id && x.OrganizationUnitPositionId == pair.Id));
        Assert.True(await db.PersonAdditionalLaborRoleAssignments.AnyAsync(x => x.PersonId == focus.Id));
        Assert.True(await db.Accounts.AnyAsync(x => x.PersonId == focus.Id && x.Status == "Active"));
        Assert.True(await db.SysUsers.AnyAsync(x => x.PersonId == focus.Id && x.IsActive));
    }

    private sealed class Actor(SysUser user) : ICurrentSysUserService
    {
        public long? SysUserId => user.Id; public Guid? SysUserPublicId => user.PublicId;
        public string Username => user.Username; public IReadOnlyList<string> Roles => [SysRoleCodes.SuperAdministrator];
        public string IpAddress => "127.0.0.1"; public string UserAgent => "Prueba SQL de dependencias vigentes";
        public string CorrelationId => "bajas-asignadas194"; public string RequestPath => "/api/pruebas"; public string HttpMethod => "DELETE";
    }
}
