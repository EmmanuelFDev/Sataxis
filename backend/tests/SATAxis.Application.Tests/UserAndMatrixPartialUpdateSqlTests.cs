using Microsoft.AspNetCore.Http;
using System.Net;
using System.Net.Http.Json;
using System.Reflection;
using System.Security.Claims;
using System.Security.Cryptography;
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
using SATAxis.Application.Matrices;
using SATAxis.Application.Common;
using SATAxis.Infrastructure.Auth;
using SATAxis.Domain.Common;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;


public sealed class UserAndMatrixPartialUpdateSqlTests
{
    private const string Prefix = "SATAxisUserMatrixPatchTest_";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public Task UserProfileAndAuthenticationAreSeparateVersionedCommands() => VerifyAsync("sysusers");
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public Task MatrixGroupProfilePreservesManagedFieldsAndMatrices() => VerifyAsync("matrixgroups");
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public Task MatrixTemplateProfilePreservesFieldsAndResolvesPublicReferences() => VerifyAsync("matrixtemplates");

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
            LocalModelChangeTestActor actor;
            await using (var db = new SataxisDbContext(options))
            {
                await new DatabaseLifecycleService(db, null!, new ConfigurationBuilder().Build(), NullLogger<DatabaseLifecycleService>.Instance).EnsureSchemaAsync();
                await ExplicitGovernanceTestPolicies.ImmediateAsync(db, nameof(SysUser), nameof(MatrixGroup), nameof(MatrixTemplate));
                var person = new Person { EmployeeNumber = "PRUEBA", FirstName = "Persona", LastName = "Prueba", Email = "usuario@example.invalid", EmploymentType = "Employee", EmploymentStatus = "Active" };
                var platform = new TechnicalPlatform { Code = "PRUEBA", Name = "Plataforma de prueba" };
                var group = new MatrixGroup { Code = "GENERADO", Name = "Original", Description = "Conservar", SortOrder = 7 };
                var role = new SysRole { Code = SysRoleCodes.SuperAdministrator, Name = "Administrador", IsSystemRole = true, IsActive = true };
                db.AddRange(person, platform, group, role);
                await db.SaveChangesAsync();
                Assert.All(new[] { person.Id, platform.Id, group.Id, role.Id }, id => Assert.True(id > 0));
                var user = new SysUser { Username = "usuario-prueba", Email = person.Email, DisplayName = person.FullName, PersonId = person.Id,
                    UserType = SysUserTypes.Internal, AuthenticationSource = SysAuthenticationSources.Internal, IsActive = true,
                    PasswordHash = new Pbkdf2PasswordHasher().HashPassword("Ficticia-inicial-123!"), PasswordMetadata = "PBKDF2-SHA256", FailedLoginAttempts = 3 };
                var template = new MatrixTemplate { Code = "PLANTILLA", Name = "Original", Description = "Conservar", MatrixType = "ByUser", TechnicalPlatformId = platform.Id };
                db.AddRange(user, template);
                await db.SaveChangesAsync();
                Assert.All(new[] { user.Id, template.Id }, id => Assert.True(id > 0));
                db.AddRange(new SysUserRole { SysUserId = user.Id, SysRoleId = role.Id, IsSystemAssignment = true },
                    new MatrixTemplateField { MatrixTemplateId = template.Id, InternalName = "campo", DisplayName = "Campo", FieldType = "Text", SortOrder = 1 },
                    new SecurityMatrix { Code = "MATRIZ", Name = "Matriz intacta", MatrixGroupId = group.Id, MatrixType = "ByUser" });
                await db.SaveChangesAsync();
                publicId = resource == "sysusers" ? user.PublicId : resource == "matrixgroups" ? group.PublicId : template.PublicId;
                dependentVersion = await DependentVersion(db, resource);
                actor = new(user);
            }

