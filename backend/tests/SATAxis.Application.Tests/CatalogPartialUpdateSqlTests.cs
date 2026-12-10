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
using SATAxis.Api.Security;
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

public sealed class CatalogPartialUpdateSqlTests
{
    private const string Prefix = "SATAxisCatalogPatchTest_";

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public Task CostCenterContractPreservesPersonAndRejectsInvalidDeactivation() => VerifyAsync("costcenters");

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public Task UnitTypeContractPreservesUnitsAndTheirVersions() => VerifyAsync("organizationunittypes");

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public Task BusinessProcessContractPreservesApplicationLinks() => VerifyAsync("businessprocesses");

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
            byte[] dependentVersion;
            await using (var db = new SataxisDbContext(options))
            {
                await new DatabaseLifecycleService(db, null!, new ConfigurationBuilder().Build(), NullLogger<DatabaseLifecycleService>.Instance).EnsureSchemaAsync();
                var company = new Company { Code = "CAT", Name = "Empresa del catálogo" };
                db.Companies.Add(company);
                await db.SaveChangesAsync();
                PublicEntity item = resource switch
                {
                    "costcenters" => new CostCenter { Code = "CAT", Name = "Original", CompanyId = company.Id, Status = "Active" },
                    "organizationunittypes" => new OrganizationUnitType { Code = "CAT", Name = "Original", Description = "Conservar", CompanyId = company.Id, Status = "Active" },
                    _ => new BusinessProcess { Code = "CAT", Name = "Original", Description = "Conservar", CompanyId = company.Id, Status = "Active" }
                };
                db.Add(item);
                await db.SaveChangesAsync();
                publicId = item.PublicId;
                Assert.True(item.Id > 0);
                Assert.Equal(8, item.RowVersion.Length);
                if (resource == "costcenters")
                    db.Persons.Add(new Person { EmployeeNumber = "CAT-P", FirstName = "Persona", LastName = "Conservar", EmploymentType = "Employee", EmploymentStatus = "Active", CompanyId = company.Id, CostCenterId = item.Id });
                else if (resource == "organizationunittypes")
                {
                    db.OrganizationUnits.Add(new OrganizationUnit { Code = "CAT-U", Name = "Unidad intacta", CompanyId = company.Id, OrganizationUnitTypeId = item.Id, Status = "Active" });
                    db.Add(new ActionGovernancePolicy { Code = "TIPO_INMEDIATO", Name = "Edición inmediata de prueba",
                        EntityType = nameof(OrganizationUnitType), OperationType = ExecutionOperationTypes.UpdateAttributes,
                        ExecutionMode = ActionExecutionModes.Immediate, Status = GovernancePolicyStatuses.Active });
                    db.Add(new ActionGovernancePolicy { Code = "TIPO_ESTADO_INMEDIATO", Name = "Estado inmediato de prueba",
                        EntityType = nameof(OrganizationUnitType), OperationType = ExecutionOperationTypes.Deactivate,
                        ExecutionMode = ActionExecutionModes.Immediate, Status = GovernancePolicyStatuses.Active });
                }
                else
                {
                    var application = new BusinessApplication { Code = "CAT-A", Name = "Aplicación intacta" };
                    db.BusinessApplications.Add(application);
                    await db.SaveChangesAsync();
                    db.Set<BusinessApplicationBusinessProcess>().Add(new BusinessApplicationBusinessProcess { BusinessApplicationId = application.Id, BusinessProcessId = item.Id });
                }
                if (resource is "costcenters" or "businessprocesses")
                    foreach (var operation in new[] { ExecutionOperationTypes.UpdateAttributes, ExecutionOperationTypes.Deactivate })
                        db.Add(new ActionGovernancePolicy { Code = "CAT_" + operation, Name = "Edición inmediata de prueba",
                            EntityType = resource == "costcenters" ? nameof(CostCenter) : nameof(BusinessProcess), OperationType = operation,
                            ExecutionMode = ActionExecutionModes.Immediate, Status = GovernancePolicyStatuses.Active });
                await db.SaveChangesAsync();
                dependentVersion = await DependentVersionAsync(db, resource);
            }

