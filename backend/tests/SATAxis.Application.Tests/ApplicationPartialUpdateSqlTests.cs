using System.Net;
using System.Net.Http.Json;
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
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using SATAxis.Api.Controllers;
using SATAxis.Api.Serialization;
using SATAxis.Api.Validation;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Domain.Common;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Batch;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class ApplicationPartialUpdateSqlTests
{
    private const string Prefix = "SATAxisApplicationPatchTest_";

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ApplicationAndConnectorEditsProtectAggregateIntentAndAtomicity()
    {
        var database = Prefix + Guid.NewGuid().ToString("N");
        var created = false;
        try
        {
            await MasterAsync(database, $"CREATE DATABASE [{database}]");
            created = true;
            var options = new DbContextOptionsBuilder<SataxisDbContext>().UseSqlServer(ConnectionString(database), sql =>
                sql.EnableRetryOnFailure().CommandTimeout(120).MigrationsHistoryTable("__EFMigrationsHistory", SataxisDbContext.DefaultSchema)).Options;
            Guid applicationId, platformId, secondPlatformId, processId, connectorId, otherConnectorId;
            LocalModelChangeTestActor actor;
            BusinessApplicationManagementService Service(SataxisDbContext db, IAuditWriter? audit = null)
            {
                var submission = actor.ForSubmission();
                audit ??= new AuditWriter(db, submission, NullLogger<AuditWriter>.Instance);
                return new(db, audit, new AccessChangeTaskApplicationService(db, submission, audit: audit), new AccessImpactPopulationQuery(db));
            }
            await using (var db = new SataxisDbContext(options))
            {
                await new DatabaseLifecycleService(db, null!, new ConfigurationBuilder().Build(), NullLogger<DatabaseLifecycleService>.Instance).EnsureSchemaAsync();
                await ApplicationModelSqlTestPolicies.UseImmediateAsync(db);
                actor = await LocalModelChangeTestActor.CreateAsync(db);
                var platform = new TechnicalPlatform { Code = "SQL", Name = "SQL", Status = "Active" };
                var second = new TechnicalPlatform { Code = "WEB", Name = "Web", Status = "Active" };
                var process = new BusinessProcess { Code = "PROCESO", Name = "Proceso", Status = "Active" };
                db.AddRange(platform, second, process);
                await db.SaveChangesAsync();
                var connection = new TechnicalConnection { Code = "CONEXION", Name = "Conexión ficticia", TechnicalPlatformId = platform.Id };
                db.Add(connection);
                await db.SaveChangesAsync();
                var connector = new Connector { Code = "C1", Name = "Conector ficticio", TechnicalConnectionId = connection.Id, Status = "Active" };
                var other = new Connector { Code = "C2", Name = "Otro Conector", TechnicalConnectionId = connection.Id, Status = "Active" };
                db.AddRange(connector, other);
                await db.SaveChangesAsync();
                var service = Service(db);
                var application = await service.CreateAsync(new SaveBusinessApplicationRequest(
                    "APP", "Original", "Conservar", "Medium", null, null, "Active", "Quarterly", [process.PublicId]));
                // La creación reserva la Aplicación hasta que el Worker aplica su definición.
                var creation = await db.ExecutionQueueItems.SingleAsync(x => x.PublicId == application.ModelChangeTaskId);
                await using (var concurrent = new SataxisDbContext(options))
                {
                    await Assert.ThrowsAsync<SATAxis.Application.Common.ResourceVersionConflictException>(() =>
                        Service(concurrent).CreateConnectorAsync(application.PublicId, new(connector.PublicId)));
                    Assert.Empty(await concurrent.BusinessApplicationConnectors.AsNoTracking().ToArrayAsync());
                }
                creation.Status = ExecutionQueueStatuses.Running;
                await db.SaveChangesAsync();
                await service.PrepareModelPopulationAsync(creation.Id);
                await new SoDActivationGuard(db).ExecuteAsync(creation.Id, ct => service.ApplyDefinitionModelAsync(creation.Id, ct));
                db.ChangeTracker.Clear();
                await new ExecutionQueueService(db).CompleteByInternalIdAsync(creation.Id, new(true));
                await Service(db).CreateConnectorAsync(application.PublicId, new SaveBusinessApplicationConnectorRequest(
                    connector.PublicId));
                await Service(db).CreateConnectorAsync(application.PublicId, new SaveBusinessApplicationConnectorRequest(
                    other.PublicId));
                Assert.Equal(2, await db.BusinessApplicationConnectors.CountAsync());
                applicationId = application.PublicId; platformId = platform.PublicId; secondPlatformId = second.PublicId;
                processId = process.PublicId; connectorId = connector.PublicId; otherConnectorId = other.PublicId;
            }
            var builder = WebApplication.CreateEmptyBuilder(new WebApplicationOptions { ApplicationName = typeof(BusinessApplicationsController).Assembly.FullName });
            builder.WebHost.UseKestrel().UseUrls("http://127.0.0.1:0");
            builder.Logging.ClearProviders();
            builder.Services.AddScoped(_ => new SataxisDbContext(options));
            builder.Services.AddAuthentication("Prueba").AddScheme<AuthenticationSchemeOptions, Authentication>("Prueba", _ => { });
            builder.Services.AddAuthorization();
            builder.Services.AddControllers(mvc => mvc.Filters.Add<PutRequestInputResourceFilter>())
                .AddApplicationPart(typeof(BusinessApplicationsController).Assembly)
                .ConfigureApplicationPartManager(manager => manager.FeatureProviders.Add(new ApplicationControllers()))
                .AddControllersAsServices().ConfigureApiBehaviorOptions(api => api.InvalidModelStateResponseFactory =
                    context => new BadRequestObjectResult(UpdateRequestValidation.CreateProblem(context)));
            builder.Services.AddTransient(provider =>
            {
                var db = provider.GetRequiredService<SataxisDbContext>();
                return new BusinessApplicationsController(null!, null!, Service(db), null!,
                    new TechnicalCatalogLifecycleService(db, new AuditWriter(db, actor, NullLogger<AuditWriter>.Instance), null!, null!),
                    provider.GetRequiredService<IOptions<JsonOptions>>());
            });
            await using var app = builder.Build();
            app.UseMiddleware<SATAxis.Api.Middleware.ErrorHandlingMiddleware>();
            app.UseAuthentication(); app.UseAuthorization(); app.MapControllers();
            await app.StartAsync();
            using var client = new HttpClient { BaseAddress = new Uri(app.Urls.Single()) };
            var route = $"/api/applications/{applicationId}";
            Assert.Equal(HttpStatusCode.Unauthorized, await Send(HttpMethod.Patch, route, "{}"));
            client.DefaultRequestHeaders.Add("X-Test-Role", "Lectura");
            Assert.Equal(HttpStatusCode.Forbidden, await Send(HttpMethod.Put, route, "{}"));
            client.DefaultRequestHeaders.Remove("X-Test-Role");
            client.DefaultRequestHeaders.Add("X-Test-Role", SysRoleCodes.SuperAdministrator);
            var original = (await client.GetFromJsonAsync<JsonObject>(route))!;
            var version = original["rowVersion"]!.GetValue<string>();
            var fields = new[] { "code", "name", "description", "criticality", "functionalOwnerPersonId", "technicalOwnerPersonId",
                "status", "certificationFrequency", "businessProcessIds", "rowVersion" };
            var replacement = new JsonObject();
            foreach (var field in fields) replacement[field] = original[field]?.DeepClone();
            foreach (var field in fields)
            {
                var missing = (JsonObject)replacement.DeepClone(); missing.Remove(field);
                Assert.Equal(HttpStatusCode.BadRequest, await Send(HttpMethod.Put, route, missing.ToJsonString()));
            }
            foreach (var invalid in new[] { "{}", "{\"id\":null}", "{\"isDeleted\":true}", "{\"connectorLinks\":[]}",
                "{\"technicalPlatformIds\":[]}", "{\"name\":null}", "{\"name\":\"Uno\",\"NAME\":\"Dos\"}" })
                Assert.Equal(HttpStatusCode.BadRequest, await Send(HttpMethod.Patch, route, Patch(version, invalid)));
            Assert.Equal(HttpStatusCode.BadRequest, await Send(HttpMethod.Patch, route,
                Patch(version, JsonSerializer.Serialize(new { technicalPlatformIds = new[] { platformId, platformId } }))));
            Assert.Equal(HttpStatusCode.OK, await Send(HttpMethod.Put, route, replacement.ToJsonString()));
            Assert.Equal(version, (await client.GetFromJsonAsync<JsonObject>(route))!["rowVersion"]!.GetValue<string>());
            Assert.Equal(HttpStatusCode.OK, await Send(HttpMethod.Patch, route, Patch(version, "{\"name\":\"Editado\"}")));
            var saved = (await client.GetFromJsonAsync<JsonObject>(route))!;
            foreach (var field in fields.Except(new[] { "name", "rowVersion" }))
                Assert.True(JsonNode.DeepEquals(original[field], saved[field]), field);
            Assert.Equal(HttpStatusCode.Conflict, await Send(HttpMethod.Patch, route, Patch(version, "{\"name\":\"Obsoleto\"}")));
            version = saved["rowVersion"]!.GetValue<string>();
            var linkRoute = $"{route}/connectors/{connectorId}";
            var links = (await client.GetFromJsonAsync<JsonArray>($"{route}/connectors"))!;
            var link = links.Single(item => item!["connectorId"]!.GetValue<Guid>() == connectorId)!;
            Assert.Equal(version, link["rowVersion"]!.GetValue<string>());
            Assert.Equal(HttpStatusCode.MethodNotAllowed, await Send(HttpMethod.Put, linkRoute, "{}"));
            Assert.Equal(HttpStatusCode.MethodNotAllowed, await Send(HttpMethod.Patch, linkRoute, Patch(version, "{\"notes\":\"No disponible\"}")));
            var currentVersion = version;
            Assert.Equal(HttpStatusCode.OK, await Send(HttpMethod.Patch, route,
                Patch(currentVersion, JsonSerializer.Serialize(new { businessProcessIds = Array.Empty<Guid>() }))));
            var reordered = (await client.GetFromJsonAsync<JsonObject>(route))!;
            Assert.Equal(platformId, Assert.Single(reordered["technicalPlatformIds"]!.AsArray())!.GetValue<Guid>());
            Assert.Empty(reordered["businessProcessIds"]!.AsArray());
            await using (var db = new SataxisDbContext(options))
            {
                var service = Service(db, new FailingAudit());
                var before = (await service.GetAsync(applicationId))!;
                var partial = JsonSerializer.Deserialize<SATAxis.Application.Common.PatchRequest<PutBusinessApplicationRequest>>(
                    Patch(Convert.ToBase64String(before.RowVersion), JsonSerializer.Serialize(new { name = "No persistir", businessProcessIds = new[] { processId } })),
                    new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
                var update = SATAxis.Application.Common.PartialUpdateContract<PutBusinessApplicationRequest>.Apply(
                    PutBusinessApplicationRequest.From(before), partial, new(JsonSerializerDefaults.Web));
                var failure = await Assert.ThrowsAsync<InvalidOperationException>(() => service.UpdateAsync(applicationId, update));
                Assert.Equal("Fallo de auditoría simulado.", failure.Message);
            }
            Assert.True(JsonNode.DeepEquals(reordered, await client.GetFromJsonAsync<JsonObject>(route)));
            await using (var staleDb = new SataxisDbContext(options))
            {
                var tracked = await staleDb.BusinessApplications.SingleAsync(entity => entity.PublicId == applicationId);
                var service = Service(staleDb);
                var before = PutBusinessApplicationRequest.From((await service.GetAsync(applicationId))!);
                await using (var concurrent = new SataxisDbContext(options))
                {
                    var process = await concurrent.BusinessProcesses.SingleAsync(entity => entity.PublicId == processId);
                    concurrent.Add(new BusinessApplicationBusinessProcess { BusinessApplicationId = tracked.Id, BusinessProcessId = process.Id });
                    await concurrent.SaveChangesAsync();
                }
                await Assert.ThrowsAsync<SATAxis.Application.Common.ResourceVersionConflictException>(() => service.UpdateAsync(applicationId, before));
            }
            await using (var db = new SataxisDbContext(options))
            {
                var audits = JsonSerializer.Serialize(await db.AuditLogs.ToListAsync());
                Assert.Contains("RequestedProperties", audits);
                Assert.Contains("ChangedProperties", audits);
                var creation = Assert.Single(await db.ExecutionQueueItems.ToListAsync());
                Assert.Equal(ExecutionOperationTypes.Create, creation.OperationType);
                Assert.Equal(ExecutionQueueStatuses.Completed, creation.Status);
                Assert.Equal(4, await db.ModelChangeRequests.CountAsync(x => x.Status == ModelChangeRequestStatuses.Applied));
            }
            await app.StopAsync();

            async Task<HttpStatusCode> Send(HttpMethod method, string target, string json)
            {
                using var result = await client.SendAsync(new HttpRequestMessage(method, target) { Content = new StringContent(json, Encoding.UTF8, "application/json") });
                Assert.True((int)result.StatusCode < 500, await result.Content.ReadAsStringAsync());
                return result.StatusCode;
            }
        }
        finally
        {
            if (created)
            {
                using var pool = new SqlConnection(ConnectionString(database));
                SqlConnection.ClearPool(pool);
                await MasterAsync(database, $"ALTER DATABASE [{database}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{database}]");
            }
        }
    }

    private static string Patch(string version, string changes) => "{\"rowVersion\":\"" + version + "\",\"changes\":" + changes + "}";
    private static string ConnectionString(string database) => new SqlConnectionStringBuilder
    { DataSource = "localhost", InitialCatalog = database, IntegratedSecurity = true, Encrypt = false, ConnectTimeout = 10 }.ConnectionString;
    private static async Task MasterAsync(string database, string sql)
    {
        if (!database.StartsWith(Prefix, StringComparison.Ordinal) || !Guid.TryParseExact(database[Prefix.Length..], "N", out _))
            throw new InvalidOperationException("La prueba sólo puede operar sobre su base temporal identificada.");
        await using var connection = new SqlConnection(ConnectionString("master"));
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.CommandTimeout = 120;
        await command.ExecuteNonQueryAsync();
    }
    private sealed class ApplicationControllers : IApplicationFeatureProvider<ControllerFeature>
    {
        public void PopulateFeature(IEnumerable<ApplicationPart> parts, ControllerFeature feature)
        {
            foreach (var controller in feature.Controllers.ToArray())
                if (controller.AsType() != typeof(BusinessApplicationsController))
                    feature.Controllers.Remove(controller);
        }
    }
    private sealed class Authentication(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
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
    private sealed class FailingAudit : IAuditWriter
    {
        public Task WriteAsync(string action, string targetEntityType, Guid? targetEntityPublicId,
            object? oldValues = null, object? newValues = null, string result = "Success", string justification = "",
            CancellationToken cancellationToken = default, string? module = null, string? category = null,
            string? severity = null, string? eventType = null, string? message = null, string? errorCode = null,
            string? source = null, Guid? sysUserPublicIdOverride = null, string? usernameOverride = null)
            => throw new InvalidOperationException("Fallo de auditoría simulado.");
    }
}
