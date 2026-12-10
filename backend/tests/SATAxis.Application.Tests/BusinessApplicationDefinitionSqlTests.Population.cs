using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Application.TechnicalAccess;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Batch;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Application.Tests;

public sealed partial class BusinessApplicationDefinitionSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ApplicationDefinitionReconcilesOnlyPeopleAndTargetsFromChangedAccessOrigins()
    {
        await using var fixture = Fixture();
        await fixture.InitializeAsync();
        var connector = await SeedConnectorAsync(fixture);
        await using var db = fixture.CreateContext();
        var (requester, _) = await ActorsAsync(db);
        var original = Request(connector);
        var management = Management(db, requester);
        var definitions = GovernedDefinitions(db, requester);
        var appId = (await definitions.SaveAsync(null, original)).Application.PublicId;
        await ApplyLatestAsync();

        var child = await db.TechnicalRoles.SingleAsync(role => role.Code == "HIJO");
        var existingPermission = await db.TechnicalPermissions.SingleAsync();
        var position = new Position { Code = "OPERADOR", Name = "Operador" };
        var unitType = new OrganizationUnitType { Code = "TIPO", Name = "Tipo de unidad" };
        db.Add(unitType);
        await db.SaveChangesAsync();
        var unitA = new OrganizationUnit { Code = "A", Name = "Unidad A", OrganizationUnitTypeId = unitType.Id };
        var unitB = new OrganizationUnit { Code = "B", Name = "Unidad B", OrganizationUnitTypeId = unitType.Id };
        var personA = new Person { EmployeeNumber = "EMP-A", FirstName = "Persona", LastName = "A", EmploymentStatus = "Active" };
        var personB = new Person { EmployeeNumber = "EMP-B", FirstName = "Persona", LastName = "B", EmploymentStatus = "Active" };
        var contextual = new LaborRole { Code = "CONTEXTUAL", Name = "Rol contextual", Status = "Active" };
        var additional = new LaborRole { Code = "ADICIONAL", Name = "Rol adicional", Status = "Active" };
        db.AddRange(position, unitA, unitB, personA, personB, contextual, additional);
        await db.SaveChangesAsync();
        var pairA = new OrganizationUnitPosition { OrganizationUnitId = unitA.Id, PositionId = position.Id };
        var pairB = new OrganizationUnitPosition { OrganizationUnitId = unitB.Id, PositionId = position.Id };
        db.AddRange(pairA, pairB);
        await db.SaveChangesAsync();
        var effective = DateTimeOffset.UtcNow.AddDays(-1);
        db.AddRange(
            new PersonOrganizationalAssignment { PersonId = personA.Id, OrganizationUnitPositionId = pairA.Id, ValidFrom = effective },
            new PersonOrganizationalAssignment { PersonId = personB.Id, OrganizationUnitPositionId = pairB.Id, ValidFrom = effective },
            new OrganizationUnitPositionLaborRole { OrganizationUnitPositionId = pairA.Id, LaborRoleId = contextual.Id },
            new LaborRoleTechnicalRoleRequirement { LaborRoleId = contextual.Id, TechnicalRoleId = child.Id },
            new PersonAdditionalLaborRoleAssignment { PersonId = personB.Id, LaborRoleId = additional.Id },
            new LaborRoleTechnicalPermissionRequirement { LaborRoleId = additional.Id, TechnicalPermissionId = existingPermission.Id });
        await db.SaveChangesAsync();
        var population = new AccessImpactPopulationQuery(db);
        Assert.Equal(new[] { personA.Id }, (await population.GetForTechnicalRoleByInternalIdAsync(child.Id))!.PersonIds);
        var application = (await management.GetAsync(appId))!;
        Assert.Equal(new[] { personA.Id, personB.Id }.Order(),
            (await population.GetForBusinessApplicationByInternalIdAsync(application.Id))!.PersonIds.Order());

        ApplicationPermissionDraftChange NewPermission(string code) => new(Guid.NewGuid(), null, "Save",
            original.Permissions[0].Definition! with { Code = code, Name = code,
                Resource = new() { ResourceType = "Object", ExternalReference = code, ExternalReferenceType = "SqlCustomCommand" } }, null);
        var unusedRole = original.Roles.Single(change => change.Definition!.Code == "HIJO").Definition! with
        {
            Code = "SIN-USO", Name = "Sin uso", DefaultTargetScope = "RoleAndContents",
            TechnicalPermissionIds = [existingPermission.PublicId],
            Resource = new() { ResourceType = "Object", ExternalReference = "ROL_SIN_USO", ExternalReferenceType = "SqlCustomCommand", ExternalScope = "VENTAS" }
        };
        await definitions.SaveAsync(appId, new(PutBusinessApplicationRequest.From(application).ToSaveRequest(),
            Convert.ToBase64String(application.RowVersion), [NewPermission("ALTA-SIN-USO")],
            [new(Guid.NewGuid(), null, "Save", unusedRole, null)], "Alta de catálogo"));
        var creation = await ApplyLatestAsync();
        Assert.Empty(creation.ProposedPeople);
        Assert.Empty(creation.Scope.PersonScopes);

        application = (await management.GetAsync(appId))!;
        var model = (await Models(db).GetTechnicalRoleAsync(child.PublicId))!;
        var edit = PutTechnicalRoleRequest.From(model).ToSaveRequest() with { DefaultTargetScope = "RoleAndContents" };
        await definitions.SaveAsync(appId, new(PutBusinessApplicationRequest.From(application).ToSaveRequest(),
            Convert.ToBase64String(application.RowVersion), [NewPermission("OTRA-ALTA")],
            [new(child.PublicId, child.PublicId, "Save", edit, model.RowVersion)], "Cambio combinado"));
        var grant = await ApplyLatestAsync();
        Assert.Equal(new[] { personA.Id }, grant.ProposedPeople);
        var grantForPerson = Assert.Single(grant.Scope.PersonScopes);
        Assert.Equal(personA.Id, grantForPerson.Key);
        Assert.Equal(new[] { existingPermission.Id }, grantForPerson.Value.GrantTechnicalPermissionIds);

        application = (await management.GetAsync(appId))!;
        model = (await Models(db).GetTechnicalRoleAsync(child.PublicId))!;
        edit = PutTechnicalRoleRequest.From(model).ToSaveRequest() with { DefaultTargetScope = "RoleOnly" };
        await definitions.SaveAsync(appId, new(PutBusinessApplicationRequest.From(application).ToSaveRequest(),
            Convert.ToBase64String(application.RowVersion), [],
            [new(child.PublicId, child.PublicId, "Save", edit, model.RowVersion)], "Retiro de contenido"));
        var removal = Assert.Single((await ApplyLatestAsync()).Scope.PersonScopes);
        Assert.Equal(personA.Id, removal.Key);
        Assert.Equal(new[] { existingPermission.Id }, removal.Value.RemovedTechnicalPermissionIds);
        Assert.Empty(removal.Value.GrantTechnicalPermissionIds!);

        async Task<(long[] ProposedPeople, PolicyAccessReconciliationCheckpoint Scope)> ApplyLatestAsync()
        {
            var task = await db.ExecutionQueueItems.OrderByDescending(item => item.Id).FirstAsync();
            using var payload = JsonDocument.Parse(task.PayloadJson);
            var proposed = payload.RootElement.GetProperty("personIds").Deserialize<long[]>()!;
            await ApplyDefinitionAsync(db, requester, task);
            var result = await management.ApplyDefinitionModelAsync(task.Id);
            await management.ValidateModelResultAsync(task.Id, result);
            var scope = (await ModelReconciliationCheckpointReader.ReadAsync(db, task, default))!;
            db.ChangeTracker.Clear();
            var completed = await db.ExecutionQueueItems.SingleAsync(item => item.Id == task.Id);
            completed.Status = ExecutionQueueStatuses.Completed;
            await db.SaveChangesAsync();
            return (proposed, scope);
        }
    }
}
