using Microsoft.AspNetCore.Http;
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
using SATAxis.Application.Auth;
using SATAxis.Application.Operations;
using SATAxis.Domain.Common;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class SecurityPartialUpdateSqlTests
{
    private const string Prefix = "SATAxisSecurityPatchTest_";

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public Task GroupProfilePreservesAssignmentsAndTheLastAdministrator() => VerifyAsync("sysgroups");

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public Task RoleProfilePreservesAssignmentsAndProtectedRoles() => VerifyAsync("sysroles");

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public Task ProtectedRoleRejectsRemovalOfRecoveryGrant() => VerifyAsync("sysroles", recoveryOnly: true);

    private static async Task VerifyAsync(string resource, bool recoveryOnly = false)
    {
        var database = Prefix + Guid.NewGuid().ToString("N");
        var created = false;
        try
        {
            await MasterAsync(database, $"CREATE DATABASE [{database}]");
            created = true;
            var options = new DbContextOptionsBuilder<SataxisDbContext>().UseSqlServer(ConnectionString(database), sql =>
                sql.EnableRetryOnFailure().CommandTimeout(120).MigrationsHistoryTable("__EFMigrationsHistory", SataxisDbContext.DefaultSchema)).Options;
            Guid publicId, protectedRoleId, actorId, delegateId;
            long delegatedRoleId;
            byte[] userLinkVersion, roleLinkVersion;
            await using (var db = new SataxisDbContext(options))
            {
                await new DatabaseLifecycleService(db, null!, new ConfigurationBuilder().Build(), NullLogger<DatabaseLifecycleService>.Instance).EnsureSchemaAsync();
                var user = new SysUser { Username = "administrador-prueba", DisplayName = "Administrador de prueba", IsActive = true };
                var group = new SysGroup { Code = "GRUPO", Name = "Original", Description = "Conservar", GroupSource = SysGroupSources.Internal, IsActive = true };
                var admin = new SysRole { Code = SysRoleCodes.SuperAdministrator, Name = "Administrador protegido", IsSystemRole = true, IsActive = true };
                var role = new SysRole { Code = "ROL", Name = "Original", Description = "Conservar", SysMenuPermissionsJson = OriginalPermissions, IsActive = true };
                var delegatedUser = new SysUser { Username = "administrador-delegado", Email = "administrador-delegado@example.invalid", IsActive = true };
                var delegatedRole = new SysRole { Code = "DELEGADO", Name = "Delegado", IsActive = true };
                db.AddRange(user, group, admin, role, delegatedUser, delegatedRole);
                db.AddInitialRoleGrants(admin);
                await db.SaveChangesAsync();
                Assert.All(new[] { user.Id, group.Id, admin.Id, role.Id }, id => Assert.True(id > 0));
                db.AddRange(
                    new SysUserGroup { SysUserId = user.Id, SysGroupId = group.Id, Source = SysGroupSources.Internal },
                    new SysGroupRole { SysGroupId = group.Id, SysRoleId = admin.Id, IsSystemAssignment = true },
                    new SysGroupRole { SysGroupId = group.Id, SysRoleId = role.Id });
                db.SysUserRoles.Add(new SysUserRole { SysUserId = delegatedUser.Id, SysRoleId = delegatedRole.Id });
                foreach (var permission in new[] { SysRolePermissions.Read, SysRolePermissions.Create })
                    db.SysRoleResourcePermissions.Add(new SysRoleResourcePermission { SysRoleId = delegatedRole.Id, PermissionKey = permission });
                await db.SaveChangesAsync();
                delegateId = delegatedUser.PublicId;
                delegatedRoleId = delegatedRole.Id;
                publicId = resource == "sysgroups" ? group.PublicId : role.PublicId;
                protectedRoleId = admin.PublicId;
                actorId = user.PublicId;
                userLinkVersion = await db.SysUserGroups.AsNoTracking().Select(x => x.RowVersion).SingleAsync();
                roleLinkVersion = await db.SysGroupRoles.AsNoTracking().Where(x => x.SysRoleId == role.Id).Select(x => x.RowVersion).SingleAsync();
            }

            var builder = WebApplication.CreateEmptyBuilder(new WebApplicationOptions { ApplicationName = typeof(SysGroupsController).Assembly.FullName });
            builder.WebHost.UseKestrel().UseUrls("http://127.0.0.1:0");
            builder.Logging.ClearProviders();
            builder.Services.AddHttpContextAccessor();
            builder.Services.AddScoped(provider =>
            {
                var request = provider.GetRequiredService<IHttpContextAccessor>().HttpContext!.Request;
                if (request.Headers["X-Test-Actor"] == "delegado") return new Actor(delegateId);
                return new Actor(request.Headers["X-Test-Role"] == "Lectura" ? null : actorId);
            });
            builder.Services.AddScoped(provider => new SataxisDbContext(options, provider.GetRequiredService<Actor>()));
            builder.Services.AddAuthentication("Prueba").AddScheme<AuthenticationSchemeOptions, Authentication>("Prueba", _ => { });
            builder.Services.AddAuthorization();
            builder.Services.AddScoped<IResourcePermissionEvaluator>(provider =>
                new ResourcePermissionEvaluator(provider.GetRequiredService<SataxisDbContext>(), provider.GetRequiredService<Actor>()));
            builder.Services.AddCatalogContractPermissions();
            builder.Services.AddControllers(mvc => mvc.Filters.Add<PutRequestInputResourceFilter>())
                .AddApplicationPart(typeof(SysGroupsController).Assembly)
                .ConfigureApplicationPartManager(manager => manager.FeatureProviders.Add(new SecurityControllers()))
                .AddControllersAsServices().ConfigureApiBehaviorOptions(api => api.InvalidModelStateResponseFactory =
                    context => new BadRequestObjectResult(UpdateRequestValidation.CreateProblem(context)));
            builder.Services.AddTransient(provider => new SysGroupsController(
                Service(provider.GetRequiredService<SataxisDbContext>(), provider.GetRequiredService<Actor>(), provider.GetRequiredService<IResourcePermissionEvaluator>()),
                null!, null!, provider.GetRequiredService<IOptions<JsonOptions>>()));
            builder.Services.AddTransient(provider => new SysRolesController(
                Service(provider.GetRequiredService<SataxisDbContext>(), provider.GetRequiredService<Actor>(), provider.GetRequiredService<IResourcePermissionEvaluator>()),
                null!, null!, provider.GetRequiredService<IOptions<JsonOptions>>()));
            await using var app = builder.Build();
            app.UseAuthentication();
            app.UseAuthorization();
            app.MapControllers();
            await app.StartAsync();
            using var client = new HttpClient { BaseAddress = new Uri(app.Urls.Single()) };
            var route = $"/api/{resource}/{publicId}";
            Assert.Equal(HttpStatusCode.Unauthorized, await Send(HttpMethod.Patch, route, "{}"));
            client.DefaultRequestHeaders.Add("X-Test-Role", "Lectura");
            foreach (var method in new[] { HttpMethod.Patch, HttpMethod.Put })
                Assert.Equal(HttpStatusCode.Forbidden, await Send(method, route, "{}"));
            client.DefaultRequestHeaders.Remove("X-Test-Role");
            client.DefaultRequestHeaders.Add("X-Test-Role", SysRoleCodes.SuperAdministrator);
            if (recoveryOnly)
            {
                await VerifyProtectedRoleAsync();
                await VerifyDelegatedRoleCreationAsync();
                return;
            }
            var original = (await client.GetFromJsonAsync<JsonObject>(route))!;
            var version = original["rowVersion"]!.GetValue<string>();
            Assert.Equal(8, Convert.FromBase64String(version).Length);
            var listing = (await client.GetFromJsonAsync<JsonObject>($"/api/{resource}"))!;
            Assert.Contains(listing["items"]!.AsArray(), item => item!["id"]!.GetValue<Guid>() == publicId && item["rowVersion"]!.GetValue<string>() == version);
            var fields = resource == "sysgroups"
                ? new[] { "code", "name", "description", "groupSource", "externalAccountName", "isActive", "sysRoleIds", "sysRoleCollectionVersion",
                    "sysUserIds", "sysUserCollectionVersion", "rowVersion" }
                : new[] { "code", "name", "description", "sysMenuPermissionsJson", "isActive", "sysUserIds", "sysGroupIds",
                    "sysUserCollectionVersion", "sysGroupCollectionVersion", "rowVersion" };
            var replacement = new JsonObject();
            foreach (var field in fields) replacement[field] = original[field]?.DeepClone();
            foreach (var field in fields)
            {
                var missing = (JsonObject)replacement.DeepClone();
                missing.Remove(field);
                Assert.Equal(HttpStatusCode.BadRequest, await Send(HttpMethod.Put, route, missing.ToJsonString()));
            }
            Assert.Equal(HttpStatusCode.BadRequest, await Send(HttpMethod.Put, route, replacement.ToJsonString().Replace("\"name\":", "\"NAME\":\"Duplicado\",\"name\":")));
            Assert.Equal(HttpStatusCode.OK, await Send(HttpMethod.Put, route, replacement.ToJsonString()));
            foreach (var changes in new[] { "{}", "{\"id\":null}", "{\"isDeleted\":true}", "{\"isSystemRole\":true}", "{\"isSystemGroup\":true}",
                "{\"sysRoles\":[]}", "{\"sysUsers\":[]}", "{\"name\":null}", "{\"name\":\"Uno\",\"NAME\":\"Dos\"}", "{\"description\":null}" })
                Assert.Equal(HttpStatusCode.BadRequest, await Send(HttpMethod.Patch, route, Patch(version, changes)));
            Assert.Equal(HttpStatusCode.BadRequest, await Send(HttpMethod.Patch, route, Patch(version, JsonSerializer.Serialize(new { name = new string('X', 257) }))));
            Assert.Equal(HttpStatusCode.NotFound, await Send(HttpMethod.Patch, $"/api/{resource}/{Guid.NewGuid()}", Patch(version, "{\"name\":\"Cambio\"}")));

            var selections = resource == "sysgroups"
                ? new[] { ("sysRoleIds", "sysRoleCollectionVersion"), ("sysUserIds", "sysUserCollectionVersion") }
                : new[] { ("sysUserIds", "sysUserCollectionVersion"), ("sysGroupIds", "sysGroupCollectionVersion") };
            foreach (var (selection, collectionVersion) in selections)
            {
                var changes = new JsonObject { [selection] = original[selection]!.DeepClone() };
                Assert.Equal(HttpStatusCode.BadRequest, await Send(HttpMethod.Patch, route, Patch(version, changes.ToJsonString())));
                changes[collectionVersion] = Convert.ToBase64String(new byte[32]);
                Assert.Equal(HttpStatusCode.Conflict, await Send(HttpMethod.Patch, route, Patch(version, changes.ToJsonString())));
                changes[collectionVersion] = original[collectionVersion]!.DeepClone();
                Assert.Equal(HttpStatusCode.OK, await Send(HttpMethod.Patch, route, Patch(version, changes.ToJsonString())));
            }

            if (resource == "sysgroups")
            {
                Assert.Equal(HttpStatusCode.BadRequest, await Send(HttpMethod.Patch, route, Patch(version, "{\"name\":\"No persistir\",\"isActive\":false}")));
                Assert.Equal(HttpStatusCode.BadRequest, await Send(HttpMethod.Patch, route, Patch(version, "{\"code\":\"OTRO\"}")));
            }
            else
            {
                var equivalent = JsonNode.Parse(OriginalPermissions)!.AsObject();
                var permissionRows = equivalent["permissions"]!.AsArray().Reverse().Select(row => row!.DeepClone()).ToArray();
                equivalent["permissions"] = new JsonArray(permissionRows);
                equivalent["updatedAt"] = "2026-07-20T12:00:00Z";
                Assert.Equal(HttpStatusCode.OK, await Send(HttpMethod.Patch, route, Patch(version, JsonSerializer.Serialize(
                    new { sysMenuPermissionsJson = equivalent.ToJsonString(new JsonSerializerOptions { WriteIndented = true }) }))));
                foreach (var invalid in new[] { "[]", "null", "{\"permissions\":[]}", "{\"version\":2,\"permissions\":[{\"menuKey\":\"sysusers\",\"view\":\"true\"}]}", "{\"version\":2,\"version\":1,\"permissions\":[]}" })
                    Assert.Equal(HttpStatusCode.BadRequest, await Send(HttpMethod.Patch, route, Patch(version, JsonSerializer.Serialize(new { sysMenuPermissionsJson = invalid }))));
                await VerifyProtectedRoleAsync();
            }
            Assert.Equal(version, (await client.GetFromJsonAsync<JsonObject>(route))!["rowVersion"]!.GetValue<string>());
            await using (var db = new SataxisDbContext(options)) Assert.Empty(await db.AuditLogs.ToListAsync());

            // El Administrador IAM puede consultar Grupos, pero sólo Super Administrador puede modificarlos.
            client.DefaultRequestHeaders.Remove("X-Test-Role");
            client.DefaultRequestHeaders.Add("X-Test-Role", SysRoleCodes.IamAdministrator);
            Assert.Equal(HttpStatusCode.Forbidden,
                await Send(HttpMethod.Patch, route, Patch(version, "{\"name\":\"Original\"}")));
            client.DefaultRequestHeaders.Remove("X-Test-Role");
            client.DefaultRequestHeaders.Add("X-Test-Role", SysRoleCodes.SuperAdministrator);

            Assert.Equal(HttpStatusCode.OK, await Send(HttpMethod.Patch, route, Patch(version, "{\"name\":\"Editado\",\"description\":\"\"}")));
            var saved = (await client.GetFromJsonAsync<JsonObject>(route))!;
            Assert.Equal("Editado", saved["name"]!.GetValue<string>());
            Assert.Equal("", saved["description"]!.GetValue<string>());
            foreach (var field in fields.Except(new[] { "name", "description", "rowVersion" }))
                Assert.True(JsonNode.DeepEquals(original[field], saved[field]), field);
            var savedVersion = saved["rowVersion"]!.GetValue<string>();
            Assert.NotEqual(version, savedVersion);
            Assert.Equal(HttpStatusCode.Conflict, await Send(HttpMethod.Patch, route, Patch(version, "{\"name\":\"Obsoleto\"}")));
            Assert.Equal(HttpStatusCode.Conflict, await Send(HttpMethod.Put, route, replacement.ToJsonString()));
            Assert.Equal(HttpStatusCode.OK, await Send(HttpMethod.Patch, route, Patch(savedVersion, "{\"name\":\"Editado\"}")));
            Assert.Equal(savedVersion, (await client.GetFromJsonAsync<JsonObject>(route))!["rowVersion"]!.GetValue<string>());

            await using (var db = new SataxisDbContext(options))
            {
                Assert.Single(await db.AuditLogs.Where(log => log.TargetEntityPublicId == publicId && log.Action == "Update").ToListAsync());
                Assert.Equal(userLinkVersion, await db.SysUserGroups.AsNoTracking().Select(x => x.RowVersion).SingleAsync());
                Assert.Equal(roleLinkVersion, await db.SysGroupRoles.AsNoTracking().Where(x => !x.IsSystemAssignment).Select(x => x.RowVersion).SingleAsync());
                var service = Service(db, new Actor(actorId), audit: new FailingAudit());
                var json = new JsonSerializerOptions(JsonSerializerDefaults.Web);
                if (resource == "sysgroups")
                {
                    var current = (await service.GetGroupAsync(publicId))!;
                    var patch = JsonSerializer.Deserialize<SATAxis.Application.Common.PatchRequest<PutSysGroupRequest>>(Patch(savedVersion, "{\"name\":\"No persistir\"}"), json)!;
                    var request = SATAxis.Application.Common.PartialUpdateContract<PutSysGroupRequest>.Apply(PutSysGroupRequest.From(current), patch, json);
                    await Assert.ThrowsAsync<InvalidOperationException>(() => service.UpdateGroupAsync(publicId, request));
                }
                else
                {
                    var current = (await service.GetRoleAsync(publicId))!;
                    var patch = JsonSerializer.Deserialize<SATAxis.Application.Common.PatchRequest<PutSysRoleRequest>>(Patch(savedVersion, "{\"name\":\"No persistir\"}"), json)!;
                    var request = SATAxis.Application.Common.PartialUpdateContract<PutSysRoleRequest>.Apply(PutSysRoleRequest.From(current), patch, json);
                    await Assert.ThrowsAsync<InvalidOperationException>(() => service.UpdateRoleAsync(publicId, request));
                }
            }
            var afterRollback = (await client.GetFromJsonAsync<JsonObject>(route))!;
            Assert.Equal("Editado", afterRollback["name"]!.GetValue<string>());
            Assert.Equal(savedVersion, afterRollback["rowVersion"]!.GetValue<string>());
            // Un contexto con una entidad ya seguida tampoco puede validar un no-op
            // contra su copia vieja: la comprobación de versión debe consultar SQL.
            await using (var staleDb = new SataxisDbContext(options))
            {
                var staleService = Service(staleDb);
                if (resource == "sysgroups")
                {
                    await staleDb.SysGroups.SingleAsync(x => x.PublicId == publicId);
                    var request = PutSysGroupRequest.From((await staleService.GetGroupAsync(publicId))!);
                    Assert.Equal(HttpStatusCode.OK, await Send(HttpMethod.Patch, route, Patch(savedVersion, "{\"name\":\"Otro actor\"}")));
                    Assert.Equal(OperationStatus.Conflict, (await staleService.UpdateGroupAsync(publicId, request)).Status);
                }
                else
                {
                    await staleDb.SysRoles.SingleAsync(x => x.PublicId == publicId);
                    var request = PutSysRoleRequest.From((await staleService.GetRoleAsync(publicId))!);
                    Assert.Equal(HttpStatusCode.OK, await Send(HttpMethod.Patch, route, Patch(savedVersion, "{\"name\":\"Otro actor\"}")));
                    Assert.Equal(OperationStatus.Conflict, (await staleService.UpdateRoleAsync(publicId, request)).Status);
                }
            }
            var concurrent = (await client.GetFromJsonAsync<JsonObject>(route))!;
            Assert.Equal("Otro actor", concurrent["name"]!.GetValue<string>());
            if (resource == "sysroles")
            {
                Assert.Equal(HttpStatusCode.OK, await Send(HttpMethod.Patch, route,
                    Patch(concurrent["rowVersion"]!.GetValue<string>(), "{\"isActive\":false,\"sysMenuPermissionsJson\":\"{\\\"version\\\":2,\\\"permissions\\\":[]}\"}")));
                var inactive = (await client.GetFromJsonAsync<JsonObject>(route))!;
                Assert.False(inactive["isActive"]!.GetValue<bool>());
                Assert.Equal("{\"version\":2,\"permissions\":[]}", inactive["sysMenuPermissionsJson"]!.GetValue<string>());
            }
            var beforeMembershipChange = (await client.GetFromJsonAsync<JsonObject>(route))!;
            var parentVersion = beforeMembershipChange["rowVersion"]!.GetValue<string>();
            var oldUsersVersion = beforeMembershipChange["sysUserCollectionVersion"]!.GetValue<string>();
            await using (var db = new SataxisDbContext(options))
            {
                var user = new SysUser { Username = "usuario-concurrente", Email = "concurrente@example.invalid", IsActive = true };
                db.Add(user);
                await db.SaveChangesAsync();
                if (resource == "sysgroups")
                {
                    var groupId = await db.SysGroups.Where(group => group.PublicId == publicId).Select(group => group.Id).SingleAsync();
                    db.Add(new SysUserGroup { SysUserId = user.Id, SysGroupId = groupId, Source = SysGroupSources.Internal });
                }
                else
                {
                    var roleId = await db.SysRoles.Where(role => role.PublicId == publicId).Select(role => role.Id).SingleAsync();
                    db.Add(new SysUserRole { SysUserId = user.Id, SysRoleId = roleId });
                }
                await db.SaveChangesAsync();
            }
            var currentMembership = (await client.GetFromJsonAsync<JsonObject>(route))!;
            Assert.Equal(parentVersion, currentMembership["rowVersion"]!.GetValue<string>());
            Assert.NotEqual(oldUsersVersion, currentMembership["sysUserCollectionVersion"]!.GetValue<string>());
            var staleSelection = new JsonObject { ["sysUserIds"] = beforeMembershipChange["sysUserIds"]!.DeepClone() };
            Assert.Equal(HttpStatusCode.BadRequest, await Send(HttpMethod.Patch, route, Patch(parentVersion, staleSelection.ToJsonString())));
            staleSelection["sysUserCollectionVersion"] = oldUsersVersion;
            Assert.Equal(HttpStatusCode.Conflict, await Send(HttpMethod.Patch, route, Patch(parentVersion, staleSelection.ToJsonString())));
            Assert.True(JsonNode.DeepEquals(currentMembership["sysUserIds"], (await client.GetFromJsonAsync<JsonObject>(route))!["sysUserIds"]));
            await app.StopAsync();

            async Task VerifyProtectedRoleAsync()
            {
                var adminRoute = $"/api/sysroles/{protectedRoleId}";
                var admin = (await client.GetFromJsonAsync<JsonObject>(adminRoute))!;
                var adminVersion = admin["rowVersion"]!.GetValue<string>();
                foreach (var changes in new[] { "{\"code\":\"OTRO\"}", "{\"isActive\":false}" })
                    Assert.Equal(HttpStatusCode.BadRequest, await Send(HttpMethod.Patch, adminRoute, Patch(adminVersion, changes)));
                foreach (var protectedGrant in new[] { SysUserPermissions.UpdateAuthentication, SysRolePermissions.Create, SysGroupPermissions.Create })
                {
                    var retainedGrants = SecurityAdministrationPermissions.RecoveryGrants.Where(key => key != protectedGrant).ToArray();
                    Assert.Equal(HttpStatusCode.BadRequest, await Send(HttpMethod.Patch, adminRoute,
                        Patch(adminVersion, JsonSerializer.Serialize(new { resourcePermissionKeys = retainedGrants }))));
                }
                var protectedRole = (await client.GetFromJsonAsync<JsonObject>(adminRoute))!;
                Assert.Equal(adminVersion, protectedRole["rowVersion"]!.GetValue<string>());
                Assert.Contains(SysUserPermissions.UpdateAuthentication,
                    protectedRole["resourcePermissionKeys"]!.AsArray().Select(key => key!.GetValue<string>()));
            }

            async Task VerifyDelegatedRoleCreationAsync()
            {
                const string createRoute = "/api/sysroles";
                string Body(string code) => JsonSerializer.Serialize(new { code, name = code, description = "",
                    sysMenuPermissionsJson = "{}", isActive = false });
                client.DefaultRequestHeaders.Remove("X-Test-Role");
                client.DefaultRequestHeaders.Add("X-Test-Role", "DELEGADO");
                client.DefaultRequestHeaders.Add("X-Test-Actor", "delegado");
                Assert.Equal(HttpStatusCode.Created, await Send(HttpMethod.Post, createRoute, Body("ROL_DELEGADO")));
                await using (var db = new SataxisDbContext(options))
                {
                    await db.SysRoleResourcePermissions.Where(grant => grant.SysRoleId == delegatedRoleId
                        && grant.PermissionKey == SysRolePermissions.Create).ExecuteDeleteAsync();
                }
                Assert.Equal(HttpStatusCode.Forbidden, await Send(HttpMethod.Post, createRoute, Body("ROL_SIN_PERMISO")));
                client.DefaultRequestHeaders.Remove("X-Test-Role");
                client.DefaultRequestHeaders.Add("X-Test-Role", SysRoleCodes.SuperAdministrator);
                Assert.Equal(HttpStatusCode.Forbidden, await Send(HttpMethod.Post, createRoute, Body("ROL_SIN_PERMISO")));
            }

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

    private const string OriginalPermissions = """
        {"version":3,"permissions":[{"menuKey":"sysusers","view":true,"create":false,"edit":false,"delete":false},{"menuKey":"sysgroups","view":false,"create":false,"edit":false,"delete":false}]}
        """;
    private static string Patch(string version, string changes) => "{\"rowVersion\":\"" + version + "\",\"changes\":" + changes + "}";
    private static SysSecurityCatalogService Service(SataxisDbContext db, Actor? actor = null,
        IResourcePermissionEvaluator? permissions = null, IAuditWriter? audit = null)
    {
        actor ??= new Actor();
        audit ??= new AuditWriter(db, actor, NullLogger<AuditWriter>.Instance);
        return new(new EfApplicationDataSession(db), audit, new AccessChangeTaskApplicationService(db, actor, audit: audit), permissions);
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
    private sealed class SecurityControllers : IApplicationFeatureProvider<ControllerFeature>
    {
        public void PopulateFeature(IEnumerable<ApplicationPart> parts, ControllerFeature feature)
        {
            foreach (var controller in feature.Controllers.ToArray())
                if (controller.AsType() != typeof(SysGroupsController) && controller.AsType() != typeof(SysRolesController))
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
    private sealed class Actor(Guid? publicId = null) : ICurrentSysUserService
    {
        public Guid? ModelSubmissionKey { get; } = Guid.NewGuid();
        public Guid? SysUserPublicId => publicId;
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
