using System.Text.Json;
using System.Net;
using System.Net.Http.Json;
using System.Reflection;
using System.Security.Claims;
using System.Text;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ApplicationParts;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using SATAxis.Api.Controllers;
using SATAxis.Api.Security;
using SATAxis.Api.Serialization;
using SATAxis.Api.Validation;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed class CompanyPartialUpdateSqlTests
{
    private const string Prefix = "SATAxisPartialUpdateTest_";

    [LiveSqlServerFact]
    [Trait("Category", "LiveConnector")]
    public async Task PartialUpdatePreservesOtherValuesAndSqlProtectsConcurrencyAuditAndNoOp()
    {
        var database = Prefix + Guid.NewGuid().ToString("N");
        var created = false;
        try
        {
            await ExecuteMasterAsync(database, $"CREATE DATABASE [{database}]");
            created = true;
            var options = new DbContextOptionsBuilder<SataxisDbContext>()
                .UseSqlServer(ConnectionString(database), sql => sql.EnableRetryOnFailure()
                    .CommandTimeout(120).MigrationsHistoryTable("__EFMigrationsHistory", SataxisDbContext.DefaultSchema)).Options;
            long internalId;
            Guid publicId;
            byte[] initialVersion;
            await using (var db = new SataxisDbContext(options))
            {
                await new DatabaseLifecycleService(db, null!, new ConfigurationBuilder().Build(),
                    NullLogger<DatabaseLifecycleService>.Instance).EnsureSchemaAsync();
                var company = new Company { Code = "PATCH", Name = "Original", LegalName = "Razón social", TaxId = "123", Description = "Conservar" };
                db.Companies.Add(company);
                db.ActionGovernancePolicies.Add(new ActionGovernancePolicy
                {
                    Code = "EMPRESA_INMEDIATA", Name = "Edición inmediata de prueba", EntityType = nameof(Company),
                    OperationType = ExecutionOperationTypes.UpdateAttributes, ExecutionMode = ActionExecutionModes.Immediate,
                    Status = GovernancePolicyStatuses.Active
                });
                await db.SaveChangesAsync();
                internalId = company.Id;
                publicId = company.PublicId;
                initialVersion = company.RowVersion.ToArray();
                Assert.True(internalId > 0);
                Assert.Equal(8, initialVersion.Length);
            }

            var updatedVersion = await VerifyHttpAsync(options, publicId, initialVersion);
            await using (var db = new SataxisDbContext(options))
            {
                var company = await db.Companies.SingleAsync(item => item.Id == internalId);
                Assert.Null(company.TaxId);
                Assert.Equal("Original", company.Name);
                Assert.Equal("Razón social", company.LegalName);
                Assert.Equal("Conservar", company.Description);
                Assert.Single(await db.AuditLogs.Where(log => log.Action == "Update").ToListAsync());

                var noOp = Copy(company);
                await Service(db).UpdateByInternalIdAsync(internalId, noOp);
                db.ChangeTracker.Clear();
                company = await db.Companies.SingleAsync(item => item.Id == internalId);
                Assert.Equal(updatedVersion, company.RowVersion);
                Assert.Single(await db.AuditLogs.Where(log => log.Action == "Update").ToListAsync());
            }

            // El fallo posterior de auditoría debe revertir también la escritura del modelo.
            await using (var db = new SataxisDbContext(options))
            {
                var incoming = Copy(await db.Companies.AsNoTracking().SingleAsync(item => item.Id == internalId));
                incoming.Name = "No persistir";
                await Assert.ThrowsAsync<InvalidOperationException>(() =>
                    new CrudService<Company>(db, new FailingAuditWriter()).UpdateByInternalIdAsync(internalId, incoming));
            }
            await using (var db = new SataxisDbContext(options))
            {
                var company = await db.Companies.SingleAsync(item => item.Id == internalId);
                Assert.Equal("Original", company.Name);
                Assert.Equal(updatedVersion, company.RowVersion);
            }

            // Ambos contextos leyeron la misma base. El WHERE de EF debe rechazar al perdedor,
            // aun cuando su entidad rastreada conserve una versión aparentemente coincidente.
            await using (var stale = new SataxisDbContext(options))
            {
                var staleValue = Copy(await stale.Companies.SingleAsync(item => item.Id == internalId));
                await using (var winner = new SataxisDbContext(options))
                {
                    var company = await winner.Companies.SingleAsync(item => item.Id == internalId);
                    company.Name = "Ganador";
                    await winner.SaveChangesAsync();
                }
                var noOp = Copy(staleValue);
                await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => Service(stale).UpdateByInternalIdAsync(internalId, noOp));
            }
            await using (var stale = new SataxisDbContext(options))
            {
                var staleValue = Copy(await stale.Companies.SingleAsync(item => item.Id == internalId));
                await using (var winner = new SataxisDbContext(options))
                {
                    var company = await winner.Companies.SingleAsync(item => item.Id == internalId);
                    company.Description = "Cambio concurrente";
                    await winner.SaveChangesAsync();
                }
                staleValue.Name = "Perdedor";
                await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => Service(stale).UpdateByInternalIdAsync(internalId, staleValue));
            }
            await using (var verification = new SataxisDbContext(options))
            {
                var company = await verification.Companies.SingleAsync(item => item.Id == internalId);
                Assert.Equal("Ganador", company.Name);
                Assert.Equal("Cambio concurrente", company.Description);
                Assert.Single(await verification.AuditLogs.Where(log => log.Action == "Update").ToListAsync());
            }
        }
        finally
        {
            if (created)
            {
                using var pool = new SqlConnection(ConnectionString(database));
                SqlConnection.ClearPool(pool);
                await ExecuteMasterAsync(database, $"ALTER DATABASE [{database}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{database}]");
            }
        }
    }

    private static CrudService<Company> Service(SataxisDbContext db) =>
        new(db, new AuditWriter(db, new Actor(), NullLogger<AuditWriter>.Instance));

    private static async Task<byte[]> VerifyHttpAsync(DbContextOptions<SataxisDbContext> options, Guid publicId, byte[] version)
    {
        // Host aislado: controladores reales, puerto efímero local y autenticación ficticia.
        // No carga Program, perfiles, JWT, credenciales ni la instalación del usuario.
        var builder = WebApplication.CreateEmptyBuilder(new WebApplicationOptions
        {
            EnvironmentName = "Testing", ApplicationName = typeof(CompaniesController).Assembly.GetName().Name
        });
        builder.Configuration.AddInMemoryCollection();
        builder.Logging.ClearProviders();
        builder.WebHost.UseKestrel().UseUrls("http://127.0.0.1:0");
        builder.Services.AddAuthentication("Prueba").AddScheme<AuthenticationSchemeOptions, TestAuthentication>("Prueba", _ => { });
        builder.Services.AddAuthorization();
        builder.Services.AddCatalogContractPermissions();
        builder.Services.AddScoped(_ => new SataxisDbContext(options));
        builder.Services.AddControllers(mvc => mvc.Filters.Add<PutRequestInputResourceFilter>())
            .AddApplicationPart(typeof(CompaniesController).Assembly)
            .ConfigureApplicationPartManager(manager => manager.FeatureProviders.Add(new OnlyUpdateControllers()))
            .AddControllersAsServices()
            .ConfigureApiBehaviorOptions(api => api.InvalidModelStateResponseFactory = context =>
                new BadRequestObjectResult(UpdateRequestValidation.CreateProblem(context)));
        builder.Services.AddTransient(provider =>
        {
            var db = provider.GetRequiredService<SataxisDbContext>();
            var crud = Service(db);
            return new CompaniesController(crud, null!, new CompanyModelService(db, crud,
                new SATAxis.Infrastructure.Operations.AccessChangeTaskApplicationService(db, new Actor()),
                new AuditWriter(db, new Actor(), NullLogger<AuditWriter>.Instance)), provider.GetRequiredService<IOptions<JsonOptions>>());
        });
        await using var app = builder.Build();
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapControllers().ApplyResourcePermissions();
        await app.StartAsync();
        using var client = new HttpClient { BaseAddress = new Uri(app.Urls.Single()) };
        var route = $"/api/companies/{publicId}";
        var token = Convert.ToBase64String(version);
        var validPatch = JsonSerializer.Serialize(new { rowVersion = version, changes = new { taxId = (string?)null } });

        Assert.Equal(HttpStatusCode.Unauthorized, await SendAsync(HttpMethod.Patch, route, validPatch));
        client.DefaultRequestHeaders.Add("X-Test-Role", "SoloLectura");
        Assert.Equal(HttpStatusCode.Forbidden, await SendAsync(HttpMethod.Patch, route, validPatch));
        client.DefaultRequestHeaders.Remove("X-Test-Role");
        client.DefaultRequestHeaders.Add("X-Test-Role", SysRoleCodes.SuperAdministrator);
        foreach (var body in new[]
        {
            "{}", "null", "{\"changes\":{\"name\":\"Inválido\"}}",
            $$$"""{"rowVersion":"{{{token}}}","changes":{}}""",
            $$$"""{"rowVersion":"{{{token}}}","changes":{"id":1}}""",
            $$$"""{"rowVersion":"{{{token}}}","changes":{"rowVersion":"{{{token}}}"}}""",
            $$$"""{"rowVersion":"{{{token}}}","changes":{"name":null}}""",
            $$$"""{"rowVersion":"{{{token}}}","changes":{"name":3}}""",
            $$$"""{"rowVersion":"{{{token}}}","changes":{"name":"Uno","NAME":"Dos"}}"""
        })
            Assert.Equal(HttpStatusCode.BadRequest, await SendAsync(HttpMethod.Patch, route, body));

        var replacement = $$"""{"rowVersion":"{{token}}","code":"PATCH","name":"Original","legalName":"Razón social","taxId":"123","description":"Conservar"}""";
        foreach (var method in new[] { HttpMethod.Put, HttpMethod.Post })
        {
            var target = method == HttpMethod.Put ? route : route + "/update";
            Assert.Equal(HttpStatusCode.BadRequest, await SendAsync(method, target, "{}"));
            Assert.Equal(HttpStatusCode.BadRequest, await SendAsync(method, target, replacement.Replace(",\"taxId\":\"123\"", "")));
            Assert.Equal(HttpStatusCode.BadRequest, await SendAsync(method, target, replacement.Replace("\"name\":", "\"NAME\":\"Duplicado\",\"name\":")));
            Assert.Equal(HttpStatusCode.BadRequest, await SendAsync(method, target, replacement.Replace("\"code\":", "\"isDeleted\":true,\"code\":")));
            Assert.Equal(HttpStatusCode.OK, await SendAsync(method, target, replacement));
        }
        Assert.Equal(HttpStatusCode.NotFound, await SendAsync(HttpMethod.Patch, $"/api/companies/{Guid.NewGuid()}", validPatch));
        Assert.Equal(HttpStatusCode.MethodNotAllowed, await SendAsync(HttpMethod.Put, $"/api/sodviolations/{Guid.NewGuid()}", "{}"));
        Assert.Equal(HttpStatusCode.MethodNotAllowed, await SendAsync(HttpMethod.Patch, $"/api/sodviolations/{Guid.NewGuid()}", "{}"));
        Assert.Equal(HttpStatusCode.NotFound, await SendAsync(HttpMethod.Post, $"/api/sodviolations/{Guid.NewGuid()}/update", "{}"));

        using var response = await client.SendAsync(new HttpRequestMessage(HttpMethod.Patch, route)
        {
            Content = new StringContent(validPatch, Encoding.UTF8, "application/json")
        });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var saved = (await response.Content.ReadFromJsonAsync<Company>())!;
        Assert.Null(saved.TaxId);
        Assert.NotEqual(version, saved.RowVersion);
        Assert.Equal(HttpStatusCode.Conflict, await SendAsync(HttpMethod.Patch, route, validPatch));
        await app.StopAsync();
        return saved.RowVersion;

        async Task<HttpStatusCode> SendAsync(HttpMethod method, string target, string json)
        {
            using var result = await client.SendAsync(new HttpRequestMessage(method, target)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json")
            });
            if (result.StatusCode == HttpStatusCode.BadRequest)
            {
                var body = await result.Content.ReadAsStringAsync();
                Assert.DoesNotContain("could not be converted", body, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("missing required properties", body, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("SATAxis.Application", body, StringComparison.Ordinal);
            }
            return result.StatusCode;
        }
    }

    private static Company Copy(Company company) => new()
    {
        Code = company.Code, Name = company.Name, LegalName = company.LegalName, TaxId = company.TaxId,
        Description = company.Description, RowVersion = company.RowVersion.ToArray()
    };

    private static string ConnectionString(string database) => new SqlConnectionStringBuilder
    {
        DataSource = "localhost", InitialCatalog = database, IntegratedSecurity = true, Encrypt = false, ConnectTimeout = 10
    }.ConnectionString;

    private static async Task ExecuteMasterAsync(string database, string sql)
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

    private sealed class Actor : ICurrentSysUserService
    {
        public Guid? SysUserPublicId => null;
        public string Username => "prueba-actualización-parcial";
        public IReadOnlyList<string> Roles => [SysRoleCodes.SuperAdministrator];
        public string IpAddress => "127.0.0.1";
        public string UserAgent => "Prueba SQL aislada";
        public string CorrelationId => "prueba-patch";
        public string RequestPath => "/api/companies";
        public string HttpMethod => "PATCH";
    }

    private sealed class OnlyUpdateControllers : IApplicationFeatureProvider<ControllerFeature>
    {
        public void PopulateFeature(IEnumerable<ApplicationPart> parts, ControllerFeature feature)
        {
            foreach (var controller in feature.Controllers.ToArray())
                if (controller.AsType() != typeof(CompaniesController) && controller.AsType() != typeof(SoDViolationsController))
                    feature.Controllers.Remove(controller);
        }
    }

    private sealed class TestAuthentication(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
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

    private sealed class FailingAuditWriter : IAuditWriter
    {
        public Task WriteAsync(string action, string targetEntityType, Guid? targetEntityPublicId,
            object? oldValues = null, object? newValues = null, string result = "Success", string justification = "",
            CancellationToken cancellationToken = default, string? module = null, string? category = null,
            string? severity = null, string? eventType = null, string? message = null, string? errorCode = null,
            string? source = null, Guid? sysUserPublicIdOverride = null, string? usernameOverride = null)
            => throw new InvalidOperationException("Fallo de auditoría simulado.");
    }
}
