using System.Net;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using SATAxis.Api.Controllers;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class OperationalDefinitionGovernanceSqlTests
{
    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData(true, "PUT"), InlineData(true, "POST"), InlineData(true, "PATCH")]
    [InlineData(false, "PUT"), InlineData(false, "POST"), InlineData(false, "PATCH")]
    public async Task HttpSaveRegistersTheCompleteProposalAndPreservesTheEffectiveDefinition(bool job, string verb)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync(); Seed seed;
        await using (var setup = fixture.CreateContext()) seed = await SeedAsync(setup);
        if (job) await fixture.StartAsync(provider =>
        {
            var db = provider.GetRequiredService<SataxisDbContext>();
            return new ScheduledJobsController(new CrudService<ScheduledJob>(db, PartialUpdateSqlFixture.Audit(db)), null!, Jobs(db, seed), null!, provider.GetRequiredService<IOptions<JsonOptions>>());
        });
        else await fixture.StartAsync(provider =>
        {
            var db = provider.GetRequiredService<SataxisDbContext>();
            return new ReportsController(new CrudService<ReportDefinition>(db, PartialUpdateSqlFixture.Audit(db)), Reports(db, seed), null!, provider.GetRequiredService<IOptions<JsonOptions>>());
        });
        var method = new HttpMethod(verb); var route = $"/api/{(job ? "scheduledjobs" : "reports")}/{(job ? seed.Job.PublicId : seed.Report.PublicId)}" + (verb == "POST" ? "/update" : "");
        JsonNode request = job ? System.Text.Json.JsonSerializer.SerializeToNode(Changed(Changed(PutScheduledJobRequest.From(seed.Job), "name", "Nuevo"), "isEnabled", false), Json)!
            : System.Text.Json.JsonSerializer.SerializeToNode(Changed(Changed(PutReportDefinitionRequest.From(seed.Report), "name", "Nuevo"), "isActive", false), Json)!;
        if (verb == "PATCH") request = new JsonObject
        {
            ["rowVersion"] = request["rowVersion"]!.DeepClone(),
            ["changes"] = new JsonObject { ["name"] = "Nuevo", [job ? "isEnabled" : "isActive"] = false }
        };
        if (verb == "PATCH") request["operationReason"] = job ? "Cambio de proceso solicitado" : "Cambio de reporte solicitado";
        Assert.Equal(HttpStatusCode.Unauthorized, await fixture.SendAsync(method, route, request.ToJsonString()));
        fixture.SetRole("Lectura"); Assert.Equal(HttpStatusCode.Forbidden, await fixture.SendAsync(method, route, request.ToJsonString()));
        fixture.SetRole(SysRoleCodes.SuperAdministrator); Assert.Equal(HttpStatusCode.OK, await fixture.SendAsync(method, route, request.ToJsonString()));
        var result = JsonNode.Parse(fixture.LastResponseBody)!; Assert.NotNull(result["governedTask"]); Assert.Equal("Original", result["name"]!.GetValue<string>());
        await using var verify = fixture.CreateContext(); Assert.Equal(2, await verify.ApprovalWorkflows.CountAsync());
        Assert.Equal("Original", job ? (await verify.ScheduledJobs.SingleAsync()).Name : (await verify.ReportDefinitions.SingleAsync()).Name);
        await using (var concurrent = fixture.CreateContext())
        {
            if (job) (await concurrent.ScheduledJobs.SingleAsync()).Name = "Cambio concurrente";
            else (await concurrent.ReportDefinitions.SingleAsync()).Name = "Cambio concurrente";
            await concurrent.SaveChangesAsync();
        }
        Assert.Equal(HttpStatusCode.Conflict, await fixture.SendAsync(method, route, request.ToJsonString()));
    }
}
