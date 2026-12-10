using System.Net;
using System.Reflection;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using System.Security.Claims;
using System.Text;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.ApplicationParts;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using SATAxis.Api.Serialization;
using SATAxis.Api.Security;
using SATAxis.Api.Validation;
using SATAxis.Application.Abstractions;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

/// <summary>HTTP real y SQL aislado para contratos de edición. No usa configuración ni credenciales instaladas.</summary>
internal sealed class PartialUpdateSqlFixture : IAsyncDisposable
{
    private const string Prefix = "SATAxisPartialUpdateTest_";
    private readonly string _database = Prefix + Guid.NewGuid().ToString("N");
    private bool _created;
    private WebApplication? _app;
    public DbContextOptions<SataxisDbContext> Options { get; private set; } = null!;
    public HttpClient Client { get; private set; } = null!;
    public string? InitialMigration { get; init; }
    public bool ApplyPublicIdentifierResponseFilter { get; init; }
    public bool ResolveCurrentSysUser { get; init; }
    public IReadOnlyCollection<Type> AdditionalControllers { get; init; } = [];
    public IReadOnlyCollection<Type> TestOnlyControllers { get; init; } = [];
    public Action<IServiceCollection>? ConfigureServices { get; init; }
    public Action<WebApplication>? ConfigureApplication { get; init; }
    public string LastResponseBody { get; private set; } = "";

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        // La creación termina antes de observar la cancelación para garantizar la limpieza.
        await MasterAsync($"CREATE DATABASE [{_database}]");
        _created = true;
        Options = TestOptions(_database);
        await using var db = CreateContext();
        if (InitialMigration is not null)
            await db.GetService<IMigrator>().MigrateAsync(InitialMigration, cancellationToken);
        else
            await new DatabaseLifecycleService(db, null!, new ConfigurationBuilder().Build(), NullLogger<DatabaseLifecycleService>.Instance).EnsureSchemaAsync(cancellationToken);
    }

    // El proceso secundario sólo abre una base de esta familia. No es propietario de su ciclo de vida.
    internal static PartialUpdateSqlFixture OpenWorkerPeer(string database) => new() { Options = TestOptions(database) };

    private static DbContextOptions<SataxisDbContext> TestOptions(string database)
    {
        if (!database.StartsWith(Prefix, StringComparison.Ordinal) || !Guid.TryParseExact(database[Prefix.Length..], "N", out _))
            throw new InvalidOperationException("Se esperaba una base temporal de prueba.");
        return new DbContextOptionsBuilder<SataxisDbContext>().UseSqlServer(ConnectionString(database), sql =>
            sql.EnableRetryOnFailure().CommandTimeout(120).MigrationsHistoryTable("__EFMigrationsHistory", SataxisDbContext.DefaultSchema)).Options;
    }

    public SataxisDbContext CreateContext() => new(Options);
    public static ICurrentSysUserService CurrentUser(Guid? publicId = null) => new Actor(publicId);
    public static IAuditWriter Audit(SataxisDbContext db) => new AuditWriter(db, new Actor(), NullLogger<AuditWriter>.Instance);

    public async Task StartAsync<TController>(Func<IServiceProvider, TController> factory, params IInterceptor[] interceptors) where TController : class
    {
        var builder = WebApplication.CreateEmptyBuilder(new WebApplicationOptions { ApplicationName = typeof(TController).Assembly.FullName });
        builder.WebHost.UseKestrel().UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();
        builder.Services.AddScoped(_ => new SataxisDbContext(new DbContextOptionsBuilder<SataxisDbContext>(Options)
            .AddInterceptors(interceptors).Options));
        builder.Services.AddAuthentication("Prueba").AddScheme<AuthenticationSchemeOptions, Authentication>("Prueba", _ => { });
        builder.Services.AddAuthorization();
        builder.Services.AddControllers(mvc =>
            {
                mvc.Filters.Add<PutRequestInputResourceFilter>();
                if (ApplyPublicIdentifierResponseFilter)
                    mvc.Filters.Add<SATAxis.Api.Diagnostics.PublicIdentifierResponseResultFilter>();
            })
            .AddApplicationPart(typeof(TController).Assembly)
            .ConfigureApplicationPartManager(manager => manager.FeatureProviders.Add(new SelectedControllers(
                AdditionalControllers.Append(typeof(TController)).Concat(TestOnlyControllers).ToHashSet(), TestOnlyControllers)))
            .AddControllersAsServices().ConfigureApiBehaviorOptions(api => api.InvalidModelStateResponseFactory =
                context => new Microsoft.AspNetCore.Mvc.BadRequestObjectResult(UpdateRequestValidation.CreateProblem(context)));
        builder.Services.AddTransient(factory);
        ConfigureServices?.Invoke(builder.Services);
        builder.Services.AddCatalogContractPermissions(migratedInstallation: true);
        _app = builder.Build();
        _app.UseMiddleware<SATAxis.Api.Middleware.ErrorHandlingMiddleware>();
        ConfigureApplication?.Invoke(_app);
        _app.UseAuthentication();
        if (ResolveCurrentSysUser) _app.UseMiddleware<SATAxis.Api.Security.CurrentSysUserResolutionMiddleware>();
        _app.UseAuthorization();
        _app.MapControllers().ApplyResourcePermissions();
        await _app.StartAsync();
        Client = new HttpClient { BaseAddress = new Uri(_app.Urls.Single()) };
    }

    public void SetRole(string? role)
    {
        Client.DefaultRequestHeaders.Remove("X-Test-Role");
        if (role is not null) Client.DefaultRequestHeaders.Add("X-Test-Role", role);
    }

    public void SetUser(Guid actor)
    {
        Client.DefaultRequestHeaders.Remove("X-Test-User");
        Client.DefaultRequestHeaders.Add("X-Test-User", actor.ToString("D"));
    }

    public async Task<HttpStatusCode> SendAsync(HttpMethod method, string route, string json)
    {
        using var response = await Client.SendAsync(new HttpRequestMessage(method, route)
            { Content = new StringContent(json, Encoding.UTF8, "application/json") });
        LastResponseBody = await response.Content.ReadAsStringAsync();
        Assert.True((int)response.StatusCode < 500, LastResponseBody);
        return response.StatusCode;
    }

    public async ValueTask DisposeAsync()
    {
        Client?.Dispose();
        if (_app is not null) await _app.DisposeAsync();
        if (!_created) return;
        using var pool = new SqlConnection(ConnectionString(_database));
        SqlConnection.ClearPool(pool);
        await MasterAsync($"ALTER DATABASE [{_database}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{_database}]");
    }

    private static string ConnectionString(string database) => new SqlConnectionStringBuilder
    { DataSource = "localhost", InitialCatalog = database, IntegratedSecurity = true, Encrypt = false, ConnectTimeout = 10 }.ConnectionString;

    private async Task MasterAsync(string sql)
    {
        if (!_database.StartsWith(Prefix, StringComparison.Ordinal) || !Guid.TryParseExact(_database[Prefix.Length..], "N", out _))
            throw new InvalidOperationException("La prueba sólo puede operar sobre su base temporal identificada.");
        await using var connection = new SqlConnection(ConnectionString("master"));
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.CommandTimeout = 120;
        await command.ExecuteNonQueryAsync();
    }

    private sealed class SelectedControllers(IReadOnlySet<Type> controllerTypes, IReadOnlyCollection<Type> testOnlyControllers)
        : IApplicationFeatureProvider<ControllerFeature>
    {
        public void PopulateFeature(IEnumerable<ApplicationPart> parts, ControllerFeature feature)
        {
            foreach (var controller in feature.Controllers.ToArray())
                if (!controllerTypes.Contains(controller.AsType())) feature.Controllers.Remove(controller);
            foreach (var type in testOnlyControllers)
            {
                var controller = type.GetTypeInfo();
                if (!feature.Controllers.Contains(controller)) feature.Controllers.Add(controller);
            }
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
            if (Guid.TryParse(Request.Headers["X-Test-User"].ToString(), out var userId))
                identity.AddClaim(new Claim(ClaimTypes.NameIdentifier, userId.ToString("D")));
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), Scheme.Name)));
        }
    }
    private sealed class Actor(Guid? publicId = null) : ICurrentSysUserService
    {
        public Guid? SysUserPublicId => publicId;
        public string Username => "prueba-contratos";
        public IReadOnlyList<string> Roles => [SysRoleCodes.SuperAdministrator];
        public string IpAddress => "127.0.0.1";
        public string UserAgent => "Prueba SQL aislada";
        public string CorrelationId => "prueba-contratos";
        public string RequestPath => "/api";
        public string HttpMethod => "PATCH";
    }
}
