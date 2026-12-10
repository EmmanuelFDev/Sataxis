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
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class ReportDefinitionPartialUpdateSqlTests
{
    private const string Prefix = "SATAxisReportPatchTest_";

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public Task ReportDefinitionPatchPreservesExecutionHistory() => VerifyAsync("reports");

    private static async Task VerifyAsync(string resource)
    {
        var database = Prefix + Guid.NewGuid().ToString("N");
        var created = false;
        try
        {
            await MasterAsync(database, $"CREATE DATABASE [{database}]");
            created = true;
            var options = new DbContextOptionsBuilder<SataxisDbContext>().UseSqlServer(ConnectionString(database), sql =>
                sql.EnableRetryOnFailure().CommandTimeout(120).MigrationsHistoryTable("__EFMigrationsHistory", SataxisDbContext.DefaultSchema)).Options;
            Guid publicId;

            await using (var db = new SataxisDbContext(options))
            {
                await new DatabaseLifecycleService(db, null!, new ConfigurationBuilder().Build(), NullLogger<DatabaseLifecycleService>.Instance).EnsureSchemaAsync();
                var item = new ReportDefinition { Code = "CAT", Name = "Original", Description = "Conservar", IsActive = true };
                foreach (var operation in new[] { ExecutionOperationTypes.UpdateAttributes, ExecutionOperationTypes.Activate, ExecutionOperationTypes.Deactivate })
                    db.Add(new ActionGovernancePolicy { Code = "HTTP" + operation, Name = "Edición inmediata", EntityType = nameof(ReportDefinition),
                        OperationType = operation, ExecutionMode = ActionExecutionModes.Immediate, Status = GovernancePolicyStatuses.Active });
                db.Add(item);
                await db.SaveChangesAsync();
                db.ReportRuns.Add(new ReportRun { ReportDefinitionId = item.Id, RunNumber = "PRUEBA", ReportCode = item.Code,
                    Status = "Completed", Format = "HTML", Content = "Historia intacta", FiltersJson = "{}" });
                await db.SaveChangesAsync();
                publicId = item.PublicId;
                Assert.True(item.Id > 0);
                Assert.Equal(8, item.RowVersion.Length);
            }

            var builder = WebApplication.CreateEmptyBuilder(new WebApplicationOptions { ApplicationName = typeof(ReportsController).Assembly.FullName });
            builder.WebHost.UseKestrel().UseUrls("http://127.0.0.1:0");
            builder.Logging.ClearProviders();
            builder.Services.AddScoped(_ => new SataxisDbContext(options));
            builder.Services.AddAuthentication("Prueba").AddScheme<AuthenticationSchemeOptions, Authentication>("Prueba", _ => { });
            builder.Services.AddAuthorization();
            builder.Services.AddControllers(mvc => mvc.Filters.Add<PutRequestInputResourceFilter>())
                .AddApplicationPart(typeof(ReportsController).Assembly)
                .ConfigureApplicationPartManager(manager => manager.FeatureProviders.Add(new CatalogControllers()))
                .AddControllersAsServices().ConfigureApiBehaviorOptions(api => api.InvalidModelStateResponseFactory =
                    context => new BadRequestObjectResult(UpdateRequestValidation.CreateProblem(context)));
            builder.Services.AddTransient(provider =>
            {
                var db = provider.GetRequiredService<SataxisDbContext>();
                return new ReportsController(Service<ReportDefinition>(db), new ReportService(db, audit: Audit(db)), null!, provider.GetRequiredService<IOptions<JsonOptions>>());
            });
            await using var app = builder.Build();
            app.UseAuthentication();
            app.UseAuthorization();
            app.MapControllers();
            await app.StartAsync();
            using var client = new HttpClient { BaseAddress = new Uri(app.Urls.Single()) };
            var route = $"/api/{resource}/{publicId}";
            Assert.Equal(HttpStatusCode.Unauthorized, await Send(HttpMethod.Patch, route, "{}"));
            client.DefaultRequestHeaders.Add("X-Test-Role", "Lectura");
            foreach (var method in new[] { HttpMethod.Patch, HttpMethod.Put, HttpMethod.Post })
                Assert.Equal(HttpStatusCode.Forbidden, await Send(method, method == HttpMethod.Post ? route + "/update" : route, "{}"));
            client.DefaultRequestHeaders.Remove("X-Test-Role");
            client.DefaultRequestHeaders.Add("X-Test-Role", SysRoleCodes.SuperAdministrator);
            var original = (await client.GetFromJsonAsync<JsonObject>(route))!;
            var version = original["rowVersion"]!.GetValue<string>();
            var replacement = new JsonObject();
            var contract = typeof(PutReportDefinitionRequest);
            var fields = contract.GetProperties().Where(property => property.GetCustomAttributes(typeof(System.Text.Json.Serialization.JsonRequiredAttribute), true).Length > 0)
                .Select(property => JsonNamingPolicy.CamelCase.ConvertName(property.Name));
            foreach (var field in fields) replacement[field] = original[field]?.DeepClone();

            foreach (var method in new[] { HttpMethod.Put, HttpMethod.Post })
            {
                var target = method == HttpMethod.Post ? route + "/update" : route;
                foreach (var field in replacement.Select(x => x.Key).ToArray())
                {
                    var missing = (JsonObject)replacement.DeepClone();
                    missing.Remove(field);
                    Assert.Equal(HttpStatusCode.BadRequest, await Send(method, target, missing.ToJsonString()));
                }
                Assert.Equal(HttpStatusCode.BadRequest, await Send(method, target, replacement.ToJsonString().Replace("\"name\":", "\"NAME\":\"Duplicado\",\"name\":")));
                Assert.Equal(HttpStatusCode.OK, await Send(method, target, replacement.ToJsonString()));
            }
            foreach (var changes in new[] { "{}", "{\"id\":null}", "{\"isDeleted\":true}", "{\"suggestedBySecurityMatrixVersionId\":null}", "{\"createdAt\":null}", "{\"name\":null}", "{\"defaultFormat\":\"Unknown\"}", "{\"name\":\"Uno\",\"NAME\":\"Dos\"}" })
                Assert.Equal(HttpStatusCode.BadRequest, await Send(HttpMethod.Patch, route, Patch(version, changes)));
            Assert.Equal(HttpStatusCode.BadRequest, await Send(HttpMethod.Patch, route, Patch(version, JsonSerializer.Serialize(new { code = new string('X', 451) }))));
            Assert.Equal(HttpStatusCode.NotFound, await Send(HttpMethod.Patch, $"/api/{resource}/{Guid.NewGuid()}", Patch(version, "{\"name\":\"Cambio\"}")));
            Assert.Equal(version, (await client.GetFromJsonAsync<JsonObject>(route))!["rowVersion"]!.GetValue<string>());
            await using (var db = new SataxisDbContext(options)) Assert.Empty(await db.AuditLogs.ToListAsync());
            Assert.Equal(HttpStatusCode.OK, await Send(HttpMethod.Patch, route,
                Patch(version, "{\"name\":\"Editado\"}", "Corrección del nombre de la definición")));
            var saved = (await client.GetFromJsonAsync<JsonObject>(route))!;
            foreach (var field in replacement.Select(x => x.Key).Except(new[] { "name", "rowVersion" }))
                Assert.True(JsonNode.DeepEquals(original[field], saved[field]), field);
            var savedVersion = saved["rowVersion"]!.GetValue<string>();
            Assert.NotEqual(version, savedVersion);
            Assert.Equal(HttpStatusCode.Conflict, await Send(HttpMethod.Patch, route, Patch(version, "{\"name\":\"Obsoleto\"}")));
            Assert.Equal(HttpStatusCode.Conflict, await Send(HttpMethod.Put, route, replacement.ToJsonString()));
            Assert.Equal(HttpStatusCode.OK, await Send(HttpMethod.Patch, route, Patch(savedVersion, "{\"name\":\"Editado\"}")));
            Assert.Equal(savedVersion, (await client.GetFromJsonAsync<JsonObject>(route))!["rowVersion"]!.GetValue<string>());
            var booleanChange = "{\"isActive\":false}";
            Assert.Equal(HttpStatusCode.OK, await Send(HttpMethod.Patch, route, Patch(savedVersion, booleanChange)));
            saved = (await client.GetFromJsonAsync<JsonObject>(route))!;
            savedVersion = saved["rowVersion"]!.GetValue<string>();
            Assert.False(saved["isActive"]!.GetValue<bool>());
            await using (var db = new SataxisDbContext(options))
            {
                var auditRows = await db.AuditLogs.ToListAsync();
                Assert.Equal(4, auditRows.Count);
                Assert.Equal(2, auditRows.Count(audit => audit.Action == "UpdateReportDefinition"));
                Assert.Contains(auditRows, audit => audit.Justification == "Corrección del nombre de la definición"
                    && !string.IsNullOrWhiteSpace(audit.OperationReasonContextJson));
                var audits = JsonSerializer.Serialize(auditRows);
                Assert.Contains("RequestedProperties", audits);
                Assert.Contains("ChangedProperties", audits);
                Assert.Empty(await db.ExecutionQueueItems.ToListAsync());
                var run = await db.ReportRuns.SingleAsync();
                Assert.Equal("Historia intacta", run.Content);
                Assert.Equal("Completed", run.Status);
                await AssertRollbackAsync<ReportDefinition>(db, publicId);
            }
            var afterRollback = (await client.GetFromJsonAsync<JsonObject>(route))!;
            Assert.Equal("Editado", afterRollback["name"]!.GetValue<string>());
            Assert.Equal(savedVersion, afterRollback["rowVersion"]!.GetValue<string>());
            await using (var db = new SataxisDbContext(options))
            {
                db.SystemParameters.Add(new SystemParameter { Key = GovernanceParameterKeys.OperationReasonMode, Value = "Required" });
                await db.SaveChangesAsync();
            }
            Assert.Equal(HttpStatusCode.BadRequest, await Send(HttpMethod.Patch, route,
                Patch(savedVersion, "{\"name\":\"Sin motivo\"}")));
            Assert.Equal(savedVersion, (await client.GetFromJsonAsync<JsonObject>(route))!["rowVersion"]!.GetValue<string>());
            Assert.Equal(HttpStatusCode.OK, await Send(HttpMethod.Patch, route,
                Patch(savedVersion, "{\"name\":\"Motivo exigido\"}", "Actualizar definición para auditoría")));
            await using (var db = new SataxisDbContext(options))
                Assert.Contains(await db.AuditLogs.ToListAsync(), audit => audit.Justification == "Actualizar definición para auditoría");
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

    private static string Patch(string version, string changes, string? operationReason = null)
        => "{\"rowVersion\":\"" + version + "\"," + (operationReason is null ? "" : "\"operationReason\":"
            + JsonSerializer.Serialize(operationReason) + ",") + "\"changes\":" + changes + "}";
    private static async Task AssertRollbackAsync<T>(SataxisDbContext db, Guid publicId) where T : PublicEntity
    {
        var current = await db.Set<T>().AsNoTracking().SingleAsync(x => x.PublicId == publicId);
        // La reflexión aquí sólo prepara el dato de prueba común de tres catálogos; el producto usa DTOs explícitos.
        typeof(T).GetProperty("Name")!.SetValue(current, "No persistir");
        await Assert.ThrowsAsync<InvalidOperationException>(() => new CrudService<T>(db, new FailingAudit()).UpdateByInternalIdAsync(current.Id, current));
        db.ChangeTracker.Clear();
    }
    private static CrudService<T> Service<T>(SataxisDbContext db) where T : PublicEntity => new(db, Audit(db));
    private static IAuditWriter Audit(SataxisDbContext db) => new AuditWriter(db, new Actor(), NullLogger<AuditWriter>.Instance);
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
    private sealed class CatalogControllers : IApplicationFeatureProvider<ControllerFeature>
    {
        public void PopulateFeature(IEnumerable<ApplicationPart> parts, ControllerFeature feature)
        {
            foreach (var controller in feature.Controllers.ToArray())
                if (controller.AsType() != typeof(ReportsController))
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
    private sealed class Actor : ICurrentSysUserService
    {
        public Guid? SysUserPublicId => null;
        public string Username => "prueba-catálogo";
        public IReadOnlyList<string> Roles => [SysRoleCodes.SuperAdministrator];
        public string IpAddress => "127.0.0.1";
        public string UserAgent => "Prueba SQL aislada";
        public string CorrelationId => "prueba-catálogo";
        public string RequestPath => "/api";
        public string HttpMethod => "PATCH";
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
