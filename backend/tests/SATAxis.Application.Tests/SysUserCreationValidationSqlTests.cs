using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SATAxis.Api.Controllers;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Domain.Common;
using SATAxis.Infrastructure.Auth;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Application.Tests;

public sealed class SysUserCreationValidationSqlTests
{
    [LiveSqlServerFact]
    public async Task CreationWithDerivedFieldsCanAssignANewRoleAndRejectInvalidRoleReferences()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var role = new SysRole { Code = "QA_APPROVAL", Name = "Aprobación de prueba", IsActive = true };
        await using (var db = fixture.CreateContext())
        {
            db.Add(role);
            await db.SaveChangesAsync();
        }
        await Start(fixture);
        Assert.Equal(HttpStatusCode.Created, await fixture.SendAsync(HttpMethod.Post, "/api/sysusers",
            """{"username":"qa-user","email":"qa@example.invalid","displayName":"Usuario QA","userType":"ExternalAd","isActive":true,"personId":null}"""));
        using var created = JsonDocument.Parse(fixture.LastResponseBody);
        var id = created.RootElement.GetProperty("id").GetGuid();
        Assert.Equal("Usuario QA", created.RootElement.GetProperty("displayName").GetString());
        var route = $"/api/sysusers/{id}/sysroles";
        var roles = await fixture.Client.GetFromJsonAsync<JsonElement>(route);
        var version = roles.GetProperty("collectionVersion").GetString();
        Assert.Equal(HttpStatusCode.OK, await fixture.SendAsync(HttpMethod.Post, route + "/sync",
            JsonSerializer.Serialize(new { collectionVersion = version, sysRoleIds = new[] { role.PublicId } })));
        using var assigned = JsonDocument.Parse(fixture.LastResponseBody);
        version = assigned.RootElement.GetProperty("collectionVersion").GetString();
        Assert.Equal(HttpStatusCode.BadRequest, await fixture.SendAsync(HttpMethod.Post, route + "/sync",
            JsonSerializer.Serialize(new { collectionVersion = version, sysRoleIds = new[] { Guid.NewGuid() } })));
        Assert.DoesNotContain("Error interno", fixture.LastResponseBody);
        await using var check = fixture.CreateContext();
        Assert.Single(await check.SysUserRoles.ToListAsync());
        Assert.Equal(role.Id, (await check.SysUserRoles.SingleAsync()).SysRoleId);

        Assert.Equal(HttpStatusCode.BadRequest, await fixture.SendAsync(HttpMethod.Post, "/api/sysusers",
            """{"username":null,"email":"email-only@example.invalid","displayName":"Prueba","userType":"ExternalAd","isActive":true,"personId":null}"""));
        Assert.Contains("sAMAccountName", fixture.LastResponseBody);
        Assert.Equal(HttpStatusCode.BadRequest, await fixture.SendAsync(HttpMethod.Post, "/api/sysusers",
            """{"username":"username-only","email":null,"displayName":null,"userType":"ExternalAd","isActive":true,"personId":null}"""));
        Assert.Contains("correo electrónico es obligatorio", fixture.LastResponseBody);
    }

    [LiveSqlServerFact]
    public async Task InvalidUserRequestsReturn400WithTheReasonAndDoNotPersist()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using (var db = fixture.CreateContext())
        {
            db.Add(new SysUser { Username = "existing", Email = "existing@example.invalid", DisplayName = "Existente",
                UserType = "ExternalAd", AuthenticationSource = "ActiveDirectory", IsActive = true });
            await db.SaveChangesAsync();
        }
        await Start(fixture);
        foreach (var (username, email, expected) in new[]
        {
            ("other", "correo-invalido", "correo electrónico válido"),
            ("existing", "other@example.invalid", "Ya existe o existió"),
            ("other", "existing@example.invalid", "Ya existe o existió"),
            ("", "", "correo electrónico es obligatorio"),
            (new string('x', 257), "other@example.invalid", "256 caracteres")
        })
        {
            Assert.Equal(HttpStatusCode.BadRequest, await fixture.SendAsync(HttpMethod.Post, "/api/sysusers",
                JsonSerializer.Serialize(new { username, email, displayName = "Prueba", userType = "ExternalAd",
                    isActive = true, personId = (Guid?)null })));
            Assert.Contains(expected, JsonDocument.Parse(fixture.LastResponseBody).RootElement.GetProperty("error").GetString());
        }
        Assert.Equal(HttpStatusCode.BadRequest, await fixture.SendAsync(HttpMethod.Post, "/api/sysusers",
            """{"username":null,"email":null,"displayName":null,"userType":"ExternalAd","isActive":true,"personId":null}"""));
        Assert.Contains("correo electrónico es obligatorio", fixture.LastResponseBody);
        Assert.Equal(HttpStatusCode.BadRequest, await fixture.SendAsync(HttpMethod.Post, "/api/sysusers",
            """{"username":"no-password","email":null,"displayName":null,"userType":"Internal","isActive":true,"personId":null}"""));
        Assert.Contains("contraseña", fixture.LastResponseBody);
        Assert.Equal(HttpStatusCode.BadRequest, await fixture.SendAsync(HttpMethod.Post, "/api/sysusers",
            """{"username":"no-type","email":null,"displayName":null,"userType":null,"isActive":true,"personId":null}"""));
        using var missingType = JsonDocument.Parse(fixture.LastResponseBody);
        Assert.True(missingType.RootElement.GetProperty("errors").TryGetProperty("UserType", out _));
        Assert.DoesNotContain("field is required", fixture.LastResponseBody);
        await using var check = fixture.CreateContext();
        Assert.Single(await check.SysUsers.ToListAsync());
        Assert.Empty(await check.SysUserRoles.ToListAsync());
    }

    private static async Task Start(PartialUpdateSqlFixture fixture)
    {
        await using (var db = fixture.CreateContext())
        {
            foreach (var operation in new[] { ExecutionOperationTypes.Create, ExecutionOperationTypes.UpdateSystemAssignments })
                db.ActionGovernancePolicies.Add(new ActionGovernancePolicy { Code = "VALIDACION_" + operation,
                    Name = "Validación directa de Usuarios", EntityType = nameof(SysUser), OperationType = operation,
                    ExecutionMode = ActionExecutionModes.Immediate, Status = GovernancePolicyStatuses.Active });
            await db.SaveChangesAsync();
        }
        await fixture.StartAsync(provider =>
        {
            var db = provider.GetRequiredService<SataxisDbContext>();
            var actor = PartialUpdateSqlFixture.CurrentUser();
            var service = new SysUserSecurityAssignmentService(new EfApplicationDataSession(db),
                PartialUpdateSqlFixture.Audit(db), new Pbkdf2PasswordHasher(), actor, new AccessChangeTaskApplicationService(db, actor));
            return new SysUsersController(service, null!, null!);
        });
        fixture.SetRole(SysRoleCodes.SuperAdministrator);
    }
}