            var builder = WebApplication.CreateEmptyBuilder(new WebApplicationOptions { ApplicationName = typeof(CostCentersController).Assembly.FullName });
            builder.WebHost.UseKestrel().UseUrls("http://127.0.0.1:0");
            builder.Logging.ClearProviders();
            builder.Services.AddScoped(_ => new SataxisDbContext(options));
            builder.Services.AddAuthentication("Prueba").AddScheme<AuthenticationSchemeOptions, Authentication>("Prueba", _ => { });
            builder.Services.AddAuthorization();
            builder.Services.AddCatalogContractPermissions();
            builder.Services.AddControllers(mvc => mvc.Filters.Add<PutRequestInputResourceFilter>())
                .AddApplicationPart(typeof(CostCentersController).Assembly)
                .ConfigureApplicationPartManager(manager => manager.FeatureProviders.Add(new CatalogControllers()))
                .AddControllersAsServices().ConfigureApiBehaviorOptions(api => api.InvalidModelStateResponseFactory =
                    context => new BadRequestObjectResult(UpdateRequestValidation.CreateProblem(context)));
            builder.Services.AddTransient(provider =>
            {
                var db = provider.GetRequiredService<SataxisDbContext>();
                var boundary = new RelationshipPublicBoundaryService(db);
                var audit = Audit(db);
                var lifecycle = new FormalOrganizationLifecycleService(db, audit, boundary, null!);
                var costCenters = new CostCenterApplicationService(db, boundary, lifecycle, audit);
                return new CostCentersController(Service<CostCenter>(db), null!, lifecycle, boundary,
                    costCenters, provider.GetRequiredService<IOptions<JsonOptions>>());
            });
            builder.Services.AddTransient(provider =>
            {
                var db = provider.GetRequiredService<SataxisDbContext>();
                return new OrganizationUnitTypesController(Service<OrganizationUnitType>(db), null!, null!, new RelationshipPublicBoundaryService(db),
                    new OrganizationUnitTypeModelService(db, Service<OrganizationUnitType>(db), new RelationshipPublicBoundaryService(db), null!, Audit(db)),
                    provider.GetRequiredService<IOptions<JsonOptions>>());
            });
            builder.Services.AddTransient(provider =>
            {
                var db = provider.GetRequiredService<SataxisDbContext>();
                return new BusinessProcessesController(Service<BusinessProcess>(db), null!, null!, new RelationshipPublicBoundaryService(db), null!, new BusinessProcessModelService(db, Service<BusinessProcess>(db), new RelationshipPublicBoundaryService(db), null!, Audit(db)), provider.GetRequiredService<IOptions<JsonOptions>>());
            });
            await using var app = builder.Build();
            app.UseAuthentication();
            app.UseAuthorization();
            app.MapControllers().ApplyResourcePermissions();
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
            foreach (var field in resource == "costcenters" ? new[] { "code", "name", "companyId", "status", "personIds", "rowVersion" }
                : new[] { "code", "name", "companyId", "description", "status", "rowVersion" })
                replacement[field] = field == "personIds"
                    ? new JsonArray(original["persons"]!.AsArray().Select(person => JsonValue.Create(person!["id"]!.GetValue<Guid>())).ToArray())
                    : original[field]?.DeepClone();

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
            foreach (var changes in new[] { "{}", "{\"id\":null}", "{\"isDeleted\":true}", "{\"company\":{}}", "{\"persons\":[]}", "{\"organizationUnits\":[]}", "{\"businessApplications\":[]}", "{\"tribes\":[]}", "{\"name\":null}", "{\"status\":\"Unknown\"}", "{\"name\":\"Uno\",\"NAME\":\"Dos\"}" })
                Assert.Equal(HttpStatusCode.BadRequest, await Send(HttpMethod.Patch, route, Patch(version, changes)));
            Assert.Equal(HttpStatusCode.NotFound, await Send(HttpMethod.Patch, route, Patch(version, JsonSerializer.Serialize(new { companyId = Guid.NewGuid() }))));
            Assert.Equal(HttpStatusCode.BadRequest, await Send(HttpMethod.Patch, route, Patch(version, JsonSerializer.Serialize(new { name = new string('X', resource == "organizationunittypes" ? 121 : 161) }))));
            Assert.Equal(HttpStatusCode.BadRequest, await Send(HttpMethod.Patch, route, Patch(version, JsonSerializer.Serialize(new { code = new string('X', 65) }))));
            Assert.Equal(HttpStatusCode.NotFound, await Send(HttpMethod.Patch, $"/api/{resource}/{Guid.NewGuid()}", Patch(version, "{\"name\":\"Cambio\"}")));
            if (resource == "costcenters")
                Assert.Equal(HttpStatusCode.Conflict, await Send(HttpMethod.Patch, route, Patch(version, "{\"name\":\"No persistir\",\"status\":\"Inactive\"}")));
            Assert.Equal(version, (await client.GetFromJsonAsync<JsonObject>(route))!["rowVersion"]!.GetValue<string>());
            await using (var db = new SataxisDbContext(options)) Assert.Empty(await db.AuditLogs.ToListAsync());

