using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SATAxis.Api.Controllers;
using SATAxis.Api.Security;
using SATAxis.Application.Matrices;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class MatrixPublicationGovernanceSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public async Task DirectModelChangeMatrixHeaderHttpRoutesKeepPublicationOnWorker()
    {
        const string reason = "Validar la cabecera de Matriz por HTTP";
        var json = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        await using var fixture = new PartialUpdateSqlFixture
        {
            TestOnlyControllers = [typeof(SecurityMatricesController)],
            ConfigureServices = services => services.AddHttpContextAccessor()
        };
        await fixture.InitializeAsync();
        await using var setup = fixture.CreateContext();
        var seed = await SeedPublishedAsync(setup);
        var updatePolicy = await setup.ActionGovernancePolicies.SingleAsync(x => x.EntityType == nameof(SecurityMatrix)
            && x.OperationType == ExecutionOperationTypes.UpdateAttributes);
        updatePolicy.RequiredApprovalCount = 0;
        updatePolicy.ApprovalLevels = [];
        await setup.SaveChangesAsync();
        await fixture.StartAsync(provider =>
        {
            var db = provider.GetRequiredService<SataxisDbContext>();
            var http = new CurrentSysUserService(provider.GetRequiredService<IHttpContextAccessor>());
            var actor = new LocalModelChangeTestActor(seed.Requester) { ModelSubmissionKey = http.ModelSubmissionKey };
            var writer = PartialUpdateSqlFixture.Audit(db);
            var boundary = new MatrixPublicBoundaryService(db);
            var tasks = new AccessChangeTaskApplicationService(db, actor, audit: writer);
            return new SecurityMatricesController(new CrudService<SecurityMatrix>(db, writer),
                new SecurityMatrixService(db, actor, writer, boundary, tasks), null!, boundary, null!);
        });
        fixture.SetRole(SysRoleCodes.SuperAdministrator);

        const string collection = "/api/securitymatrices";
        var header = await new MatrixPublicBoundaryService(setup).ToMatrixResponseAsync(seed.Matrix);
        var created = await Send<SecurityMatrixResponse>(HttpMethod.Post, collection,
            new SaveSecurityMatrixRequest(header.MatrixGroupId, "MATRIZ-HTTP", "Matriz HTTP", "Conservar", "ByUser",
                null, null, null, null, null, null, "") { OperationReason = reason });
        var createdRoute = $"{collection}/{created.Id:D}";
        var edited = await Send<SecurityMatrixResponse>(HttpMethod.Put, createdRoute, WithName(created, "Cabecera PUT"));
        Assert.Equal("Cabecera PUT", edited.Name);
        var patched = await Send<SecurityMatrixResponse>(HttpMethod.Patch, createdRoute,
            new { rowVersion = edited.RowVersion, changes = new { name = "Cabecera PATCH" }, operationReason = reason });
        Assert.Equal("Cabecera PATCH", patched.Name);
        Assert.Equal("Conservar", patched.Description);
        var removed = await fixture.SendAsync(HttpMethod.Delete, createdRoute, JsonSerializer.Serialize(new { operationReason = reason }, json));
        Assert.True(removed is HttpStatusCode.OK or HttpStatusCode.Accepted or HttpStatusCode.NoContent, fixture.LastResponseBody);
        Assert.True(await setup.SecurityMatrices.IgnoreQueryFilters().AnyAsync(x => x.PublicId == created.Id && x.IsDeleted));

        var publishedRoute = $"{collection}/{seed.Matrix.PublicId:D}";
        await Send<SecurityMatrixVersionResponse>(HttpMethod.Post, publishedRoute + "/versions", new { changeSummary = "Nueva revisión" });
        var publication = await fixture.SendAsync(HttpMethod.Post, publishedRoute + "/submitapproval",
            JsonSerializer.Serialize(new { operationReason = "Solicitar publicación" }, json));
        Assert.Equal(HttpStatusCode.Created, publication);
        var job = await setup.ExecutionQueueItems.AsNoTracking().SingleAsync(x => x.OperationType == ExecutionOperationTypes.PublishVersion);
        Assert.True(await setup.ApprovalWorkflows.AnyAsync(x => x.SourceId == job.PublicId && x.Status == "Pending"));
        Assert.Equal(seed.Version.Id, (await setup.SecurityMatrices.AsNoTracking().SingleAsync(x => x.Id == seed.Matrix.Id)).PublishedVersionId);
        Assert.Equal(4, await setup.ModelChangeRequests.CountAsync(x => x.Status == ModelChangeRequestStatuses.Applied
            && x.ExecutionQueueItemId == null && x.Snapshot.EffectiveJson != null));
        Assert.Equal(4, await setup.ModelChangeAttempts.CountAsync(x => x.Result == "Applied" && x.Executor == "Api"));

        async Task<T> Send<T>(HttpMethod method, string address, object body)
        {
            var status = await fixture.SendAsync(method, address, JsonSerializer.Serialize(body, json));
            Assert.True(status is HttpStatusCode.OK or HttpStatusCode.Created, $"{method} {address} devolvió {(int)status}. {fixture.LastResponseBody}");
            return JsonSerializer.Deserialize<T>(fixture.LastResponseBody, json)!;
        }
    }
}