            var builder = WebApplication.CreateEmptyBuilder(new WebApplicationOptions { ApplicationName = typeof(SysUsersController).Assembly.FullName });
            builder.WebHost.UseKestrel().UseUrls("http://127.0.0.1:0");
            builder.Logging.ClearProviders();
            var secrets = new ConfigurationSecretProtector(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["SATAxis:ConfigurationSecretKey"] = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))
            }).Build());
            builder.Services.AddScoped(_ => new SataxisDbContext(options, configurationSecrets: secrets));
            builder.Services.AddAuthentication("Prueba").AddScheme<AuthenticationSchemeOptions, Authentication>("Prueba", _ => { });
            builder.Services.AddAuthorization();
            builder.Services.AddControllers(mvc => mvc.Filters.Add<PutRequestInputResourceFilter>())
                .AddApplicationPart(typeof(SysUsersController).Assembly)
                .ConfigureApplicationPartManager(manager => manager.FeatureProviders.Add(new SelectedControllers()))
                .AddControllersAsServices().ConfigureApiBehaviorOptions(api => api.InvalidModelStateResponseFactory =
                    context => new BadRequestObjectResult(UpdateRequestValidation.CreateProblem(context)));
            builder.Services.AddTransient(provider => new SysUsersController(
                Users(provider.GetRequiredService<SataxisDbContext>(), actor), null!, null!, provider.GetRequiredService<IOptions<JsonOptions>>()));
            builder.Services.AddTransient(provider =>
            {
                var db = provider.GetRequiredService<SataxisDbContext>();
                return new MatrixGroupsController(Crud<MatrixGroup>(db), MatrixGroups(db, actor), null!, provider.GetRequiredService<IOptions<JsonOptions>>());
            });
            builder.Services.AddTransient(provider =>
            {
                var db = provider.GetRequiredService<SataxisDbContext>();
                var boundary = new MatrixPublicBoundaryService(db);
                var audit = Audit(db);
                return new MatrixTemplatesController(Crud<MatrixTemplate>(db), new MatrixTemplateApplicationService(db, boundary,
                    new AccessChangeTaskApplicationService(db, actor.ForSubmission(), audit: audit), audit),
                    boundary, null!, provider.GetRequiredService<IOptions<JsonOptions>>());
            });
            await using var app = builder.Build();
            app.Use(async (context, next) =>
            {
                try { await next(); }
                catch (Exception exception)
                {
                    context.Response.StatusCode = 500;
                    await context.Response.WriteAsync(exception.ToString());
                }
            });
            app.UseAuthentication();
            app.UseAuthorization();
            app.MapControllers();
            await app.StartAsync();
            using var client = new HttpClient { BaseAddress = new Uri(app.Urls.Single()) };
            var route = $"/api/{resource}/{publicId}";
            Assert.Equal(HttpStatusCode.Unauthorized, await Send(HttpMethod.Patch, route, "{}"));
            client.DefaultRequestHeaders.Add("X-Test-Role", "Lectura");
            foreach (var method in new[] { HttpMethod.Put, HttpMethod.Patch })
                Assert.Equal(HttpStatusCode.Forbidden, await Send(method, route, "{}"));
            if (resource == "sysusers")
                Assert.Equal(HttpStatusCode.Forbidden, await Send(HttpMethod.Put, route + "/authentication", "{}"));
            if (resource == "matrixgroups")
                Assert.Equal(HttpStatusCode.Forbidden, await Send(HttpMethod.Post, route + "/update", "{}"));
            client.DefaultRequestHeaders.Remove("X-Test-Role");
            client.DefaultRequestHeaders.Add("X-Test-Role", SysRoleCodes.SuperAdministrator);
            var original = (await client.GetFromJsonAsync<JsonObject>(route))!;
            var version = original["rowVersion"]!.GetValue<string>();
            Assert.Equal(8, Convert.FromBase64String(version).Length);
            if (resource == "sysusers")
            {
                var listing = (await client.GetFromJsonAsync<JsonObject>("/api/sysusers"))!;
                Assert.Equal(version, Assert.Single(listing["items"]!.AsArray())!["rowVersion"]!.GetValue<string>());
            }
            var name = resource == "sysusers" ? "displayName" : "name";
            var fields = resource switch
            {
                "sysusers" => new[] { "username", "email", "displayName", "isActive", "personId", "sysGroupIds", "sysRoleIds", "sysGroupCollectionVersion", "sysRoleCollectionVersion", "rowVersion" },
                "matrixgroups" => new[] { "name", "description", "rowVersion" },
                _ => new[] { "code", "name", "description", "matrixType", "technicalPlatformId", "businessApplicationId", "fields", "rowVersion" }
            };
            var replacement = new JsonObject();
            foreach (var field in fields) replacement[field] = original[field]?.DeepClone();
            foreach (var field in fields)
            {
                var missing = (JsonObject)replacement.DeepClone();
                missing.Remove(field);
                Assert.Equal(HttpStatusCode.BadRequest, await Send(HttpMethod.Put, route, missing.ToJsonString()));
            }
            Assert.Equal(HttpStatusCode.BadRequest, await Send(HttpMethod.Put, route,
                replacement.ToJsonString().Replace($"\"{name}\":", $"\"{name.ToUpperInvariant()}\":\"Duplicado\",\"{name}\":")));
            Assert.Equal(HttpStatusCode.OK, await Send(HttpMethod.Put, route, replacement.ToJsonString()));
            if (resource == "matrixgroups")
                Assert.Equal(HttpStatusCode.OK, await Send(HttpMethod.Post, route + "/update", replacement.ToJsonString()));
            foreach (var changes in new[] { "{}", "{\"id\":null}", "{\"isDeleted\":true}", "{\"fields\":[{\"internalName\":\"campo\",\"isDeleted\":true}]}", "{\"sysRoles\":[]}",
                "{\"password\":null}", "{\"authenticationSource\":\"Internal\"}", $"{{\"{name}\":null}}", $"{{\"{name}\":\"Uno\",\"{name.ToUpperInvariant()}\":\"Dos\"}}" })
                Assert.Equal(HttpStatusCode.BadRequest, await Send(HttpMethod.Patch, route, Patch(version, changes)));
            Assert.Equal(HttpStatusCode.BadRequest, await Send(HttpMethod.Patch, route, "{\"changes\":{\"" + name + "\":\"Otro\"}}"));
            Assert.Equal(HttpStatusCode.NotFound, await Send(HttpMethod.Patch, $"/api/{resource}/{Guid.NewGuid()}", Patch(version, "{\"" + name + "\":\"Cambio\"}")));
            if (resource == "sysusers")
            {
                Assert.Equal(HttpStatusCode.BadRequest, await Send(HttpMethod.Patch, route, Patch(version, "{\"isActive\":false}")));
                Assert.Equal(HttpStatusCode.BadRequest, await Send(HttpMethod.Patch, route, Patch(version, "{\"username\":\"Otro\"}")));
                Assert.Equal(HttpStatusCode.BadRequest, await Send(HttpMethod.Patch, route, Patch(version, JsonSerializer.Serialize(new { personId = Guid.NewGuid() }))));
            }
            else if (resource == "matrixgroups")
            {
                Assert.Equal(HttpStatusCode.BadRequest, await Send(HttpMethod.Patch, route, Patch(version, "{\"sortOrder\":0}")));
                Assert.Equal(HttpStatusCode.BadRequest, await Send(HttpMethod.Patch, route, Patch(version, "{\"code\":\"OTRO\"}")));
                Assert.Equal(HttpStatusCode.BadRequest, await Send(HttpMethod.Patch, route, Patch(version, JsonSerializer.Serialize(new { name = new string('x', 241) }))));
            }
            else
                Assert.Equal(HttpStatusCode.NotFound, await Send(HttpMethod.Patch, route, Patch(version, JsonSerializer.Serialize(new { technicalPlatformId = Guid.NewGuid() }))));
            Assert.Equal(version, (await client.GetFromJsonAsync<JsonObject>(route))!["rowVersion"]!.GetValue<string>());
            await using (var db = new SataxisDbContext(options)) Assert.Empty(await db.AuditLogs.ToListAsync());

            var change = new JsonObject { [name] = "Editado" };
            if (resource == "sysusers") change["personId"] = null;
            else if (resource == "matrixtemplates") change["technicalPlatformId"] = null;
            else change["description"] = "";
            Assert.Equal(HttpStatusCode.OK, await Send(HttpMethod.Patch, route, Patch(version, change.ToJsonString())));
            var saved = (await client.GetFromJsonAsync<JsonObject>(route))!;
            Assert.Equal("Editado", saved[name]!.GetValue<string>());
            var savedVersion = saved["rowVersion"]!.GetValue<string>();
            Assert.NotEqual(version, savedVersion);
            foreach (var field in fields.Except(change.Select(x => x.Key)).Except(new[] { "rowVersion" }))
                Assert.True(JsonNode.DeepEquals(original[field], saved[field]), field);
            if (resource == "matrixgroups")
            {
                Assert.Equal("GENERADO", saved["code"]!.GetValue<string>());
                Assert.Equal(7, saved["sortOrder"]!.GetValue<int>());
            }
            Assert.Equal(HttpStatusCode.Conflict, await Send(HttpMethod.Patch, route, Patch(version, change.ToJsonString())));
            Assert.Equal(HttpStatusCode.Conflict, await Send(HttpMethod.Put, route, replacement.ToJsonString()));
            Assert.Equal(HttpStatusCode.OK, await Send(HttpMethod.Patch, route, Patch(savedVersion, change.ToJsonString())));
            Assert.Equal(savedVersion, (await client.GetFromJsonAsync<JsonObject>(route))!["rowVersion"]!.GetValue<string>());
            await using (var db = new SataxisDbContext(options))
            {
                Assert.Single(await db.AuditLogs.Where(x => x.Action == "ApplyModelChange").ToArrayAsync());
                Assert.Single(await db.ModelChangeRequests.Where(x => x.Status == "Applied" && x.ExecutionQueueItemId == null).ToArrayAsync());
                Assert.Equal(dependentVersion, await DependentVersion(db, resource));
                if (resource == "sysusers")
                {
                    var user = await db.SysUsers.SingleAsync();
                    Assert.Equal(3, user.FailedLoginAttempts);
                    Assert.True(new Pbkdf2PasswordHasher().VerifyPassword("Ficticia-inicial-123!", user.PasswordHash));
                }
                await AssertRollback(db, resource, publicId, actor);
            }
            Assert.Equal(savedVersion, (await client.GetFromJsonAsync<JsonObject>(route))!["rowVersion"]!.GetValue<string>());
            if (resource == "sysusers")
            {
                var authentication = new JsonObject();
                foreach (var field in fields) authentication[field] = saved[field]?.DeepClone();
                authentication["userType"] = "Internal";
                authentication["password"] = " Nueva-ficticia-123! ";
                authentication["passwordConfirmation"] = " Nueva-ficticia-123! ";
                authentication["rowVersion"] = version;
                Assert.Equal(HttpStatusCode.Conflict, await Send(HttpMethod.Put, route + "/authentication", authentication.ToJsonString()));
                authentication["rowVersion"] = savedVersion;
                authentication["passwordConfirmation"] = "Distinta";
                Assert.Equal(HttpStatusCode.BadRequest, await Send(HttpMethod.Put, route + "/authentication", authentication.ToJsonString()));
                authentication["passwordConfirmation"] = " Nueva-ficticia-123! ";
                authentication["displayName"] = "Ficha y contraseña";
                Assert.Equal(HttpStatusCode.OK, await Send(HttpMethod.Put, route + "/authentication", authentication.ToJsonString()));
                var authenticated = (await client.GetFromJsonAsync<JsonObject>(route))!;
                Assert.Equal("Ficha y contraseña", authenticated[name]!.GetValue<string>());
                savedVersion = authenticated["rowVersion"]!.GetValue<string>();
                await using var verification = new SataxisDbContext(options);
                var user = await verification.SysUsers.SingleAsync();
                Assert.True(new Pbkdf2PasswordHasher().VerifyPassword(" Nueva-ficticia-123! ", user.PasswordHash));
                Assert.Equal(0, user.FailedLoginAttempts);
                var auditText = JsonSerializer.Serialize(await verification.AuditLogs.AsNoTracking().ToListAsync());
                Assert.DoesNotContain("Nueva-ficticia", auditText);
                Assert.DoesNotContain(user.PasswordHash, auditText);
                Assert.DoesNotContain("password", authenticated.ToJsonString(), StringComparison.OrdinalIgnoreCase);
                var proposal = await verification.ModelChangeRequests.AsNoTracking().Include(x => x.Snapshot).OrderBy(x => x.Id).LastAsync();
                Assert.Equal("Applied", proposal.Status);
                Assert.Null(proposal.ExecutionQueueItemId);
                Assert.DoesNotContain("Nueva-ficticia", proposal.PayloadJson + proposal.Snapshot.ApplicationCheckpointJson);
                Assert.Equal(1, await verification.AuditLogs.CountAsync(x => x.Action == "ResetPassword"));
            }
            // Una copia ya seguida no debe aprobar un no-op con una versión que SQL dejó atrás.
            if (resource is "sysusers" or "matrixgroups")
            {
                await using var staleDb = new SataxisDbContext(options);
                if (resource == "sysusers")
                {
                    await staleDb.SysUsers.SingleAsync(x => x.PublicId == publicId);
                    var request = PutSysUserRequest.From((await Users(staleDb, actor).GetSysUserAsync(publicId))!);
                    Assert.Equal(HttpStatusCode.OK, await Send(HttpMethod.Patch, route, Patch(savedVersion, "{\"displayName\":\"Otro actor\"}")));
                    Assert.Equal(OperationStatus.Conflict, (await Users(staleDb, actor).UpdateSysUserAsync(publicId, request)).Status);
                }
                else
                {
                    var current = await staleDb.MatrixGroups.SingleAsync(x => x.PublicId == publicId);
                    var request = PutMatrixGroupRequest.From(current);
                    Assert.Equal(HttpStatusCode.OK, await Send(HttpMethod.Patch, route, Patch(savedVersion, "{\"name\":\"Otro actor\"}")));
                    Assert.Equal(OperationStatus.Conflict, (await MatrixGroups(staleDb, actor).UpdateAsync(publicId, request)).Status);
                }
                savedVersion = (await client.GetFromJsonAsync<JsonObject>(route))!["rowVersion"]!.GetValue<string>();
            }
            // La baja gobernada bloquea el PATCH de ficha.
            await using (var db = new SataxisDbContext(options))
            {
                PublicEntity target = resource == "sysusers" ? await db.SysUsers.SingleAsync()
                    : resource == "matrixgroups" ? await db.MatrixGroups.SingleAsync() : await db.MatrixTemplates.SingleAsync();
                db.ExecutionQueueItems.Add(new ExecutionQueueItem { EntityType = target.GetType().Name, EntityId = target.Id,
                    OperationType = ExecutionOperationTypes.Delete, JobType = "Prueba", Status = ExecutionQueueStatuses.Paused });
                await db.SaveChangesAsync();
            }
            Assert.Equal(HttpStatusCode.Conflict,
                await Send(HttpMethod.Patch, route, Patch(savedVersion, "{\"" + name + "\":\"Bloqueado\"}")));
            Assert.Equal(savedVersion, (await client.GetFromJsonAsync<JsonObject>(route))!["rowVersion"]!.GetValue<string>());
            if (resource == "sysusers")
            {
                Guid historicalPersonId;
                long historicalPersonInternalId;
                await using (var db = new SataxisDbContext(options))
                {
                    var person = await db.Persons.SingleAsync();
                    var user = await db.SysUsers.SingleAsync();
                    actor = await LocalModelChangeTestActor.CreateAsync(db);
                    var pending = await db.ExecutionQueueItems.SingleAsync();
                    pending.Status = ExecutionQueueStatuses.Cancelled;
                    user.IsActive = false;
                    user.PersonId = person.Id;
                    person.IsDeleted = true;
                    historicalPersonId = person.PublicId;
                    historicalPersonInternalId = person.Id;
                    await db.SaveChangesAsync();
                }
                var historical = (await client.GetFromJsonAsync<JsonObject>(route))!;
                Assert.Equal(historicalPersonId, historical["personId"]!.GetValue<Guid>());
                var historicalListing = (await client.GetFromJsonAsync<JsonObject>("/api/sysusers"))!;
                var listedUser = Assert.Single(historicalListing["items"]!.AsArray(), row => row?["id"]?.GetValue<Guid>() == publicId);
                Assert.Equal(historicalPersonId, listedUser!["personId"]!.GetValue<Guid>());
                var historicalVersion = historical["rowVersion"]!.GetValue<string>();
                // No se permite reasignar a una Persona eliminada ni borrar el vínculo por omisión.
                Assert.Equal(HttpStatusCode.BadRequest, await Send(HttpMethod.Patch, route,
                    Patch(historicalVersion, "{\"displayName\":\"No borrar vínculo\"}")));
                await using (var db = new SataxisDbContext(options))
                {
                    var persisted = await db.SysUsers.AsNoTracking().SingleAsync(x => x.PublicId == publicId);
                    Assert.Equal(historicalPersonInternalId, persisted.PersonId);
                    Assert.Equal(historicalVersion, Convert.ToBase64String(persisted.RowVersion));
                }
                // La desvinculación sí requiere una intención explícita.
                Assert.Equal(HttpStatusCode.OK, await Send(HttpMethod.Patch, route, Patch(historicalVersion, "{\"personId\":null}")));
                Assert.Null((await client.GetFromJsonAsync<JsonObject>(route))!["personId"]);
            }
            await app.StopAsync();

            async Task<HttpStatusCode> Send(HttpMethod method, string target, string json)
            {
                using var result = await client.SendAsync(new HttpRequestMessage(method, target) { Content = new StringContent(json, Encoding.UTF8, "application/json") });
                Assert.True((int)result.StatusCode < 500, $"HTTP {(int)result.StatusCode}: {await result.Content.ReadAsStringAsync()}");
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
    private static IAuditWriter Audit(SataxisDbContext db) => new AuditWriter(db, new Actor(), NullLogger<AuditWriter>.Instance);
    private static CrudService<T> Crud<T>(SataxisDbContext db) where T : PublicEntity => new(db, Audit(db));
    private static SysUserSecurityAssignmentService Users(SataxisDbContext db, LocalModelChangeTestActor actor, IAuditWriter? writer = null)
    {
        var audit = writer ?? Audit(db);
        var current = actor.ForSubmission();
        return new(new EfApplicationDataSession(db), audit, new Pbkdf2PasswordHasher(), current,
            new AccessChangeTaskApplicationService(db, current, audit: audit));
    }
    private static MatrixGroupManagementService MatrixGroups(SataxisDbContext db, LocalModelChangeTestActor actor, IAuditWriter? writer = null)
    {
        var audit = writer ?? Audit(db);
        return new(db, new AccessChangeTaskApplicationService(db, actor.ForSubmission(), audit: audit), audit);
    }
    private static Task<byte[]> DependentVersion(SataxisDbContext db, string resource) => resource switch
    {
        "sysusers" => db.SysUserRoles.AsNoTracking().Select(x => x.RowVersion).SingleAsync(),
        "matrixgroups" => db.SecurityMatrices.AsNoTracking().Select(x => x.RowVersion).SingleAsync(),
        _ => db.MatrixTemplateFields.AsNoTracking().Select(x => x.RowVersion).SingleAsync()
    };

    private static async Task AssertRollback(SataxisDbContext db, string resource, Guid id, LocalModelChangeTestActor actor)
    {
        if (resource == "sysusers")
        {
            var request = PutSysUserRequest.From((await Users(db, actor).GetSysUserAsync(id))!);
            var patch = JsonSerializer.Deserialize<PatchRequest<PutSysUserRequest>>(Patch(Convert.ToBase64String(request.RowVersion), "{\"displayName\":\"No persistir\"}"), Json)!;
            await Assert.ThrowsAsync<InvalidOperationException>(() => Users(db, actor, new FailingAudit()).UpdateSysUserAsync(id, PartialUpdateContract<PutSysUserRequest>.Apply(request, patch, Json)));
        }
        else if (resource == "matrixgroups")
        {
            var current = await db.MatrixGroups.SingleAsync(x => x.PublicId == id);
            await Assert.ThrowsAsync<InvalidOperationException>(() => MatrixGroups(db, actor, new FailingAudit()).UpdateAsync(id,
                new PutMatrixGroupRequest { RowVersion = current.RowVersion, Name = "No persistir", Description = current.Description }));
        }
        else
        {
            var current = await db.MatrixTemplates.AsNoTracking().SingleAsync(x => x.PublicId == id);
            current.Name = "No persistir";
            await Assert.ThrowsAsync<InvalidOperationException>(() => new CrudService<MatrixTemplate>(db, new FailingAudit()).UpdateByInternalIdAsync(current.Id, current));
        }
    }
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
    private sealed class SelectedControllers : IApplicationFeatureProvider<ControllerFeature>
    {
        public void PopulateFeature(IEnumerable<ApplicationPart> parts, ControllerFeature feature)
        {
            // Este host prueba los contratos internos; producción mantiene Matrices sin rutas públicas.
            feature.Controllers.Clear();
            feature.Controllers.Add(typeof(SysUsersController).GetTypeInfo());
            feature.Controllers.Add(typeof(MatrixGroupsController).GetTypeInfo());
            feature.Controllers.Add(typeof(MatrixTemplatesController).GetTypeInfo());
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