            Assert.Equal(HttpStatusCode.OK, await Send(HttpMethod.Patch, route, Patch(version, "{\"companyId\":null}")));
            var saved = (await client.GetFromJsonAsync<JsonObject>(route))!;
            Assert.Null(saved["companyId"]);
            Assert.Equal("Original", saved["name"]!.GetValue<string>());
            Assert.Equal("CAT", saved["code"]!.GetValue<string>());
            if (resource != "costcenters") Assert.Equal("Conservar", saved["description"]!.GetValue<string>());
            var savedVersion = saved["rowVersion"]!.GetValue<string>();
            Assert.NotEqual(version, savedVersion);
            Assert.Equal(HttpStatusCode.Conflict, await Send(HttpMethod.Patch, route, Patch(version, "{\"name\":\"Obsoleto\"}")));
            Assert.Equal(HttpStatusCode.Conflict, await Send(HttpMethod.Put, route, replacement.ToJsonString()));
            Assert.Equal(HttpStatusCode.OK, await Send(HttpMethod.Patch, route, Patch(savedVersion, "{\"name\":\"Original\"}")));
            Assert.Equal(savedVersion, (await client.GetFromJsonAsync<JsonObject>(route))!["rowVersion"]!.GetValue<string>());
            if (resource != "costcenters")
            {
                Assert.Equal(HttpStatusCode.OK, await Send(HttpMethod.Patch, route, Patch(savedVersion, "{\"status\":\"inactive\"}")));
                var inactive = (await client.GetFromJsonAsync<JsonObject>(route))!;
                Assert.Equal("Inactive", inactive["status"]!.GetValue<string>());
                savedVersion = inactive["rowVersion"]!.GetValue<string>();
            }
            await using (var db = new SataxisDbContext(options))
            {
                var expectedChanges = resource == "costcenters" ? 1 : 2;
                var capturedAction = resource switch
                {
                    "costcenters" => "SaveCostCenter",
                    "organizationunittypes" => "UpdateOrganizationUnitType",
                    _ => "UpdateBusinessProcess"
                };
                Assert.Equal(expectedChanges, await db.AuditLogs.CountAsync(item => item.Action == "Update"));
                Assert.Equal(expectedChanges, await db.AuditLogs.CountAsync(item => item.Action == capturedAction));
                Assert.Equal(expectedChanges * 2, await db.AuditLogs.CountAsync());
                Assert.Equal(dependentVersion, await DependentVersionAsync(db, resource));
                if (resource == "businessprocesses") Assert.Single(await db.Set<BusinessApplicationBusinessProcess>().ToListAsync());
                // Mismo servicio versionado, con auditoría fallida: el cambio no debe quedar aplicado.
                if (resource == "costcenters") await AssertRollbackAsync<CostCenter>(db, publicId);
                else if (resource == "organizationunittypes") await AssertRollbackAsync<OrganizationUnitType>(db, publicId);
                else await AssertRollbackAsync<BusinessProcess>(db, publicId);
            }
            var afterRollback = (await client.GetFromJsonAsync<JsonObject>(route))!;
            Assert.Equal("Original", afterRollback["name"]!.GetValue<string>());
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
    private static async Task<byte[]> DependentVersionAsync(SataxisDbContext db, string resource) => resource switch
    {
        "costcenters" => await db.Persons.AsNoTracking().Select(x => x.RowVersion).SingleAsync(),
        "organizationunittypes" => await db.OrganizationUnits.AsNoTracking().Select(x => x.RowVersion).SingleAsync(),
        _ => await db.BusinessApplications.AsNoTracking().Select(x => x.RowVersion).SingleAsync()
    };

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
                if (controller.AsType() != typeof(CostCentersController) && controller.AsType() != typeof(OrganizationUnitTypesController) && controller.AsType() != typeof(BusinessProcessesController))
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
