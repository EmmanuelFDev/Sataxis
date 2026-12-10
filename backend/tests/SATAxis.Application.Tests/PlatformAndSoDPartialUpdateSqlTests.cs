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
using SATAxis.Application.DynamicQueries;
using SATAxis.Application.Operations;
using SATAxis.Domain.Common;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.DynamicQueries;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class PlatformAndSoDPartialUpdateSqlTests
{
    private const string Prefix = "SATAxisPlatformSoDPatchTest_";

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public Task PlatformPatchPreservesMetadataAndOwners() => VerifyAsync("technicalplatforms");

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public Task SoDRulePatchPreservesScopeAndEvidence() => VerifyAsync("sodrules");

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
                await ExplicitGovernanceTestPolicies.ImmediateAsync(db, nameof(SoDRule));
                PublicEntity item = resource == "technicalplatforms"
                    ? new TechnicalPlatform { Code = "CAT", Name = "Original", Description = "Conservar", Status = "Active" }
                    : new SoDRule { Code = "CAT", Name = "Original", Description = "Conservar", Status = "Active", DefinitionSource = "Manual",
                        ValidFrom = DateTimeOffset.Parse("2026-01-01T12:34:56Z"), ValidTo = DateTimeOffset.Parse("2028-01-01T18:23:45Z") };
                if (item is SoDRule rule)
                {
                    var platform = new TechnicalPlatform { Code = "PLATAFORMA", Name = "Plataforma" };
                    var application = new BusinessApplication { Code = "APP", Name = "Aplicación" };
                    db.AddRange(platform, application);
                    await db.SaveChangesAsync();
                    var connection = new TechnicalConnection { Code = "CONEXION", Name = "Conexión", TechnicalPlatformId = platform.Id };
                    db.Add(connection);
                    await db.SaveChangesAsync();
                    var connector = new Connector { Code = "CONECTOR", Name = "Conector", TechnicalConnectionId = connection.Id };
                    db.Add(connector);
                    await db.SaveChangesAsync();
                    var first = new TechnicalRole { MaterializationMode = TechnicalRoleMaterializationModes.PlatformEntitlement, Code = "ROL1", Name = "Primero", BusinessApplicationId = application.Id, ConnectorId = connector.Id };
                    var second = new TechnicalRole { MaterializationMode = TechnicalRoleMaterializationModes.PlatformEntitlement, Code = "ROL2", Name = "Segundo", BusinessApplicationId = application.Id, ConnectorId = connector.Id };
                    db.AddRange(first, second, new BusinessApplicationConnector { BusinessApplicationId = application.Id, ConnectorId = connector.Id });
                    await db.SaveChangesAsync();
                    rule.FirstTechnicalRoleId = first.Id;
                    rule.SecondTechnicalRoleId = second.Id;
                    rule.BusinessApplicationId = application.Id;
                    rule.TechnicalPlatformId = platform.Id;
                }
                db.Add(item);
                await db.SaveChangesAsync();
                publicId = item.PublicId;
                Assert.True(item.Id > 0);
                Assert.Equal(8, item.RowVersion.Length);
                if (resource == "technicalplatforms")
                {
                    db.Add(new ActionGovernancePolicy { Code = "PLATAFORMA_INMEDIATA", Name = "Edición inmediata de prueba",
                        EntityType = nameof(TechnicalPlatform), OperationType = ExecutionOperationTypes.UpdateAttributes,
                        ExecutionMode = ActionExecutionModes.Immediate, Status = GovernancePolicyStatuses.Active });
                    await db.SaveChangesAsync();
                    // SQL real comprueba el esquema inicial; el contrato dinámico no admite capacidades de Plataforma.
                    Assert.Equal(0, await db.Database.SqlQueryRaw<int>("""
                        SELECT COUNT(*) AS [Value] FROM sys.columns
                        WHERE object_id = OBJECT_ID(N'[sataxis].[TechnicalPlatform]')
                          AND name IN (N'SupportsConnector', N'SupportsAutomaticRemediation', N'ReadOnlyMode')
                        """).SingleAsync());
                    Assert.Equal(2, await db.Database.SqlQueryRaw<int>("""
                        SELECT COUNT(*) AS [Value] FROM sys.columns
                        WHERE object_id = OBJECT_ID(N'[sataxis].[Connector]')
                          AND name IN (N'SupportsRemediation', N'ReadOnlyMode')
                        """).SingleAsync());
                    var queries = new DynamicEntityQueryService<TechnicalPlatform>(db, new DynamicEntityQueryOptions(), []);
                    var record = Assert.Single((await queries.SearchAsync<TechnicalPlatformDynamicQueryDto>(new() { Fields = ["*"] })).Records);
                    foreach (var field in new[] { "supportsConnector", "supportsAutomaticRemediation", "readOnlyMode" })
                    {
                        Assert.False(record.ContainsKey(field));
                        foreach (var query in new EntityGetManyDto[]
                        {
                            new() { Fields = [field] },
                            new() { Order = [new() { Field = field, Direction = QueryOrderDirection.ASC }] },
                            new() { Filter = new() { Filters = [new() { Field = field, Operator = QueryFilterOperator.EQUAL, Value = JsonSerializer.SerializeToElement(true) }] } }
                        })
                        {
                            var error = await Assert.ThrowsAsync<DynamicEntityQueryException>(() => queries.SearchAsync<TechnicalPlatformDynamicQueryDto>(query));
                            Assert.Equal(400, error.StatusCode);
                        }
                    }
                }
            }

            var builder = WebApplication.CreateEmptyBuilder(new WebApplicationOptions { ApplicationName = typeof(TechnicalPlatformsController).Assembly.FullName });
            builder.WebHost.UseKestrel().UseUrls("http://127.0.0.1:0");
            builder.Logging.ClearProviders();
            builder.Services.AddScoped(_ => new SataxisDbContext(options));
            builder.Services.AddAuthentication("Prueba").AddScheme<AuthenticationSchemeOptions, Authentication>("Prueba", _ => { });
            builder.Services.AddAuthorization();
            builder.Services.AddControllers(mvc => mvc.Filters.Add<PutRequestInputResourceFilter>())
                .AddApplicationPart(typeof(TechnicalPlatformsController).Assembly)
                .ConfigureApplicationPartManager(manager => manager.FeatureProviders.Add(new CatalogControllers()))
                .AddControllersAsServices().ConfigureApiBehaviorOptions(api => api.InvalidModelStateResponseFactory =
                    context => new BadRequestObjectResult(UpdateRequestValidation.CreateProblem(context)));
            builder.Services.AddTransient(provider =>
            {
                var db = provider.GetRequiredService<SataxisDbContext>();
                return new TechnicalPlatformsController(Service<TechnicalPlatform>(db), null!, new AccessCatalogPublicBoundaryService(db),
                    new TechnicalCatalogLifecycleService(db, Audit(db), null!, null!), new TechnicalPlatformModelService(db, Service<TechnicalPlatform>(db), new AccessCatalogPublicBoundaryService(db), null!, Audit(db)), provider.GetRequiredService<IOptions<JsonOptions>>());
            });
            builder.Services.AddTransient(provider =>
            {
                var db = provider.GetRequiredService<SataxisDbContext>();
                return new SoDRulesController(Service<SoDRule>(db), new AccessCatalogPublicBoundaryService(db),
                    new SoDRuleLifecycleService(db, null!, Audit(db)), null!, new CatalogUpdateExecution(new EfApplicationDataSession(db)), provider.GetRequiredService<IOptions<JsonOptions>>());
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
            var contract = resource == "technicalplatforms" ? typeof(PutTechnicalPlatformRequest) : typeof(PutSoDRuleRequest);
            var fields = contract.GetProperties().Where(property => property.GetCustomAttributes(typeof(System.Text.Json.Serialization.JsonRequiredAttribute), true).Length > 0)
                .Select(property => JsonNamingPolicy.CamelCase.ConvertName(property.Name));
            foreach (var field in fields) replacement[field] = original[field]?.DeepClone();

            if (resource == "technicalplatforms")
            {
                foreach (var field in new[] { "supportsConnector", "supportsAutomaticRemediation", "readOnlyMode" })
                {
                    Assert.False(original.ContainsKey(field));
                    Assert.Equal(HttpStatusCode.BadRequest, await Send(HttpMethod.Patch, route,
                        Patch(version, new JsonObject { [field] = true }.ToJsonString())));
                    var obsolete = (JsonObject)replacement.DeepClone();
                    obsolete[field] = true;
                    Assert.Equal(HttpStatusCode.BadRequest, await Send(HttpMethod.Put, route, obsolete.ToJsonString()));
                    Assert.Equal(HttpStatusCode.BadRequest, await Send(HttpMethod.Post, route + "/update", obsolete.ToJsonString()));
                }
            }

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
            foreach (var changes in new[] { "{}", "{\"id\":null}", "{\"isDeleted\":true}", "{\"suggestedBySecurityMatrixVersionId\":null}", "{\"createdAt\":null}", "{\"name\":null}", "{\"status\":\"Unknown\"}", "{\"name\":\"Uno\",\"NAME\":\"Dos\"}" })
                Assert.Equal(HttpStatusCode.BadRequest, await Send(HttpMethod.Patch, route, Patch(version, changes)));
            if (resource == "sodrules")
            {
                foreach (var changes in new[] { "{\"firstTechnicalRoleId\":null}", "{\"severity\":\"Desconocida\"}", "{\"validTo\":\"2025-01-01T00:00:00Z\"}" })
                    Assert.Equal(HttpStatusCode.BadRequest, await Send(HttpMethod.Patch, route, Patch(version, changes)));
                Assert.Equal(HttpStatusCode.BadRequest, await Send(HttpMethod.Patch, route, Patch(version,
                    JsonSerializer.Serialize(new { secondTechnicalRoleId = original["firstTechnicalRoleId"]!.GetValue<Guid>() }))));
            }
            Assert.Equal(HttpStatusCode.BadRequest, await Send(HttpMethod.Patch, route, Patch(version, JsonSerializer.Serialize(new { code = new string('X', 451) }))));
            Assert.Equal(HttpStatusCode.NotFound, await Send(HttpMethod.Patch, $"/api/{resource}/{Guid.NewGuid()}", Patch(version, "{\"name\":\"Cambio\"}")));
            Assert.Equal(version, (await client.GetFromJsonAsync<JsonObject>(route))!["rowVersion"]!.GetValue<string>());
            await using (var db = new SataxisDbContext(options)) Assert.Empty(await db.AuditLogs.ToListAsync());
            Assert.Equal(HttpStatusCode.OK, await Send(HttpMethod.Patch, route, Patch(version, "{\"name\":\"Editado\"}")));
            var saved = (await client.GetFromJsonAsync<JsonObject>(route))!;
            foreach (var field in replacement.Select(x => x.Key).Except(new[] { "name", "rowVersion" }))
                Assert.True(JsonNode.DeepEquals(original[field], saved[field]), field);
            var savedVersion = saved["rowVersion"]!.GetValue<string>();
            Assert.NotEqual(version, savedVersion);
            Assert.Equal(HttpStatusCode.Conflict, await Send(HttpMethod.Patch, route, Patch(version, "{\"name\":\"Obsoleto\"}")));
            Assert.Equal(HttpStatusCode.Conflict, await Send(HttpMethod.Put, route, replacement.ToJsonString()));
            Assert.Equal(HttpStatusCode.OK, await Send(HttpMethod.Patch, route, Patch(savedVersion, "{\"name\":\"Editado\"}")));
            Assert.Equal(savedVersion, (await client.GetFromJsonAsync<JsonObject>(route))!["rowVersion"]!.GetValue<string>());
            var valueChange = resource == "technicalplatforms" ? "{\"description\":\"\"}" : "{\"requiresAccessException\":false}";
            Assert.Equal(HttpStatusCode.OK, await Send(HttpMethod.Patch, route, Patch(savedVersion, valueChange)));
            saved = (await client.GetFromJsonAsync<JsonObject>(route))!;
            savedVersion = saved["rowVersion"]!.GetValue<string>();
            if (resource == "technicalplatforms") Assert.Equal("", saved["description"]!.GetValue<string>());
            else Assert.False(saved["requiresAccessException"]!.GetValue<bool>());
            await using (var db = new SataxisDbContext(options))
            {
                var auditCount = resource == "technicalplatforms" ? 4 : 2;
                Assert.Equal(auditCount, await db.AuditLogs.CountAsync());
                if (resource == "technicalplatforms")
                {
                    Assert.Equal(2, await db.AuditLogs.CountAsync(value => value.Action == "Update"));
                    Assert.Equal(2, await db.AuditLogs.CountAsync(value => value.Action == "UpdateTechnicalPlatform"));
                }
                var audits = JsonSerializer.Serialize(await db.AuditLogs.ToListAsync());
                Assert.Contains("RequestedProperties", audits);
                Assert.Contains("ChangedProperties", audits);
                Assert.Empty(await db.ExecutionQueueItems.ToListAsync());
                if (resource == "technicalplatforms") await AssertRollbackAsync<TechnicalPlatform>(db, publicId);
                else await AssertRollbackAsync<SoDRule>(db, publicId);
            }
            var afterRollback = (await client.GetFromJsonAsync<JsonObject>(route))!;
            Assert.Equal("Editado", afterRollback["name"]!.GetValue<string>());
            Assert.Equal(savedVersion, afterRollback["rowVersion"]!.GetValue<string>());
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
                if (controller.AsType() != typeof(TechnicalPlatformsController) && controller.AsType() != typeof(SoDRulesController))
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
