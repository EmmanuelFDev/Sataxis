using System.Security.Claims;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using SATAxis.Application.Abstractions;
using SATAxis.Domain.Entities;

namespace SATAxis.Api.Security;

internal static class SysUserSessionValidation
{
    internal static async Task ValidateAsync(TokenValidatedContext context)
    {
        if (!Guid.TryParse(context.Principal?.FindFirstValue(ClaimTypes.NameIdentifier), out var publicId))
        {
            context.Fail("El token no identifica un Usuario del Sistema válido.");
            return;
        }

        var http = context.HttpContext;
        var user = await http.RequestServices.GetRequiredService<ISysUserIdentityResolver>()
            .ReadActiveSessionAsync(publicId, http.RequestAborted);
        if (user is null)
        {
            context.Fail("El Usuario del Sistema fue desactivado o eliminado.");
            return;
        }
        if (!string.Equals(context.Principal?.FindFirstValue("auth_source"), user.AuthenticationSource, StringComparison.OrdinalIgnoreCase))
        {
            context.Fail("El mecanismo de autenticación del Usuario cambió. Vuelva a iniciar sesión.");
            return;
        }
        var recoveryClaim = context.Principal?.FindFirstValue(JwtTokenFactory.AdministrativeRecoveryRevisionClaim);
        if (!string.Equals(recoveryClaim, user.AdministrativeRecoveryRevision?.ToString("D"), StringComparison.Ordinal))
        {
            context.Fail("El acceso administrativo fue recuperado. Vuelva a iniciar sesión.");
            return;
        }
        if (user.AuthenticationSource == SysAuthenticationSources.ActiveDirectory || user.UserType == SysUserTypes.ExternalAd)
        {
            var sessions = http.RequestServices.GetRequiredService<IExternalDirectorySessionValidator>();
            if (!await sessions.IsValidAsync(context.Principal?.FindFirstValue(JwtTokenFactory.DirectoryRevisionClaim), http.RequestAborted))
            {
                context.Fail("La configuración de Active Directory cambió. Vuelva a iniciar sesión.");
                return;
            }
        }

        // Sólo esta petición: no conservar una activación o una fuente de autenticación entre lecturas.
        http.Features.Set(user);
    }
}
