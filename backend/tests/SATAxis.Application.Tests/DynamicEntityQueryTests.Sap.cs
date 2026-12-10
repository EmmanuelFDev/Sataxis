using System.Reflection;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Routing;
using SATAxis.Api.Controllers;
using SATAxis.Api.Security;
using SATAxis.Application.Auth;
using SATAxis.Application.DynamicQueries;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Tests;

public sealed partial class DynamicEntityQueryTests
{
    [Fact]
    public async Task SapWriteAttemptQueriesExposePublicTaskIdentityAndHideInternalRecoveryEvidence()
    {
        await using var db = await CreateDatabaseAsync();
        var task = new AccessRemediationTask { TaskNumber = "SAP-CONSULTA-1" };
        db.AccessRemediationTasks.Add(task);
        await db.SaveChangesAsync();
        var attempt = new SapRoleWriteAttempt
        {
            AccessRemediationTaskId = task.Id,
            AccountName = "ZSAXQUERY",
            SapClient = "000",
            TargetFingerprint = "huella-interna",
            ResolutionJson = "{\"datoInterno\":42}"
        };
        db.SapRoleWriteAttempts.Add(attempt);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var service = CreateService<SapRoleWriteAttempt>(db);
        var result = await service.SearchAsync<SapRoleWriteAttemptDynamicQueryDto>(new() { Fields = ["*"] });
        var row = Assert.Single(result.Records);
        Assert.Equal(attempt.PublicId, Assert.IsType<Guid>(row["id"]));
        Assert.Equal(task.PublicId, Assert.IsType<Guid>(row["accessRemediationTaskId"]));
        Assert.Equal("ZSAXQUERY", row["accountName"]);
        Assert.Equal("000", row["sapClient"]);
        Assert.Null(row["resolvedAt"]);
        Assert.DoesNotContain("targetFingerprint", row.Keys);
        Assert.DoesNotContain("resolutionJson", row.Keys);
        Assert.DoesNotContain("recoveryExecutionQueueItemId", row.Keys);

        var detail = await service.GetByIdAsync<SapRoleWriteAttemptDynamicQueryDto>(attempt.PublicId.ToString(), new() { Fields = ["Id", "AccessRemediationTaskId"] });
        Assert.Equal(task.PublicId, Assert.IsType<Guid>(detail["accessRemediationTaskId"]));
        foreach (var hidden in new[] { "TargetFingerprint", "ResolutionJson", "RecoveryExecutionQueueItemId" })
        {
            var error = await Assert.ThrowsAsync<DynamicEntityQueryException>(() =>
                service.SearchAsync<SapRoleWriteAttemptDynamicQueryDto>(new() { Fields = [hidden] }));
            Assert.Equal("FIELD_NOT_FOUND", error.Code);
        }

        db.SapRoleWriteAttempts.Attach(attempt);
        attempt.IsDeleted = true;
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        Assert.Empty((await service.SearchAsync<SapRoleWriteAttemptDynamicQueryDto>(new())).Records);
    }

    [Fact]
    public void SapWriteAttemptControllerHasOnlyAuthorizedQueryActions()
    {
        var controller = typeof(SapRoleWriteAttemptsController);
        Assert.Equal("api/saprolewriteattempts", controller.GetCustomAttribute<RouteAttribute>()!.Template);
        var permission = Assert.Single(controller.GetCustomAttributes<ResourcePermissionAttribute>());
        var requirement = Assert.IsType<ResourcePermissionRequirement>(Assert.Single(permission.GetRequirements()));
        Assert.Equal(AccessOperationPermissions.ReadEvidence, Assert.Single(requirement.AnyOf));
        Assert.DoesNotContain(controller.GetCustomAttributes<AuthorizeAttribute>(), attribute => !string.IsNullOrEmpty(attribute.Roles));
        var actions = controller.GetMethods().SelectMany(method => method.GetCustomAttributes<HttpMethodAttribute>()).ToArray();
        Assert.Equal(2, actions.Length);
        Assert.All(actions, action => Assert.Equal("POST", Assert.Single(action.HttpMethods)));
        Assert.Equal(new[] { "search", "{id}" }, actions.Select(action => action.Template).Order(StringComparer.Ordinal));
    }
}
