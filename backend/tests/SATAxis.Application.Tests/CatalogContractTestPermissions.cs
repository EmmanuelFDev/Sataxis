using Microsoft.EntityFrameworkCore;
using SATAxis.Infrastructure.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using SATAxis.Api.Security;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Auth;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Tests;

internal static class CatalogContractTestPermissions
{
    internal static void AddInitialRoleGrants(this SataxisDbContext db, SysRole role) =>
        db.SysRoleResourcePermissions.AddRange(ResourcePermissionCatalog.InitialPermissions(role.Code)
            .Select(key => new SysRoleResourcePermission { Role = role, PermissionKey = key }));

    internal static async Task AssignInitialRoleAsync(this SataxisDbContext db, SysUser user, string roleCode)
    {
        var role = await db.SysRoles.SingleOrDefaultAsync(row => row.Code == roleCode);
        if (role is null)
        {
            role = new SysRole { Code = roleCode, Name = roleCode };
            db.SysRoles.Add(role);
            db.AddInitialRoleGrants(role);
        }
        await db.SaveChangesAsync();
        db.SysUserRoles.Add(new SysUserRole { SysUserId = user.Id, SysRoleId = role.Id });
        await db.SaveChangesAsync();
    }

    internal static async Task<ICurrentSysUserService> CreateAdministratorAsync(this SataxisDbContext db)
    {
        var user = new SysUser { Username = $"prueba-administracion-{Guid.NewGuid():N}" };
        db.SysUsers.Add(user);
        await db.AssignInitialRoleAsync(user, SysRoleCodes.SuperAdministrator);
        return PartialUpdateSqlFixture.CurrentUser(user.PublicId);
    }

    internal static void AddCatalogContractPermissions(this IServiceCollection services, bool migratedInstallation = false)
    {
        services.AddHttpContextAccessor();
        services.TryAddScoped<IResourcePermissionEvaluator>(provider =>
            new TestPermissionEvaluator(provider.GetRequiredService<IHttpContextAccessor>(), migratedInstallation));
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IAuthorizationHandler, ResourcePermissionHandler>());
    }

    // Sólo para fixtures HTTP de contratos de actualización que usan una identidad artificial.
    private sealed class TestPermissionEvaluator(IHttpContextAccessor context, bool migratedInstallation) : IResourcePermissionEvaluator
    {
        public Task<IReadOnlyList<string>> ReadCurrentAsync(CancellationToken cancellationToken)
        {
            var actor = context.HttpContext?.User;
            if (actor?.Identity?.IsAuthenticated != true) return Task.FromResult<IReadOnlyList<string>>([]);
            var grants = SysRoleCodes.ReadRoles.Split(',').Where(actor.IsInRole)
                .SelectMany(ResourcePermissionCatalog.InitialPermissions);
            if (migratedInstallation && actor.IsInRole(SysRoleCodes.ConnectorOperator))
                grants = grants.Concat(ResourcePermissionCatalog.Assignable.Select(permission => permission.Key)
                    .Where(key => key.StartsWith("Connector.", StringComparison.Ordinal)
                        || key.StartsWith("TechnicalConnection.", StringComparison.Ordinal)));
            return Task.FromResult<IReadOnlyList<string>>(grants.Distinct(StringComparer.Ordinal).ToArray());
        }

        public async Task RequireAsync(IEnumerable<string> keys, CancellationToken cancellationToken)
        {
            var granted = await ReadCurrentAsync(cancellationToken);
            if (keys.Any(key => !granted.Contains(key, StringComparer.Ordinal))) throw new UnauthorizedAccessException();
        }
    }
}
