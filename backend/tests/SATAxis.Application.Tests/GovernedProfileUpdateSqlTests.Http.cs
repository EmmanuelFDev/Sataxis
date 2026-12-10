using System.Net;
using System.Net.Http.Json;
using System.Reflection;
using System.Security.Claims;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ApplicationParts;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using SATAxis.Api.Controllers;
using SATAxis.Api.Serialization;
using SATAxis.Api.Validation;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed partial class GovernedProfileUpdateSqlTests
{
    private static async Task VerifyHttpAsync(DbContextOptions<SataxisDbContext> options)
    {
        await using (var policies = new SataxisDbContext(options))
        {
            await ExplicitGovernanceTestPolicies.ImmediateAsync(policies, nameof(Person));
            // El escenario anterior ya comprobó la propuesta obsoleta. El recorrido HTTP
            // empieza sin esa solicitud pendiente, conservando su evidencia histórica.
            await policies.ExecutionQueueItems.Where(x => x.EntityType == nameof(Person)
                && (x.Status == ExecutionQueueStatuses.Paused || x.Status == ExecutionQueueStatuses.Failed))
                .ExecuteUpdateAsync(x => x.SetProperty(p => p.Status, ExecutionQueueStatuses.Cancelled));
        }
        var builder = WebApplication.CreateEmptyBuilder(new WebApplicationOptions { ApplicationName = typeof(PersonsController).Assembly.FullName });
        builder.WebHost.UseKestrel().UseUrls("http://127.0.0.1:0");
        builder.Services.AddLogging();
        builder.Services.AddScoped(_ => new SataxisDbContext(options));
        builder.Services.AddAuthentication("Prueba").AddScheme<AuthenticationSchemeOptions, ProfileAuthentication>("Prueba", _ => { });
        builder.Services.AddAuthorization();
        builder.Services.AddControllers(mvc => mvc.Filters.Add<PutRequestInputResourceFilter>())
            .AddApplicationPart(typeof(PersonsController).Assembly)
            .ConfigureApplicationPartManager(manager => manager.FeatureProviders.Add(new ProfileControllers()))
            .AddControllersAsServices()
            .ConfigureApiBehaviorOptions(api => api.InvalidModelStateResponseFactory = context => new BadRequestObjectResult(UpdateRequestValidation.CreateProblem(context)));
        builder.Services.AddTransient(provider =>
        {
            var db = provider.GetRequiredService<SataxisDbContext>();
            return new PersonsController(new CrudService<Person>(db, Audit(db)), null!, new PersonPublicBoundaryService(db),
                null!, null!, null!, Tasks(db), Formal(db), null!, null!, provider.GetRequiredService<IOptions<JsonOptions>>());
        });
        builder.Services.AddTransient(provider =>
        {
            var db = provider.GetRequiredService<SataxisDbContext>();
            return new OrganizationTreeAdminController(new OrganizationTreeAdministrationService(db, Formal(db), Tasks(db), Audit(db)), provider.GetRequiredService<IOptions<JsonOptions>>());
        });
        builder.Services.AddTransient(provider =>
        {
            var db = provider.GetRequiredService<SataxisDbContext>();
            return new OrganizationTreeController(new OrganizationTreeApplicationService(db, new OrganizationTreeAdministrationService(db, Formal(db), Tasks(db), Audit(db))));
        });
        builder.Services.AddTransient(provider =>
        {
            var db = provider.GetRequiredService<SataxisDbContext>();
            return new OrganizationTreePersonProfileController(new PersonProfileApplicationService(db, null!, NullLogger<PersonProfileApplicationService>.Instance, Tasks(db)));
        });
        await using var app = builder.Build();
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapControllers();
        await app.StartAsync();
        using var client = new HttpClient { BaseAddress = new Uri(app.Urls.Single()) };
        await using var verification = new SataxisDbContext(options);
        var person = await verification.Persons.AsNoTracking().SingleAsync();
        var unit = await verification.OrganizationUnits.AsNoTracking().SingleAsync();
        var personRoute = $"/api/persons/{person.PublicId}";
        var unitRoute = $"/api/organizationtree/admin/nodes/unit/{unit.PublicId}";
        foreach (var route in new[] { personRoute, unitRoute })
            Assert.Equal(HttpStatusCode.Unauthorized, await Send(HttpMethod.Patch, route, "{}"));
        client.DefaultRequestHeaders.Add("X-Test-Role", "SoloLectura");
        Assert.Equal(HttpStatusCode.Forbidden, await Send(HttpMethod.Patch, personRoute, "{}"));
        client.DefaultRequestHeaders.Remove("X-Test-Role");
        client.DefaultRequestHeaders.Add("X-Test-Role", SysRoleCodes.SuperAdministrator);

        foreach (var route in new[] { personRoute, personRoute + "/update", unitRoute,
            "/api/organizationtree/nodes", $"/api/organizationtree/personprofile/{person.PublicId}" })
            Assert.Equal(HttpStatusCode.BadRequest, await Send(route.EndsWith("/update", StringComparison.Ordinal) ? HttpMethod.Post : HttpMethod.Put, route, "{}"));

        foreach (var (route, version) in new[] { (personRoute, person.RowVersion), (unitRoute, unit.RowVersion) })
        {
            Assert.Equal(HttpStatusCode.BadRequest, await Send(HttpMethod.Patch, route, JsonSerializer.Serialize(new { rowVersion = version, changes = new { isDeleted = true } })));
            Assert.Equal(HttpStatusCode.BadRequest, await Send(HttpMethod.Patch, route, JsonSerializer.Serialize(new { rowVersion = version, changes = new { } })));
        }
        var personDto = PutPersonRequest.From(await new PersonPublicBoundaryService(verification).ToResponseAsync(person));
        var jsonOptions = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        var put = JsonSerializer.Serialize(personDto, jsonOptions);
        Assert.Equal(HttpStatusCode.OK, await Send(HttpMethod.Put, personRoute, put));
        Assert.Equal(HttpStatusCode.OK, await Send(HttpMethod.Post, personRoute + "/update", put));
        Assert.Equal(HttpStatusCode.BadRequest, await Send(HttpMethod.Put, personRoute, put.Replace("\"firstName\":", "\"FIRSTNAME\":\"Duplicado\",\"firstName\":")));

        Assert.Equal(HttpStatusCode.OK, await Send(HttpMethod.Patch, personRoute,
            JsonSerializer.Serialize(new { rowVersion = person.RowVersion, changes = new { notes = (string?)null } })));
        var updated = await verification.Persons.AsNoTracking().SingleAsync();
        Assert.Equal(person.FirstName, updated.FirstName);
        Assert.Equal(string.Empty, updated.Notes);
        Assert.NotEqual(person.RowVersion, updated.RowVersion);
        Assert.Equal(HttpStatusCode.Conflict, await Send(HttpMethod.Patch, personRoute,
            JsonSerializer.Serialize(new { rowVersion = person.RowVersion, changes = new { firstName = "Obsoleto" } })));
        await VerifyDirectAudit(nameof(Person), ["notes"], ["notes"], person.RowVersion);
        var profile = new PutPersonProfileRequest
        {
            RowVersion = updated.RowVersion, FirstName = updated.FirstName, LastName = updated.LastName,
            Email = updated.Email, EmploymentType = updated.EmploymentType, EmploymentStatus = updated.EmploymentStatus,
            CompanyId = null, CostCenterId = null, Notes = "Edición desde el perfil del árbol"
        };
        Assert.Equal(HttpStatusCode.OK, await Send(HttpMethod.Put, $"/api/organizationtree/personprofile/{person.PublicId}",
            JsonSerializer.Serialize(profile, jsonOptions)));
        await VerifyDirectAudit(nameof(Person), ["firstName", "lastName", "email", "employmentType", "employmentStatus", "companyId", "costCenterId", "notes", "terminationDate"],
            ["notes"], updated.RowVersion);
        updated = await verification.Persons.AsNoTracking().SingleAsync();
        var alias = JsonSerializer.SerializeToNode(PutPersonRequest.From(await new PersonPublicBoundaryService(verification)
            .ToResponseAsync(updated)), jsonOptions)!.AsObject();
        alias["notes"] = "Edición desde el alias POST";
        Assert.Equal(HttpStatusCode.OK, await Send(HttpMethod.Post, personRoute + "/update", alias.ToJsonString()));
        await VerifyDirectAudit(nameof(Person), ["employeeNumber", "firstName", "lastName", "email", "documentNumber",
            "employmentType", "employmentStatus", "hireDate", "terminationDate", "companyId", "costCenterId", "notes"],
            ["notes"], updated.RowVersion);
        updated = await verification.Persons.AsNoTracking().SingleAsync();
        var proposal = await client.PatchAsJsonAsync(personRoute,
            new { rowVersion = updated.RowVersion, changes = new { firstName = "Propuesta HTTP", lastName = updated.LastName, employmentStatus = "Inactive" } });
        Assert.Equal(HttpStatusCode.Accepted, proposal.StatusCode);
        var receipt = (await proposal.Content.ReadFromJsonAsync<GovernedUpdateReceipt>())!;
        Assert.False(receipt.Saved);
        Assert.NotEqual(Guid.Empty, receipt.ReconciliationTaskId);
        Assert.Equal(updated.FirstName, (await verification.Persons.AsNoTracking().SingleAsync()).FirstName);
        var personTask = await verification.ExecutionQueueItems.AsNoTracking().SingleAsync(x => x.PublicId == receipt.ReconciliationTaskId);
        using (var payload = JsonDocument.Parse(personTask.PayloadJson))
        {
            Assert.Equal(Convert.ToBase64String(updated.RowVersion), payload.RootElement.GetProperty("baseRowVersion").GetString());
            var intent = payload.RootElement.GetProperty("updateIntent");
            Assert.Equal(new[] { "firstName", "lastName", "employmentStatus" }, intent.GetProperty("RequestedProperties").EnumerateArray().Select(x => x.GetString()));
            Assert.Equal(new[] { "firstName", "employmentStatus" }, intent.GetProperty("ChangedProperties").EnumerateArray().Select(x => x.GetString()));
        }

        var unitPolicy = new ActionGovernancePolicy { Code = "UNIT-HTTP-ATTRS", Name = "Edición inmediata de Unidad",
            EntityType = nameof(OrganizationUnit), OperationType = ExecutionOperationTypes.UpdateAttributes,
            ExecutionMode = ActionExecutionModes.Immediate, Status = GovernancePolicyStatuses.Active };
        verification.Add(unitPolicy); await verification.SaveChangesAsync();
        var unitDto = (await UnitService(verification).GetUpdateAsync(unit.PublicId))!;
        var tree = new PutOrganizationTreeNodeRequest { Id = unit.PublicId, Type = "unit", Code = unitDto.Code,
            Name = unitDto.Name, Description = "Edición desde el árbol", Status = unitDto.Status,
            OrganizationUnitTypeId = unitDto.OrganizationUnitTypeId, ParentId = unitDto.ParentId,
            CompanyId = unitDto.CompanyId, ResponsiblePersonId = unitDto.ResponsiblePersonId, RowVersion = unitDto.RowVersion,
            OperationReason = "Actualizar la Unidad desde la ruta anterior del organigrama" };
        Assert.Equal(HttpStatusCode.OK, await Send(HttpMethod.Put, "/api/organizationtree/nodes", JsonSerializer.Serialize(tree, jsonOptions)));
        await VerifyDirectAudit(nameof(OrganizationUnit), ["code", "name", "description", "status", "organizationUnitTypeId",
            "parentId", "companyId", "responsiblePersonId", "positions"], ["description"], unit.RowVersion);
        Assert.Equal(tree.OperationReason, (await verification.AuditLogs.AsNoTracking()
            .Where(x => x.Action == "Update" && x.TargetEntityType == nameof(OrganizationUnit))
            .OrderByDescending(x => x.Id).FirstAsync()).Justification);
        unit = await verification.OrganizationUnits.AsNoTracking().SingleAsync();
        unitDto = (await UnitService(verification).GetUpdateAsync(unit.PublicId))!;
        Assert.Equal(HttpStatusCode.OK, await Send(HttpMethod.Put, unitRoute, JsonSerializer.Serialize(unitDto, jsonOptions)));
        unitPolicy.ExecutionMode = ActionExecutionModes.Governed; await verification.SaveChangesAsync();
        Assert.Equal(HttpStatusCode.Accepted, await Send(HttpMethod.Patch, unitRoute,
            JsonSerializer.Serialize(new { rowVersion = unit.RowVersion, changes = new { name = "Propuesta HTTP", description = $" {unit.Description} ", status = "Active", parentId = (Guid?)null } })));
        Assert.Equal(unit.Name, (await verification.OrganizationUnits.AsNoTracking().SingleAsync()).Name);
        Assert.Equal(HttpStatusCode.Conflict, await Send(HttpMethod.Patch, unitRoute,
            JsonSerializer.Serialize(new { rowVersion = new byte[8], changes = new { description = "Obsoleto" } })));
        var unitTask = await verification.ExecutionQueueItems.AsNoTracking().Where(x => x.EntityType == nameof(OrganizationUnit)
            && x.EntityId == unit.Id).OrderByDescending(x => x.Id).FirstAsync();
        await VerifyIntentApplicationAsync(options, personTask.Id, updated.RowVersion,
            ["firstName", "lastName", "employmentStatus"], ["firstName", "employmentStatus"]);
        await VerifyIntentApplicationAsync(options, unitTask.Id, unit.RowVersion,
            ["name", "description", "status", "parentId"], ["name", "status"]);
        await app.StopAsync();

        async Task<HttpStatusCode> Send(HttpMethod method, string route, string json)
        {
            using var response = await client.SendAsync(new HttpRequestMessage(method, route) { Content = new StringContent(json, Encoding.UTF8, "application/json") });
            if (response.StatusCode == HttpStatusCode.BadRequest)
                Assert.DoesNotContain("missing required properties", await response.Content.ReadAsStringAsync(), StringComparison.OrdinalIgnoreCase);
            return response.StatusCode;
        }

        async Task VerifyDirectAudit(string entityType, string[] requested, string[] changed, byte[] baseVersion)
        {
            var audit = await verification.AuditLogs.AsNoTracking().Where(x => x.Action == "Update" && x.TargetEntityType == entityType)
                .OrderByDescending(x => x.Id).FirstAsync();
            var snapshot = JsonNode.Parse(audit.NewValuesJson)!;
            AssertIntent(snapshot["UpdateIntent"]!, requested, changed);
            Assert.Equal(Convert.ToBase64String(baseVersion), snapshot["RowVersion"]!.GetValue<string>());
        }
    }

    private sealed class ProfileControllers : IApplicationFeatureProvider<ControllerFeature>
    {
        public void PopulateFeature(IEnumerable<ApplicationPart> parts, ControllerFeature feature)
        {
            var allowed = new[] { typeof(PersonsController), typeof(OrganizationTreeAdminController), typeof(OrganizationTreeController), typeof(OrganizationTreePersonProfileController) };
            foreach (var controller in feature.Controllers.ToArray())
                if (!allowed.Contains(controller.AsType())) feature.Controllers.Remove(controller);
        }
    }

    private sealed class ProfileAuthentication(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            var role = Request.Headers["X-Test-Role"].ToString();
            if (string.IsNullOrEmpty(role)) return Task.FromResult(AuthenticateResult.NoResult());
            var identity = new ClaimsIdentity([new Claim(ClaimTypes.Name, "prueba-local"), new Claim(ClaimTypes.Role, role)], Scheme.Name);
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), Scheme.Name)));
        }
    }
}
