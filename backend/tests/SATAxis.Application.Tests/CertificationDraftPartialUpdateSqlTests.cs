using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SATAxis.Api.Controllers;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Certification;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Application.Tests;

public sealed class CertificationDraftPartialUpdateSqlTests
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task HttpEditsOnlyDraftConfigurationWithStrictOwnContractAndNoWorkerDispatch()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var id = await Seed(fixture);
        await fixture.StartAsync(provider => new CertificationWorkbenchController(
            CertificationDraftTestData.Service(provider.GetRequiredService<SataxisDbContext>()), null!));
        var route = $"/api/certificationworkbench/campaigns/{id}/draft";
        var before = await Read(fixture, id); var put = await Put(fixture, before);
        var original = JsonSerializer.SerializeToNode(put, Json)!.AsObject();
        Assert.Equal(HttpStatusCode.Unauthorized, await fixture.SendAsync(HttpMethod.Patch, route, Patch(before, new { campaignName = "Revisada" })));
        fixture.SetRole("Auditor");
        Assert.Equal(HttpStatusCode.Forbidden, await fixture.SendAsync(HttpMethod.Put, route, original.ToJsonString()));
        fixture.SetRole(SysRoleCodes.SuperAdministrator);
        foreach (var field in original.Select(x => x.Key).Where(x => x != "operationReason"))
        {
            var missing = (JsonObject)original.DeepClone(); missing.Remove(field);
            Assert.Equal(HttpStatusCode.BadRequest, await fixture.SendAsync(HttpMethod.Put, route, missing.ToJsonString()));
        }
        foreach (var field in new[] { "requestId", "scheduleType", "status", "companyId", "evaluationVersion", "nextOccurrenceAt", "isDeleted", "requestedProperties", "RequestedProperties" })
        {
            var extra = (JsonObject)original.DeepClone(); extra[field] = "Ajeno";
            Assert.Equal(HttpStatusCode.BadRequest, await fixture.SendAsync(HttpMethod.Put, route, extra.ToJsonString()));
            Assert.Equal(HttpStatusCode.BadRequest, await fixture.SendAsync(HttpMethod.Patch, route,
                Patch(before, new Dictionary<string, object?> { [field] = null })));
        }
        var nested = (JsonObject)original.DeepClone(); nested["scopeDefinition"]!["companyId"] = Guid.NewGuid().ToString();
        Assert.Equal(HttpStatusCode.BadRequest, await fixture.SendAsync(HttpMethod.Put, route, nested.ToJsonString()));
        Assert.Equal(HttpStatusCode.BadRequest, await fixture.SendAsync(HttpMethod.Patch, route,
            Patch(before, new { scopeDefinition = new { orientation = "OrganizationalToTechnical", organizationalSelection = (object?)null,
                technicalSelection = new { all = true, dimensions = Array.Empty<object>() } } })));
        Assert.Equal(HttpStatusCode.BadRequest, await fixture.SendAsync(HttpMethod.Patch, route,
            Patch(before, new { scopeDefinition = new CertificationScopeDefinition("OrganizationalToTechnical", new(true, []), new(false, [])) })));
        foreach (var changes in new object[] { new { }, new { campaignName = " " }, new { ownerPersonId = (Guid?)null },
                     new { ownerPersonId = Guid.NewGuid() }, new { executionMode = "Invalid" }, new { scopeDefinition = (object?)null },
                     new { recurrenceFrequency = "Weekly" }, new { startAt = DateTimeOffset.UtcNow.AddDays(1) } })
            Assert.Equal(HttpStatusCode.BadRequest, await fixture.SendAsync(HttpMethod.Patch, route, Patch(before, changes)));
        Assert.Equal(HttpStatusCode.OK, await fixture.SendAsync(HttpMethod.Put, route, original.ToJsonString()));
        await using (var db = fixture.CreateContext())
        { Assert.Empty(await db.AuditLogs.ToListAsync()); Assert.Empty(await db.CertificationCampaignEvents.ToListAsync()); }
        Assert.Equal(before.RowVersion, (await Read(fixture, id)).RowVersion);
        Assert.Equal(HttpStatusCode.OK, await fixture.SendAsync(HttpMethod.Patch, route, Patch(before, new { description = (string?)null }, "Corrijo la descripción")));
        var after = await Read(fixture, id);
        Assert.Equal("", after.Description); Assert.Equal(before.Name, after.Name); Assert.Equal(before.OwnerPersonId, after.OwnerPersonId);
        Assert.Equal(before.EvaluationVersion, after.EvaluationVersion); Assert.NotEqual(before.RowVersion, after.RowVersion);
        Assert.Equal(HttpStatusCode.Conflict, await fixture.SendAsync(HttpMethod.Put, route, original.ToJsonString()));
        Assert.Equal(HttpStatusCode.Conflict, await fixture.SendAsync(HttpMethod.Patch, route, Patch(before, new { campaignName = "Vieja" })));
        Assert.Equal(HttpStatusCode.OK, await fixture.SendAsync(HttpMethod.Patch, route, Patch(after, new { description = (string?)null })));
        await using (var db = fixture.CreateContext())
        {
            var audit = Assert.Single(await db.AuditLogs.ToListAsync());
            Assert.Equal("Corrijo la descripción", audit.Justification);
            Assert.Equal("Unknown", JsonNode.Parse(audit.OperationReasonContextJson)!["origin"]!.GetValue<string>());
            Assert.Single(await db.CertificationCampaignEvents.ToListAsync());
            Assert.Null(JsonNode.Parse((await db.CertificationCampaigns.SingleAsync()).ScopeJson)!["operationReason"]);
            Assert.Empty(await db.ExecutionQueueItems.ToListAsync()); Assert.Empty(await db.CertificationCampaignRuns.ToListAsync());
            var campaign = await db.CertificationCampaigns.SingleAsync(); campaign.Status = CertificationCampaignStatuses.Scheduled;
            await db.SaveChangesAsync();
        }
        after = await Read(fixture, id);
        Assert.Equal(HttpStatusCode.Conflict, await fixture.SendAsync(HttpMethod.Patch, route, Patch(after, new { campaignName = "Historia" })));
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task DraftAuditFailureRollsBackConfigurationEventAndVersion()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var id = await Seed(fixture); var before = await Read(fixture, id);
        await using (var db = fixture.CreateContext())
            await Assert.ThrowsAsync<InvalidOperationException>(() => CertificationDraftTestData.Service(db, new FailingAudit()).PatchDraftAsync(id,
                JsonSerializer.Deserialize<JsonElement>(Patch(before, new { campaignName = "No confirmada" }))));
        var after = await Read(fixture, id);
        Assert.Equal(before.RowVersion, after.RowVersion); Assert.Equal(before.ScopeJson, after.ScopeJson); Assert.Equal(before.Name, after.Name);
        await using var verify = fixture.CreateContext();
        Assert.Empty(await verify.CertificationCampaignEvents.ToListAsync()); Assert.Empty(await verify.ExecutionQueueItems.ToListAsync());
    }

    private static string Patch(CertificationCampaign value, object changes, string? operationReason = null)
        => JsonSerializer.Serialize(new { value.RowVersion, operationReason, changes }, Json);

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task NestedDraftPatchPreservesExclusionsUntilExplicitlyCleared()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var id = await Seed(fixture);
        Guid excludedId;
        await using (var db = fixture.CreateContext())
        {
            var campaign = await db.CertificationCampaigns.SingleAsync(x => x.PublicId == id);
            var excluded = new Person { EmployeeNumber = "ED-EX", FirstName = "Persona", LastName = "Excluida", CompanyId = campaign.CompanyId };
            db.Add(excluded); await db.SaveChangesAsync(); excludedId = excluded.PublicId;
            campaign.ScopeJson = JsonSerializer.Serialize(new { executionMode = "RunNow", scopeDefinition =
                new CertificationScopeDefinition("OrganizationalToTechnical", new(true, [new("Person", [], [excludedId])]), new(true, [])) }, Json);
            await db.SaveChangesAsync();
        }
        await fixture.StartAsync(provider => new CertificationWorkbenchController(
            CertificationDraftTestData.Service(provider.GetRequiredService<SataxisDbContext>()), null!));
        fixture.SetRole(SysRoleCodes.SuperAdministrator);
        var route = $"/api/certificationworkbench/campaigns/{id}/draft";
        var before = await Read(fixture, id);
        Assert.Equal(HttpStatusCode.OK, await fixture.SendAsync(HttpMethod.Patch, route, Patch(before,
            new { campaignName = "Revisada", scopeDefinition = new { organizationalSelection = new { all = true } } })));
        var after = await Read(fixture, id);
        var stored = JsonNode.Parse(after.ScopeJson)!;
        Assert.Equal(excludedId, stored["scopeDefinition"]!["organizationalSelection"]!["dimensions"]![0]!["excludedIds"]![0]!.GetValue<Guid>());
        Assert.True(stored["scopeDefinition"]!["technicalSelection"]!["all"]!.GetValue<bool>());
        Assert.Equal(before.Description, after.Description);
        Assert.Equal(HttpStatusCode.BadRequest, await fixture.SendAsync(HttpMethod.Patch, route, Patch(after,
            new { scopeDefinition = new { organizationalSelection = new { dimensions = new[] { new { type = "Person", includedIds = Array.Empty<Guid>() } } } } })));
        Assert.Equal(after.RowVersion, (await Read(fixture, id)).RowVersion);
        Assert.Equal(HttpStatusCode.OK, await fixture.SendAsync(HttpMethod.Patch, route, Patch(after,
            new { scopeDefinition = new { organizationalSelection = new { dimensions = Array.Empty<object>() } } })));
        var cleared = JsonNode.Parse((await Read(fixture, id)).ScopeJson)!;
        Assert.Empty(cleared["scopeDefinition"]!["organizationalSelection"]!["dimensions"]!.AsArray());
        await using var verify = fixture.CreateContext();
        Assert.Empty(await verify.ExecutionQueueItems.ToListAsync());
    }
    private static async Task<CertificationCampaign> Read(PartialUpdateSqlFixture fixture, Guid id)
    { await using var db = fixture.CreateContext(); return await db.CertificationCampaigns.AsNoTracking().SingleAsync(x => x.PublicId == id); }
    private static async Task<PutCertificationCampaignDraftRequest> Put(PartialUpdateSqlFixture fixture, CertificationCampaign campaign)
    {
        await using var db = fixture.CreateContext();
        return new() { CampaignName = campaign.Name, Description = campaign.Description, RowVersion = campaign.RowVersion,
            OwnerPersonId = await db.Persons.Where(x => x.Id == campaign.OwnerPersonId).Select(x => x.PublicId).SingleAsync(), ScopeDefinition = CertificationDraftTestData.Scope() };
    }
    private static async Task<Guid> Seed(PartialUpdateSqlFixture fixture)
    {
        await using var db = fixture.CreateContext();
        var company = new Company { Code = "ED-COMP", Name = "Empresa" };
        db.AddRange(company, new SystemParameter { Key = "SystemTimeZoneId", Value = "UTC" }); await db.SaveChangesAsync();
        var person = new Person { EmployeeNumber = "ED-PER", FirstName = "Persona", LastName = "Responsable", CompanyId = company.Id };
        db.Add(person); await db.SaveChangesAsync(); await CertificationDraftTestData.AddPermissionAsync(db);
        var campaign = new CertificationCampaign { Code = "ED-CAMP", Name = "Campaña", Description = "Detalle", CompanyId = company.Id,
            OwnerPersonId = person.Id, Status = CertificationCampaignStatuses.Draft, Schedule = "Draft", EvaluationVersion = CertificationEvaluationVersions.Current,
            ScopeJson = JsonSerializer.Serialize(new { scopeDefinition = CertificationDraftTestData.Scope(), executionMode = "RunNow" }, Json) };
        db.Add(campaign); await db.SaveChangesAsync(); return campaign.PublicId;
    }
    private sealed class FailingAudit : IAuditWriter
    {
        public Task WriteAsync(string action, string targetEntityType, Guid? targetEntityPublicId, object? oldValues = null, object? newValues = null,
            string result = "Success", string justification = "", CancellationToken cancellationToken = default, string? module = null, string? category = null,
            string? severity = null, string? eventType = null, string? message = null, string? errorCode = null, string? source = null,
            Guid? sysUserPublicIdOverride = null, string? usernameOverride = null) => throw new InvalidOperationException("Fallo de auditoría simulado.");
    }
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task DraftPatchIgnoresIdPermutationsAndRejectsRepeatedIds()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var id = await Seed(fixture);
        Guid[] excludedIds;
        await using (var db = fixture.CreateContext())
        {
            var campaign = await db.CertificationCampaigns.SingleAsync(x => x.PublicId == id);
            var people = new[] {
                new Person { EmployeeNumber = "ED-EX-A", FirstName = "Persona", LastName = "Excluida A", CompanyId = campaign.CompanyId },
                new Person { EmployeeNumber = "ED-EX-B", FirstName = "Persona", LastName = "Excluida B", CompanyId = campaign.CompanyId }
            };
            db.AddRange(people); await db.SaveChangesAsync();
            excludedIds = people.Select(person => person.PublicId).ToArray();
            campaign.ScopeJson = JsonSerializer.Serialize(new { executionMode = "RunNow", scopeDefinition =
                new CertificationScopeDefinition("OrganizationalToTechnical", new(true, [new("Person", [], excludedIds)]), new(true, [])) }, Json);
            await db.SaveChangesAsync();
        }
        await fixture.StartAsync(provider => new CertificationWorkbenchController(
            CertificationDraftTestData.Service(provider.GetRequiredService<SataxisDbContext>()), null!));
        fixture.SetRole(SysRoleCodes.SuperAdministrator);
        var before = await Read(fixture, id);
        var route = $"/api/certificationworkbench/campaigns/{id}/draft";
        static object Scope(Guid[] ids) => new { organizationalSelection = new
        {
            dimensions = new[] { new CertificationOrganizationalDimension("Person", [], ids) }
        } };
        var permuted = Scope(excludedIds.Reverse().ToArray());
        Assert.Equal(HttpStatusCode.OK, await fixture.SendAsync(HttpMethod.Patch, route, Patch(before, new { scopeDefinition = permuted })));
        Assert.Equal(HttpStatusCode.BadRequest, await fixture.SendAsync(HttpMethod.Patch, route, Patch(before,
            new { scopeDefinition = Scope([excludedIds[0], excludedIds[0]]), campaignName = "No guardar" })));
        var unchanged = await Read(fixture, id);
        Assert.Equal(before.RowVersion, unchanged.RowVersion);
        Assert.Equal(before.ScopeJson, unchanged.ScopeJson);
        await using var verify = fixture.CreateContext();
        Assert.Empty(await verify.CertificationCampaignEvents.ToListAsync());
        Assert.Empty(await verify.AuditLogs.ToListAsync());
        Assert.Equal(HttpStatusCode.OK, await fixture.SendAsync(HttpMethod.Patch, route, Patch(before,
            new { scopeDefinition = permuted, campaignName = "Sólo nombre" })));
        var saved = await Read(fixture, id);
        Assert.Equal("Sólo nombre", saved.Name);
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(before.ScopeJson)!["scopeDefinition"], JsonNode.Parse(saved.ScopeJson)!["scopeDefinition"]));
    }
}
