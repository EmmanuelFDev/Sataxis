using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SATAxis.Api.Controllers;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Application.TechnicalAccess;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Batch;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class TechnicalPartialUpdateSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ConnectorTechnicalOwnerAppliesWithoutReplacingItsConnectionOrCreatingAReviewJob()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await SeedAsync(fixture);
        await using var db = fixture.CreateContext();
        var actor = await LocalModelChangeTestActor.CreateAsync(db);
        var audit = PartialUpdateSqlFixture.Audit(db);
        var tasks = new AccessChangeTaskApplicationService(db, actor, audit: audit);
        var service = new ConnectorConsoleApplicationService(db, null!, new NoticeSecretProtector194(), audit, modelTasks: tasks);
        var connector = await db.Connectors.SingleAsync();
        var owner = new Person { EmployeeNumber = "CON-RESP", FirstName = "Ana", LastName = "Técnica" };
        db.Add(owner);
        db.Add(new SystemParameter { Key = SATAxis.Application.AccountDiscovery.AccountNamePolicyResolver.GlobalExpressionKey,
            Value = "{{EmployeeNumber}}" });
        await db.SaveChangesAsync();

        var payload = JsonSerializer.SerializeToElement(new
        {
            rowVersion = Convert.ToBase64String(connector.RowVersion),
            operationReason = "Cambiar responsable técnico",
            changes = new { code = "CONECTOR-LOCAL", technicalOwnerPersonId = owner.PublicId }
        });
        var result = await service.PatchAsync(connector.PublicId, payload);
        Assert.True((int)result.Status < 400, JsonSerializer.Serialize(result.Value));
        var effective = await db.Connectors.AsNoTracking().SingleAsync();
        Assert.Equal(owner.Id, effective.TechnicalOwnerPersonId);
        Assert.Equal("CONECTOR-LOCAL", effective.Code);
        Assert.Equal(connector.TechnicalConnectionId, effective.TechnicalConnectionId);
        var connectionActor = actor.ForSubmission();
        tasks = new AccessChangeTaskApplicationService(db, connectionActor, audit: audit);
        var connections = new TechnicalConnectionConsoleApplicationService(db, new NoticeSecretProtector194(), audit, connectionActor, modelTasks: tasks);
        var connection = await db.TechnicalConnections.SingleAsync();
        var connectionResult = await connections.PatchAsync(connection.PublicId, JsonSerializer.SerializeToElement(new
        {
            rowVersion = Convert.ToBase64String(connection.RowVersion),
            operationReason = "Cambiar código de conexión",
            changes = new { code = "CONEXION-LOCAL" }
        }));
        Assert.True((int)connectionResult.Status < 400, JsonSerializer.Serialize(connectionResult.Value));
        Assert.Equal("CONEXION-LOCAL", (await db.TechnicalConnections.AsNoTracking().SingleAsync()).Code);
        var localStatuses = await db.ModelChangeRequests.Select(row => row.Status).ToArrayAsync();
        Assert.Equal(2, localStatuses.Length);
        Assert.All(localStatuses, status => Assert.Equal(ModelChangeRequestStatuses.Applied, status));
        Assert.Empty(await db.ExecutionQueueItems.AsNoTracking().ToArrayAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task TechnicalRoleAndPermissionProfileEditsPreservePhysicalResourcesAndDoNotEnqueueWork()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        await using var db = fixture.CreateContext();
        var actor = await LocalModelChangeTestActor.CreateAsync(db);
        var audit = PartialUpdateSqlFixture.Audit(db);
        TechnicalAccessModelsController Controller(LocalModelChangeTestActor user) =>
            new(new TechnicalAccessModelService(db, new TechnicalAccessCatalogService(db), audit,
                new AccessChangeTaskApplicationService(db, user, audit: audit), new AccessImpactPopulationQuery(db)));
        var originalRole = await ReadPutAsync(db, true, seed.Role);
        using var rolePatch = JsonDocument.Parse(Patch(originalRole["rowVersion"]!.GetValue<string>(),
            new JsonObject { ["description"] = "Descripción del Rol", ["criticality"] = "High" }, "Editar el perfil del Rol"));
        var role = await Controller(actor).PatchTechnicalRole(seed.Role,
            PartialUpdateContract<PutTechnicalRoleRequest>.Read(rolePatch.RootElement, Json), default);
        var savedRole = Assert.IsType<TechnicalRoleModelReadModel>(Assert.IsType<OkObjectResult>(role.Result).Value);
        Assert.Equal(ModelChangeRequestStatuses.Applied, savedRole.GovernedTask?.ApplicationStatus);
        Assert.Equal("Descripción del Rol", savedRole.Description);
        Assert.Equal("High", savedRole.Criticality);

        var originalPermission = await ReadPutAsync(db, false, seed.Permission);
        using var permissionPatch = JsonDocument.Parse(Patch(originalPermission["rowVersion"]!.GetValue<string>(),
            new JsonObject { ["name"] = "Permiso actualizado", ["criticality"] = "Critical" }, "Editar el perfil del Permiso"));
        var permission = await Controller(actor.ForSubmission()).PatchTechnicalPermission(seed.Permission,
            PartialUpdateContract<PutTechnicalPermissionRequest>.Read(permissionPatch.RootElement, Json), default);
        var savedPermission = Assert.IsType<TechnicalPermissionModelReadModel>(Assert.IsType<OkObjectResult>(permission.Result).Value);
        Assert.Equal(ModelChangeRequestStatuses.Applied, savedPermission.GovernedTask?.ApplicationStatus);
        Assert.Equal("Permiso actualizado", savedPermission.Name);
        Assert.Equal("Critical", savedPermission.Criticality);
        Assert.Equal(originalPermission["technicalAccessResourceId"]!.GetValue<Guid>(), savedPermission.TechnicalAccessResourceId);
        Assert.True(await db.AuditLogs.AsNoTracking().AnyAsync(entry =>
            entry.Action == "UpdateTechnicalPermissionModel" && entry.Severity == "W"));
        Assert.Empty(await db.ExecutionQueueItems.AsNoTracking().ToArrayAsync());
    }
}
