using System.Net;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SATAxis.Api.Controllers;
using SATAxis.Application.Access;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Batch;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;
using SATAxis.Worker.QueueProcessing;

namespace SATAxis.Application.Tests;

public sealed partial class PositionModelApplicationSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task MixedUnitChildrenPreserveCompanyEditsAndRejectUnverifiableContinuation()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var seed = await SeedAsync(db);
        var actors = await ActorsAsync(db);
        var actor = new Actor(actors.Requester);
        var company = await db.Companies.SingleAsync();
        var unit = await db.OrganizationUnits.SingleAsync(x => x.Id == seed.Pairs[0].OrganizationUnitId);
        unit.CompanyId = company.Id;
        db.Add(new Company { Code = "EXISTE", Name = "Otra", LegalName = "Otra Empresa" });
        db.Add(new SystemParameter { Key = "WorkerDispatch.AccessModelChange", Value = "AutomaticAfterApproval" });
        await db.SaveChangesAsync();
        await AssignAsync(db, seed, 0);
        await AssignAsync(db, seed, 1);

        OrganizationTreeAdministrationService Tree(SataxisDbContext session) =>
            new(session, null!, new AccessChangeTaskApplicationService(session, actor), PartialUpdateSqlFixture.Audit(session));
        await Tree(db).UpdateAsync("unit", unit.PublicId, await FormalUnitRequestAsync(db, seed, status: "Inactive"));
        var root = await db.ExecutionQueueItems.AsNoTracking().SingleAsync();
        var queue = new ExecutionQueueService(db);
        Assert.Equal(root.Id, (await queue.ClaimNextAsync("worker-posicion", TimeSpan.FromMinutes(10)))!.Id);
        var handler = new AccessImpactQueueJobHandler(new AccessImpactService(db, PartialUpdateSqlFixture.Audit(db), null!, null!),
            new AccessImpactPopulationQuery(db), null!, null!, null!, null!, null!,
            executionQueue: queue, sodActivationGuard: new SoDActivationGuard(db), organizationUnits: Tree(db));
        await handler.HandleAsync(new((await queue.GetByInternalIdAsync(root.Id))!, QueuePayload.Parse(root.PayloadJson),
            new SqlRuntime(fixture, root.Id)), default);
        db.ChangeTracker.Clear();
        var applied = await db.ExecutionQueueItems.SingleAsync(x => x.Id == root.Id);
        applied.Status = ExecutionQueueStatuses.Completed;
        var children = await db.ExecutionQueueItems.Where(x => x.ParentExecutionQueueItemId == root.Id)
            .OrderBy(x => x.EntityId).ToListAsync();
        Assert.Equal(2, children.Count);
        var failed = children[0];
        failed.Status = ExecutionQueueStatuses.Failed;
        failed.ErrorMessage = "Receptora ambigua";
        children[1].Status = ExecutionQueueStatuses.Completed;
        await db.SaveChangesAsync();
        var snapshot = await db.AccessChangeEntitySnapshots.SingleAsync(x => x.ExecutionQueueItemId == root.Id);
        var frozen = snapshot.ApplicationCheckpointJson;
        var payload = failed.PayloadJson;
        var checkpoint = ModelPopulationReconciliationCheckpointService.RequireAppliedScope(applied, snapshot);
        Assert.All(children, child => Assert.True(ModelChangeAdmissionGuard.MatchesContinuation(child, checkpoint)));

        CompanyModelService Model(SataxisDbContext session)
        {
            var audit = PartialUpdateSqlFixture.Audit(session);
            var editor = new ChangeTaskTestActor(actors.Requester, SysRoleCodes.SuperAdministrator) { ModelSubmissionKey = Guid.NewGuid() };
            return new(session, new CrudService<Company>(session, audit),
                new AccessChangeTaskApplicationService(session, editor, audit: audit), audit);
        }
        await fixture.StartAsync<CompaniesController>(provider =>
        {
            var session = provider.GetRequiredService<SataxisDbContext>();
            return new(new CrudService<Company>(session, PartialUpdateSqlFixture.Audit(session)), null!, Model(session));
        });
        fixture.SetRole(SysRoleCodes.SuperAdministrator);
        var route = $"/api/companies/{company.PublicId}";
        async Task<Company> ReadAsync() => await db.Companies.AsNoTracking().SingleAsync(x => x.Id == company.Id);
        static JsonObject Values(Company c) => new()
        {
            ["code"] = c.Code, ["name"] = c.Name, ["legalName"] = c.LegalName, ["taxId"] = c.TaxId,
            ["description"] = c.Description
        };
        static string Patch(Company c, JsonObject delta) => new JsonObject
        {
            ["rowVersion"] = Convert.ToBase64String(c.RowVersion), ["changes"] = delta
        }.ToJsonString();

        // Cada intento vuelve a abrir la sesión. Un checkpoint revertido o ilegible
        // y un consumidor inesperado mantienen la versión anterior de Empresa.
        async Task RejectAsync()
        {
            await db.SaveChangesAsync();
            var before = await ReadAsync();
            Assert.Equal(HttpStatusCode.Conflict, await fixture.SendAsync(HttpMethod.Patch, route,
                Patch(before, new() { ["description"] = "No guardar" })));
            Assert.Equal(before.RowVersion, (await ReadAsync()).RowVersion);
        }
        snapshot.RevertedAt = DateTimeOffset.UtcNow;
        await RejectAsync();
        snapshot.RevertedAt = null;
        foreach (var broken in new[] { null, "{}", "{", "null" })
        {
            snapshot.ApplicationCheckpointJson = broken;
            await RejectAsync();
        }
        snapshot.ApplicationCheckpointJson = frozen;
        foreach (var broken in new[] { "{}", "{", "null", children[1].PayloadJson })
        {
            failed.PayloadJson = broken;
            await RejectAsync();
        }
        failed.PayloadJson = payload;
        children[1].Status = ExecutionQueueStatuses.Queued;
        children[1].JobType = ExecutionQueueTypes.LogicalAccountRequirement;
        await RejectAsync();
        children[1].JobType = ExecutionQueueTypes.AccessModelPersonReconciliation;
        children[1].Status = ExecutionQueueStatuses.Completed;
        await db.SaveChangesAsync();

        var sequence = 0;
        foreach (var method in new HttpMethod?[] { HttpMethod.Patch, HttpMethod.Put, HttpMethod.Post, null })
        {
            foreach (var fields in new[] { "code", "name", "legalName", "taxId", "description", "code name legalName taxId description" })
            {
                var before = await ReadAsync();
                var expected = Values(before);
                var delta = new JsonObject();
                foreach (var field in fields.Split(' '))
                {
                    var value = (++sequence + 20000).ToString();
                    expected[field] = value;
                    delta[field] = value;
                }
                if (method is null)
                {
                    await using var session = fixture.CreateContext();
                    var result = await Model(session).SaveAsync(company.PublicId, new PutCompanyRequest
                    {
                        RowVersion = before.RowVersion, Code = expected["code"]!.GetValue<string>(),
                        Name = expected["name"]!.GetValue<string>(), LegalName = expected["legalName"]!.GetValue<string>(),
                        TaxId = expected["taxId"]?.GetValue<string>(), Description = expected["description"]?.GetValue<string>() ?? ""
                    });
                    Assert.Equal(UseCaseHttpStatus.Ok, result.Status);
                }
                else
                {
                    var target = method == HttpMethod.Post ? route + "/update" : route;
                    var put = expected.DeepClone().AsObject();
                    put["rowVersion"] = Convert.ToBase64String(before.RowVersion);
                    var body = method == HttpMethod.Patch ? Patch(before, delta) : put.ToJsonString();
                    Assert.Equal(HttpStatusCode.OK, await fixture.SendAsync(method, target, body));
                    Assert.Equal(HttpStatusCode.Conflict, await fixture.SendAsync(method, target, body));
                }
                var saved = await ReadAsync();
                Assert.NotEqual(before.RowVersion, saved.RowVersion);
                Assert.True(JsonNode.DeepEquals(expected, Values(saved)));
            }
        }
        var final = await ReadAsync();
        await using (var session = fixture.CreateContext())
        {
            var error = await Assert.ThrowsAsync<InvalidOperationException>(() => Model(session).SaveAsync(company.PublicId,
                new PutCompanyRequest { RowVersion = final.RowVersion, Code = "EXISTE", Name = "Cambio combinado",
                    LegalName = final.LegalName, TaxId = final.TaxId, Description = final.Description }));
            Assert.Contains("mismo código", error.Message);
        }
        Assert.Equal(final.RowVersion, (await ReadAsync()).RowVersion);
        db.ChangeTracker.Clear();
        var savedChildren = await db.ExecutionQueueItems.Where(x => x.ParentExecutionQueueItemId == root.Id)
            .OrderBy(x => x.EntityId).ToListAsync();
        Assert.Equal(2, savedChildren.Count);
        Assert.Equal(ExecutionQueueStatuses.Failed, savedChildren[0].Status);
        Assert.Equal("Receptora ambigua", savedChildren[0].ErrorMessage);
        Assert.Equal(payload, savedChildren[0].PayloadJson);
        Assert.Equal(ExecutionQueueStatuses.Completed, savedChildren[1].Status);
        Assert.Equal(24, await db.ModelChangeRequests.CountAsync(x => x.EntityType == nameof(Company)
            && x.EntityId == company.Id && x.Status == ModelChangeRequestStatuses.Applied));
    }
}
