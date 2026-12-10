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
    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData(true)]
    [InlineData(false)]
    public async Task LocalOperationLimitsPreserveAuthorityAndMixedChangesUseTheWorker(bool role)
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        await using var db = fixture.CreateContext();
        var connector = await db.Connectors.SingleAsync();
        var permission = await db.TechnicalPermissions.SingleAsync();
        var technicalRole = await db.TechnicalRoles.SingleAsync();
        technicalRole.BusinessApplicationId = permission.BusinessApplicationId;
        technicalRole.ConnectorId = connector.Id;
        technicalRole.MaterializationMode = "PlatformEntitlement";
        technicalRole.DefaultTargetScope = "RoleOnly";
        technicalRole.Action = permission.Action;
        technicalRole.TechnicalAccessResourceId = permission.TechnicalAccessResourceId;
        db.Add(new TechnicalRoleOperation { TechnicalRoleId = technicalRole.Id, OperationType = "Query",
            ConfigurationSource = "Override", ExecutionMode = "Automatic", TimeoutSeconds = 20, IdempotencyMode = "None" });
        var permissionOperation = await db.TechnicalPermissionOperations.SingleAsync(value => value.OperationType == "Query");
        permissionOperation.ExecutionMode = "Automatic";
        permissionOperation.TimeoutSeconds = 20;
        permissionOperation.IdempotencyMode = "None";
        await db.SaveChangesAsync();
        var actor = await LocalModelChangeTestActor.CreateAsync(db);
        var audit = PartialUpdateSqlFixture.Audit(db);
        var id = role ? seed.Role : seed.Permission;

        var changed = await EditAsync(changeAuthority: false);
        var receipt = role ? Assert.IsType<TechnicalRoleModelReadModel>(changed).GovernedTask
            : Assert.IsType<TechnicalPermissionModelReadModel>(changed).GovernedTask;
        Assert.Equal(ModelChangeRequestStatuses.Applied, receipt?.ApplicationStatus);
        var request = await db.ModelChangeRequests.AsNoTracking().Include(value => value.Snapshot).SingleAsync();
        Assert.Null(request.ExecutionQueueItemId);
        Assert.Contains("\"timeoutSeconds\":20", request.Snapshot.BeforeJson);
        Assert.Contains("\"timeoutSeconds\":35", request.Snapshot.EffectiveJson);
        Assert.Contains("\"maxRetries\":2", request.Snapshot.EffectiveJson);
        Assert.Contains("\"idempotencyMode\":\"Executor\"", request.Snapshot.EffectiveJson);
        Assert.Equal(permission.TechnicalAccessResourceId, (await db.TechnicalPermissions.AsNoTracking().SingleAsync()).TechnicalAccessResourceId);
        Assert.Equal(permission.TechnicalAccessResourceId, (await db.TechnicalRoles.AsNoTracking().SingleAsync()).TechnicalAccessResourceId);
        Assert.False(await db.ExecutionQueueItems.AnyAsync(value => value.JobType != ExecutionQueueTypes.Notification));

        await EditAsync(changeAuthority: true);
        Assert.Single(await db.ModelChangeRequests.ToArrayAsync());
        Assert.True(await db.ExecutionQueueItems.AnyAsync(value => value.JobType ==
            (role ? ExecutionQueueTypes.RoleModelApplication : ExecutionQueueTypes.PermissionModelApplication)));

        async Task<object?> EditAsync(bool changeAuthority)
        {
            var original = await ReadPutAsync(db, role, id);
            var operations = original["operations"]!.AsArray().DeepClone().AsArray();
            var query = operations.Single(value => value!["operationType"]!.GetValue<string>() == "Query")!;
            query["timeoutSeconds"] = changeAuthority ? 42 : 35;
            query["maxRetries"] = 2;
            query["idempotencyMode"] = "Executor";
            if (changeAuthority) query[role ? "targetScope" : "status"] = role ? "ContentsOnly" : "Inactive";
            using var patch = JsonDocument.Parse(Patch(original["rowVersion"]!.GetValue<string>(),
                new JsonObject { ["operations"] = operations }, "Configurar el plazo de consulta"));
            var controller = new TechnicalAccessModelsController(new TechnicalAccessModelService(db, new TechnicalAccessCatalogService(db), audit,
                new AccessChangeTaskApplicationService(db, actor.ForSubmission(), audit: audit), new AccessImpactPopulationQuery(db)));
            return role
                ? Assert.IsType<OkObjectResult>((await controller.PatchTechnicalRole(id,
                    PartialUpdateContract<PutTechnicalRoleRequest>.Read(patch.RootElement, Json), default)).Result).Value
                : Assert.IsType<OkObjectResult>((await controller.PatchTechnicalPermission(id,
                    PartialUpdateContract<PutTechnicalPermissionRequest>.Read(patch.RootElement, Json), default)).Result).Value;
        }
    }
}
